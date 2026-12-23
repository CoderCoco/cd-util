using CdUtil.Core.Contracts;
using CdUtil.Core.DiscHandlers;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    private const string NewerVersionReason = "This disc was handled by a newer version of the app";
    private const string NotUpgradedReason = "This disc's saved data could not be upgraded";
    private static readonly TimeSpan LookupWait = TimeSpan.FromSeconds(10);

    private InDrive? _current;
    private HeldDisc? _held;
    private ArrivedDisc? _waitingArrival;
    private DiscIdentity? _gaveUp;
    private int _arrivals;

    private enum Showing
    {
        Nothing,
        LookingUp,
        AlreadyRead,
        AlreadyRipped,
        Read,
    }

    /// <summary>The disc Session knows to be in the selected drive.</summary>
    private sealed class InDrive
    {
        public InDrive(DiscIdentity? identity) => Identity = identity;

        public DiscIdentity? Identity { get; }

        public Showing Showing { get; set; }

        public bool Removable { get; set; }

        public List<string> Messages { get; } = new();
    }

    /// <summary>An arriving disc not started for lack of space.</summary>
    private sealed class HeldDisc
    {
        public required ArrivedDisc Disc { get; init; }

        public required RoomCheck Room { get; set; }

        public required SaveFolder Folder { get; set; }

        public bool Checking { get; set; }
    }

    private bool DiscBeingRead => _reading is not null;

    // @spec SES-001, SES-014
    private void OnMediaArrived(DriveKey drive)
    {
        if (!_started || drive != _settings.Drive)
        {
            return;
        }

        _driveAttached = true;
        _mediaPresent = true;
        _gaveUp = null;

        // While setup shows, only a disc being read is of interest: its handler may be waiting for it.
        if (_setup is not null && (_reading is null || !_setup.CanCancel))
        {
            Changed();
            return;
        }

        Fire(ArriveAsync());
    }

    private void OnMediaRemoved(DriveKey drive)
    {
        if (drive == _settings.Drive)
        {
            NoteLeaving(removed: true);
            ForgetMedia();
        }
    }

    // @spec SES-013
    private void OnDriveLost(DriveKey drive)
    {
        _driveList = _driveList.Where(d => d.Details.DriveKey != drive).ToList();
        if (drive == _settings.Drive)
        {
            _driveAttached = false;
            NoteLeaving(removed: false);
            ForgetMedia();
        }
    }

    private void OnDriveArrived(DriveKey drive)
    {
        if (drive == _settings.Drive)
        {
            _driveAttached = true;
        }

        Fire(RefreshDriveListAsync());
    }

    private async Task RefreshDriveListAsync()
    {
        _driveList = await _opticalDrives.ListDrivesAsync(_closing.Token);
        Changed();
    }

    private void ForgetMedia()
    {
        _mediaPresent = false;
        _current = null;
        _held = null;
        _waitingArrival = null;
        _gaveUp = null;
        _arrivals++;
        Changed();
    }

    // @spec SES-015, SES-040
    private void ArriveIfPresent()
    {
        if (_setup is null && _reading is null && _driveAttached && _mediaPresent)
        {
            Fire(ArriveAsync());
        }
    }

    private async Task ArriveAsync()
    {
        if (_settings.Drive is not { } drive)
        {
            return;
        }

        var arrival = ++_arrivals;
        var arrived = await _handlers.MediaArrivedAsync(drive, _clock.Now, _closing.Token);
        if (arrival != _arrivals || Closed)
        {
            return;
        }

        if (arrived is null)
        {
            // A waiting presence guard took it: the disc being read is back.
            if (_reading is { } run)
            {
                _current = new InDrive(run.Identity);
            }

            Changed();
            return;
        }

        await ProcessArrivedAsync(arrived);
    }

    private void OnNewDiscArrived(ArrivedDisc arrived)
    {
        if (_setup is not null || (arrived.Identity is not null && arrived.Identity == _gaveUp))
        {
            return;
        }

        _mediaPresent = true;
        _arrivals++;
        Fire(ProcessArrivedAsync(arrived));
    }

    // @spec SES-020, SES-030, SES-031, SES-037, SES-038, SES-039
    private async Task ProcessArrivedAsync(ArrivedDisc arrived)
    {
        if (_setup is not null)
        {
            return;
        }

        if (_reading is { } run)
        {
            // One disc at a time: it is looked at once the reading has ended.
            if (arrived.Identity != run.Identity)
            {
                _waitingArrival = arrived;
            }

            return;
        }

        var disc = new InDrive(arrived.Identity);
        _current = disc;
        _toClean = null;
        if (_held is not null && _held.Disc.Identity != arrived.Identity)
        {
            _held = null;
        }

        if (arrived.Identity is { } identity)
        {
            if (_records.IsFromNewerVersion(identity))
            {
                await ListProblemAsync(new Problem(NewerVersionReason, identity, false, arrived, disc));
                return;
            }

            // @spec DATA-016
            if (_records.IsNotUpgraded(identity))
            {
                await ListProblemAsync(new Problem(NotUpgradedReason, identity, false, arrived, disc));
                return;
            }

            if (_records.Get(identity) is { } entry)
            {
                if (entry.State == DiscState.Reading)
                {
                    await ResumeAsync(entry, arrived, disc);
                }
                else if (InterruptedReadAgain(entry))
                {
                    ContinueReadAgain(entry, arrived, disc);
                }
                else
                {
                    await ShowRecordedAsync(identity, disc);
                }

                return;
            }
        }

        if (arrived.Identity is null || !arrived.Verdicts.Any(v => v.Claimed))
        {
            var reason = arrived.ProblemReason ?? (arrived.Identity is null ? "Could not read this disc" : "Unrecognised disc layout");
            await ListProblemAsync(new Problem(reason, arrived.Identity, false, arrived, disc));
            return;
        }

        await RemoveEntriesAsync(arrived.Identity.Value);
        await StartNewAsync(arrived, disc);
    }

    private async Task RemoveEntriesAsync(DiscIdentity identity)
    {
        foreach (var entry in _records.GetProblemEntries().Where(p => p.Identity == identity).ToList())
        {
            await _records.RemoveProblemEntryAsync(entry, _closing.Token);
        }

        Changed();
    }

    private static bool InterruptedReadAgain(DiscRecordEntry entry) =>
        entry.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items).Any(i => i.ReadingAgain is { Result: null });

    // @spec SES-184, RIP-177
    private void ContinueReadAgain(DiscRecordEntry entry, ArrivedDisc arrived, InDrive disc)
    {
        if (!ReferenceEquals(_current, disc) || _reading is not null || _setup is not null)
        {
            return;
        }

        Log(entry.Identity, "Continuing to read a track again");
        StartReading(entry.Identity, arrived.Description, ReadMode.TrackAgain);
    }

    // @spec SES-031
    private async Task ResumeAsync(DiscRecordEntry entry, ArrivedDisc arrived, InDrive disc)
    {
        var wasSetAside = entry.SetAside;
        entry = await _records.UpdateAsync(entry.Identity, e => e with { SetAside = false, Problem = null }, _closing.Token);
        await RemoveEntriesAsync(entry.Identity);
        if (wasSetAside)
        {
            var room = await _library.CheckRoomAsync(entry.SaveFolder, arrived.Description, entry.Parts.Select(p => p.Kind).ToList(), entry.OutputFormats, _closing.Token);
            _library.Reserve(entry.Identity, entry.SaveFolder, room.NeededBytes);
        }

        if (!ReferenceEquals(_current, disc) || _reading is not null || _setup is not null)
        {
            return;
        }

        Log(entry.Identity, "Resuming the disc");
        StartReading(entry.Identity, arrived.Description, ReadMode.Normal);
        foreach (var part in entry.Parts.Where(p => p.Naming.Status == NamingStatus.LookingUp))
        {
            Fire(_naming.BeginAsync(entry.Identity, part.Kind, _closing.Token));
        }

        if (entry.Parts.Any(p => p.Naming.Status == NamingStatus.AwaitingAnswer))
        {
            Fire(_naming.RetryAsync(RetryTrigger.DiscInserted, entry.Identity, _closing.Token));
        }
    }

    // @spec SES-032, SES-033, SES-034, SES-035, SES-036, SES-043, SES-044, SES-075, SES-077
    private async Task ShowRecordedAsync(DiscIdentity identity, InDrive disc)
    {
        var entry = _records.Get(identity)!;
        if (entry.Parts.Any(p => p.Naming.Status == NamingStatus.AwaitingAnswer))
        {
            disc.Showing = Showing.LookingUp;
            Changed();
            var retry = _naming.RetryAsync(RetryTrigger.DiscInserted, identity, _closing.Token);
            Fire(retry);
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token))
            {
                await Task.WhenAny(retry, _clock.DelayAsync(LookupWait, limit.Token));
                limit.Cancel();
            }

            if (!ReferenceEquals(_current, disc) || Closed)
            {
                return;
            }

            entry = _records.Get(identity)!;
        }

        disc.Showing = entry.State == DiscState.Read ? Showing.AlreadyRead : Showing.AlreadyRipped;
        disc.Removable = entry.State == DiscState.Read && !_settings.EjectWhenRead;
        Changed();

        var unnamed = UnnamedParts(entry);
        if (unnamed.Count > 0)
        {
            ShowQuestion(identity, unnamed[0], NamingQuestionOrigin.Other, unnamed.Skip(1).ToList(), onlyUnnamed: true);
        }

        if (await ReadDiscCodesAsync(identity, disc) && entry.State == DiscState.Read && _settings.EjectWhenRead)
        {
            await EjectAsync(disc);
        }
    }

    private static List<NewDiscPart> ClaimedParts(DiscDescription description)
    {
        var parts = new List<NewDiscPart>();
        var tracks = description.TableOfContents.Value?.Tracks.Where(t => t.Type == TrackType.Audio)
            .Select(t => new NewDiscItem(t.Number, null)).ToList();
        if (tracks is { Count: > 0 })
        {
            parts.Add(new NewDiscPart(PartKind.AudioTracks, tracks));
        }

        var files = description.FileListing.Value?.Entries.Where(AudioExtensions.IsAudioFile)
            .Select(f => new NewDiscItem(null, f.RelativePath)).ToList();
        if (files is { Count: > 0 })
        {
            parts.Add(new NewDiscPart(PartKind.AudioFiles, files));
        }

        return parts;
    }

    /// <summary>
    /// The room check, and whether it stops the disc. A save folder that is away stops
    /// nothing: the files are held until it returns.
    /// </summary>
    // @spec SES-147
    private async Task<(RoomCheck Room, bool Fits)> CheckRoomAsync(
        SaveFolder folder, DiscDescription description, IReadOnlyList<PartKind> parts, OutputFormats formats)
    {
        var room = await _library.CheckRoomAsync(folder, description, parts, formats, _closing.Token);
        return (room, room.HasRoom || !await _library.IsReachableAsync(folder, _closing.Token));
    }

    // @spec SES-030, SES-041, SES-115
    private async Task StartNewAsync(ArrivedDisc arrived, InDrive disc)
    {
        var folder = _settings.SaveFolder!;
        var parts = ClaimedParts(arrived.Description);
        var (room, fits) = await CheckRoomAsync(folder, arrived.Description, parts.Select(p => p.Kind).ToList(), _settings.OutputFormats);
        if (!ReferenceEquals(_current, disc) || _reading is not null || _setup is not null)
        {
            return;
        }

        if (!fits)
        {
            var alreadyHeld = _held?.Disc.Identity == arrived.Identity;
            _held = new HeldDisc { Disc = arrived, Room = room, Folder = folder };
            if (!alreadyHeld)
            {
                Log(arrived.Identity, "Not started: not enough space");
                _events!.PlaySound(SoundKind.Problem);
            }

            Changed();
            return;
        }

        await CreateAndStartAsync(arrived, folder, parts, room);
    }

    // @spec SES-011, SES-016, SES-126, SES-144, SES-145
    private async Task CreateAndStartAsync(ArrivedDisc arrived, SaveFolder folder, List<NewDiscPart> parts, RoomCheck room)
    {
        var identity = arrived.Identity!.Value;
        _held = null;
        if (_records.Get(identity) is not null)
        {
            return;
        }

        await _records.CreateAsync(
            new NewDiscRecord(identity, _clock.Now, arrived.Description, _settings.Verify, folder, parts, _settings.OutputFormats, _settings.CompareWithOtherRips) { RepairOn = _settings.Repair }, _closing.Token);
        _library.Reserve(identity, folder, room.NeededBytes);
        Log(identity, "Starting the disc");
        StartReading(identity, arrived.Description, ReadMode.Normal);
        Fire(CheckSaveFoldersAsync());
        foreach (var part in parts)
        {
            Fire(_naming.BeginAsync(identity, part.Kind, _closing.Token));
        }
    }

    private void OnFreeSpaceIncreased()
    {
        Fire(RefreshAndRecheckAsync());
    }

    private async Task RefreshAndRecheckAsync()
    {
        await RefreshSpaceAsync();
        await RecheckHeldAsync();
        Changed();
    }

    // @spec SES-042, SES-045, SES-046
    private async Task RecheckHeldAsync()
    {
        if (_held is not { Checking: false } held || _setup is not null || _reading is not null)
        {
            return;
        }

        var folder = _settings.SaveFolder!;
        var parts = ClaimedParts(held.Disc.Description);
        held.Checking = true;
        var (room, fits) = await CheckRoomAsync(folder, held.Disc.Description, parts.Select(p => p.Kind).ToList(), _settings.OutputFormats);
        held.Checking = false;
        if (!ReferenceEquals(_held, held) || _setup is not null || _reading is not null)
        {
            return;
        }

        if (fits)
        {
            await CreateAndStartAsync(held.Disc, folder, parts, room);
        }
        else
        {
            held.Room = room;
            held.Folder = folder;
        }

        Changed();
    }

    private void ReleaseReservation(DiscIdentity disc)
    {
        _library.ReleaseReservation(disc);

        // Library raises nothing for room freed this way.
        Fire(RecheckHeldAsync());
    }
}
