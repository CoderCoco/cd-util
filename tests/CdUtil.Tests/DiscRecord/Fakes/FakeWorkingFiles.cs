using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord.Fakes;

/// <summary>Records which discs' working files the store asked to have deleted.</summary>
internal sealed class FakeWorkingFiles : IWorkingFiles
{
    private readonly string _localDataFolder;

    public FakeWorkingFiles(string localDataFolder) => _localDataFolder = localDataFolder;

    public List<DiscIdentity> DeletedDiscs { get; } = new();

    public string GetDiscFolder(DiscIdentity disc) => _localDataFolder + @"\work\" + disc.Value;

    public Task DeleteDiscAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        DeletedDiscs.Add(disc);
        return Task.CompletedTask;
    }

    public Task WaitUntilReadingMayProceedAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;

    public void SetHeld(ItemRef item, bool held)
    {
    }

    public void QueueBackgroundWork(DiscIdentity disc, Func<CancellationToken, Task> job)
    {
    }
}
