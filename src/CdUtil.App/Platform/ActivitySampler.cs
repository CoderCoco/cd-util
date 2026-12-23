using System.Diagnostics;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Platform;

/// <summary>
/// Reads, once a second and off the window's thread, what this app is using of the computer. It
/// starts no helper programs, so its own process is all there is to read.
/// </summary>
// @spec UI-562
public sealed class ActivitySampler : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    private readonly ActivityCounters _counters;
    private readonly Action<ActivityHistory> _sampled;
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly ActivityLog _log = new(Environment.ProcessorCount);
    private readonly object _sync = new();
    private readonly Timer _timer;
    private GraphicsUse? _graphics;
    private bool _opened;
    private bool _disposed;

    public ActivitySampler(ActivityCounters counters, Action<ActivityHistory> sampled)
    {
        _counters = counters;
        _sampled = sampled;
        _timer = new Timer(_ => Sample(), null, Every, Every);
    }

    public void Dispose()
    {
        _timer.Dispose();
        lock (_sync)
        {
            _disposed = true;
            _graphics?.Dispose();
            _process.Dispose();
        }
    }

    private void Sample()
    {
        // A sample that is still being taken is not waited for.
        if (!Monitor.TryEnter(_sync))
        {
            return;
        }

        try
        {
            if (_disposed)
            {
                return;
            }

            if (!_opened)
            {
                _opened = true;
                _graphics = GraphicsUse.Open(_process.Id);
            }

            _process.Refresh();
            var reading = new ActivityReading(
                _process.TotalProcessorTime, _graphics?.Percent(), _counters.Downloaded, _counters.LibraryWritten);
            _sampled(_log.Add(DateTimeOffset.Now, reading));
        }
        catch (Exception)
        {
            // A graph missing a second is all that is lost, and a timer's error would end the app.
        }
        finally
        {
            Monitor.Exit(_sync);
        }
    }
}
