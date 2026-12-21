using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

internal sealed class FakeSettingsStore : ISettingsStore
{
    /// <summary>What is remembered; null means the app has never been set up.</summary>
    public AppSettings? Current { get; set; }

    public List<AppSettings> Saved { get; } = new();

    public Task<AppSettings?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Current);

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        Saved.Add(settings);
        Current = settings;
        return Task.CompletedTask;
    }
}
