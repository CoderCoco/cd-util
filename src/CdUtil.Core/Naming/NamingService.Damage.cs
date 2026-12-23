using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// Marking the library files of tracks with damaged audio.
public sealed partial class NamingService
{
    // @spec NAME-131, NAME-132, NAME-133, NAME-134, NAME-135, NAME-138, NAME-142, NAME-145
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

                var target = mark ? Damage.Of(item) : new DamageMark(0, false, "");
                if (target.Sectors == (item.Mark?.Sectors ?? 0)
                    && Damage.SuffixOf(target) == Damage.SuffixOf(item.Mark)
                    && target.Slight == (item.Mark?.Slight ?? false)
                    && item.Mark?.Pending != true)
                {
                    continue;
                }

                // A track whose files cannot be changed now does not hold up the others.
                await MarkTrackAsync(disc, item, target, cancellationToken);
            }
        }
        finally
        {
            turn.Release();
        }
    }

    // Left pending when it cannot be finished.
    private async Task MarkTrackAsync(DiscIdentity disc, DiscItem item, DamageMark target, CancellationToken cancellationToken)
    {
        var number = item.TrackNumber!.Value;
        Task Record(DamageMark? mark) => UpdatePartAsync(disc, PartKind.AudioTracks, _ => true, p => p with
        {
            Items = p.Items.Select(i => i.TrackNumber == number ? i with { Mark = mark } : i).ToList(),
        });

        // Recorded first, so that a stop part way is taken up again.
        await Record(target with { Pending = true });
        var suffix = Damage.SuffixOf(target);
        Decide(disc, $"marking track {number}: {target.Sectors} damaged sectors, label '{suffix.Trim()}'");

        var title = PartOf(records.Get(disc), PartKind.AudioTracks)!.Naming.AppliedResult?.Tracks
            .FirstOrDefault(t => t.Number == number)?.Title ?? TagPlan.PlaceholderTitle(number);
        var error = await library.MarkTrackAsync(disc, number, suffix, title, cancellationToken);
        if (error is not null)
        {
            diagnostics.Log(LogLevel.Warning, Component, disc, $"track {number} not marked: {error.Kind}: {error.Detail}");
            return;
        }

        var note = Damage.NoteOf(target);
        var fields = new TagFields(title, null, null, null, null, null, null, null, null, false, note);
        var files = PartOf(records.Get(disc), PartKind.AudioTracks)!.Items.First(i => i.TrackNumber == number).LibraryFiles;
        foreach (var file in files)
        {
            if (!await RewriteAsync(disc, item, file.RelativePath, fields, null, TagWriteMode.DamageMarkOnly, cancellationToken, suffix, missingIsDone: true))
            {
                return;
            }
        }

        await Record(note is null && suffix.Length == 0 ? null : target);
    }

    /// <summary>A ripped track's tags, with the mark its files are recorded as carrying.</summary>
    // @spec NAME-137
    private static TagFields Marked(TagFields fields, DiscItem? item) =>
        item?.Mark is not { } mark
            ? fields
            : fields with
            {
                Title = fields.Title is { } title ? title + Damage.SuffixOf(mark) : null,
                Comment = Damage.NoteOf(mark),
            };
}
