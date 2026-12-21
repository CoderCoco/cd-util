using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>
/// The working files on local disk, the backlog limits and the pool of background workers.
/// The disc record is taken as a factory because the record store itself consumes
/// <see cref="IWorkingFiles"/>.
/// </summary>
public sealed class WorkingFiles : IWorkingFiles
{
    private const long BacklogLimitBytes = 4_000_000_000;
    private const long MinimumFreeBytes = 2_000_000_000;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    private readonly IFileSystem _fs;
    private readonly ISystemInfo _system;
    private readonly Func<IDiscRecordStore> _discRecord;
    private readonly IPipelineEvents _events;
    private readonly IClock _clock;
    private readonly IDiagnostics _diagnostics;

    private readonly object _gate = new();
    private readonly HashSet<ItemRef> _held = new();
    private readonly Queue<Work> _queue = new();
    private readonly List<Work> _running = new();
    private readonly Dictionary<DiscIdentity, CancellationTokenSource> _cancellations = new();
    private int _workers;

    public WorkingFiles(
        IFileSystem fileSystem,
        ISystemInfo systemInfo,
        Func<IDiscRecordStore> discRecord,
        IPipelineEvents events,
        IClock clock,
        IDiagnostics diagnostics)
    {
        _fs = fileSystem;
        _system = systemInfo;
        _discRecord = discRecord;
        _events = events;
        _clock = clock;
        _diagnostics = diagnostics;
    }

    /// <summary>Raised when a disc's working files are being deleted, so queued and held work is dropped.</summary>
    internal event Action<DiscIdentity>? DiscDeleted;

    private string WorkRoot => _system.LocalDataFolder + @"\work";

    // @spec RIP-001, RIP-002
    public string GetDiscFolder(DiscIdentity disc) => WorkRoot + @"\" + disc.Value;

    public async Task DeleteDiscAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        Task[] running;
        CancellationTokenSource? cancellation;
        lock (_gate)
        {
            if (_cancellations.Remove(disc, out cancellation))
            {
                var rest = _queue.Where(w => w.Disc != disc).ToList();
                _queue.Clear();
                foreach (var work in rest) _queue.Enqueue(work);
            }
            running = _running.Where(w => w.Disc == disc).Select(w => w.Done.Task).ToArray();
            _held.RemoveWhere(i => i.Disc == disc);
        }

        DiscDeleted?.Invoke(disc);
        cancellation?.Cancel();
        await Task.WhenAll(running).WaitAsync(cancellationToken);

        var folder = GetDiscFolder(disc);
        if (_fs.DirectoryExists(folder)) _fs.DeleteFolder(folder, recursive: true);
    }

    // @spec RIP-100, RIP-102, RIP-103
    public async Task WaitUntilReadingMayProceedAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        WaitingReason? reported = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var reason = PauseReason();
            if (reason is null) break;
            if (reason != reported)
            {
                reported = reason;
                _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, reason == WaitingReason.LocalDiskNearlyFull
                    ? "Reading paused: under 2 GB free on the local disk"
                    : "Reading paused: more than 4 GB of working files waiting to be encoded");
                _events.ReadingPaused(disc, reason.Value);
            }
            await _clock.DelayAsync(PollInterval, cancellationToken);
        }

        if (reported is not null)
        {
            _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, "Reading resumed: back within limits");
            _events.ReadingResumed(disc);
        }
    }

    public void SetHeld(ItemRef item, bool held)
    {
        lock (_gate)
        {
            if (held) _held.Add(item);
            else _held.Remove(item);
        }
    }

    // @spec RIP-081
    public void QueueBackgroundWork(DiscIdentity disc, Func<CancellationToken, Task> job)
    {
        var limit = Math.Max(1, _system.LogicalProcessorCount - 1);
        lock (_gate)
        {
            if (!_cancellations.TryGetValue(disc, out var cancellation))
                _cancellations[disc] = cancellation = new CancellationTokenSource();
            _queue.Enqueue(new Work(disc, job, cancellation.Token));
            if (_workers >= limit) return;
            _workers++;
        }
        _ = Task.Run(RunWorkerAsync);
    }

    private async Task RunWorkerAsync()
    {
        while (true)
        {
            Work work;
            lock (_gate)
            {
                if (!_queue.TryDequeue(out work!))
                {
                    _workers--;
                    return;
                }
                _running.Add(work);
            }

            try
            {
                if (!work.Token.IsCancellationRequested) await work.Job(work.Token);
            }
            catch (OperationCanceledException) when (work.Token.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                _diagnostics.Log(LogLevel.Error, "RipPipeline", work.Disc, "Background work failed: " + error);
            }
            finally
            {
                lock (_gate) _running.Remove(work);
                work.Done.TrySetResult();
            }
        }
    }

    private WaitingReason? PauseReason()
    {
        var volume = _fs.GetVolume(_system.LocalDataFolder);
        if (volume is not null && volume.FreeBytes < MinimumFreeBytes) return WaitingReason.LocalDiskNearlyFull;
        return BacklogBytes() > BacklogLimitBytes ? WaitingReason.WaitingForEncoding : null;
    }

    /// <summary>Working files waiting to be encoded or placed and able to proceed, across all discs.</summary>
    // @spec RIP-101
    private long BacklogBytes()
    {
        if (!_fs.DirectoryExists(WorkRoot)) return 0;
        long total = 0;
        foreach (var folder in _fs.ListFolders(WorkRoot))
        {
            var disc = new DiscIdentity(folder[(folder.LastIndexOf('\\') + 1)..]);
            var entry = _discRecord().Get(disc);
            if (entry is null) continue;

            IReadOnlyList<string> files;
            try
            {
                files = _fs.ListFiles(folder, recursive: true);
            }
            catch (IOException)
            {
                continue; // the folder went away while being looked at
            }

            foreach (var file in files)
            {
                if (!Counts(entry, file[(folder.Length + 1)..])) continue;
                try
                {
                    total += _fs.GetFileSize(file);
                }
                catch (IOException)
                {
                    // deleted since it was listed
                }
            }
        }
        return total;
    }

    private bool Counts(DiscRecordEntry entry, string relative)
    {
        var slash = relative.IndexOf('\\');
        if (slash < 0) return CountsTrackFile(entry, relative);

        var top = relative[..slash];
        var isCopy = top.Equals("files", StringComparison.OrdinalIgnoreCase);
        var isCandidate = top.Equals("candidates", StringComparison.OrdinalIgnoreCase);
        if (!isCopy && !isCandidate) return false;

        var discPath = relative[(slash + 1)..];
        var item = entry.Parts.Where(p => p.Kind == PartKind.AudioFiles).SelectMany(p => p.Items)
            .FirstOrDefault(i => string.Equals(i.DiscPath, discPath, StringComparison.OrdinalIgnoreCase));
        if (item is null) return true;
        if (IsHeld(entry.Identity, PartKind.AudioFiles, null, item.DiscPath)) return false;
        return isCopy ? item.State == ItemState.Read : item.State != ItemState.Failed;
    }

    private bool CountsTrackFile(DiscRecordEntry entry, string name)
    {
        // trackNN.pcm is a track's working audio; trackNN.replacement-K.pcm a candidate awaiting encoding.
        if (!name.StartsWith("track", StringComparison.OrdinalIgnoreCase)
            || !name.EndsWith(".pcm", StringComparison.OrdinalIgnoreCase)) return false;
        var dot = name.IndexOf('.');
        if (!int.TryParse(name.AsSpan(5, dot - 5), NumberStyles.None, CultureInfo.InvariantCulture, out var track)) return false;
        var rest = name[dot..];
        var isMain = rest.Equals(".pcm", StringComparison.OrdinalIgnoreCase);
        if (!isMain && !rest.StartsWith(".replacement", StringComparison.OrdinalIgnoreCase)) return false;
        if (IsHeld(entry.Identity, PartKind.AudioTracks, track, null)) return false;
        if (!isMain) return true;
        return entry.Parts.Where(p => p.Kind == PartKind.AudioTracks).SelectMany(p => p.Items)
            .Any(i => i.TrackNumber == track && i.State == ItemState.Read);
    }

    private bool IsHeld(DiscIdentity disc, PartKind part, int? track, string? discPath)
    {
        lock (_gate) return _held.Contains(new ItemRef(disc, part, track, discPath));
    }

    private sealed class Work
    {
        public Work(DiscIdentity disc, Func<CancellationToken, Task> job, CancellationToken token)
        {
            Disc = disc;
            Job = job;
            Token = token;
        }

        public DiscIdentity Disc { get; }
        public Func<CancellationToken, Task> Job { get; }
        public CancellationToken Token { get; }
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
