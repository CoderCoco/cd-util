using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>What a fake drive answers while this disc is in it. All fields may be changed mid-test.</summary>
internal sealed class FakeDisc
{
    public TableOfContents? Toc;

    /// <summary>When set, every table-of-contents read fails this way.</summary>
    public DriveFailure? TocFailure;

    /// <summary>When set, table-of-contents reads fail as Unresponsive until the fake clock reaches this time.</summary>
    public DateTimeOffset? TocReadableFrom;

    public RawCdText CdText = new(false, Array.Empty<byte>());
    public DriveFailure? CdTextFailure;

    /// <summary>Null means the disc has no volume.</summary>
    public VolumeInfo? Volume;
    public DriveFailure? VolumeFailure;

    /// <summary>When set, Windows has not mounted the volume until the fake clock reaches this time.</summary>
    public DateTimeOffset? MountedFrom;

    public List<DriveFileEntry> Files = new();
    public DriveFailure? FilesFailure;
}

internal sealed record DriveCall(string Operation, DateTimeOffset At);

internal sealed class FakeDrive : IOpticalDrive
{
    private readonly FakeClock _clock;

    public FakeDrive(FakeClock clock, DriveDetails details, bool attached)
    {
        _clock = clock;
        Details = details;
        Attached = attached;
    }

    public DriveDetails Details { get; }

    public bool Attached { get; set; }

    /// <summary>The disc in the drive; null when it is empty. Setting it raises no event (a silent swap).</summary>
    public FakeDisc? Media { get; set; }

    public List<DriveCall> Calls { get; } = new();

    public DriveKey DriveKey => Details.DriveKey;

    public IEnumerable<DriveCall> CallsOf(params string[] operations) => Calls.Where(c => operations.Contains(c.Operation));

    public Task<DriveResult<TableOfContents>> ReadTocAsync(CancellationToken cancellationToken)
    {
        Log("ReadToc");
        var failure = TocFailureNow();
        return Task.FromResult(failure is null
            ? new DriveResult<TableOfContents>(Media!.Toc, null)
            : new DriveResult<TableOfContents>(null, failure));
    }

    public Task<bool> CheckHealthAsync(CancellationToken cancellationToken)
    {
        Log("CheckHealth");
        return Task.FromResult(TocFailureNow() is null);
    }

    public Task<DiscCodes> ReadDiscCodesAsync(int isrcTrack, CancellationToken cancellationToken)
        => Task.FromResult(new DiscCodes(new DiscCode(false, null), new DiscCode(false, null), isrcTrack));

    public Task<DriveResult<RawCdText>> ReadCdTextAsync(CancellationToken cancellationToken)
    {
        Log("ReadCdText");
        var failure = Gone() ?? Media!.CdTextFailure;
        return Task.FromResult(failure is null
            ? new DriveResult<RawCdText>(Media!.CdText, null)
            : new DriveResult<RawCdText>(null, failure));
    }

    public Task<DriveResult<VolumeRead>> ReadVolumeInfoAsync(CancellationToken cancellationToken)
    {
        Log("ReadVolumeInfo");
        var failure = Gone() ?? Media!.VolumeFailure;
        if (failure is not null)
        {
            return Task.FromResult(new DriveResult<VolumeRead>(null, failure));
        }

        var read = Mounted() ? new VolumeRead(true, Media!.Volume) : new VolumeRead(false, null);
        return Task.FromResult(new DriveResult<VolumeRead>(read, null));
    }

    public Task<DriveResult<IReadOnlyList<DriveFileEntry>>> ListFilesAsync(CancellationToken cancellationToken)
    {
        Log("ListFiles");
        var failure = Gone() ?? Media!.VolumeFailure ?? Media!.FilesFailure;
        if (failure is null && !Mounted())
        {
            failure = new DriveFailure(DriveFailureKind.Failed, 1005, DriveProbeResult.HealthCheckSucceeded);
        }

        return Task.FromResult(failure is null
            ? new DriveResult<IReadOnlyList<DriveFileEntry>>(Media!.Files.ToList(), null)
            : new DriveResult<IReadOnlyList<DriveFileEntry>>(null, failure));
    }

    public Task<DriveResult<byte[]>> ReadAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken)
    {
        Log("ReadAudio");
        throw new NotSupportedException("Disc handlers does not read audio itself.");
    }

    public Task<DriveResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken)
    {
        Log("ReadFile");
        throw new NotSupportedException("Disc handlers does not read file contents itself.");
    }

    public Task<DriveResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken)
    {
        Log("SetSpeed");
        throw new NotSupportedException("Disc handlers does not set the read speed.");
    }

    public Task<DriveResult<int?>> GetBestReadSpeedAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<int?>(null, null));

    public Task<DriveFailure?> EjectAsync(CancellationToken cancellationToken)
    {
        Log("Eject");
        throw new NotSupportedException("Disc handlers does not eject.");
    }

    private void Log(string operation) => Calls.Add(new DriveCall(operation, _clock.Now));

    private DriveFailure? Gone()
    {
        if (!Attached)
        {
            return new DriveFailure(DriveFailureKind.DriveGone, 2, DriveProbeResult.DriveNotAttached);
        }

        return Media is null ? new DriveFailure(DriveFailureKind.MediaGone, 21, DriveProbeResult.NoMedia) : null;
    }

    private DriveFailure? TocFailureNow()
    {
        var failure = Gone() ?? Media!.TocFailure;
        if (failure is null && Media!.TocReadableFrom is { } from && _clock.Now < from)
        {
            failure = new DriveFailure(DriveFailureKind.Unresponsive, 121, DriveProbeResult.HealthCheckFailed);
        }

        if (failure is null && Media!.Toc is null)
        {
            failure = new DriveFailure(DriveFailureKind.Failed, 1117, DriveProbeResult.HealthCheckFailed);
        }

        return failure;
    }

    private bool Mounted() => Media!.Volume is not null && !(Media.MountedFrom is { } from && _clock.Now < from);
}

/// <summary>Drive access with drives the test attaches, detaches, loads and empties.</summary>
internal sealed class FakeOpticalDrives : IOpticalDrives
{
    private readonly FakeClock _clock;
    private readonly List<FakeDrive> _drives = new();

    public FakeOpticalDrives(FakeClock clock) => _clock = clock;

    public event EventHandler<DriveArrivedEvent>? DriveArrived;
    public event EventHandler<DriveLostEvent>? DriveLost;
    public event EventHandler<MediaArrivedEvent>? MediaArrived;
    public event EventHandler<MediaRemovedEvent>? MediaRemoved;

    public FakeDrive AddDrive(DriveDetails details)
    {
        var drive = new FakeDrive(_clock, details, attached: true);
        _drives.Add(drive);
        return drive;
    }

    /// <summary>Windows drops the drive (its disc stays inside it).</summary>
    public void LoseDrive(FakeDrive drive)
    {
        drive.Attached = false;
        DriveLost?.Invoke(this, new DriveLostEvent(drive.DriveKey, drive.Details.Letter));
    }

    /// <summary>The drive comes back; if it holds a disc, that is announced too.</summary>
    public void ReattachDrive(FakeDrive drive)
    {
        drive.Attached = true;
        DriveArrived?.Invoke(this, new DriveArrivedEvent(drive.DriveKey, drive.Details.Letter));
        if (drive.Media is not null)
        {
            MediaArrived?.Invoke(this, new MediaArrivedEvent(drive.DriveKey, drive.Details.Letter));
        }
    }

    public void InsertMedia(FakeDrive drive, FakeDisc disc)
    {
        drive.Media = disc;
        MediaArrived?.Invoke(this, new MediaArrivedEvent(drive.DriveKey, drive.Details.Letter));
    }

    public void RemoveMedia(FakeDrive drive)
    {
        drive.Media = null;
        MediaRemoved?.Invoke(this, new MediaRemovedEvent(drive.DriveKey, drive.Details.Letter));
    }

    public Task<IReadOnlyList<OpticalDriveInfo>> ListDrivesAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<OpticalDriveInfo>>(
            _drives.Where(d => d.Attached).Select(d => new OpticalDriveInfo(d.Details, d.Media is not null)).ToList());

    public Task<OpticalDriveInfo?> FindAsync(DriveKey driveKey, char? lastKnownLetter, CancellationToken cancellationToken)
    {
        var drive = _drives.FirstOrDefault(d => d.Attached && d.DriveKey == driveKey);
        return Task.FromResult(drive is null ? null : new OpticalDriveInfo(drive.Details, drive.Media is not null));
    }

    public IOpticalDrive Open(DriveKey driveKey, char? lastKnownLetter)
        => _drives.FirstOrDefault(d => d.DriveKey == driveKey)
           ?? new FakeDrive(_clock, new DriveDetails(driveKey, lastKnownLetter ?? 'Z', "", "", ""), attached: false);
}
