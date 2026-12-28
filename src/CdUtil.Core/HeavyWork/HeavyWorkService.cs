using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.HeavyWork;

// @spec HEAVY-001, HEAVY-002, HEAVY-003
public sealed class HeavyWorkService : IHeavyWork, IDisposable
{
    private const string Component = "HeavyWork";
    private const long EnoughMemory = 4L << 30;
    private static readonly TimeSpan MemoryWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LogAfter = TimeSpan.FromMinutes(5);

    private readonly IClock _clock;
    private readonly IResourceProbe _probe;
    private readonly IDiagnostics _diagnostics;
    private readonly int _processors;
    private readonly SlotScheduler _scheduler;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private int _running;
    private int _waiting;
    private DateTimeOffset _logUntil;
    private bool _logging;

    public HeavyWorkService(IClock clock, ISystemInfo system, IResourceProbe probe, IDiagnostics diagnostics)
    {
        _clock = clock;
        _probe = probe;
        _diagnostics = diagnostics;
        _processors = Math.Max(1, system.LogicalProcessorCount);
        _scheduler = new SlotScheduler(Math.Max(1, _processors / 2));
    }

    // @spec HEAVY-020
    public async Task<T> RunAsync<T>(string what, DiscIdentity disc, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await AdmitAsync(cancellationToken);
        var started = _clock.Now;
        try
        {
            _diagnostics.Log(LogLevel.Info, Component, disc, "Started: " + what);
            StartLogging();
            return await Task.Factory
                .StartNew(work, cancellationToken, TaskCreationOptions.DenyChildAttach, _scheduler)
                .Unwrap();
        }
        finally
        {
            var seconds = (_clock.Now - started).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
            _diagnostics.Log(LogLevel.Info, Component, disc, $"Ended after {seconds} s: {what}");
            lock (_gate)
            {
                _running--;
                if (_running == 0) LogFor(LogAfter);
            }
        }
    }

    // @spec HEAVY-021
    public void TrayAsked()
    {
        lock (_gate) LogFor(LogAfter);
        StartLogging();
    }

    // @spec HEAVY-010, HEAVY-011
    /// <summary>Counts a job as running, at once unless another runs and the PC is short of memory.</summary>
    private async Task AdmitAsync(CancellationToken cancellationToken)
    {
        var waited = false;
        try
        {
            while (true)
            {
                lock (_gate)
                {
                    if (_running == 0 || _probe.Read().FreePhysicalBytes >= EnoughMemory)
                    {
                        _running++;
                        return;
                    }

                    if (!waited) _waiting++;
                    waited = true;
                }

                await _clock.DelayAsync(MemoryWait, cancellationToken);
            }
        }
        finally
        {
            if (waited)
            {
                lock (_gate) _waiting--;
            }
        }
    }

    private void LogFor(TimeSpan time)
    {
        var until = _clock.Now + time;
        if (until > _logUntil) _logUntil = until;
    }

    private void StartLogging()
    {
        lock (_gate)
        {
            if (_logging) return;
            _logging = true;
        }

        _ = LogResourcesAsync();
    }

    private async Task LogResourcesAsync()
    {
        try
        {
            var at = _clock.Now;
            var used = _probe.Read().ProcessorTime;
            while (true)
            {
                await _clock.DelayAsync(LogEvery, _stop.Token);
                var use = _probe.Read();
                var now = _clock.Now;
                var share = (use.ProcessorTime - used) / ((now - at) * _processors);
                (at, used) = (now, use.ProcessorTime);
                int running, waiting;
                lock (_gate) (running, waiting) = (_running, _waiting);
                _diagnostics.Log(LogLevel.Info, Component, null, Line(share, use, running, waiting));
                lock (_gate)
                {
                    if (_running == 0 && _clock.Now >= _logUntil)
                    {
                        _logging = false;
                        return;
                    }
                }
            }
        }
        catch (Exception error)
        {
            lock (_gate) _logging = false;
            if (error is not OperationCanceledException)
                _diagnostics.Log(LogLevel.Warning, Component, null, "Stopped logging resource use: " + error.Message);
        }
    }

    private static string Line(double share, ResourceUse use, int running, int waiting)
    {
        var card = use.GraphicsPercent is { } percent ? $", graphics card {percent:0}%" : "";
        return string.Create(CultureInfo.InvariantCulture,
            $"Resources: processor {share * 100:0}%{card}, memory {use.MemoryBytes >> 20} MB, PC free {use.FreePhysicalBytes / (double)(1L << 30):0.0} GB, heavy work {running} running, {waiting} waiting");
    }

    public void Dispose()
    {
        _stop.Cancel();
        _scheduler.Dispose();
    }
}
