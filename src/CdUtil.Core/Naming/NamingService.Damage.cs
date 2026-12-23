using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// Marking the library files of tracks with damaged audio.
public sealed partial class NamingService
{
    // @spec NAME-131, NAME-132, NAME-133, NAME-134, NAME-135, NAME-138, NAME-140, NAME-141
    public async Task MarkDamageAsync(DiscIdentity disc, bool mark, CancellationToken cancellationToken)
    {
        var turn = TurnOf(disc);
        await turn.WaitAsync(cancellationToken);
        try
        {
            if (records.Get(disc) is not { State: DiscState.Finished } entry
                || PartOf(entry, PartKind.AudioTracks) is not { PendingOperation: null } part
                || !await library.IsReachableAsync(entry.SaveFolder, cancellationToken))
            {
                return;
            }

            foreach (var item in part.Items.ToList())
            {
                if (item.LibraryFiles.Count == 0 || item.StillChecking || item.LibraryFilesOutdated)
                {
                    continue;
                }

                var sectors = mark ? Damage.Sectors(SectionRatings.Unsettled(item.FlaggedRegions, item.Heard, item.Splits), item.Verdict, item.SoundsFine) : 0;
                if (sectors == (item.Mark?.Sectors ?? 0) && item.Mark?.Pending != true)
                {
                    continue;
                }

                if (!await MarkTrackAsync(disc, item, sectors, cancellationToken))
                {
                    return;
                }
            }
        }
        finally
        {
            turn.Release();
        }
    }

    // False when it could not be finished, and stays pending.
    private async Task<bool> MarkTrackAsync(DiscIdentity disc, DiscItem item, int sectors, CancellationToken cancellationToken)
    {
        var number = item.TrackNumber!.Value;
        Task Record(DamageMark? mark) => UpdatePartAsync(disc, PartKind.AudioTracks, _ => true, p => p with
        {
            Items = p.Items.Select(i => i.TrackNumber == number ? i with { Mark = mark } : i).ToList(),
        });

        // Recorded first, so that a stop part way is taken up again.
        await Record(new DamageMark(sectors, true));
        Decide(disc, $"marking track {number}: {sectors} damaged sectors");

        var damaged = Damage.Renames(sectors);
        var error = await library.MarkTrackAsync(disc, number, damaged, cancellationToken);
        if (error is not null)
        {
            diagnostics.Log(LogLevel.Warning, Component, disc, $"track {number} not marked: {error.Kind}: {error.Detail}");
            return false;
        }

        var fields = new TagFields(null, null, null, null, null, null, null, null, null, false,
            sectors > 0 ? Damage.Comment(sectors) : null);
        var files = PartOf(records.Get(disc), PartKind.AudioTracks)!.Items.First(i => i.TrackNumber == number).LibraryFiles;
        foreach (var file in files)
        {
            if (!await RewriteAsync(disc, item, file.RelativePath, fields, null, TagWriteMode.DamageMarkOnly, cancellationToken, damaged))
            {
                return false;
            }
        }

        await Record(sectors > 0 ? new DamageMark(sectors, false) : null);
        return true;
    }

    /// <summary>A ripped track's tags, with the mark its files are recorded as carrying.</summary>
    // @spec NAME-137
    private static TagFields Marked(TagFields fields, DiscItem? item) =>
        item?.Mark is not { Sectors: > 0 } mark
            ? fields
            : fields with
            {
                Title = fields.Title is { } title ? Damage.Marked(title, Damage.Renames(mark.Sectors)) : null,
                Comment = Damage.Comment(mark.Sectors),
            };
}
