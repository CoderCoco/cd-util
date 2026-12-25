using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// The online side of naming: disc-ID lookups, covers, retries.
public sealed partial class NamingService
{
    private async Task NameAudioAsync(DiscRecordEntry entry)
    {
        var disc = entry.Identity;
        if (CompleteText(entry.Description) is { } text)
        {
            // @spec NAME-012, NAME-013
            Decide(disc, "named from complete on-disc text");
            // Marked for retry until the year-and-cover lookup answers, so that it is not lost.
            await ApplyAsync(disc, PartKind.AudioTracks,
                p => p.Naming.Status == NamingStatus.LookingUp,
                n => n with { Status = NamingStatus.Confident, AppliedResult = text, RetryDue = true },
                PendingOperationKind.Rename);
            await YearAndCoverAsync(disc);
        }
        else
        {
            await LookUpNamesAsync(disc, NamingStatus.LookingUp);
        }
    }

    // @spec NAME-010, NAME-011
    private static NamingResult? CompleteText(DiscDescription description)
    {
        var text = description.OnDiscText.Value?.Decoded;
        var numbers = NameRules.AudioTracks(description).Select(t => t.Number).ToList();
        if (text is null || numbers.Count == 0 || Blank(text.AlbumTitle) is null || Blank(text.AlbumArtist) is null)
        {
            return null;
        }

        var tracks = new List<NamedTrack>();
        foreach (var number in numbers)
        {
            var track = text.Tracks.FirstOrDefault(t => t.Number == number);
            if (Blank(track?.Title) is not { } title)
            {
                return null;
            }

            tracks.Add(new NamedTrack(number, title, Blank(track!.Artist)));
        }

        return new NamingResult(
            text.AlbumArtist!.Trim(), text.AlbumTitle!.Trim(), null, null, null, tracks, null, NamingSource.OnDiscText, null);
    }

    // The disc-ID lookup for names. Nothing is stored unless the part still has the status it
    // had when the lookup was asked for.
    // @spec NAME-005, NAME-020, NAME-021, NAME-022, NAME-023, NAME-024, NAME-027, NAME-028, NAME-040, NAME-041, NAME-044, NAME-045, NAME-109, NAME-120
    private async Task LookUpNamesAsync(DiscIdentity disc, NamingStatus expected)
    {
        var entry = records.Get(disc);
        if (entry is null)
        {
            return;
        }

        bool StillWaiting(DiscPart p) => p.Naming.Status == expected;

        if (entry.Description.TableOfContents.Value is not { } toc)
        {
            Decide(disc, "no table of contents to look up: needs a name");
            await SetNamingAsync(disc, PartKind.AudioTracks, StillWaiting,
                n => n with { Status = NamingStatus.NeedsName, RetryDue = false });
            return;
        }

        var reply = await musicBrainz.LookupDiscAsync(disc.Value, toc, CancellationToken.None);
        // A disc looked at again while it needs a name keeps its status and what was found before.
        // @spec NAME-152
        if (!reply.Answered && expected == NamingStatus.NeedsName)
        {
            Decide(disc, "no answer to looking again: " + reply.Error);
            await SetNamingAsync(disc, PartKind.AudioTracks, StillWaiting, n => n with { Failure = reply.Failure });
            return;
        }

        if (!reply.Answered)
        {
            Decide(disc, "no answer to the disc ID lookup, awaiting an answer: " + reply.Error);
            await SetNamingAsync(disc, PartKind.AudioTracks, StillWaiting,
                n => n with { Status = NamingStatus.AwaitingAnswer, RetryDue = true, Failure = reply.Failure });
            RetryLater(disc);
            return;
        }

        var lookup = reply.Value!;
        var lengths = AudioLengths(entry.Description);
        var compared = Compared(disc, lookup);
        var albums = Albums(compared);
        // With no disc ID on record, the track lengths alone may single out one album.
        var close = lookup.Match == MbDiscMatch.Approximate
            ? Albums(compared.Where(r => NameRules.CloseMedium(r, lengths) is not null).ToList())
            : new List<List<MbRelease>>();
        // @spec NAME-150
        var answer = new DiscIdAnswer(
            lookup.Match,
            lookup.Match == MbDiscMatch.Exact ? albums.Count : lookup.Releases.Count == 0 ? 0 : Albums(compared).Count,
            close.Count);
        await SetNamingAsync(disc, PartKind.AudioTracks, StillWaiting, n => n with { DiscIdAnswer = answer, Failure = null });
        if ((lookup.Match == MbDiscMatch.Exact && albums.Count == 1) || close.Count == 1)
        {
            var byLength = close.Count == 1;
            var release = NameRules.Preferred(byLength ? close[0] : albums[0]);
            var (cover, coverFailed) = await CoverAsync(disc, release, CancellationToken.None);
            var medium = byLength ? NameRules.CloseMedium(release, lengths) : NameRules.MediumFor(release, lengths);
            var result = new NamingResult(
                NameRules.AlbumArtist(release), release.Title, NameRules.Year(release), medium?.Position, release.Media.Count,
                ReleaseTracks(entry, medium), cover, NamingSource.Online, release.Id)
            {
                GenresLookedUp = true,
            };
            // @spec NAME-121
            Decide(disc, byLength
                ? $"only one album of the approximate matches fits every track within 2 seconds: matched by track length, using {release.Id}"
                : $"exact disc ID match and {compared.Count} release(s) agree: confident, using {release.Id}");
            await ApplyAsync(disc, PartKind.AudioTracks, StillWaiting,
                n => n with { Status = NamingStatus.Confident, AppliedResult = result, Candidates = Array.Empty<NamingCandidate>(), RetryDue = coverFailed },
                PendingOperationKind.Rename);
        }
        else
        {
            var releases = lookup.Match == MbDiscMatch.Exact
                ? albums.Select(NameRules.Preferred).ToList()
                : compared.ToList();
            var partial = Blank(entry.Description.OnDiscText.Value?.Decoded.AlbumTitle);
            var candidates = releases
                .OrderBy(r => partial is not null && NameRules.Same(r.Title, partial) ? 0 : 1)
                .Select(r => Candidate(r, NameRules.MediumFor(r, lengths)?.Tracks.Count ?? lengths.Count))
                .ToList();
            var reason = lookup.Match switch
            {
                MbDiscMatch.Exact => "releases with this disc ID differ in album or artist",
                MbDiscMatch.Approximate => "only approximate table-of-contents matches",
                _ => "no matches",
            };
            Decide(disc, $"not confident ({reason}): needs a name, {candidates.Count} candidate(s)");
            await SetNamingAsync(disc, PartKind.AudioTracks, StillWaiting,
                n => n with { Status = NamingStatus.NeedsName, Candidates = candidates, RetryDue = false });
        }

        Track(RetryDueAsync(RetryTrigger.OtherRequestSucceeded, null, disc));
    }

    // Asks again by itself, since no other request may come along to set off a retry.
    // @spec NAME-122
    private void RetryLater(DiscIdentity disc)
    {
        lock (gate)
        {
            if (!timed.Add(disc))
            {
                return;
            }
        }

        _ = Run();

        async Task Run()
        {
            try
            {
                foreach (var wait in RetryWaits)
                {
                    await clock.DelayAsync(wait, CancellationToken.None);
                    if (PartOf(records.Get(disc), PartKind.AudioTracks)?.Naming.Status != NamingStatus.AwaitingAnswer)
                    {
                        return;
                    }

                    var work = Exclusive((disc, PartKind.AudioTracks), () => RetryPartAsync(disc, PartKind.AudioTracks));
                    Track(work);
                    await work;
                }
            }
            catch (Exception error)
            {
                diagnostics.Log(LogLevel.Error, Component, disc, "timed retry failed: " + error);
            }
        }
    }

    // For a disc named from its own text: the year, the cover and its place in a set only.
    // @spec NAME-005, NAME-013, NAME-014, NAME-015, NAME-016, NAME-118
    private async Task YearAndCoverAsync(DiscIdentity disc)
    {
        var entry = records.Get(disc);
        var applied = PartOf(entry, PartKind.AudioTracks)?.Naming.AppliedResult;
        if (entry?.Description.TableOfContents.Value is not { } toc || applied?.Source != NamingSource.OnDiscText)
        {
            return;
        }

        bool StillFromText(DiscPart p) => p.Naming.AppliedResult?.Source == NamingSource.OnDiscText;

        var reply = await musicBrainz.LookupDiscAsync(disc.Value, toc, CancellationToken.None);
        if (!reply.Answered)
        {
            Decide(disc, "no answer to the year-and-cover lookup, to be retried: " + reply.Error);
            return;
        }

        var albums = Albums(Compared(disc, reply.Value!));
        var release = reply.Value.Match == MbDiscMatch.Exact && albums.Count == 1 ? NameRules.Preferred(albums[0]) : null;
        if (release is null || !NameRules.Same(release.Title, applied.AlbumTitle))
        {
            Decide(disc, "year-and-cover lookup not confident or for another album title: no year or cover");
            await SetNamingAsync(disc, PartKind.AudioTracks, StillFromText, n => n with { RetryDue = false });
        }
        else
        {
            var (cover, coverFailed) = await CoverAsync(disc, release, CancellationToken.None);
            var medium = NameRules.MediumFor(release, AudioLengths(entry.Description));
            var placed = applied with
            {
                DiscNumber = medium?.Position,
                DiscCount = medium is null ? null : release.Media.Count,
            };
            Decide(disc, $"year, cover and disc number taken from release {release.Id}");
            await ApplyAsync(disc, PartKind.AudioTracks, StillFromText,
                n => n with
                {
                    AppliedResult = n.AppliedResult! with
                    {
                        Year = NameRules.Year(release),
                        // @spec NAME-167
                        FrontCover = n.AppliedResult!.FrontCover ?? cover,
                        ReleaseId = release.Id,
                        DiscNumber = placed.DiscNumber,
                        DiscCount = placed.DiscCount,
                        // @spec NAME-173
                        Tracks = WithGenres(n.AppliedResult!.Tracks, medium),
                        GenresLookedUp = true,
                    },
                    RetryDue = coverFailed,
                },
                // The files already placed move only when the disc's folder changes.
                placed.FolderNumber() == applied.FolderNumber() ? PendingOperationKind.Retag : PendingOperationKind.Rename);
        }

        Track(RetryDueAsync(RetryTrigger.OtherRequestSucceeded, null, disc));
    }

    // The chosen release's cover, else its release group's.
    // @spec NAME-082, NAME-083, NAME-168
    private async Task<(byte[]? Cover, bool Failed)> CoverAsync(
        DiscIdentity disc, MbRelease release, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await FrontAsync(disc, release.Id, false, cancellationToken);
            if (TryGroupAfter(reply) && release.ReleaseGroupId is { } group)
            {
                reply = await GroupCoverAsync(disc, reply, group, cancellationToken);
            }

            return (reply.Value, !reply.Answered);
        }
        finally
        {
            EndDownloading(disc);
        }
    }

    // The site can go on refusing one release's picture while the group's downloads.
    private static bool Refused(OnlineReply<byte[]> reply) => reply.Failure?.HttpStatus == 403;

    private static bool TryGroupAfter(OnlineReply<byte[]> release)
        => Refused(release) || release is { Answered: true, Value: null };

    // A refusal does not say there is no cover, so it stands unless the group gives a picture.
    // @spec NAME-082, NAME-168
    private async Task<OnlineReply<byte[]>> GroupCoverAsync(
        DiscIdentity disc, OnlineReply<byte[]> release, string group, CancellationToken cancellationToken)
    {
        var reply = await FrontAsync(disc, group, true, cancellationToken);
        return Refused(release) && reply.Value is null ? release : reply;
    }

    private async Task RetryCoverAsync(DiscIdentity disc, PartKind part, string releaseId)
    {
        bool StillWanted(DiscPart p) => p.Naming.AppliedResult is { FrontCover: null } r && r.ReleaseId == releaseId;

        OnlineReply<byte[]> reply;
        try
        {
            reply = await FrontAsync(disc, releaseId, false, CancellationToken.None);
            if (TryGroupAfter(reply))
            {
                var release = await musicBrainz.GetReleaseAsync(releaseId, CancellationToken.None);
                if (!release.Answered)
                {
                    return;
                }

                if (release.Value?.ReleaseGroupId is { } group)
                {
                    reply = await GroupCoverAsync(disc, reply, group, CancellationToken.None);
                }
            }
        }
        finally
        {
            EndDownloading(disc);
        }

        if (!reply.Answered)
        {
            Decide(disc, "cover download failed again: " + reply.Error);
            return;
        }

        if (reply.Value is not { } cover)
        {
            Decide(disc, "there is no cover for release " + releaseId);
            await SetNamingAsync(disc, part, StillWanted, n => n with { RetryDue = false });
        }
        else
        {
            Decide(disc, "cover downloaded on retry");
            await ApplyAsync(disc, part, StillWanted,
                n => n with { AppliedResult = n.AppliedResult! with { FrontCover = cover }, RetryDue = false },
                PendingOperationKind.Retag);
        }

        Track(RetryDueAsync(RetryTrigger.OtherRequestSucceeded, null, disc));
    }

    // @spec NAME-042, NAME-043, NAME-046, NAME-088, NAME-123
    private async Task RetryDueAsync(RetryTrigger trigger, DiscIdentity? inserted, DiscIdentity? exclude)
    {
        IEnumerable<DiscRecordEntry> entries;
        // Something done with this one disc: it is retried whether or not it has been before.
        var asked = trigger is RetryTrigger.DiscInserted or RetryTrigger.QuestionOpened;
        if (asked)
        {
            entries = inserted is { } id && records.Get(id) is { } one ? new[] { one } : Array.Empty<DiscRecordEntry>();
        }
        else
        {
            entries = records.GetNeedingNameOrAwaitingAnswer()
                .Concat(records.GetReading())
                .Concat(records.GetWithItemsRead())
                .Concat(records.GetFinished())
                .DistinctBy(e => e.Identity)
                .ToList();
        }

        foreach (var entry in entries)
        {
            if (entry.Identity == exclude)
            {
                continue;
            }

            foreach (var part in entry.Parts.Where(p => p.Naming.RetryDue))
            {
                var key = (entry.Identity, part.Kind);
                Task? running;
                lock (gate)
                {
                    inFlight.TryGetValue(key, out running);
                    if (running is null && !retried.Add(key) && !asked)
                    {
                        continue;
                    }
                }

                if (running is null)
                {
                    await Exclusive(key, () => RetryPartAsync(entry.Identity, key.Kind));
                }
                else if (asked)
                {
                    // Only an insert or an opened question waits: a retry set off by running work must not wait on it.
                    await running;
                }
            }
        }
    }

    private async Task RetryPartAsync(DiscIdentity disc, PartKind part)
    {
        var naming = PartOf(records.Get(disc), part)?.Naming;
        if (naming is not { RetryDue: true })
        {
            return;
        }

        if (part == PartKind.AudioTracks && naming.Status == NamingStatus.AwaitingAnswer)
        {
            await LookUpNamesAsync(disc, NamingStatus.AwaitingAnswer);
        }
        else if (naming.AppliedResult is { FrontCover: null, ReleaseId: { } releaseId })
        {
            await RetryCoverAsync(disc, part, releaseId);
        }
        else if (part == PartKind.AudioFiles)
        {
            await FillInPartAsync(disc, CancellationToken.None);
        }
        else if (naming.AppliedResult is { Source: NamingSource.OnDiscText, ReleaseId: null })
        {
            await YearAndCoverAsync(disc);
        }
    }

    // The releases to be compared: a multi-disc release is left out of an exact match when a
    // single-disc release has its album artist and, for this disc, its track titles.
    // @spec NAME-093, NAME-094, NAME-095
    private IReadOnlyList<MbRelease> Compared(DiscIdentity disc, MbDiscLookup lookup)
    {
        if (lookup.Match != MbDiscMatch.Exact)
        {
            return lookup.Releases;
        }

        var singles = lookup.Releases.Where(r => r.Media.Count == 1).ToList();
        var kept = new List<MbRelease>();
        foreach (var release in lookup.Releases)
        {
            var same = release.Media.Count > 1
                ? singles.FirstOrDefault(s => NameRules.SameDisc(release, s))
                : null;
            if (same is null)
            {
                kept.Add(release);
            }
            else
            {
                Decide(disc, $"left out release {release.Id} \"{release.Title}\" ({release.Media.Count} discs): " +
                             $"single-disc release {same.Id} \"{same.Title}\" has the same artist and track titles");
            }
        }

        return kept;
    }

    // The releases grouped into distinct albums, in the order first seen.
    private static List<List<MbRelease>> Albums(IReadOnlyList<MbRelease> releases)
        => releases
            .GroupBy(r => (NameRules.Normalise(r.Title), NameRules.Normalise(NameRules.AlbumArtist(r))))
            .Select(g => g.ToList())
            .ToList();

    private static NamingCandidate Candidate(MbRelease release, int tracks)
        => new(release.Id, NameRules.AlbumArtist(release), release.Title, NameRules.Year(release), tracks);

    private static IReadOnlyList<TimeSpan?> AudioLengths(DiscDescription description)
        => NameRules.AudioTracks(description).Select(t => (TimeSpan?)TimeSpan.FromSeconds(t.LengthSectors / 75.0)).ToList();

    private static IReadOnlyList<int> AudioNumbers(DiscRecordEntry entry)
    {
        var numbers = NameRules.AudioTracks(entry.Description).Select(t => t.Number).ToList();
        return numbers.Count > 0
            ? numbers
            : PartOf(entry, PartKind.AudioTracks)?.Items.Select(i => i.TrackNumber).OfType<int>().ToList() ?? new List<int>();
    }

    // The medium's tracks under this disc's own track numbers.
    private static List<NamedTrack> ReleaseTracks(DiscRecordEntry entry, MbMedium? medium)
        => AudioNumbers(entry)
            .Select((number, i) => medium is not null && i < medium.Tracks.Count
                ? new NamedTrack(number, medium.Tracks[i].Title, medium.Tracks[i].Artist) { Genre = medium.Tracks[i].Genre }
                : new NamedTrack(number, TagPlan.PlaceholderTitle(number), null))
            .ToList();

    // A result's tracks, in the disc's order, with the genres of the medium's tracks in the same order.
    private static List<NamedTrack> WithGenres(IReadOnlyList<NamedTrack> tracks, MbMedium? medium)
        => tracks
            .Select((track, i) => track with { Genre = medium is not null && i < medium.Tracks.Count ? medium.Tracks[i].Genre : null })
            .ToList();

    // The copied audio files of a part, in file order.
    private static List<DiscItem> FileOrder(DiscPart part)
    {
        var items = part.Items.Where(i => i.DiscPath is not null && i.State != ItemState.Unreadable).ToList();
        items.Sort((a, b) => NameRules.CompareFileOrder(a.DiscPath!, b.DiscPath!));
        return items;
    }

    // @spec NAME-055, NAME-048
    private async Task<IReadOnlyList<TimeSpan?>> LengthsAsync(DiscRecordEntry entry, PartKind part, CancellationToken cancellationToken)
    {
        if (part == PartKind.AudioTracks)
        {
            return AudioLengths(entry.Description);
        }

        var lengths = new List<TimeSpan?>();
        foreach (var item in PartOf(entry, part) is { } files ? FileOrder(files) : new List<DiscItem>())
        {
            lengths.Add((await ReadInfoAsync(entry, item, cancellationToken))?.Duration);
        }

        return lengths;
    }

    private async Task<EmbeddedInfo?> ReadInfoAsync(DiscRecordEntry entry, DiscItem item, CancellationToken cancellationToken)
    {
        if (item.LibraryFiles.Count == 0)
        {
            return null;
        }

        var path = Path.Combine(entry.SaveFolder.Path, item.LibraryFiles[0].RelativePath);
        try
        {
            return await tagReader.ReadAsync(path, cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            diagnostics.Log(LogLevel.Warning, Component, entry.Identity, $"could not read {item.DiscPath}: {error.Message}");
            return null;
        }
    }
}
