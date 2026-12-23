using CdUtil.Core.Contracts;

namespace CdUtil.Tests.RipPipeline.Fakes;

/// <summary>One audio read the drive was asked for, and how it ended.</summary>
public sealed record AudioRead(int Seq, int Index, int Start, int Count, DriveFailureKind? Failure, DateTimeOffset Time)
{
    public int End => Start + Count;
    public bool Succeeded => Failure is null;
    public bool Covers(int sector) => sector >= Start && sector < End;
    public bool Overlaps(int start, int count) => Start < start + count && start < End;
}

/// <summary>
/// A drive whose disc is scripted per sector: each sector has fixed content, and a script can
/// make the Nth read of a sector return different bytes or fail with any classification.
/// </summary>
public sealed class ScriptedDrive : IOpticalDrive
{
    public const int SectorSize = 2352;

    private readonly object _gate = new();
    private readonly FakeClock _clock;
    private readonly Timeline _timeline;
    private readonly Dictionary<int, int> _sectorReads = new();
    private readonly List<(int Sector, int From, int To, DriveFailureKind Kind)> _failures = new();
    private readonly List<(int Sector, int From, int To, int? Variant)> _variants = new();

    public ScriptedDrive(FakeClock clock, Timeline timeline)
    {
        _clock = clock;
        _timeline = timeline;
    }

    public List<TocTrack> Tracks { get; } = new();
    public List<AudioRead> Reads { get; } = new();
    public List<(int Seq, int KbPerSec)> SpeedRequests { get; } = new();
    public bool AcceptSpeed { get; set; } = true;

    /// <summary>The fastest speed the drive states in kB/s, or null when it does not say.</summary>
    public int? MaxSpeedKbPerSec { get; set; }

    /// <summary>Makes the maximum speed question fail with this classification.</summary>
    public DriveFailureKind? MaxSpeedFailure { get; set; }

    public int MaxSpeedRequests { get; private set; }

    /// <summary>
    /// A speed the drive was left set to: until it is told to return to its own, it states this
    /// as the maximum for the disc, as real drives do.
    /// </summary>
    public int? SetSpeedKbPerSec { get; set; }

    public Task<DriveResult<int?>> GetMaxReadSpeedAsync(CancellationToken cancellationToken)
    {
        lock (_gate) MaxSpeedRequests++;
        if (SetSpeedKbPerSec is { } set) return Task.FromResult(new DriveResult<int?>(set, null));
        return Task.FromResult(MaxSpeedFailure is { } kind
            ? new DriveResult<int?>(null, new DriveFailure(kind, 1117, DriveProbeResult.HealthCheckSucceeded))
            : new DriveResult<int?>(MaxSpeedKbPerSec, null));
    }

    /// <summary>The drive's best read speed in kB/s, or null when not known.</summary>
    public int? BestSpeedKbPerSec { get; set; }

    /// <summary>Makes the best speed question fail with this classification.</summary>
    public DriveFailureKind? BestSpeedFailure { get; set; }

    public int BestSpeedRequests { get; private set; }

    public Task<DiscCodes> ReadDiscCodesAsync(int isrcTrack, CancellationToken cancellationToken)
        => Task.FromResult(new DiscCodes(new DiscCode(false, null), new DiscCode(false, null), isrcTrack));

    public Task<DriveResult<int?>> GetBestReadSpeedAsync(CancellationToken cancellationToken)
    {
        lock (_gate) BestSpeedRequests++;
        return Task.FromResult(BestSpeedFailure is { } kind
            ? new DriveResult<int?>(null, new DriveFailure(kind, 1117, DriveProbeResult.HealthCheckSucceeded))
            : new DriveResult<int?>(BestSpeedKbPerSec, null));
    }

    /// <summary>Whether the drive takes a lower retry count when asked.</summary>
    public bool TakesRetryLimit { get; set; } = true;

    /// <summary>The retry counts asked for and the restores, in order with the reads.</summary>
    public List<(int Seq, int? Retries)> RetryRequests { get; } = new();

    public Task<bool> LimitReadRetriesAsync(int retries, CancellationToken cancellationToken)
    {
        lock (_gate) RetryRequests.Add((_timeline.Next(), retries));
        return Task.FromResult(TakesRetryLimit);
    }

    public Task RestoreReadRetriesAsync(CancellationToken cancellationToken)
    {
        lock (_gate) RetryRequests.Add((_timeline.Next(), null));
        return Task.CompletedTask;
    }

    /// <summary>How far the clock moves for every audio read.</summary>
    public TimeSpan ReadDuration { get; set; }

    /// <summary>Called with (start, count) of a read about to be answered Unreadable; the clock moves this far first.</summary>
    public Func<int, int, TimeSpan>? UnreadableDuration { get; set; }

    /// <summary>Called with (sector, read number); a non-null answer is what that read of the sector returns.</summary>
    public Func<int, int, byte[]?>? Content { get; set; }

    /// <summary>Called with (start, count) before each audio read is answered.</summary>
    public Action<int, int>? BeforeRead { get; set; }

    /// <summary>Called with (start, count); a non-null answer fails the whole read.</summary>
    public Func<int, int, DriveFailureKind?>? Intercept { get; set; }

    /// <summary>Called with (start, count); a non-null task holds the read until it completes.</summary>
    public Func<int, int, Task?>? Gate { get; set; }

    public DriveKey DriveKey { get; } = new("drive-1");
    public int TotalSectors => Tracks.Sum(t => t.LengthSectors);

    /// <summary>The disc's true content of one sector; a non-zero variant gives different bytes.</summary>
    public static byte[] SectorBytes(int sector, int variant = 0)
    {
        var b = new byte[SectorSize];
        for (var i = 0; i < b.Length; i++) b[i] = (byte)(sector * 31 + i * 7 + variant * 101 + 1);
        b[0] = 0x5A;
        b[1] = (byte)sector;
        b[2] = (byte)(sector >> 8);
        b[3] = (byte)variant;
        return b;
    }

    /// <summary>Reads number <paramref name="fromRead"/>..<paramref name="toRead"/> (1-based, counted per sector) of this sector fail.</summary>
    public void FailSector(int sector, DriveFailureKind kind, int fromRead = 1, int toRead = int.MaxValue)
    {
        lock (_gate) _failures.Add((sector, fromRead, toRead, kind));
    }

    /// <summary>Every read of this sector in the range returns bytes different from every other read.</summary>
    public void VarySector(int sector, int fromRead = 1, int toRead = int.MaxValue)
    {
        lock (_gate) _variants.Add((sector, fromRead, toRead, null));
    }

    /// <summary>One particular read of this sector returns the given variant of its bytes.</summary>
    public void VarySectorOnRead(int sector, int readNumber, int variant)
    {
        lock (_gate) _variants.Add((sector, readNumber, readNumber, variant));
    }

    public void ClearRules()
    {
        lock (_gate)
        {
            _failures.Clear();
            _variants.Clear();
        }
    }

    /// <summary>How many reads so far covered this sector.</summary>
    public int SectorReadCount(int sector)
    {
        lock (_gate) return _sectorReads.GetValueOrDefault(sector);
    }

    public async Task<DriveResult<byte[]>> ReadAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hold = Gate?.Invoke(startSector, sectorCount);
        if (hold is not null) await hold.WaitAsync(cancellationToken);
        return Answer(startSector, sectorCount);
    }

    private DriveResult<byte[]> Answer(int startSector, int sectorCount)
    {
        lock (_gate)
        {
            BeforeRead?.Invoke(startSector, sectorCount);
            _clock.Advance(ReadDuration);
            var failure = Intercept?.Invoke(startSector, sectorCount);
            if (startSector < 0 || sectorCount <= 0 || startSector + sectorCount > TotalSectors)
                failure ??= DriveFailureKind.Failed;
            var data = new byte[Math.Max(sectorCount, 0) * SectorSize];
            for (var i = 0; i < sectorCount; i++)
            {
                var sector = startSector + i;
                var n = _sectorReads.GetValueOrDefault(sector) + 1;
                _sectorReads[sector] = n;
                if (failure is null)
                {
                    foreach (var f in _failures)
                    {
                        if (f.Sector == sector && n >= f.From && n <= f.To)
                        {
                            failure = f.Kind;
                            break;
                        }
                    }
                }
                var variant = 0;
                foreach (var v in _variants)
                {
                    if (v.Sector == sector && n >= v.From && n <= v.To)
                    {
                        variant = v.Variant ?? (n % 250) + 1;
                        break;
                    }
                }
                (Content?.Invoke(sector, n) ?? SectorBytes(sector, variant)).CopyTo(data, i * SectorSize);
            }
            if (failure == DriveFailureKind.Unreadable && UnreadableDuration is { } duration)
                _clock.Advance(duration(startSector, sectorCount));
            Reads.Add(new AudioRead(_timeline.Next(), Reads.Count + 1, startSector, sectorCount, failure, _clock.Now));
            if (failure is null) return new DriveResult<byte[]>(data, null);
            var probe = failure switch
            {
                DriveFailureKind.DriveGone => DriveProbeResult.DriveNotAttached,
                DriveFailureKind.MediaGone => DriveProbeResult.NoMedia,
                DriveFailureKind.Unresponsive => DriveProbeResult.HealthCheckFailed,
                _ => DriveProbeResult.HealthCheckSucceeded,
            };
            return new DriveResult<byte[]>(null, new DriveFailure(failure.Value, 1117, probe));
        }
    }

    public Task<DriveResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            SpeedRequests.Add((_timeline.Next(), kbPerSec));
            if (AcceptSpeed) SetSpeedKbPerSec = kbPerSec == 0xFFFF ? null : kbPerSec;
        }
        return Task.FromResult(new DriveResult<bool>(AcceptSpeed, null));
    }

    public TableOfContents Toc()
    {
        var leadOut = TotalSectors;
        var sessions = new[] { new TocSession(1, 1, Math.Max(Tracks.Count, 1), leadOut) };
        return new TableOfContents(sessions, Tracks.ToArray(), Array.Empty<byte>());
    }

    public Task<DriveResult<TableOfContents>> ReadTocAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<TableOfContents>(Toc(), null));

    public Task<DriveResult<RawCdText>> ReadCdTextAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<RawCdText>(new RawCdText(false, Array.Empty<byte>()), null));

    public Task<DriveFailure?> EjectAsync(CancellationToken cancellationToken)
        => Task.FromResult<DriveFailure?>(null);

    public Task<DriveResult<VolumeRead>> ReadVolumeInfoAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<VolumeRead>(new VolumeRead(false, null), null));

    public Task<DriveResult<IReadOnlyList<DriveFileEntry>>> ListFilesAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<IReadOnlyList<DriveFileEntry>>(Array.Empty<DriveFileEntry>(), null));

    public Task<DriveResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<byte[]>(null, new DriveFailure(DriveFailureKind.Failed, 2, DriveProbeResult.HealthCheckSucceeded)));

    public Task<bool> CheckHealthAsync(CancellationToken cancellationToken) => Task.FromResult(true);
}
