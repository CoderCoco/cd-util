using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

internal sealed class FakeOpticalDrive : IOpticalDrive
{
    public FakeOpticalDrive(DriveKey driveKey) => DriveKey = driveKey;

    public DriveKey DriveKey { get; }

    /// <summary>How many times the tray was asked to open.</summary>
    public int Ejects { get; private set; }

    /// <summary>Results for coming eject requests, in order; when empty the tray opens.</summary>
    public Queue<DriveFailure?> EjectResults { get; } = new();

    public static DriveFailure TrayStuck { get; } = new(DriveFailureKind.Failed, 21, DriveProbeResult.HealthCheckSucceeded);

    /// <summary>What the disc's codes read as, and the tracks they were asked for, with the ejects made by then.</summary>
    public DiscCodes Codes { get; set; } = new(new DiscCode(true, "0743215587240"), new DiscCode(true, "USRC19800412"), 1);

    public List<(int Track, int EjectsBefore)> CodeReads { get; } = new();

    public bool FailsCodes { get; set; }

    /// <summary>Set for a drive that does not answer about its codes until the request is cancelled.</summary>
    public bool SitsOnCodes { get; set; }

    /// <summary>How many requests for the codes were cancelled.</summary>
    public int CodesAbandoned { get; private set; }

    public async Task<DiscCodes> ReadDiscCodesAsync(int isrcTrack, CancellationToken cancellationToken)
    {
        CodeReads.Add((isrcTrack, Ejects));
        if (SitsOnCodes)
        {
            var cancelled = new TaskCompletionSource();
            using var registration = cancellationToken.Register(() => { CodesAbandoned++; cancelled.SetCanceled(cancellationToken); });
            await cancelled.Task;
        }

        return FailsCodes ? throw new IOException("no codes") : Codes with { IsrcTrack = isrcTrack };
    }

    public Task<DriveResult<int?>> GetBestReadSpeedAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<int?>(null, null));

    public Task<DriveFailure?> EjectAsync(CancellationToken cancellationToken)
    {
        Ejects++;
        return Task.FromResult(EjectResults.Count > 0 ? EjectResults.Dequeue() : null);
    }

    public Task<bool> CheckHealthAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<DriveResult<TableOfContents>> ReadTocAsync(CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<DriveResult<RawCdText>> ReadCdTextAsync(CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<DriveResult<byte[]>> ReadAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<DriveResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<DriveResult<VolumeRead>> ReadVolumeInfoAsync(CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<DriveResult<IReadOnlyList<DriveFileEntry>>> ListFilesAsync(CancellationToken cancellationToken) => throw NotSessionsJob();

    public Task<DriveResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken) => throw NotSessionsJob();

    private static Exception NotSessionsJob() => new NotSupportedException("Session reads nothing from the disc itself.");
}

internal sealed class FakeOpticalDrives : IOpticalDrives
{
    private readonly Dictionary<DriveKey, FakeOpticalDrive> _opened = new();

    public List<OpticalDriveInfo> Drives { get; } = new();

    public event EventHandler<DriveArrivedEvent>? DriveArrived;
    public event EventHandler<DriveLostEvent>? DriveLost;
    public event EventHandler<MediaArrivedEvent>? MediaArrived;
    public event EventHandler<MediaRemovedEvent>? MediaRemoved;

    public static OpticalDriveInfo Info(DriveKey key, char letter, bool media = false) =>
        new(new DriveDetails(key, letter, "ACME", "CD-RW 52x", "1.0"), media);

    public FakeOpticalDrive Drive(DriveKey key)
    {
        if (!_opened.TryGetValue(key, out var drive))
        {
            drive = new FakeOpticalDrive(key);
            _opened[key] = drive;
        }

        return drive;
    }

    public void SetMedia(DriveKey key, bool present)
    {
        var index = Drives.FindIndex(d => d.Details.DriveKey == key);
        if (index >= 0)
        {
            Drives[index] = Drives[index] with { MediaPresent = present };
        }
    }

    public void Remove(DriveKey key) => Drives.RemoveAll(d => d.Details.DriveKey == key);

    public Task<IReadOnlyList<OpticalDriveInfo>> ListDrivesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OpticalDriveInfo>>(Drives.ToList());

    public Task<OpticalDriveInfo?> FindAsync(DriveKey driveKey, char? lastKnownLetter, CancellationToken cancellationToken) =>
        Task.FromResult(Drives.FirstOrDefault(d => d.Details.DriveKey == driveKey));

    public IOpticalDrive Open(DriveKey driveKey, char? lastKnownLetter) => Drive(driveKey);

    public void RaiseDriveArrived(DriveKey key, char letter) => DriveArrived?.Invoke(this, new DriveArrivedEvent(key, letter));

    public void RaiseDriveLost(DriveKey key, char letter) => DriveLost?.Invoke(this, new DriveLostEvent(key, letter));

    public void RaiseMediaArrived(DriveKey key, char letter) => MediaArrived?.Invoke(this, new MediaArrivedEvent(key, letter));

    public void RaiseMediaRemoved(DriveKey key, char letter) => MediaRemoved?.Invoke(this, new MediaRemovedEvent(key, letter));
}
