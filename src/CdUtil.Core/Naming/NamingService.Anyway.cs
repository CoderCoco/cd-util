using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// Files without names of their own, once their part has been named.
public sealed partial class NamingService
{
    // Discs whose typed name has had its search answered in full.
    private readonly HashSet<DiscIdentity> typedSearched = new();

    // @spec NAME-103
    public async Task WriteTagsToPlacedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool Late(DiscItem i) => SamePath(i.DiscPath, discPath) && i.LackedNames == true && i.LibraryFiles.Count > 0;

        var turn = TurnOf(disc);
        await turn.WaitAsync(cancellationToken);
        try
        {
            // Pending, so that a save folder lost meanwhile does not lose the write.
            var stored = await UpdatePartAsync(disc, PartKind.AudioFiles,
                p => p.Naming.AppliedResult is not null && p.Items.Any(Late),
                p =>
                {
                    var pending = p.PendingOperation;
                    var remaining = (pending?.RemainingLibraryPaths ?? Array.Empty<string>())
                        .Concat(p.Items.Where(Late).SelectMany(i => i.LibraryFiles).Select(f => f.RelativePath))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    return p with
                    {
                        PendingOperation = new PendingOperation(
                            pending?.Kind ?? PendingOperationKind.Retag, p.Naming.AppliedResult!, remaining),
                    };
                });
            if (stored is not null)
            {
                await PerformAsync(disc, PartKind.AudioFiles, cancellationToken);
            }
        }
        finally
        {
            turn.Release();
        }
    }

    // "Use this name anyway": a result the person typed, with no release behind it.
    private static bool IsTyped(NamingResult? result)
        => result is { Source: NamingSource.ByPerson, ReleaseId: null };

    private static bool SameTyped(NamingResult? result, NamingResult typed)
        => IsTyped(result) && result!.AlbumArtist == typed.AlbumArtist && result.AlbumTitle == typed.AlbumTitle;

    // @spec NAME-105
    private void StartTypedFillIn(DiscIdentity disc)
    {
        lock (gate)
        {
            typedSearched.Remove(disc);
        }

        Track(AfterRunningWork(disc, async () =>
        {
            var (failed, answered) = await FillTypedGroupAsync(disc, CancellationToken.None);
            if (failed)
            {
                await SetNamingAsync(disc, PartKind.AudioFiles, p => !p.Naming.RetryDue, n => n with { RetryDue = true });
            }

            if (answered)
            {
                Track(RetryDueAsync(RetryTrigger.OtherRequestSucceeded, null, disc));
            }
        }));
    }

    // Unlike Exclusive, never settles for work already running, which may have passed a file by.
    private async Task AfterRunningWork(DiscIdentity disc, Func<Task> work)
    {
        var started = false;
        while (!started)
        {
            await Exclusive((disc, PartKind.AudioFiles), () =>
            {
                started = true;
                return work();
            });
        }
    }

    // The files that took the typed name, as one group. The cover and year found are kept with
    // the applied result, which gives them to the files not yet in the library.
    // @spec NAME-104, NAME-105, NAME-106, NAME-107
    private async Task<(bool Failed, bool Answered)> FillTypedGroupAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        var entry = records.Get(disc);
        var part = PartOf(entry, PartKind.AudioFiles);
        if (entry is null || part?.Naming.AppliedResult is not { } typed || !IsTyped(typed)
            || typed.AlbumArtist == NameRules.UnknownArtist
            // Until every file is read, the size of the group is not known.
            || part.Items.Any(i => i.State == ItemState.Pending))
        {
            return (false, false);
        }

        var group = FileOrder(part).Where(TookTypedName).ToList();
        if (group.Count == 0)
        {
            return (false, false);
        }

        bool searched;
        lock (gate)
        {
            searched = typedSearched.Contains(disc);
        }

        var failed = false;
        var answered = false;
        if (!searched && (typed.Year is null || typed.FrontCover is null))
        {
            var wanted = false;
            var coverWanted = false;
            foreach (var item in group)
            {
                // A file not yet in the library may turn out to lack either.
                var info = await ReadInfoAsync(entry, item, cancellationToken);
                wanted |= info is null || !info.HasCover || info.Fields.Year is null;
                coverWanted |= info is null || !info.HasCover;
            }

            if (!wanted)
            {
                return (false, false);
            }

            var (matches, error) = await MatchingReleasesAsync(typed.AlbumTitle, typed.AlbumArtist, group.Count, cancellationToken);
            if (matches is null)
            {
                Decide(disc, $"fill-in of \"{typed.AlbumTitle}\": no answer, to be retried: {error}");
                return (true, false);
            }

            answered = true;
            if (matches.Count != 1)
            {
                Decide(disc, $"fill-in of \"{typed.AlbumTitle}\": {matches.Count} releases match, nothing added");
            }
            else
            {
                byte[]? cover = null;
                if (coverWanted)
                {
                    (cover, failed) = await CoverAsync(disc, matches[0], cancellationToken);
                }

                var year = NameRules.Year(matches[0]);
                Decide(disc, $"fill-in of \"{typed.AlbumTitle}\": adding cover and year from release {matches[0].Id}");
                await UpdatePartAsync(disc, PartKind.AudioFiles, p => SameTyped(p.Naming.AppliedResult, typed), p => p with
                {
                    Naming = p.Naming with
                    {
                        AppliedResult = p.Naming.AppliedResult! with
                        {
                            Year = p.Naming.AppliedResult!.Year ?? year,
                            FrontCover = p.Naming.AppliedResult!.FrontCover ?? cover,
                        },
                    },
                });
            }

            if (!failed)
            {
                lock (gate)
                {
                    typedSearched.Add(disc);
                }
            }
        }

        // No rename may move the files while they are being written.
        var turn = TurnOf(disc);
        await turn.WaitAsync(cancellationToken);
        try
        {
            entry = records.Get(disc);
            part = PartOf(entry, PartKind.AudioFiles);
            if (entry is null || part?.Naming.AppliedResult is not { } found || !SameTyped(found, typed)
                || (found.Year is null && found.FrontCover is null))
            {
                return (failed, answered);
            }

            foreach (var item in FileOrder(part).Where(i => TookTypedName(i) && i.LibraryFiles.Count > 0))
            {
                if (await ReadInfoAsync(entry, item, cancellationToken) is { } info
                    && !await AddMissingAsync(disc, item, info, found.Year, found.FrontCover, null, cancellationToken))
                {
                    break;
                }
            }
        }
        finally
        {
            turn.Release();
        }

        return (failed, answered);
    }

    private static bool TookTypedName(DiscItem item) => item.LackedNames == true && item.Given is not null;
}
