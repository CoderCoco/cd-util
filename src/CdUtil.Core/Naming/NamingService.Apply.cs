using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// Applying a result to the library, and filling in copied files.
public sealed partial class NamingService
{
    private readonly Dictionary<DiscIdentity, SemaphoreSlim> applying = new();

    // @spec NAME-063
    public async Task CompletePendingAsync(CancellationToken cancellationToken)
    {
        foreach (var entry in records.GetWithPendingOperation())
        {
            if (!await library.IsReachableAsync(entry.SaveFolder, cancellationToken))
            {
                continue;
            }

            foreach (var part in entry.Parts.Where(p => p.PendingOperation is not null))
            {
                var turn = TurnOf(entry.Identity);
                await turn.WaitAsync(cancellationToken);
                try
                {
                    Decide(entry.Identity, $"{part.Kind}: completing a pending naming operation");
                    await PerformAsync(entry.Identity, part.Kind, cancellationToken);
                }
                finally
                {
                    turn.Release();
                }
            }
        }
    }

    // @spec NAME-051, NAME-052, NAME-053, NAME-054, NAME-066, NAME-108
    public async Task FillInAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var work = AfterRunningWork(disc, () => FillInPartAsync(disc, cancellationToken));
        Track(work);
        await work;
    }

    private async Task FillInPartAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        var entry = records.Get(disc);
        var part = PartOf(entry, PartKind.AudioFiles);
        if (entry is null || part is null)
        {
            return;
        }

        var (failed, answered) = await FillTypedGroupAsync(disc, cancellationToken);

        // Every file of the disc that kept its own names, grouped as it was placed. Those that
        // lacked them were named from a release, or make up the typed group.
        var named = new List<(DiscItem Item, EmbeddedInfo Info, string Folder)>();
        foreach (var item in FileOrder(part))
        {
            if (item.LibraryFiles.Count == 0 || item.LibraryFiles[0].Tree == LibraryTree.Discs
                || (item.LackedNames == true && part.Naming.AppliedResult is not null))
            {
                continue;
            }

            var info = await ReadInfoAsync(entry, item, cancellationToken);
            var segments = item.LibraryFiles[0].RelativePath.Split('\\');
            if (info is not null && Blank(info.Fields.Title) is not null && Blank(info.Fields.Album) is not null && segments.Length > 2)
            {
                named.Add((item, info, segments[1]));
            }
        }

        foreach (var group in named.GroupBy(f => (Folder: f.Folder.ToUpperInvariant(), Album: f.Info.Fields.Album!.ToUpperInvariant())))
        {
            var files = group.ToList();
            if (files.All(f => f.Info.HasCover && f.Info.Fields.Year is not null))
            {
                continue;
            }

            var album = files[0].Info.Fields.Album!;
            var folder = files[0].Folder;
            // The folder name is the file-system-safe form; prefer the tag it was made from.
            var artist = files
                .SelectMany(f => new[] { f.Info.Fields.AlbumArtist, f.Info.Fields.Artist })
                .FirstOrDefault(a => Blank(a) is not null && NameRules.Same(a, folder)) ?? folder;

            var (matches, error) = await MatchingReleasesAsync(album, artist, files.Count, cancellationToken);
            if (matches is null)
            {
                Decide(disc, $"fill-in of \"{album}\": no answer, to be retried: {error}");
                failed = true;
                continue;
            }

            answered = true;
            if (matches.Count != 1)
            {
                Decide(disc, $"fill-in of \"{album}\": {matches.Count} releases match, nothing added");
                continue;
            }

            byte[]? cover = null;
            if (files.Any(f => !f.Info.HasCover))
            {
                var (found, coverFailed) = await CoverAsync(disc, matches[0], cancellationToken);
                cover = found;
                failed |= coverFailed;
            }

            var year = NameRules.Year(matches[0]);
            Decide(disc, $"fill-in of \"{album}\": adding cover and year from release {matches[0].Id}");
            foreach (var (item, info, _) in files)
            {
                // Not a pending operation: files not reached simply stay as they were.
                // @spec NAME-175
                var genre = matches[0].Media.Where(m => m.Tracks.Count == files.Count)
                    .SelectMany(m => m.Tracks)
                    .FirstOrDefault(t => NameRules.Same(t.Title, info.Fields.Title!))?.Genre;
                if (!await AddMissingAsync(disc, item, info, year, cover, genre, cancellationToken))
                {
                    return;
                }
            }
        }

        var coverDue = PartOf(records.Get(disc), PartKind.AudioFiles)?.Naming.AppliedResult is { FrontCover: null, ReleaseId: not null }
                       && part.Naming.RetryDue;
        var due = failed || coverDue;
        await SetNamingAsync(disc, PartKind.AudioFiles, p => p.Naming.RetryDue != due, n => n with { RetryDue = due });
        if (answered)
        {
            Track(RetryDueAsync(RetryTrigger.OtherRequestSucceeded, null, disc));
        }
    }

    // The releases that match a group by title, artist and track count; null when there was no answer.
    // @spec NAME-053, NAME-054
    private async Task<(List<MbRelease>? Matches, string? Error)> MatchingReleasesAsync(
        string album, string artist, int fileCount, CancellationToken cancellationToken)
    {
        var reply = await musicBrainz.SearchReleasesAsync(album, artist, cancellationToken, fewestTracks: fileCount);
        if (!reply.Answered)
        {
            return (null, reply.Error);
        }

        return (reply.Value!
            .Where(r => NameRules.Same(r.Title, album)
                        && NameRules.Same(NameRules.AlbumArtist(r), artist)
                        && r.Media.Any(m => m.Tracks.Count == fileCount))
            .ToList(), null);
    }

    // Adds the cover and year a file lacks. False when the change could not be made.
    // @spec NAME-051
    private async Task<bool> AddMissingAsync(
        DiscIdentity disc, DiscItem item, EmbeddedInfo info, int? year, byte[]? cover, string? genre,
        CancellationToken cancellationToken)
    {
        var addYear = info.Fields.Year is null ? year : null;
        var addCover = info.HasCover ? null : cover;
        if (addYear is null && addCover is null)
        {
            return true;
        }

        var fields = new TagFields(null, null, null, null, null, null, null, null, addYear, false) { Genre = genre };
        return await RewriteAsync(disc, item, item.LibraryFiles[0].RelativePath, fields, addCover,
            TagWriteMode.FillEmptyFieldsOnly, cancellationToken);
    }

    // False when the answer was not written: `stillWanted` is asked as it is about to be.
    private Task<bool> ApplyByPersonAsync(
        DiscIdentity disc, PartKind part, int answer, Func<bool> stillWanted, NamingResult result, bool retryCover)
        => ApplyAsync(disc, part, _ => stillWanted(),
            n =>
            {
                lock (gate)
                {
                    written[(disc, part)] = answer;
                }

                return n with { Status = NamingStatus.ByPerson, AppliedResult = result, RetryDue = retryCover };
            },
            PendingOperationKind.Rename);

    // Stores the result with a pending operation, then carries it out.
    // @spec NAME-002, NAME-004, NAME-060, NAME-062, NAME-065, NAME-097, NAME-100
    private async Task<bool> ApplyAsync(
        DiscIdentity disc,
        PartKind kind,
        Func<DiscPart, bool> guard,
        Func<PartNaming, PartNaming> change,
        PendingOperationKind operation)
    {
        var turn = TurnOf(disc);
        await turn.WaitAsync();
        try
        {
            var stored = await UpdatePartAsync(disc, kind, guard, p =>
            {
                var naming = change(p.Naming);
                // A rename not yet done must not be lost to a later retag.
                var pendingKind = p.PendingOperation?.Kind == PendingOperationKind.Rename ? PendingOperationKind.Rename : operation;
                return p with
                {
                    // Recorded with the result itself, for the files not yet in the library.
                    Items = kind == PartKind.AudioFiles ? WithGivenNames(p, naming.AppliedResult!, _ => true) : p.Items,
                    Naming = naming,
                    PendingOperation = new PendingOperation(pendingKind, naming.AppliedResult!, Paths(p)),
                };
            });
            if (stored is null)
            {
                return false;
            }

            Raise(disc, kind, stored.Naming.Status);
            await PerformAsync(disc, kind, CancellationToken.None);
            return true;
        }
        finally
        {
            turn.Release();
        }
    }

    // Carries out a part's pending operation from the disc record alone. It stays pending if
    // interrupted.
    // @spec NAME-059, NAME-060, NAME-063, NAME-064, NAME-065
    private async Task PerformAsync(DiscIdentity disc, PartKind kind, CancellationToken cancellationToken)
    {
        var part = PartOf(records.Get(disc), kind);
        if (part?.PendingOperation is not { } operation)
        {
            return;
        }

        var result = operation.Result;
        if (operation.Kind == PendingOperationKind.Rename)
        {
            var files = kind == PartKind.AudioTracks
                ? null
                : FileOrder(part)
                    .Select((item, i) =>
                    {
                        var given = TagPlan.Given(result, i, item.DiscPath!);
                        return new RenamedFile(item.DiscPath!, given.TrackNumber, given.Title);
                    })
                    .ToList();
            var error = await library.RenamePartAsync(disc, kind, result, files, cancellationToken);
            if (error is not null)
            {
                diagnostics.Log(LogLevel.Warning, Component, disc, $"rename left pending: {error.Kind}: {error.Detail}");
                return;
            }

            part = await UpdatePartAsync(disc, kind, p => p.PendingOperation is not null,
                p => p with { PendingOperation = new PendingOperation(PendingOperationKind.Retag, result, Paths(p)) });
            if (part is null)
            {
                return;
            }
        }

        var remaining = new HashSet<string>(part.PendingOperation!.RemainingLibraryPaths, StringComparer.OrdinalIgnoreCase);
        var items = kind == PartKind.AudioTracks ? part.Items.ToList() : FileOrder(part);
        var trackCount = records.Get(disc) is { } entry ? AudioNumbers(entry).Count : 0;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var fields = kind == PartKind.AudioTracks
                ? Marked(TagPlan.Ripped(result, item.TrackNumber ?? 0, trackCount, default), item)
                : TagPlan.Copied(result, i);
            var mode = kind == PartKind.AudioTracks ? TagWriteMode.EncodedByApp : TagWriteMode.FillEmptyFieldsOnly;
            foreach (var file in item.LibraryFiles.Where(f => remaining.Contains(f.RelativePath)))
            {
                if (!await RewriteAsync(disc, item, file.RelativePath, fields, result.FrontCover, mode, cancellationToken, missingIsDone: true))
                {
                    return;
                }

                await UpdatePartAsync(disc, kind, p => p.PendingOperation is not null, p => p with
                {
                    PendingOperation = p.PendingOperation! with
                    {
                        RemainingLibraryPaths = p.PendingOperation.RemainingLibraryPaths
                            .Where(x => !string.Equals(x, file.RelativePath, StringComparison.OrdinalIgnoreCase))
                            .ToList(),
                    },
                });
            }

            SongTagged(disc, kind, i + 1);
        }

        await UpdatePartAsync(disc, kind, p => p.PendingOperation is not null, p => p with { PendingOperation = null });
    }

    // One tag change, made to a copy handed out by Library. False when it could not be made.
    // @spec NAME-059, NAME-064, NAME-075, NAME-078, NAME-079
    private async Task<bool> RewriteAsync(
        DiscIdentity disc,
        DiscItem item,
        string relativePath,
        TagFields fields,
        byte[]? cover,
        TagWriteMode mode,
        CancellationToken cancellationToken,
        string titleSuffix = "",
        bool missingIsDone = false)
    {
        // The copy ends in .part, so the format is told from the library path.
        var scaled = await ScaledAsync(disc, cover, TagPlan.CoverLimit(relativePath), cancellationToken);
        var written = true;
        try
        {
            var error = await library.RewriteFileAsync(
                disc,
                relativePath,
                async (copy, token) => written = await tagWriter.WriteAsync(copy, new TagWriteRequest(fields, scaled, mode, titleSuffix), token),
                cancellationToken);
            // A file the person removed has nothing left to write.
            // @spec NAME-180, DATA-044
            if (error is { Kind: LibraryErrorKind.Missing } && missingIsDone)
            {
                return true;
            }

            if (error is not null)
            {
                diagnostics.Log(LogLevel.Warning, Component, disc, $"tags not rewritten for {relativePath}: {error.Kind}: {error.Detail}");
                return false;
            }
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            diagnostics.Log(LogLevel.Warning, Component, disc, $"tags not rewritten for {relativePath}: {error.Message}");
            return false;
        }

        if (!written)
        {
            await MarkTagsNotWritableAsync(disc, item, relativePath);
        }

        return true;
    }

    // @spec NAME-059
    private async Task MarkTagsNotWritableAsync(DiscIdentity disc, DiscItem item, string path)
    {
        Decide(disc, $"tags of {path} cannot be written in this format");
        var kind = item.DiscPath is null ? PartKind.AudioTracks : PartKind.AudioFiles;
        await UpdatePartAsync(disc, kind, _ => true, p => p with
        {
            Items = p.Items
                .Select(i => i.TrackNumber == item.TrackNumber && i.DiscPath == item.DiscPath ? i with { TagsNotWritable = true } : i)
                .ToList(),
        });
    }

    // The part's items, with a number and title given to those chosen that lacked names.
    // @spec NAME-097, NAME-099, NAME-100
    private static List<DiscItem> WithGivenNames(DiscPart part, NamingResult result, Func<DiscItem, bool> chosen)
    {
        var order = FileOrder(part).Select(i => i.DiscPath!).ToList();
        return part.Items
            .Select(i => i.LackedNames == true && chosen(i)
                ? i with { Given = TagPlan.Given(result, order.IndexOf(i.DiscPath!), i.DiscPath!) }
                : i)
            .ToList();
    }

    // @spec NAME-073, NAME-074, NAME-075, NAME-076, NAME-084
    private async Task<byte[]?> ScaledAsync(DiscIdentity disc, byte[]? cover, int limit, CancellationToken cancellationToken)
    {
        if (cover is null)
        {
            return null;
        }

        try
        {
            return await imageScaler.ToJpegWithinAsync(cover, limit, limit, cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            diagnostics.Log(LogLevel.Warning, Component, disc, "cover could not be converted, none embedded: " + error.Message);
            return null;
        }
    }

    private SemaphoreSlim TurnOf(DiscIdentity disc)
    {
        lock (gate)
        {
            if (!applying.TryGetValue(disc, out var turn))
            {
                applying[disc] = turn = new SemaphoreSlim(1, 1);
            }

            return turn;
        }
    }

    private async Task SetNamingAsync(DiscIdentity disc, PartKind kind, Func<DiscPart, bool> guard, Func<PartNaming, PartNaming> change)
    {
        var before = PartOf(records.Get(disc), kind)?.Naming;
        var stored = await UpdatePartAsync(disc, kind, guard, p => p with { Naming = change(p.Naming) });
        if (stored is not null && before is not null && stored.Naming.Status != before.Status)
        {
            Raise(disc, kind, stored.Naming.Status);
        }
    }

    // Changes one part if it passes the guard at the moment of writing; null when it did not.
    private async Task<DiscPart?> UpdatePartAsync(DiscIdentity disc, PartKind kind, Func<DiscPart, bool> guard, Func<DiscPart, DiscPart> change)
    {
        if (PartOf(records.Get(disc), kind) is not { } current || !guard(current))
        {
            return null;
        }

        var changed = false;
        var stored = await records.UpdateAsync(
            disc,
            entry => entry with
            {
                Parts = entry.Parts.Select(p =>
                {
                    if (p.Kind != kind || !guard(p))
                    {
                        return p;
                    }

                    changed = true;
                    return change(p);
                }).ToList(),
            },
            CancellationToken.None);
        return changed ? PartOf(stored, kind) : null;
    }

    private static List<string> Paths(DiscPart part)
        => part.Items.SelectMany(i => i.LibraryFiles).Select(f => f.RelativePath).ToList();

    private void Raise(DiscIdentity disc, PartKind part, NamingStatus status)
        => NamingChanged?.Invoke(this, new NamingChangedEvent(disc, part, status));
}
