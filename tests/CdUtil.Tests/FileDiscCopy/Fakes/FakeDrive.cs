using CdUtil.Core.Contracts;

namespace CdUtil.Tests.FileDiscCopy.Fakes;

/// <summary>One ReadFileAsync call as the drive saw it.</summary>
public sealed record FileRead(string Path, long Offset, int Count, DriveFailureKind? Failure, DateTimeOffset ReturnedAt)
{
    /// <summary>The byte position reached when this read succeeded.</summary>
    public long End { get; init; }
}

/// <summary>
/// A scripted failure. When <see cref="SameRequest"/> it binds to the first matching read request
/// (path and offset) and fails only repeats of that request; otherwise it fails successive reads of
/// the file at or beyond <see cref="MinOffset"/>, whatever their offset.
/// </summary>
public sealed class FailureRule
{
    private readonly Queue<DriveFailureKind> _remaining;

    public FailureRule(string path, long minOffset, bool sameRequest, IEnumerable<DriveFailureKind> failures)
    {
        Path = path;
        MinOffset = minOffset;
        SameRequest = sameRequest;
        _remaining = new Queue<DriveFailureKind>(failures);
    }

    public string Path { get; }
    public long MinOffset { get; }
    public bool SameRequest { get; }

    /// <summary>The offset of the read request this rule bound to (same-request rules only).</summary>
    public long? BoundOffset { get; private set; }

    public int Remaining => _remaining.Count;

    internal DriveFailureKind? Apply(string path, long offset, IEnumerable<FailureRule> others)
    {
        if (!string.Equals(path, Path, StringComparison.OrdinalIgnoreCase) || offset < MinOffset)
        {
            return null;
        }

        if (SameRequest)
        {
            if (BoundOffset == null)
            {
                if (others.Any(o => o != this && o.SameRequest && o.BoundOffset == offset
                    && string.Equals(o.Path, path, StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                BoundOffset = offset;
            }
            else if (BoundOffset != offset)
            {
                return null;
            }
        }

        return _remaining.Count > 0 ? _remaining.Dequeue() : null;
    }
}

/// <summary>
/// A drive holding a data disc of files. Serves any (offset, count) the caller asks for; fails
/// reads as scripted. Never waits.
/// </summary>
public sealed class FakeDrive : IOpticalDrive
{
    private readonly FakeClock _clock;
    private readonly List<FailureRule> _rules = new();

    public FakeDrive(FakeClock clock)
    {
        _clock = clock;
    }

    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every file read, in order.</summary>
    public List<FileRead> Reads { get; } = new();

    /// <summary>Names of calls other than file reads.</summary>
    public List<string> OtherCalls { get; } = new();

    /// <summary>Runs before each file read is answered: (path, offset, count).</summary>
    public Action<string, long, int>? BeforeRead { get; set; }

    /// <summary>Custom failure script, asked before the rules: (path, offset, count) → failure or null.</summary>
    public Func<string, long, int, DriveFailureKind?>? FailWhen { get; set; }

    public DriveKey DriveKey { get; } = new("FAKE-DRIVE-1");

    /// <summary>Fails repeats of one read request: the first request for the file at or beyond <paramref name="minOffset"/>.</summary>
    public FailureRule FailSameRequest(string path, long minOffset, params DriveFailureKind[] failures)
    {
        var rule = new FailureRule(path, minOffset, sameRequest: true, failures);
        _rules.Add(rule);
        return rule;
    }

    /// <summary>Fails the next reads of the file at or beyond <paramref name="minOffset"/>, one per listed failure.</summary>
    public FailureRule FailNextReads(string path, long minOffset, params DriveFailureKind[] failures)
    {
        var rule = new FailureRule(path, minOffset, sameRequest: false, failures);
        _rules.Add(rule);
        return rule;
    }

    /// <summary>Distinct paths read, in the order each was first read.</summary>
    public IReadOnlyList<string> PathsRead()
        => Reads.Select(r => r.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<FileRead> ReadsOf(string path)
        => Reads.Where(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>How many times the file has been read from its first byte, i.e. how many copies were started.</summary>
    public int CopiesStarted(string path) => ReadsOf(path).Count(r => r.Offset == 0);

    public Task<DriveResult<byte[]>> ReadFileAsync(string relativePath, long offset, int count, CancellationToken cancellationToken)
    {
        BeforeRead?.Invoke(relativePath, offset, count);

        var failure = FailWhen?.Invoke(relativePath, offset, count);
        if (failure == null)
        {
            foreach (var rule in _rules)
            {
                failure = rule.Apply(relativePath, offset, _rules);
                if (failure != null)
                {
                    break;
                }
            }
        }

        if (failure == null && !Files.ContainsKey(relativePath))
        {
            failure = DriveFailureKind.Failed;
        }

        if (failure is { } kind)
        {
            Reads.Add(new FileRead(relativePath, offset, count, kind, _clock.Now) { End = offset });
            return Task.FromResult(new DriveResult<byte[]>(null, new DriveFailure(kind, 1117, ProbeFor(kind))));
        }

        var data = Files[relativePath];
        var available = (int)Math.Max(0, Math.Min(count, data.Length - offset));
        var bytes = new byte[available];
        if (available > 0)
        {
            Array.Copy(data, offset, bytes, 0, available);
        }

        Reads.Add(new FileRead(relativePath, offset, count, null, _clock.Now) { End = offset + available });
        return Task.FromResult(new DriveResult<byte[]>(bytes, null));
    }

    public Task<DriveResult<TableOfContents>> ReadTocAsync(CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(ReadTocAsync));
        return Task.FromResult(new DriveResult<TableOfContents>(null, NotAudio()));
    }

    public Task<DriveResult<RawCdText>> ReadCdTextAsync(CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(ReadCdTextAsync));
        return Task.FromResult(new DriveResult<RawCdText>(new RawCdText(false, Array.Empty<byte>()), null));
    }

    public Task<DriveResult<byte[]>> ReadAudioAsync(int startSector, int sectorCount, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(ReadAudioAsync));
        return Task.FromResult(new DriveResult<byte[]>(null, NotAudio()));
    }

    public Task<DriveResult<bool>> SetSpeedAsync(int kbPerSec, CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(SetSpeedAsync));
        return Task.FromResult(new DriveResult<bool>(true, null));
    }

    public Task<DriveResult<int?>> GetBestReadSpeedAsync(CancellationToken cancellationToken)
        => Task.FromResult(new DriveResult<int?>(null, null));

    public Task<DiscCodes> ReadDiscCodesAsync(int isrcTrack, CancellationToken cancellationToken)
        => Task.FromResult(new DiscCodes(new DiscCode(false, null), new DiscCode(false, null), isrcTrack));

    public Task<DriveFailure?> EjectAsync(CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(EjectAsync));
        return Task.FromResult<DriveFailure?>(null);
    }

    public Task<DriveResult<VolumeRead>> ReadVolumeInfoAsync(CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(ReadVolumeInfoAsync));
        var volume = new VolumeInfo("CDFS", "MIXDISC", 0xA1B2C3D4, 700L * 1024 * 1024);
        return Task.FromResult(new DriveResult<VolumeRead>(new VolumeRead(true, volume), null));
    }

    public Task<DriveResult<IReadOnlyList<DriveFileEntry>>> ListFilesAsync(CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(ListFilesAsync));
        IReadOnlyList<DriveFileEntry> entries = Files
            .Select(pair => new DriveFileEntry(pair.Key, pair.Value.Length, false))
            .ToList();
        return Task.FromResult(new DriveResult<IReadOnlyList<DriveFileEntry>>(entries, null));
    }

    public Task<bool> CheckHealthAsync(CancellationToken cancellationToken)
    {
        OtherCalls.Add(nameof(CheckHealthAsync));
        return Task.FromResult(true);
    }

    private static DriveFailure NotAudio()
        => new(DriveFailureKind.Failed, 1, DriveProbeResult.HealthCheckSucceeded);

    private static DriveProbeResult ProbeFor(DriveFailureKind kind) => kind switch
    {
        DriveFailureKind.DriveGone => DriveProbeResult.DriveNotAttached,
        DriveFailureKind.MediaGone => DriveProbeResult.NoMedia,
        DriveFailureKind.Unresponsive => DriveProbeResult.HealthCheckFailed,
        _ => DriveProbeResult.HealthCheckSucceeded,
    };
}
