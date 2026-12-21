using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DriveAccess.Fakes;

/// <summary>Records the four presence events in the order they were raised.</summary>
public sealed class PresenceRecorder
{
    private readonly object _gate = new();
    private readonly List<object> _events = new();

    public PresenceRecorder(IOpticalDrives drives)
    {
        drives.DriveArrived += (_, e) => Add(e);
        drives.DriveLost += (_, e) => Add(e);
        drives.MediaArrived += (_, e) => Add(e);
        drives.MediaRemoved += (_, e) => Add(e);
    }

    public IReadOnlyList<object> All
    {
        get { lock (_gate) { return _events.ToArray(); } }
    }

    public IReadOnlyList<T> Of<T>() => All.OfType<T>().ToArray();

    public Task WaitForCountAsync(int count) =>
        TestWait.UntilAsync(() => All.Count >= count, $"presence event number {count} was raised");

    private void Add(object presenceEvent)
    {
        lock (_gate) { _events.Add(presenceEvent); }
    }
}
