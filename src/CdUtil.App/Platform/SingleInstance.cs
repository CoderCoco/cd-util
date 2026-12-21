using System.Runtime.InteropServices;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>
/// A named mutex that exists while the first instance does, and a named event a later instance
/// sets to ask the first to come forward. Both are per Windows logon session.
/// </summary>
// @spec SES-120
public sealed class SingleInstance(string name = "CdUtil.SingleInstance") : ISingleInstance, IDisposable
{
    private const int AnyProcess = -1;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    private readonly object _gate = new();
    private Mutex? _claim;
    private EventWaitHandle? _show;
    private RegisteredWaitHandle? _waiting;
    private EventHandler? _secondInstanceStarted;

    public event EventHandler? SecondInstanceStarted
    {
        add
        {
            lock (_gate)
            {
                _secondInstanceStarted += value;
                Listen();
            }
        }

        remove
        {
            lock (_gate)
            {
                _secondInstanceStarted -= value;
            }
        }
    }

    public bool TryClaim()
    {
        lock (_gate)
        {
            if (_claim is not null)
            {
                return true;
            }

            // The event first, so that a signal sent as soon as the mutex exists is not lost.
            _show ??= NewEvent();
            var mutex = new Mutex(false, @"Local\" + name, out var createdNew);
            if (!createdNew)
            {
                mutex.Dispose();
                return false;
            }

            _claim = mutex;
            Listen();
            return true;
        }
    }

    public void SignalExistingInstance()
    {
        // Only the process the person just started may hand on the right to take the foreground.
        AllowSetForegroundWindow(AnyProcess);
        using var show = NewEvent();
        show.Set();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _waiting?.Unregister(null);
            _waiting = null;
            _show?.Dispose();
            _show = null;
            _claim?.Dispose();
            _claim = null;
        }
    }

    private EventWaitHandle NewEvent() => new(false, EventResetMode.AutoReset, @"Local\" + name + ".Show");

    /// <summary>Waits for signals once there is both a claim and a subscriber to hear them.</summary>
    private void Listen()
    {
        if (_waiting is null && _claim is not null && _secondInstanceStarted is not null)
        {
            _waiting = ThreadPool.RegisterWaitForSingleObject(
                _show!, (_, _) => _secondInstanceStarted?.Invoke(this, EventArgs.Empty), null, Timeout.Infinite, false);
        }
    }
}
