using CdUtil.Core.Contracts;

namespace CdUtil.Tests.HeavyWork.Fakes;

/// <summary>Runs each job at once and keeps what it was asked to do.</summary>
public sealed class FakeHeavyWork : IHeavyWork
{
    private readonly List<string> _jobs = new();

    public IReadOnlyList<string> Jobs
    {
        get { lock (_jobs) { return _jobs.ToArray(); } }
    }

    public int TraysAsked { get; private set; }

    public Task<T> RunAsync<T>(string what, DiscIdentity disc, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        lock (_jobs) { _jobs.Add(what); }
        return work();
    }

    public void TrayAsked() => TraysAsked++;
}
