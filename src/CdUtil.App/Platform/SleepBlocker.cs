using System.Collections.Concurrent;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>
/// SetThreadExecutionState. The request belongs to the thread that made it, so every call goes
/// through one thread that lives as long as this object.
/// </summary>
// @spec SES-121
public sealed class SleepBlocker : ISleepBlocker, IDisposable
{
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x00000001;

    private readonly BlockingCollection<(uint Flags, ManualResetEventSlim Done)> _requests = new();
    private readonly Thread _thread;
    private bool _awake;
    private bool _disposed;

    public SleepBlocker()
        : this(flags => NativeMethods.SetThreadExecutionState(flags))
    {
    }

    public SleepBlocker(Action<uint> setExecutionState)
    {
        _thread = new Thread(() =>
        {
            foreach (var (flags, done) in _requests.GetConsumingEnumerable())
            {
                setExecutionState(flags);
                done.Set();
            }
        })
        { IsBackground = true, Name = "Sleep blocker" };
        _thread.Start();
    }

    public void SetKeepAwake(bool keepAwake)
    {
        lock (_requests)
        {
            if (!_disposed)
            {
                Send(keepAwake);
            }
        }
    }

    public void Dispose()
    {
        lock (_requests)
        {
            if (_disposed)
            {
                return;
            }

            if (_awake)
            {
                Send(false);
            }

            _disposed = true;
            _requests.CompleteAdding();
        }

        _thread.Join();
    }

    private void Send(bool keepAwake)
    {
        using var done = new ManualResetEventSlim();
        _requests.Add((keepAwake ? Continuous | SystemRequired : Continuous, done));
        done.Wait();
        _awake = keepAwake;
    }
}
