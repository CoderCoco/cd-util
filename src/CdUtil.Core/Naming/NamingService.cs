using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

/// <summary>Naming: decides what a disc and its tracks are called and has that written into the files.</summary>
// @spec NAME-001, NAME-003, NAME-004
public sealed partial class NamingService : INaming
{
    private const string Component = "Naming";

    private readonly IMusicBrainzClient musicBrainz;
    private readonly ICoverArtClient coverArt;
    private readonly IDiscRecordStore records;
    private readonly ILibrary library;
    private readonly ITagReader tagReader;
    private readonly ITagWriter tagWriter;
    private readonly IImageScaler imageScaler;
    private readonly IDiagnostics diagnostics;
    private readonly IClock clock;

    private readonly object gate = new();
    private readonly Dictionary<(DiscIdentity, PartKind), Task> inFlight = new();
    private readonly HashSet<(DiscIdentity, PartKind)> retried = new();
    private readonly HashSet<Task> background = new();

    // How long after an unanswered disc lookup it is asked again, and after each of those.
    private static readonly TimeSpan[] RetryWaits =
        { TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10) };

    // Discs that have had their series of timed retries in this run.
    private readonly HashSet<DiscIdentity> timed = new();

    // The person's answers for a part, numbered in the order given: the latest one given, and
    // the latest one written to the record.
    private readonly Dictionary<(DiscIdentity, PartKind), int> answered = new();
    private readonly Dictionary<(DiscIdentity, PartKind), int> written = new();

    public NamingService(
        IMusicBrainzClient musicBrainz,
        ICoverArtClient coverArt,
        IDiscRecordStore records,
        ILibrary library,
        ITagReader tagReader,
        ITagWriter tagWriter,
        IImageScaler imageScaler,
        IClock clock,
        IDiagnostics diagnostics)
    {
        this.musicBrainz = musicBrainz;
        this.coverArt = coverArt;
        this.records = records;
        this.library = library;
        this.tagReader = tagReader;
        this.tagWriter = tagWriter;
        this.imageScaler = imageScaler;
        this.diagnostics = diagnostics;
        this.clock = clock;
    }

    public event EventHandler<NamingChangedEvent>? NamingChanged;

    // @spec NAME-002, NAME-010, NAME-012, NAME-020, NAME-050
    public Task BeginAsync(DiscIdentity disc, PartKind part, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entry = records.Get(disc);
        var discPart = PartOf(entry, part);
        if (entry is null || discPart is null)
        {
            return Task.CompletedTask;
        }

        if (part == PartKind.AudioFiles)
        {
            Decide(disc, "audio-file part: no online lookup for names; the files' own information is used");
            return Task.CompletedTask;
        }

        if (discPart.Naming.Status != NamingStatus.LookingUp)
        {
            return Task.CompletedTask;
        }

        // Not awaited, and not tied to the caller's token: the result is applied whenever it arrives.
        Track(Exclusive((disc, part), () => NameAudioAsync(entry)));
        return Task.CompletedTask;
    }

    // @spec NAME-016, NAME-042, NAME-043, NAME-046, NAME-083
    public async Task RetryAsync(RetryTrigger trigger, DiscIdentity? disc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await RetryDueAsync(trigger, disc, null);
        if (trigger == RetryTrigger.AppStart)
        {
            await LookUpMissingGenresAsync(cancellationToken);
        }
    }

    // @spec NAME-029
    public SuggestedText GetSuggestedText(DiscIdentity disc, PartKind part)
    {
        var entry = records.Get(disc);
        if (entry is null || part != PartKind.AudioTracks || CompleteText(entry.Description) is not null)
        {
            return new SuggestedText(null, null);
        }

        var text = entry.Description.OnDiscText.Value?.Decoded;
        return new SuggestedText(Blank(text?.AlbumTitle), Blank(text?.AlbumArtist));
    }

    // @spec NAME-030, NAME-031, NAME-041, NAME-055, NAME-109, NAME-110, NAME-111
    public async Task<TextSearchResult> SearchAsync(
        DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken,
        IProgress<LookupAttempt>? retrying = null)
    {
        var none = new TextSearchResult(true, Array.Empty<NamingCandidate>());
        var entry = records.Get(disc);
        if (entry is null || string.IsNullOrWhiteSpace(album))
        {
            return none;
        }

        var lengths = await LengthsAsync(entry, part, cancellationToken);
        var found = await SearchOnceAsync(disc, album.Trim(), Blank(artist), lengths, retrying, cancellationToken);

        // Album and artist are easily typed into each other's boxes.
        if (found is { Answered: true, Results.Count: 0 } && Blank(artist) is { } other)
        {
            Decide(disc, "no match: searching with album and artist exchanged");
            var exchanged = await SearchOnceAsync(disc, other, album.Trim(), lengths, retrying, cancellationToken);
            found = exchanged with { Exchanged = exchanged.Results.Count > 0 };
        }

        if (found.Answered)
        {
            Track(RetryDueAsync(RetryTrigger.OtherRequestSucceeded, null, null));
        }

        return found;
    }

    private async Task<TextSearchResult> SearchOnceAsync(
        DiscIdentity disc, string album, string? artist, IReadOnlyList<TimeSpan?> lengths,
        IProgress<LookupAttempt>? retrying, CancellationToken cancellationToken)
    {
        var reply = await musicBrainz.SearchReleasesAsync(album, artist, cancellationToken, retrying, lengths.Count);
        if (!reply.Answered)
        {
            Decide(disc, "text search got no answer: " + reply.Error);
            return new TextSearchResult(false, Array.Empty<NamingCandidate>(), reply.Failure);
        }

        var results = reply.Value!
            .Where(r => r.Media.Any(m => NameRules.Fits(m, lengths)))
            .Select(r => Candidate(r, lengths.Count))
            .ToList();
        Decide(disc, $"text search: {results.Count} of {reply.Value!.Count} releases have {lengths.Count} tracks of matching length");
        return new TextSearchResult(true, results);
    }

    // @spec NAME-005, NAME-032, NAME-056, NAME-057, NAME-086, NAME-096, NAME-101, NAME-102
    public async Task<bool> ChooseAsync(DiscIdentity disc, PartKind part, NamingCandidate choice, CancellationToken cancellationToken)
    {
        var entry = records.Get(disc);
        if (entry is null || PartOf(entry, part) is null)
        {
            return true;
        }

        var answer = NextAnswer(disc, part);
        bool Latest() => IsLatestAnswer(disc, part, answer);
        bool Dropped()
        {
            Decide(disc, $"{part}: release {choice.ReleaseId} not applied, the person has answered again since");
            return false;
        }

        var reply = await musicBrainz.GetReleaseAsync(choice.ReleaseId, cancellationToken);
        if (!Latest())
        {
            return Dropped();
        }

        if (!reply.Answered || reply.Value is null)
        {
            Decide(disc, $"chosen release {choice.ReleaseId} could not be fetched, nothing changed: {reply.Error}");
            return false;
        }

        var release = reply.Value;
        var lengths = await LengthsAsync(entry, part, cancellationToken);
        if (!Latest())
        {
            return Dropped();
        }

        var (cover, coverFailed) = await CoverAsync(disc, release, cancellationToken);
        if (!Latest())
        {
            return Dropped();
        }

        var medium = NameRules.MediumFor(release, lengths);

        List<NamedTrack> tracks;
        if (part == PartKind.AudioTracks)
        {
            tracks = ReleaseTracks(entry, medium);
        }
        else
        {
            tracks = FileOrder(PartOf(entry, part)!)
                .Select((item, i) => medium is not null && i < medium.Tracks.Count
                    ? new NamedTrack(i + 1, medium.Tracks[i].Title, medium.Tracks[i].Artist) { Genre = medium.Tracks[i].Genre }
                    : new NamedTrack(i + 1, NameRules.FileTitle(item.DiscPath!), null))
                .ToList();
        }

        var result = new NamingResult(
            NameRules.AlbumArtist(release), release.Title, NameRules.Year(release),
            medium?.Position, release.Media.Count, tracks, cover, NamingSource.ByPerson, release.Id)
        {
            GenresLookedUp = true,
        };
        // Asked again at the moment of writing, since another apply may have to finish first.
        if (!await ApplyByPersonAsync(disc, part, answer, Latest, result, coverFailed) && !Latest())
        {
            return Dropped();
        }

        Decide(disc, $"{part}: named by the person's choice of release {release.Id}");
        Track(RetryDueAsync(RetryTrigger.OtherRequestSucceeded, null, disc));
        return true;
    }

    // @spec NAME-005, NAME-033, NAME-034, NAME-035, NAME-058, NAME-085, NAME-119
    public async Task UseThisNameAnywayAsync(DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken, int? discNumber = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entry = records.Get(disc);
        var discPart = PartOf(entry, part);
        if (entry is null || discPart is null || string.IsNullOrWhiteSpace(album))
        {
            return;
        }

        var tracks = part == PartKind.AudioTracks
            ? AudioNumbers(entry).Select(n => new NamedTrack(n, TagPlan.PlaceholderTitle(n), null)).ToList()
            : FileOrder(discPart).Select((item, i) => new NamedTrack(i + 1, NameRules.FileTitle(item.DiscPath!), null)).ToList();
        var result = new NamingResult(
            Blank(artist) ?? NameRules.UnknownArtist, album.Trim(), null, discNumber, null, tracks, null, NamingSource.ByPerson, null);
        // Renaming the album keeps what the person gave the songs.
        // @spec NAME-185
        if (part == PartKind.AudioTracks && discPart.Naming.AppliedResult is { SongsEdited: true } edited)
        {
            result = result with
            {
                Tracks = tracks.Select(t => edited.Tracks.FirstOrDefault(e => e.Number == t.Number) ?? t).ToList(),
                SongsEdited = true,
                GenresLookedUp = true,
            };
        }

        Decide(disc, $"{part}: named from what the person typed");
        // Given way only to a later answer already written: a later pick may yet fail.
        var answer = NextAnswer(disc, part);
        var applied = await ApplyByPersonAsync(disc, part, answer, () => IsNewerThanWritten(disc, part, answer), result, false);
        if (applied && part == PartKind.AudioFiles)
        {
            StartTypedFillIn(disc);
        }
    }

    private int NextAnswer(DiscIdentity disc, PartKind part)
    {
        lock (gate)
        {
            return answered[(disc, part)] = answered.GetValueOrDefault((disc, part)) + 1;
        }
    }

    private bool IsLatestAnswer(DiscIdentity disc, PartKind part, int answer)
    {
        lock (gate)
        {
            return answered[(disc, part)] == answer;
        }
    }

    private bool IsNewerThanWritten(DiscIdentity disc, PartKind part, int answer)
    {
        lock (gate)
        {
            return answer > written.GetValueOrDefault((disc, part));
        }
    }

    // @spec NAME-061, NAME-070, NAME-071, NAME-072, NAME-075, NAME-076, NAME-084
    public async Task WriteTagsToEncodedFileAsync(string localFilePath, DiscIdentity disc, int trackNumber, NamingResult? result, CancellationToken cancellationToken)
    {
        var entry = records.Get(disc);
        if (entry is null)
        {
            return;
        }

        var item = PartOf(entry, PartKind.AudioTracks)?.Items.FirstOrDefault(i => i.TrackNumber == trackNumber);
        var fields = Marked(TagPlan.Ripped(result, trackNumber, AudioNumbers(entry).Count, entry.FirstInserted), item);
        var cover = await ScaledAsync(disc, result?.FrontCover, TagPlan.CoverLimit(localFilePath), cancellationToken);
        if (!await tagWriter.WriteAsync(localFilePath, new TagWriteRequest(fields, cover, TagWriteMode.EncodedByApp), cancellationToken))
        {
            diagnostics.Log(LogLevel.Warning, Component, disc, $"tags of track {trackNumber} could not be written");
        }
    }

    // @spec NAME-099, NAME-100
    public async Task<GivenName?> GiveNameToCopiedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool Nameable(DiscPart p) => p.Naming.AppliedResult is not null
            && p.Items.Any(i => SamePath(i.DiscPath, discPath) && i.LackedNames == true);

        var stored = await UpdatePartAsync(disc, PartKind.AudioFiles, Nameable,
            p => p with { Items = WithGivenNames(p, p.Naming.AppliedResult!, i => SamePath(i.DiscPath, discPath)) });
        return stored?.Items.First(i => SamePath(i.DiscPath, discPath)).Given;
    }

    // @spec NAME-061, NAME-098
    public async Task WriteTagsToCopiedFileAsync(string localFilePath, DiscIdentity disc, string discPath, CancellationToken cancellationToken)
    {
        if (PartOf(records.Get(disc), PartKind.AudioFiles) is not { Naming.AppliedResult: { } result } part)
        {
            return;
        }

        var items = FileOrder(part);
        var position = items.FindIndex(i => SamePath(i.DiscPath, discPath));
        if (position < 0)
        {
            return;
        }

        // The local path need not say the format; the path on the disc does.
        var cover = await ScaledAsync(disc, result.FrontCover, TagPlan.CoverLimit(discPath), cancellationToken);
        var request = new TagWriteRequest(TagPlan.Copied(result, position), cover, TagWriteMode.FillEmptyFieldsOnly);
        if (!await tagWriter.WriteAsync(localFilePath, request, cancellationToken))
        {
            await MarkTagsNotWritableAsync(disc, items[position], discPath);
        }
    }

    /// <summary>
    /// Completes when no naming work started by an earlier call is still running in the
    /// background (lookups, cover downloads, applying a result, fill-in). Lets a caller, and
    /// the tests, wait for work that <see cref="BeginAsync"/> does not itself wait for.
    /// </summary>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task[] running;
            lock (gate)
            {
                running = background.ToArray();
            }

            if (running.Length == 0)
            {
                return;
            }

            await Task.WhenAll(running);
        }
    }

    private void Track(Task task)
    {
        lock (gate)
        {
            background.Add(task);
        }

        _ = task.ContinueWith(
            done =>
            {
                if (done.Exception is { } error)
                {
                    diagnostics.Log(LogLevel.Error, Component, null, "naming work failed: " + error.GetBaseException());
                }

                lock (gate)
                {
                    background.Remove(done);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // One piece of online work per part at a time; a second caller gets the running one.
    private Task Exclusive((DiscIdentity, PartKind) key, Func<Task> work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            if (inFlight.TryGetValue(key, out var running))
            {
                return running;
            }

            inFlight[key] = done.Task;
        }

        _ = Run();
        return done.Task;

        async Task Run()
        {
            try
            {
                await work();
            }
            catch (Exception error)
            {
                diagnostics.Log(LogLevel.Error, Component, key.Item1, "naming work failed: " + error);
            }
            finally
            {
                lock (gate)
                {
                    inFlight.Remove(key);
                }

                // A disc still without a cover is no longer being looked for.
                RaiseCover(key.Item1);
                done.SetResult();
            }
        }
    }

    private void Decide(DiscIdentity disc, string message) => diagnostics.Log(LogLevel.Info, Component, disc, message);

    private static DiscPart? PartOf(DiscRecordEntry? entry, PartKind kind) => entry?.Parts.FirstOrDefault(p => p.Kind == kind);

    private static bool SamePath(string? one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
