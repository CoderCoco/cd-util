using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    private const string OpenTrayText = "Open the tray and take the disc out";
    private const string NothingReadReason = "Nothing on this disc could be read";
    private const string GaveUpReason = "The drive stopped being able to read this disc";
    private static readonly TimeSpan TrayRetry = TimeSpan.FromSeconds(2);

    private readonly HashSet<DiscIdentity> _signalling = new();
    private readonly HashSet<DiscIdentity> _completionPending = new();
    private readonly Dictionary<DiscIdentity, int> _completed = new();
    private readonly HashSet<DiscIdentity> _tryingAgain = new();
    private readonly Dictionary<DiscIdentity, string> _suffixed = new();
    private readonly HashSet<ItemRef> _encoding = new();
    private const int ActivitiesKept = 3;
    private readonly List<TimedActivity> _activities = new();
    private bool _startingOver;

    /// <summary>When starting over began waiting for the read in progress to end; null when it is not waiting.</summary>
    private DateTimeOffset? _startingOverSince;
    private bool _markingReadAgain;
    private ReadingRun? _reading;

    private sealed class ReadingRun
    {
        public required DiscIdentity Identity { get; init; }

        public required ReadMode Mode { get; init; }

        public required DiscDescription Description { get; init; }

        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>Completes once the reading has stopped and its end has been dealt with.</summary>
        public Task Ended { get; set; } = Task.CompletedTask;

        /// <summary>Being started over: whatever this reading ends with is of no account.</summary>
        public bool Abandoned { get; set; }

        public WaitingReason? Pause { get; set; }

        public (ItemRef Item, ReadPass Pass, double Percent)? Progress { get; set; }

        /// <summary>The audio track last reported on, and the pass it is in.</summary>
        public int? Track { get; set; }

        public ReadPass Pass { get; set; }

        /// <summary>The jump or skip asked of the pipeline and not yet acted on.</summary>
        public (PassRequest What, Task Done)? Passing { get; set; }

        /// <summary>The retry or re-read in hand, until a report ends it.</summary>
        public Activity? Spot { get; set; }

        /// <summary>The latest activity reported about a track.</summary>
        public (int Track, ActivityKind Kind)? Latest { get; set; }

        /// <summary>When the latest progress or activity was reported.</summary>
        public DateTimeOffset LastReport { get; set; }

        /// <summary>When the last speed was reported, or else when reading started.</summary>
        public DateTimeOffset SpeedSince { get; set; }

        /// <summary>The time of the next zero entry to keep, should reading stall.</summary>
        public DateTimeOffset NextZero { get; set; }

        public ReadSpeed? Speed { get; set; }

        /// <summary>The audio last said to have been read again, kept while there is no speed.</summary>
        public long ReadAgainBytes { get; set; }

        /// <summary>Where the stages stand, once the reading has said.</summary>
        public StageProgress? Stage { get; set; }

        /// <summary>When the repair being tried began.</summary>
        public DateTimeOffset RepairStarted { get; set; }

        /// <summary>How far each track read again in the second read has got.</summary>
        public Dictionary<int, double> Again { get; } = new();

        /// <summary>How far through the rounds the unsettled spots are; it never falls.</summary>
        public double RoundShare { get; set; }

        public DateTimeOffset StageStarted { get; set; }

        /// <summary>The reads the stage has made since it was first reported.</summary>
        public int StageReads { get; set; }

        /// <summary>The drive dropped away and is not yet listed as back.</summary>
        public bool DriveDropped { get; set; }

        /// <summary>The tracks this reading was started to read again on their own.</summary>
        public IReadOnlyList<int> TracksAgain { get; init; } = Array.Empty<int>();

        /// <summary>Those of them nothing could be read of, so the earlier files are kept.</summary>
        public HashSet<int> GotNothing { get; } = new();
    }

    // @spec SES-020, SES-021
    private void StartReading(DiscIdentity disc, DiscDescription description, ReadMode mode)
    {
        _retried.Remove(disc);
        var run = new ReadingRun
        {
            Identity = disc,
            Mode = mode,
            Description = description,
            TracksAgain = mode == ReadMode.TrackAgain && _records.Get(disc) is { } marked ? MarkedToReadAgain(marked) : Array.Empty<int>(),
        };
        _reading = run;
        AbandonDiscCodes();
        RestartStall(run);
        _completed.Remove(disc);
        RestartTally(disc, mode);
        if (_current is { } current && current.Identity == disc)
        {
            current.Showing = Showing.Nothing;
            current.Removable = false;
            current.Messages.Clear();
        }

        Changed();
        run.Ended = ReadAsync(run, description);
        Fire(run.Ended);
    }

    /// <summary>A disc read again stays finished; any other reading, started over or not, is as a first one.</summary>
    private static bool ReadingAgain(ReadMode mode) => mode is ReadMode.RipAgain or ReadMode.TryThoseAgain or ReadMode.TrackAgain;

    // @spec SES-064, SES-091, SES-092
    private async Task ReadAsync(ReadingRun run, DiscDescription description)
    {
        var disc = run.Identity;
        DiscReadResult result;
        using var saving = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        Fire(SaveRipFiguresWhileAsync(run, saving.Token));
        try
        {
            result = await _handlers.ProcessAsync(disc, description, _settings.Drive!.Value, run.Mode, run.Cancellation.Token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _diagnostics.Log(LogLevel.Error, Component, disc, error.ToString());
            result = new DiscReadResult(DiscReadEnd.Problem, error.Message);
        }
        finally
        {
            saving.Cancel();
        }

        if (Closed || !ReferenceEquals(_reading, run) || run.Abandoned)
        {
            return;
        }

        _reading = null;
        Log(disc, $"Reading ended: {result.End}");
        // Reading one track of an unfinished disc leaves the disc's own reading, and its space, as they were.
        var unfinished = run.Mode == ReadMode.TrackAgain && _records.Get(disc) is { State: DiscState.Reading };
        if (ReadingAgain(run.Mode) && !unfinished)
        {
            ReleaseReservation(disc);
        }

        _signalling.Add(disc);
        try
        {
            // @spec SES-186
            Fire(SaveRipFiguresAsync(disc, ended: true, _closing.Token));
            Changed();
            switch (result.End)
            {
                // @spec SES-183
                case DiscReadEnd.ReadingComplete when run.Mode == ReadMode.TrackAgain:
                    ShowReadAgainEnded(run);
                    break;
                case DiscReadEnd.ReadingComplete:
                    _readThisRun.Add(disc);
                    await ReadingCompleteAsync(disc, run.Mode);
                    break;
                case DiscReadEnd.Problem:
                    await ListProblemAsync(new Problem(result.ProblemReason ?? "The disc could not be processed", disc, true, null, Holding(disc)));
                    break;
                // @spec SES-228
                case DiscReadEnd.SetAsideToClean:
                    await SetAsideToCleanAsync(disc, _records.Get(disc)!.Cleaning!);
                    break;
                case DiscReadEnd.GaveUp:
                    _gaveUp = disc;
                    var reason = result.ProblemReason is null ? GaveUpReason : $"{GaveUpReason}; {result.ProblemReason}";
                    await ListProblemAsync(new Problem(reason, disc, true, null, Holding(disc)));
                    break;
                case DiscReadEnd.Superseded when result.ProblemReason is not null:
                    await ListProblemAsync(new Problem(result.ProblemReason, disc, true, null, Holding(disc)));
                    break;
            }
        }
        finally
        {
            _signalling.Remove(disc);
        }

        if (_completionPending.Remove(disc))
        {
            OnPossiblyComplete(disc);
        }

        var waiting = _waitingArrival;
        _waitingArrival = null;
        if (waiting is not null && _mediaPresent)
        {
            await ProcessArrivedAsync(waiting);
        }

        Changed();
    }

    private static IReadOnlyList<int> MarkedToReadAgain(DiscRecordEntry entry) => entry.Parts
        .Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items)
        .Where(i => i.ReadingAgain is { Result: null })
        .Select(i => i.TrackNumber!.Value)
        .ToArray();

    /// <summary>
    /// Says on the disc how reading the track again went. The disc is shown as it would be on
    /// arriving, neither announced as read nor ejected.
    /// </summary>
    private void ShowReadAgainEnded(ReadingRun run)
    {
        if (Holding(run.Identity) is not { } disc || !_mediaPresent || _records.Get(run.Identity) is not { } entry)
        {
            return;
        }

        disc.Showing = entry.State switch
        {
            DiscState.Finished => Showing.AlreadyRipped,
            DiscState.Read => Showing.AlreadyRead,
            _ => Showing.Nothing,
        };
        foreach (var track in run.TracksAgain)
        {
            disc.Messages.Add(run.GotNothing.Contains(track)
                ? $"Track {track} could not be read; the earlier copy is kept."
                : $"Track {track} has been read again.");
        }
    }

    /// <summary>The disc in the drive when it is this one, else null.</summary>
    private InDrive? Holding(DiscIdentity disc) => _current?.Identity == disc ? _current : null;

    /// <summary>Waits up to 10 seconds for lookups still running; those still running then got no answer.</summary>
    // @spec SES-058, SES-059, SES-066
    private async Task AwaitLookupsAsync(DiscIdentity disc)
    {
        if (!LookingUp(disc))
        {
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        var deadline = _clock.DelayAsync(LookupWait, limit.Token);
        while (LookingUp(disc) && !deadline.IsCompleted)
        {
            // One signal shared by every disc waiting.
            if (_namingWait is not { Task.IsCompleted: false })
            {
                _namingWait = new TaskCompletionSource();
            }

            await Task.WhenAny(_namingWait.Task, deadline);
        }

        limit.Cancel();
        _closing.Token.ThrowIfCancellationRequested();
        foreach (var part in _records.Get(disc)!.Parts.Where(p => p.Naming.Status == NamingStatus.LookingUp))
        {
            _unanswered.Add((disc, part.Kind));
        }
    }

    private bool LookingUp(DiscIdentity disc) => _records.Get(disc)!.Parts.Any(p => p.Naming.Status == NamingStatus.LookingUp);

    // @spec SES-057, SES-060, SES-061, SES-062, SES-063, SES-064, SES-067, SES-075, SES-076, SES-077, SES-079, SES-083
    private async Task ReadingCompleteAsync(DiscIdentity disc, ReadMode mode)
    {
        var entry = _records.Get(disc)!;
        var items = entry.Parts.SelectMany(p => p.Items).ToList();
        if (!ReadingAgain(mode) && items.Count > 0 && items.All(i => i.State == ItemState.Unreadable))
        {
            await ListProblemAsync(new Problem(NothingReadReason, disc, true, null, Holding(disc)));
            return;
        }

        var drive = Holding(disc);
        if (!ReadingAgain(mode))
        {
            await AwaitLookupsAsync(disc);
            entry = _records.Get(disc)!;
        }

        // A disc read again keeps its names, so it is signalled as a named one.
        var unnamed = !ReadingAgain(mode) ? UnnamedParts(entry) : new List<PartKind>();
        var needsName = entry.Parts.Any(p => p.Naming.Status == NamingStatus.NeedsName);
        var named = unnamed.Count == 0;

        var text = !named
            ? needsName ? "Needs a name — check the label" : "Couldn't look this one up — check the label"
            : $"{NameOf(entry)} is read. Next disc.";
        var toCheck = ToCheck(entry);
        if (named && toCheck > 0)
        {
            text += $" {toCheck} need checking";
        }

        foreach (var note in Notes(entry))
        {
            text += $" — {note}";
        }

        _events!.PlaySound(named ? SoundKind.Done : SoundKind.NeedsName);
        _events.ShowNotification(new NotificationRequest(named ? NotificationKind.DiscRead : NotificationKind.NeedsName, text, disc));

        var eject = !named || _settings.EjectWhenRead;
        var here = drive is not null && ReferenceEquals(_current, drive) && _mediaPresent;
        if (here)
        {
            drive!.Showing = Showing.Read;
            drive.Removable = !eject;
        }

        if (!named)
        {
            ShowQuestion(disc, unnamed[0], NamingQuestionOrigin.DiscJustCameOut, unnamed.Skip(1).ToList(), onlyUnnamed: true);
        }

        Changed();
        var stays = here && !await ReadDiscCodesAsync(disc, drive!);
        if (eject && here && !stays)
        {
            await EjectAsync(drive!);
        }
    }

    // @spec SES-359, HEAVY-021
    /// <summary>Asks the tray to open once, logging the ask and what came of it.</summary>
    private async Task<bool> OpenTrayAsync(IOpticalDrive drive, DiscIdentity? disc)
    {
        Log(disc, "Asked the tray to open");
        Heavy?.TrayAsked();
        var asked = _clock.Now;
        var opened = await drive.EjectAsync(_closing.Token) is null;
        var seconds = (_clock.Now - asked).TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        Log(disc, $"{(opened ? "The tray opened" : "The tray did not open")} after {seconds} s");
        return opened;
    }

    // @spec SES-074
    private async Task EjectAsync(InDrive disc)
    {
        if (!ReferenceEquals(_current, disc) || !_mediaPresent || _settings.Drive is not { } key)
        {
            return;
        }

        var drive = _opticalDrives.Open(key, _settings.DriveLetter);
        if (await OpenTrayAsync(drive, disc.Identity))
        {
            return;
        }

        await _clock.DelayAsync(TrayRetry, _closing.Token);
        if (!ReferenceEquals(_current, disc) || !_mediaPresent || await OpenTrayAsync(drive, disc.Identity))
        {
            return;
        }

        Log(disc.Identity, "The tray did not open");
        disc.Messages.Add(OpenTrayText);
        _events!.ShowNotification(new NotificationRequest(NotificationKind.DiscRead, OpenTrayText, disc.Identity));
        Changed();
    }

    // @spec SES-050, SES-051, SES-052, SES-055, SES-056, SES-146, SES-147
    public Task RipAgainAsync(CancellationToken cancellationToken) => ReadAgainAsync(ReadMode.RipAgain);

    // @spec SES-050, SES-053, SES-055, SES-056
    public Task TryThoseAgainAsync(CancellationToken cancellationToken) => ReadAgainAsync(ReadMode.TryThoseAgain);

    // @spec SES-181, SES-182
    public Task ReadTrackAgainAsync(int trackNumber, CancellationToken cancellationToken) =>
        ReadOneTrackAgainAsync(trackNumber, deep: false);

    // @spec SES-341
    public Task DeepReadTrackAsync(int trackNumber, CancellationToken cancellationToken) =>
        ReadOneTrackAgainAsync(trackNumber, deep: true);

    private async Task ReadOneTrackAgainAsync(int trackNumber, bool deep)
    {
        if (_current is not { Identity: { } identity } disc || _records.Get(identity) is not { } entry
            || !CanReadAgain(identity, AudioTrack(entry, trackNumber)))
        {
            return;
        }

        if (deep && AudioTrack(entry, trackNumber)?.CanReadDeeply() != true)
        {
            return;
        }

        _markingReadAgain = true;
        AbandonDiscCodes();
        try
        {
            // The record says which track, and what to put back if the new read gets nothing.
            await _records.UpdateAsync(
                identity,
                e => e with
                {
                    Parts = e.Parts.Select(p => p.Kind != PartKind.AudioTracks ? p : p with
                    {
                        Items = p.Items.Select(i => i.TrackNumber != trackNumber ? i : i with
                        {
                            ReadingAgain = new TrackReadAgain(
                                i.ReadingAgain?.RecoveredRegions ?? i.RecoveredRegions,
                                i.ReadingAgain?.HardToReadRegions ?? i.HardToReadRegions,
                                Deep: deep),
                        }).ToList(),
                    }).ToList(),
                },
                _closing.Token);
        }
        finally
        {
            _markingReadAgain = false;
        }

        if (!ReferenceEquals(_current, disc) || _reading is not null)
        {
            return;
        }

        Log(identity, deep ? $"Deep read of track {trackNumber}" : $"Reading track {trackNumber} again");
        StartReading(identity, entry.Description, ReadMode.TrackAgain);
    }

    // @spec SES-213
    public async Task SoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken)
    {
        if (_records.Get(disc) is not { } entry || AudioTrack(entry, trackNumber) is not { } track || !(Repaired(track) || HasDamage(track) || SavedWithProblem(track)))
        {
            return;
        }

        await RecordSoundsFineAsync(disc, trackNumber, true);
    }

    // @spec SES-337
    public async Task UseAttemptAsync(DiscIdentity disc, int trackNumber, int? attempt, CancellationToken cancellationToken)
    {
        if (_records.Get(disc) is not { } entry
            || AudioTrack(entry, trackNumber) is not { State: ItemState.Placed, StillChecking: false } track
            || _reading?.Identity == disc
            || _retrying == disc
            || (attempt is { } wanted ? track.Attempts?.Any(a => a.Number == wanted) != true : track.ChosenAttempt is null))
        {
            return;
        }

        await _rip.UseAttemptAsync(disc, trackNumber, attempt, cancellationToken);
    }

    // @spec SES-269
    public async Task UndoSoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken)
    {
        if (_records.Get(disc) is not { } entry || AudioTrack(entry, trackNumber) is not { SoundsFine: true })
        {
            return;
        }

        await RecordSoundsFineAsync(disc, trackNumber, false);
    }

    // @spec SES-283
    public async Task HearSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, bool? fine, CancellationToken cancellationToken)
    {
        if (_records.Get(disc) is not { } entry
            || AudioTrack(entry, trackNumber) is not { State: ItemState.Placed, StillChecking: false } track
            || !(track.FlaggedRegions.Any(r => new HeardSection(startSector, lengthSectors, true).Overlaps(r.StartSector, r.LengthSectors))
                || track.Splits?.Any(s => s.Pieces().Contains(new TrackStretch(startSector, lengthSectors))) == true))
        {
            return;
        }

        await SayAsync(
            disc, trackNumber, new TrackStretch(startSector, lengthSectors),
            fine is { } said ? new HeardSection(startSector, lengthSectors, said) : null);
    }

    private async Task RecordSoundsFineAsync(DiscIdentity disc, int trackNumber, bool soundsFine)
    {
        await _records.UpdateAsync(
            disc,
            e => e with
            {
                Parts = e.Parts.Select(p => p.Kind != PartKind.AudioTracks ? p : p with
                {
                    Items = p.Items.Select(i => i.TrackNumber != trackNumber ? i : i with
                    {
                        SoundsFine = soundsFine,
                        // Taking back a track settled stretch by stretch takes the stretches back with it.
                        Heard = !soundsFine && SectionRatings.AllFine(SpotsToHear(i), i.Heard, i.Splits) ? null : i.Heard,
                    }).ToList(),
                }).ToList(),
            },
            _closing.Token);
        Changed();
        MarkDamage(disc);
    }

    // @spec SES-233
    private static bool HasDamage(DiscItem item) =>
        !item.StillChecking && Damage.Sectors(SectionRatings.Unsettled(item.FlaggedRegions, item.Heard, item.Splits), item.Verdict, item.SoundsFine) > 0;

    /// <summary>A saved track with spots to check, or audio that differs from other rips.</summary>
    // @spec SES-265
    private static bool SavedWithProblem(DiscItem item) =>
        item is { State: ItemState.Placed, StillChecking: false }
        && (item.FlaggedRegions.Count > 0 || item.Verdict is { Kind: TrackVerdictKind.Differs });

    // @spec SES-232
    private void MarkDamage(DiscIdentity disc) =>
        Fire(_naming.MarkDamageAsync(disc, _settings.LabelDamagedTracks, _closing.Token));

    // Only what is waiting: finished discs are not swept for work.
    // @spec SES-232, DATA-043
    private void MarkFinishedDiscs()
    {
        foreach (var entry in _records.GetFinished().Where(HasPendingMark))
        {
            MarkDamage(entry.Identity);
        }
    }

    private static bool HasPendingMark(DiscRecordEntry entry) =>
        entry.Parts.SelectMany(p => p.Items).Any(i => i.Mark?.Pending == true);

    // @spec DATA-042
    private void LogPendingMarks()
    {
        var pending = _records.GetFinished().Where(HasPendingMark).ToList();
        var retired = pending.Count(e => e.Parts.SelectMany(p => p.Items)
            .Any(i => i.Mark is { Pending: true } mark && Damage.SuffixOf(mark) == Damage.Retired));
        _diagnostics.Log(LogLevel.Info, "Session", null,
            $"{pending.Count} discs have a marking pending, {retired} of them with the label{Damage.Retired}.");
    }

    // Turning labels on or off is a change to every track that has one or calls for one.
    // @spec DATA-041
    private async Task NoteLabellingAsync(CancellationToken cancellationToken)
    {
        var now = _settings.LabelDamagedTracks;
        // Never noted counts as on.
        if ((_settings.LabelledAtLastStart ?? true) == now) return;

        bool Affected(DiscItem item) =>
            item is { TrackNumber: not null, LibraryFiles.Count: > 0 }
            && (item.Mark is not null || Damage.Of(item) is not { Sectors: 0, Label: "", Slight: false });

        foreach (var entry in _records.GetFinished().Where(e => e.Parts.SelectMany(p => p.Items).Any(Affected)))
        {
            await _records.UpdateAsync(
                entry.Identity,
                e => e with
                {
                    Parts = e.Parts.Select(p => p with
                    {
                        Items = p.Items.Select(i => Affected(i)
                            ? i with { Mark = (i.Mark ?? new DamageMark(0, false, "")) with { Pending = true } }
                            : i).ToList(),
                    }).ToList(),
                },
                cancellationToken);
        }

        _settings = _settings with { LabelledAtLastStart = now };
        await _settingsStore.SaveAsync(_settings, cancellationToken);
    }

    private static DiscItem? AudioTrack(DiscRecordEntry entry, int number) =>
        entry.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items).FirstOrDefault(i => i.TrackNumber == number);

    /// <summary>
    /// A track of the disc in the drive, at rest, that has been read or could not be, and has no
    /// earlier reading again of it still being encoded or placed.
    /// </summary>
    // @spec SES-180
    private bool CanReadAgain(DiscIdentity disc, DiscItem? item) =>
        _reading is null && !_startingOver && !_markingReadAgain && _mediaPresent && _current?.Identity == disc
        && item is { TrackNumber: not null, State: ItemState.Read or ItemState.Placed or ItemState.Unreadable }
        && item.ReadingAgain?.Result is null;

    // @spec SES-150, SES-151, SES-152, SES-153, SES-154, SES-187
    public async Task StartOverAsync(CancellationToken cancellationToken)
    {
        if (_current is not { Identity: { } identity } disc || !Actions().Contains(DiscAction.StartOver))
        {
            return;
        }

        _startingOver = true;
        try
        {
            await StartOverAsync(identity, disc);
        }
        finally
        {
            _startingOver = false;
            Changed();
        }
    }

    private async Task StartOverAsync(DiscIdentity identity, InDrive disc)
    {
        var entry = _records.Get(identity)!;
        var formats = _settings.OutputFormats;
        var verify = _settings.Verify;
        var compare = _settings.CompareWithOtherRips;
        var repair = _settings.Repair;
        var parts = entry.Parts.Select(p => p.Kind).ToList();
        var room = await _library.CheckRoomToStartOverAsync(identity, entry.SaveFolder, entry.Description, parts, formats, _closing.Token);
        var fits = room.HasRoom || !await _library.IsReachableAsync(entry.SaveFolder, _closing.Token);

        // The disc may have been read to the end, or have left the drive, in the meantime.
        if (!ReferenceEquals(_current, disc) || (_reading is { } other && other.Identity != identity)
            || _records.Get(identity) is not { State: DiscState.Reading })
        {
            return;
        }

        if (!fits)
        {
            disc.Messages.Clear();
            disc.Messages.Add(NoRoomText(entry.SaveFolder, room));
            _events!.PlaySound(SoundKind.Problem);
            return;
        }

        Log(identity, "Starting the disc over");

        // Holds the disc as the one being read, so that nothing else starts while it is being discarded.
        var run = _reading ??= new ReadingRun { Identity = identity, Mode = ReadMode.StartOver, Description = entry.Description };
        run.Abandoned = true;
        run.Cancellation.Cancel();
        try
        {
            // @spec SES-185
            if (!run.Ended.IsCompleted)
            {
                _startingOverSince = _clock.Now;
                Changed();
            }

            await run.Ended;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _startingOverSince = null;
        }

        try
        {
            _closing.Token.ThrowIfCancellationRequested();
            await _working.DeleteDiscAsync(identity, _closing.Token);
            // @spec SES-352
            foreach (var track in _records.Get(identity)?.Parts.SelectMany(p => p.Items).Where(i => i.Guesses is not null).Select(i => i.TrackNumber) ?? Enumerable.Empty<int?>())
                if (track is { } number) _rip.DropGuesses(identity, number);
            await _records.UpdateAsync(
                identity,
                e => e with
                {
                    VerifyOn = verify,
                    CompareOn = compare,
                    RepairOn = repair,
                    Stage = null,
                    Round = 0,
                    RipLookup = null,
                    OutputFormats = formats,
                    SetAside = false,
                    Problem = null,
                    RipFigures = null,
                    Parts = e.Parts.Select(p => p with { Items = p.Items.Select(Unread).ToList() }).ToList(),
                },
                _closing.Token);
        }
        catch
        {
            // Nothing is being read after all; the disc can be started over again or put back in.
            _reading = null;
            throw;
        }

        // Nothing counted before now belongs to the new reading.
        TakeUnsaved(identity, ended: true);
        _encoding.RemoveWhere(i => i.Disc == identity);
        _completionPending.Remove(identity);
        _tryingAgain.Remove(identity);
        ForgetSaveWait(identity);
        _library.Reserve(identity, entry.SaveFolder, room.NeededBytes);
        _gaveUp = null;

        if (_waitingArrival is not null || (_current is { } now && now.Identity != identity))
        {
            // Another disc has taken its place: this one is read when it is next put in.
            _reading = null;
            var waiting = _waitingArrival;
            _waitingArrival = null;
            if (waiting is not null)
            {
                await ProcessArrivedAsync(waiting);
            }

            return;
        }

        StartReading(identity, run.Description, ReadMode.StartOver);
    }

    /// <summary>An item as never read. Its library files stay until the new read replaces them.</summary>
    private static DiscItem Unread(DiscItem item) => item with
    {
        State = ItemState.Pending,
        Checked = false,
        FlaggedRegions = Array.Empty<FlaggedRegion>(),
        RegionsSoFar = null,
        SecondRead = null,
        RecoveredRegions = Array.Empty<RecoveredRegion>(),
        HardToReadRegions = Array.Empty<HardToReadRegion>(),
        LibraryFilesOutdated = item.LibraryFiles.Count > 0,
        ReadingAgain = null,
        Verdict = null,
        Rebuilt = null,
        Attempts = null,
        ChosenAttempt = null,
        StillChecking = false,
        SoundsFine = false,
        Skipped = false,
        Heard = null,
        Splits = null,
        // @spec SES-352
        Guesses = null,
        MarkedParts = null,
    };

    private async Task ReadAgainAsync(ReadMode mode)
    {
        var action = mode == ReadMode.RipAgain ? DiscAction.RipAgain : DiscAction.TryThoseAgain;
        if (_current is not { Identity: { } identity } disc || !Actions().Contains(action))
        {
            return;
        }

        var entry = _records.Get(identity)!;
        // Ripping again takes the formats chosen now; trying again keeps the disc's own.
        var formats = mode == ReadMode.RipAgain ? _settings.OutputFormats : entry.OutputFormats;
        var (room, fits) = await CheckRoomAsync(entry.SaveFolder, entry.Description, entry.Parts.Select(p => p.Kind).ToList(), formats);
        if (!ReferenceEquals(_current, disc) || _reading is not null)
        {
            return;
        }

        if (!fits)
        {
            disc.Messages.Clear();
            disc.Messages.Add(NoRoomText(entry.SaveFolder, room));
            _events!.PlaySound(SoundKind.Problem);
            Changed();
            return;
        }

        // @spec SES-187
        var clear = mode == ReadMode.RipAgain;
        if (formats != entry.OutputFormats || (clear && entry.RipFigures is not null))
        {
            await _records.UpdateAsync(
                identity, e => e with { OutputFormats = formats, RipFigures = clear ? null : e.RipFigures }, _closing.Token);
            if (!ReferenceEquals(_current, disc) || _reading is not null)
            {
                return;
            }
        }

        if (clear)
        {
            TakeUnsaved(identity, ended: true);
        }

        _library.Reserve(identity, entry.SaveFolder, room.NeededBytes);
        Log(identity, mode == ReadMode.RipAgain ? "Ripping again" : "Trying flagged items again");
        StartReading(identity, entry.Description, mode);
    }

    // @spec SES-082, SES-084
    public async Task TryAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        if (_records.Get(disc) is not { } entry)
        {
            return;
        }

        var failed = entry.Parts.Where(p => p.Items.Any(i => i.State == ItemState.Failed)).Select(p => p.Kind).ToList();
        if (failed.Count == 0)
        {
            return;
        }

        StartTryingAgain(disc, "Trying failed items again");
        foreach (var kind in failed)
        {
            await (kind == PartKind.AudioTracks
                ? _rip.TryFailedAgainAsync(disc, cancellationToken)
                : _copy.TryFailedAgainAsync(disc, cancellationToken));
        }

        TriedAgain(disc);
    }

    // @spec SES-266
    public async Task SaveTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken)
    {
        if (_records.Get(disc) is not { } entry || AudioTrack(entry, trackNumber) is not { State: ItemState.Failed })
        {
            return;
        }

        StartTryingAgain(disc, $"Trying to save track {trackNumber} again");
        await _rip.TryFailedTrackAgainAsync(disc, trackNumber, cancellationToken);
        TriedAgain(disc);
    }

    private void StartTryingAgain(DiscIdentity disc, string message)
    {
        _completed.Remove(disc);
        _tryingAgain.Add(disc);
        Log(disc, message);
    }

    private void TriedAgain(DiscIdentity disc)
    {
        // The work may only be queued; anything still failed here is reported when the disc completes.
        if (_records.Get(disc) is { State: DiscState.Finished } done && done.Parts.All(p => p.Items.All(i => i.State != ItemState.Failed)))
        {
            OnPossiblyComplete(disc);
        }

        Changed();
    }

    // @spec SES-080, SES-081, SES-084
    private void OnPossiblyComplete(DiscIdentity disc)
    {
        // The end of reading is signalled first.
        if (_reading?.Identity == disc || _signalling.Contains(disc))
        {
            _completionPending.Add(disc);
            Changed();
            return;
        }

        if (_records.Get(disc) is not { State: DiscState.Finished } entry)
        {
            Changed();
            return;
        }

        var failed = entry.Parts.SelectMany(p => p.Items).Count(i => i.State == ItemState.Failed);
        if (_completed.TryGetValue(disc, out var handled) && handled == failed)
        {
            Changed();
            return;
        }

        _completed[disc] = failed;
        MarkDamage(disc);
        _encoding.RemoveWhere(i => i.Disc == disc);
        ForgetSaveWait(disc);
        ReleaseReservation(disc);
        Log(disc, $"Disc complete, {failed} failed");
        if (failed > 0)
        {
            _tryingAgain.Remove(disc);
            var items = failed == 1 ? "item" : "items";
            var reason = $"{NameOf(entry)}: {failed} {items} could not be saved";
            Fire(ListProblemAsync(new Problem(reason, disc, true, null, Holding(disc))));
        }
        else if (_tryingAgain.Remove(disc))
        {
            Fire(ClearProblemAsync(disc));
        }

        Changed();
    }

    private async Task ClearProblemAsync(DiscIdentity disc)
    {
        await _records.UpdateAsync(disc, e => e with { Problem = null }, _closing.Token);
        Changed();
    }

    // @spec SES-106
    public async Task ForgetDiscAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        if (_reading?.Identity == disc || _records.Get(disc) is null)
        {
            return;
        }

        // What was never settled is flagged while the working files are there to say what it was.
        // @spec RIP-204
        await _rip.FlagUnsettledAsync(disc, cancellationToken);
        await _working.DeleteDiscAsync(disc, cancellationToken);
        ReleaseReservation(disc);
        await _records.UpdateAsync(
            disc,
            e => e with
            {
                SetAside = true,
                Parts = e.Parts.Select(p => p with
                {
                    Items = p.Items.Select(Undone).ToList(),
                }).ToList(),
            },
            cancellationToken);
        _encoding.RemoveWhere(i => i.Disc == disc);
        ForgetSaveWait(disc);
        Log(disc, "Forgotten");
        await CheckSaveFoldersAsync();
    }

    /// <summary>An item of a forgotten disc: audio not yet placed is given up.</summary>
    private static DiscItem Undone(DiscItem item)
    {
        if (item.ReadingAgain is { } marker)
        {
            item = item with { RecoveredRegions = marker.RecoveredRegions, HardToReadRegions = marker.HardToReadRegions, ReadingAgain = null };
        }

        // @spec RIP-195
        return item.State is ItemState.Read or ItemState.Reading
            ? item with { State = ItemState.Pending, RegionsSoFar = null }
            : item with { RegionsSoFar = null };
    }

    /// <summary>
    /// Held here as well as recorded, so that a notification raised before the record is written
    /// still states the folder.
    /// </summary>
    // @spec SES-076, SES-134
    private void OnAlbumFolderSuffixed(AlbumFolderSuffixedEvent e)
    {
        _suffixed[e.Disc] = e.FolderUsed;
        if (_records.Get(e.Disc) is not null)
        {
            Fire(_records.UpdateAsync(e.Disc, entry => entry with { SuffixedAlbumFolder = e.FolderUsed }, _closing.Token));
        }

        Changed();
    }

    // ---- milestones from the pipelines ----

    public void ItemProgress(ItemRef item, ReadPass pass, double percent) => Run(() =>
    {
        if (_reading is { } run && run.Identity == item.Disc)
        {
            run.Progress = (item, pass, percent);
            if (pass == ReadPass.Second && item.TrackNumber is { } again)
            {
                run.Again[again] = Math.Max(run.Again.GetValueOrDefault(again), Math.Clamp(percent / 100, 0, 1));
            }

            NoteProgressStep(run, item, pass);
            NoteBaseline(item.Disc);
            Changed();
        }
    });

    // @spec SES-140
    public void ReadSpeedMeasured(DiscIdentity disc, ReadSpeed speed) => Run(() =>
    {
        if (_reading is { } run && run.Identity == disc)
        {
            SettleZeros(run);
            TallySpeed(disc, speed);
            run.Speed = speed with { Maximum = TallyOf(disc).Maximum };
            run.ReadAgainBytes = speed.ReadAgainBytes;
            run.SpeedSince = _clock.Now;
            run.NextZero = _clock.Now + ZeroEvery;
            Changed();
        }
    });

    // @spec SES-156
    public void ActivityReported(DiscIdentity disc, Activity activity) => Run(() =>
    {
        if (_reading is { } run && run.Identity == disc)
        {
            NoteActivityStep(run, activity);
        }

        // Re-reads and further retries only keep the current step up to date: listed, they would
        // push everything else out of the three lines.
        if (activity.Kind is not (ActivityKind.ReReadStarting or ActivityKind.ReadingBySector or ActivityKind.TryingSilenceAgain)
            && !activity.FurtherRetry)
        {
            AddActivity(activity);
        }

        TallyActivity(disc, activity);
        Changed();
    });

    /// <summary>Puts an entry at the head of the activity list, letting the oldest fall off.</summary>
    // @spec SES-155
    private void AddActivity(Activity activity)
    {
        _activities.Insert(0, new TimedActivity(_clock.Now, activity));
        if (_activities.Count > ActivitiesKept)
        {
            _activities.RemoveAt(ActivitiesKept);
        }
    }

    // @spec SES-115, SES-159
    public void ReadingPaused(DiscIdentity disc, WaitingReason reason) => Run(() =>
    {
        if (_reading is { } run && run.Identity == disc && reason != WaitingReason.NotEnoughSpaceOnSaveDrive)
        {
            SettleZeros(run);
            run.Pause = reason;
            if (reason is WaitingReason.DriveDisconnected or WaitingReason.DriveNotResponding && !run.DriveDropped)
            {
                run.DriveDropped = true;
                TallyOf(disc).Count(dropOuts: 1);
                AddActivity(new Activity(ActivityKind.DriveStoppedResponding));
            }

            Log(disc, $"Reading paused: {reason}");
            Changed();
        }
    });

    public void ReadingResumed(DiscIdentity disc) => Run(() =>
    {
        if (_reading is { } run && run.Identity == disc)
        {
            run.Pause = null;
            RestartStall(run);
            if (run.DriveDropped)
            {
                run.DriveDropped = false;
                AddActivity(new Activity(ActivityKind.DriveBack));
            }

            _driveAttached = true;
            _mediaPresent = true;
            _current ??= new InDrive(disc);
            Log(disc, "Reading resumed");
            Changed();
        }
    });

    // @spec SES-157
    public void ItemEncoding(ItemRef item) => Run(() =>
    {
        // A track held for the save drive is reported again when it is taken up; it was listed already.
        if (_encoding.Add(item) && item is { Part: PartKind.AudioTracks, TrackNumber: { } track }
            && _records.Get(item.Disc) is { } entry)
        {
            AddActivity(new Activity(ActivityKind.TrackRead, track, Formats: entry.OutputFormats));
        }

        Changed();
    });

    public void ItemFlagged(ItemRef item) => Run(Changed);

    public void ItemFailed(ItemRef item, string detail) => Run(() =>
    {
        _encoding.Remove(item);
        Log(item.Disc, $"Item failed: {detail}");
        Changed();
    });

    public void FilesPartNeedsName(DiscIdentity disc) => Run(Changed);

    // @spec SES-183
    public void ReadAgainGotNothing(DiscIdentity disc, int trackNumber) => Run(() =>
    {
        if (_reading is { } run && run.Identity == disc)
        {
            run.GotNothing.Add(trackNumber);
        }
    });

    public void PartComplete(DiscIdentity disc, PartKind part) => Run(() => OnPossiblyComplete(disc));

    // @spec SES-158
    public void ItemPlaced(DiscIdentity disc, ItemRef item) => Run(() =>
    {
        _encoding.Remove(item);
        // A repair tried again leaves the mark to be taken off once the new files are there.
        // @spec SES-340
        if (item is { Part: PartKind.AudioTracks, TrackNumber: { } saved }
            && _records.Get(disc) is { } record && AudioTrack(record, saved) is { Mark.Pending: true })
        {
            MarkDamage(disc);
        }

        // A file read again is placed over the old one.
        ForgetSizes(disc);
        if (item is { Part: PartKind.AudioTracks, TrackNumber: { } track })
        {
            AddActivity(new Activity(ActivityKind.TrackSaved, track));
        }

        Changed();
    });
}
