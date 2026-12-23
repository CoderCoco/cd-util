using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>
/// Disc handlers as Session sees it: describes arriving media, computes the disc identity, asks
/// every registered handler to inspect it, runs the claiming handlers in registry order, and
/// owns the presence guard given to them.
/// </summary>
public sealed class DiscHandlerService : IDiscHandlers
{
    private const string Component = "DiscHandlers";

    private readonly IOpticalDrives _drives;
    private readonly IClock _clock;
    private readonly IDiscRecordStore _discRecord;
    private readonly ILibrary _library;
    private readonly IDiagnostics _diagnostics;
    private readonly IReadOnlyList<IDiscHandler> _handlers;
    private readonly DiscDescriber _describer;
    private readonly List<PresenceGuard> _guards = new();

    /// <param name="handlers">The registry, in registry order.</param>
    public DiscHandlerService(
        IOpticalDrives drives,
        IClock clock,
        IDiscRecordStore discRecord,
        ILibrary library,
        IDiagnostics diagnostics,
        IEnumerable<IDiscHandler> handlers)
    {
        _drives = drives;
        _clock = clock;
        _discRecord = discRecord;
        _library = library;
        _diagnostics = diagnostics;
        _handlers = handlers.ToList();
        _describer = new DiscDescriber(drives, clock);
    }

    public event EventHandler<DiscIdentity>? DiscComplete;

    public event EventHandler<ArrivedDisc>? NewDiscArrived;

    // @spec DISC-001, DISC-008, DISC-057
    public async Task<ArrivedDisc?> MediaArrivedAsync(DriveKey drive, DateTimeOffset arrivedAt, CancellationToken cancellationToken)
    {
        PresenceGuard? waiting;
        lock (_guards)
        {
            waiting = _guards.FirstOrDefault(g => g.Drive == drive && g.IsWaiting);
        }

        if (waiting is not null)
        {
            waiting.Offer();
            return null;
        }

        return await DescribeAsync(drive, arrivedAt, cancellationToken);
    }

    // @spec DISC-020, DISC-021, DISC-022
    public IReadOnlyList<HandlerVerdict> Inspect(DiscDescription description)
        => _handlers.Select(handler =>
        {
            var inspection = handler.Inspect(description);
            return new HandlerVerdict(handler.Name, inspection.Claimed, inspection.Reason);
        }).ToList();

    // @spec DISC-023, DISC-030, DISC-032, DISC-033, DISC-034, DISC-065
    public async Task<DiscReadResult> ProcessAsync(DiscIdentity disc, DiscDescription description, DriveKey drive, ReadMode mode, CancellationToken cancellationToken)
    {
        var claiming = _handlers.Where(h => h.Inspect(description).Claimed).ToList();
        var letter = description.Drive.Value?.Letter;
        var completion = new PartCompletion(claiming.Count, () => DiscComplete?.Invoke(this, disc));
        var errors = new List<string>();
        var stopped = (DiscReadEnd?)null;
        var replaced = false;

        for (var i = 0; i < claiming.Count && stopped is null; i++)
        {
            var part = i;
            using var guard = new PresenceGuard(_drives, _clock, drive, disc, letter, cancellationToken);
            var context = new DiscHandlerContext(
                disc, description, mode, _drives.Open(drive, letter), _discRecord, _library, guard,
                () => completion.Report(part));
            var result = await RunAsync(claiming[i], context, guard, cancellationToken);
            replaced |= guard.Outcome is PresenceOutcome.Superseded or PresenceOutcome.GaveUp;

            switch (result.End)
            {
                case PartReadEnd.StoppedByError:
                    var error = result.Error ?? $"{claiming[i].Name} could not read its part";
                    errors.Add(error);
                    _diagnostics.Log(LogLevel.Error, Component, disc, $"{claiming[i].Name} stopped: {error}");
                    break;
                case PartReadEnd.Superseded:
                    stopped = DiscReadEnd.Superseded;
                    break;
                case PartReadEnd.Cancelled:
                    stopped = DiscReadEnd.Cancelled;
                    break;
                case PartReadEnd.GaveUp:
                    stopped = DiscReadEnd.GaveUp;
                    break;
                case PartReadEnd.SetAsideToClean:
                    stopped = DiscReadEnd.SetAsideToClean;
                    break;
            }
        }

        if (replaced && !cancellationToken.IsCancellationRequested)
        {
            _ = AnnounceNewDiscAsync(drive, cancellationToken);
        }

        var reason = errors.Count > 0 ? string.Join("; ", errors) : null;
        return new DiscReadResult(stopped ?? (reason is null ? DiscReadEnd.ReadingComplete : DiscReadEnd.Problem), reason);
    }

    private async Task<PartReadResult> RunAsync(IDiscHandler handler, IDiscHandlerContext context, PresenceGuard guard, CancellationToken cancellationToken)
    {
        lock (_guards)
        {
            _guards.Add(guard);
        }

        try
        {
            return await handler.ProcessAsync(context, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new PartReadResult(PartReadEnd.Cancelled, null);
        }
        finally
        {
            lock (_guards)
            {
                _guards.Remove(guard);
            }
        }
    }

    /// <summary>After Superseded or Gave up, whatever is in the drive is a newly arrived disc.</summary>
    // @spec DISC-052, DISC-058
    private async Task AnnounceNewDiscAsync(DriveKey drive, CancellationToken cancellationToken)
    {
        try
        {
            // Lets the old disc's processing result reach its caller first.
            await Task.Yield();
            var info = await _drives.FindAsync(drive, null, cancellationToken);
            if (info is not { MediaPresent: true })
            {
                return;
            }

            var arrived = await DescribeAsync(drive, _clock.Now, cancellationToken);
            NewDiscArrived?.Invoke(this, arrived);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            _diagnostics.Log(LogLevel.Error, Component, null, $"The disc now in the drive could not be announced: {error}");
        }
    }

    // @spec DISC-008, DISC-013, DISC-014, DISC-063
    private async Task<ArrivedDisc> DescribeAsync(DriveKey drive, DateTimeOffset arrivedAt, CancellationToken cancellationToken)
    {
        var description = await _describer.DescribeAsync(drive, arrivedAt, cancellationToken);
        var identity = DiscIdentityCalculator.FromDescription(description);
        var verdicts = Inspect(description);
        var reason = ProblemReason(description, identity, verdicts.Any(v => v.Claimed));
        Log(description, identity, verdicts, reason);
        return new ArrivedDisc(description, identity, verdicts, reason);
    }

    // @spec DISC-013, DISC-040, DISC-041, DISC-042, DISC-043, DISC-044, DISC-063, DISC-064
    private static string? ProblemReason(DiscDescription description, DiscIdentity? identity, bool claimed)
    {
        if (claimed)
        {
            return identity is null ? "Could not read this disc" : null;
        }

        // Such a disc has no identity either; this reason is the more telling one.
        if (description.TableOfContents.Status != GatherStatus.Gathered && description.Volume.Status != GatherStatus.Gathered)
        {
            return "The drive could not read this disc at all";
        }

        if (identity is null)
        {
            return "Could not read this disc";
        }

        var entries = description.FileListing.Value?.Entries ?? Array.Empty<FileListingEntry>();
        if (entries.Any(IsRootVideoFolder))
        {
            return "No music found: this looks like a video disc";
        }

        return entries.Any(e => !e.IsFolder) ? "No music found on this disc" : "Unrecognised disc layout";
    }

    private static bool IsRootVideoFolder(FileListingEntry entry)
        => entry.IsFolder
           && (entry.RelativePath.Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase)
               || entry.RelativePath.Equals("BDMV", StringComparison.OrdinalIgnoreCase));

    private void Log(DiscDescription description, DiscIdentity? identity, IReadOnlyList<HandlerVerdict> verdicts, string? reason)
    {
        var toc = description.TableOfContents;
        var listing = description.FileListing;
        _diagnostics.Log(LogLevel.Info, Component, identity,
            $"Disc described: drive {description.Drive.Status}; " +
            $"contents {toc.Status} ({toc.Value?.Tracks.Count ?? 0} tracks) {toc.Error}; " +
            $"volume {description.Volume.Status} {description.Volume.Value?.Label} {description.Volume.Error}; " +
            $"on-disc text {description.OnDiscText.Status} {description.OnDiscText.Error}; " +
            $"files {listing.Status} ({listing.Value?.Entries.Count ?? 0} listed, {listing.Value?.OmittedCount ?? 0} omitted) {listing.Error}; " +
            $"identity {identity?.Value ?? "none"}");
        foreach (var verdict in verdicts)
        {
            _diagnostics.Log(LogLevel.Info, Component, identity,
                $"{verdict.HandlerName} {(verdict.Claimed ? "claims" : "refuses")}: {verdict.Reason}");
        }

        if (reason is not null)
        {
            _diagnostics.Log(LogLevel.Warning, Component, identity, $"Problem disc: {reason}");
        }
    }

    /// <summary>Which claiming handlers of one run have reported their part complete.</summary>
    // @spec DISC-031
    private sealed class PartCompletion
    {
        private readonly HashSet<int> _complete = new();
        private readonly int _parts;
        private readonly Action _all;

        public PartCompletion(int parts, Action all)
        {
            _parts = parts;
            _all = all;
        }

        public void Report(int part)
        {
            lock (_complete)
            {
                if (!_complete.Add(part) || _complete.Count != _parts)
                {
                    return;
                }
            }

            _all();
        }
    }
}
