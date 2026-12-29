using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

// How the person rated the sections of a finished disc's tracks, and where they split them.
public sealed partial class DiscSession
{
    // @spec SES-290, SES-291, SES-292, SES-296, SES-297
    public async Task RateSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, int? rating, CancellationToken cancellationToken)
    {
        var stretch = new TrackStretch(startSector, lengthSectors);
        if (rating is < 1 or > 5 || !CanRate(disc, trackNumber, stretch))
        {
            return;
        }

        await SayAsync(disc, trackNumber, stretch, rating is { } said ? HeardSection.Rated(startSector, lengthSectors, said) : null);
    }

    // @spec SES-294, SES-295, SES-296
    public async Task SplitSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, IReadOnlyList<int> dividers, CancellationToken cancellationToken)
    {
        var section = new TrackStretch(startSector, lengthSectors);
        if (!CanRate(disc, trackNumber, section))
        {
            return;
        }

        var split = new SectionSplit(
            startSector, lengthSectors, dividers.Where(d => d > section.StartSector && d < section.EndSector).Distinct().Order().ToArray());
        await ChangeTrackAsync(disc, trackNumber, item =>
        {
            var over = (item.Splits ?? Array.Empty<SectionSplit>()).Where(s => s.Stretch.Overlaps(section)).ToArray();
            var before = over.Length == 0
                ? new[] { (section, SectionRatings.Of(section, SpotsToHear(item), item.Heard)) }
                : over.SelectMany(s => s.Pieces())
                    .Select(p => (p, item.Heard?.FirstOrDefault(h => h.Holds(p.StartSector, p.LengthSectors))))
                    .ToArray();
            return item with
            {
                Heard = (item.Heard ?? Array.Empty<HeardSection>())
                    .SelectMany(h => Outside(h, section, item))
                    .Concat(SectionRatings.Carried(before, split.Pieces()))
                    .ToList(),
                Splits = (item.Splits ?? Array.Empty<SectionSplit>())
                    .Except(over)
                    .Concat(split.Dividers.Count > 0 ? new[] { split } : Array.Empty<SectionSplit>())
                    .OrderBy(s => s.StartSector)
                    .ToList(),
            };
        });
    }

    private static IReadOnlyList<TrackStretch> SpotsToHear(DiscItem item) => SectionRatings.Spots(item);

    /// <summary>
    /// What is left of something said once a stretch is judged anew: all of it where they are apart, and
    /// otherwise each side of the stretch that still holds a section's spot.
    /// </summary>
    // @spec SES-290
    private static IEnumerable<HeardSection> Outside(HeardSection said, TrackStretch stretch, DiscItem item)
    {
        if (!said.Overlaps(stretch.StartSector, stretch.LengthSectors))
        {
            return new[] { said };
        }

        var listed = SpotsToHear(item).Concat(SectionRatings.ToConfirm(item)).Concat(SectionRatings.Marked(item)).ToArray();
        var end = said.StartSector + said.LengthSectors;
        return new[]
            {
                new TrackStretch(said.StartSector, stretch.StartSector - said.StartSector),
                new TrackStretch(stretch.EndSector, end - stretch.EndSector),
            }
            .Where(side => side.LengthSectors > 0 && listed.Any(side.Holds))
            .Select(side => new HeardSection(side.StartSector, side.LengthSectors, said.Fine, said.Rating));
    }

    // @spec SES-290, SES-296
    private bool CanRate(DiscIdentity disc, int trackNumber, TrackStretch stretch)
    {
        if (_reading?.Identity == disc
            || stretch is not { StartSector: >= 0, LengthSectors: > 0 }
            || _records.Get(disc) is not { State: DiscState.Finished } entry
            || AudioTrack(entry, trackNumber) is not { State: ItemState.Placed, StillChecking: false, ReadingAgain: null } item)
        {
            return false;
        }

        if (item.Splits?.Any(s => s.Pieces().Contains(stretch)) == true)
        {
            return true;
        }

        // @spec SES-343, SES-347
        if (SectionRatings.ToConfirm(item).Concat(SectionRatings.Marked(item)).Any(stretch.Overlaps))
        {
            return true;
        }

        var spots = SpotsToHear(item);
        return spots.Count > 0
            ? spots.Any(stretch.Overlaps)
            : item.Verdict is { Kind: TrackVerdictKind.Differs }
                && stretch.StartSector == 0
                && stretch.LengthSectors == entry.Description.TableOfContents.Value?.Tracks
                    .FirstOrDefault(t => t.Number == trackNumber)?.LengthSectors;
    }

    /// <summary>Records what was said of a stretch, null for nothing, in place of what was said before.</summary>
    // @spec SES-283, SES-284, SES-291, SES-292, SES-297
    private Task SayAsync(DiscIdentity disc, int trackNumber, TrackStretch stretch, HeardSection? said) =>
        ChangeTrackAsync(disc, trackNumber, item =>
        {
            // What was said of a marked part stands beside what is said of the whole track around it.
            // @spec SES-347
            var marked = SectionRatings.Marked(item);
            bool Inside(TrackStretch s) => marked.Any(m => m.Holds(s));
            var heard = (item.Heard ?? Array.Empty<HeardSection>())
                .SelectMany(h => Inside(new TrackStretch(h.StartSector, h.LengthSectors)) != Inside(stretch)
                    ? new[] { h }
                    : Outside(h, stretch, item))
                .ToList();
            if (said is not null)
            {
                heard.Add(said);
            }

            // Judged as a whole, a section is no longer in pieces.
            var splits = item.Splits?.Where(s => s.Pieces().Contains(stretch) || !s.Stretch.Overlaps(stretch)).ToList();
            // @spec SES-345
            var settles = SpotsToHear(item).Count > 0 || item.Verdict is { Kind: TrackVerdictKind.Differs };
            var fine = said is { Fine: true } && heard.All(h => h.Rating is not >= 3)
                && (item.SoundsFine || settles && SectionRatings.AllFine(SpotsToHear(item), heard, splits, SectionRatings.Marked(item)));
            return item with { Heard = heard, Splits = splits, SoundsFine = fine };
        });

    private async Task ChangeTrackAsync(DiscIdentity disc, int trackNumber, Func<DiscItem, DiscItem> change)
    {
        await _records.UpdateAsync(
            disc,
            e => e with
            {
                Parts = e.Parts.Select(p => p.Kind != PartKind.AudioTracks ? p : p with
                {
                    Items = p.Items.Select(i => i.TrackNumber != trackNumber ? i : change(i)).ToList(),
                }).ToList(),
            },
            _closing.Token);
        Changed();
        MarkDamage(disc);
    }
}
