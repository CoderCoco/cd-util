namespace CdUtil.Core.Contracts;

/// <summary>Holds repair, encoding and sound learning to a share of the PC, and logs what the app uses.</summary>
public interface IHeavyWork
{
    /// <summary>
    /// Runs one job of heavy work. Everything it computes on <see cref="TaskScheduler.Current"/> takes
    /// its turn on the shared below-normal threads.
    /// </summary>
    /// <param name="what">What the job is, for the log.</param>
    Task<T> RunAsync<T>(string what, DiscIdentity disc, Func<Task<T>> work, CancellationToken cancellationToken);

    /// <summary>A tray was asked to open, so resource use is logged for a while.</summary>
    void TrayAsked();
}

/// <summary>What the app is using of the PC at one moment.</summary>
/// <param name="ProcessorTime">Processor time the app has used since it started.</param>
/// <param name="GraphicsPercent">The app's share of the graphics card; null where it cannot be measured.</param>
public sealed record ResourceUse(TimeSpan ProcessorTime, double? GraphicsPercent, long MemoryBytes, long FreePhysicalBytes);

public interface IResourceProbe
{
    ResourceUse Read();
}
