using CdUtil.Core.Contracts;

namespace CdUtil.App.Composition;

/// <summary>
/// Stands in for Diagnostics while the components it reads from, which themselves log, are
/// built. Nothing logs from a constructor, so the target is attached before the first call.
/// </summary>
internal sealed class ForwardingDiagnostics : IDiagnostics
{
    private IDiagnostics? _target;

    private IDiagnostics Target => _target ?? throw new InvalidOperationException("Diagnostics is not attached yet.");

    public void Attach(IDiagnostics target) => _target = target;

    public void Log(LogLevel level, string component, DiscIdentity? disc, string message) =>
        Target.Log(level, component, disc, message);

    public void LogAppStart(AppSettings settings) => Target.LogAppStart(settings);

    public void LogAppStop() => Target.LogAppStop();

    public Task<string> WriteProblemReportAsync(ProblemReportRequest request, CancellationToken cancellationToken) =>
        Target.WriteProblemReportAsync(request, cancellationToken);

    public Task<string> ReadProblemReportAsync(string reportPath, CancellationToken cancellationToken) =>
        Target.ReadProblemReportAsync(reportPath, cancellationToken);

    public Task ReportUnhandledErrorAsync(Exception error, DiscIdentity? discInDrive, CancellationToken cancellationToken) =>
        Target.ReportUnhandledErrorAsync(error, discInDrive, cancellationToken);

    public string ReportsFolder => Target.ReportsFolder;

    public string LogFolder => Target.LogFolder;
}

/// <summary>
/// The pipeline milestones go to Session, which is built after the pipelines it is given.
/// Nothing is reading or queued until Session starts, so none arrive before it is attached.
/// </summary>
internal sealed class ForwardingPipelineEvents : IPipelineEvents
{
    private IPipelineEvents? _target;

    private IPipelineEvents Target => _target ?? throw new InvalidOperationException("Session is not attached yet.");

    public void Attach(IPipelineEvents target) => _target = target;

    public void ItemProgress(ItemRef item, ReadPass pass, double percent) => Target.ItemProgress(item, pass, percent);

    public void ReadSpeedMeasured(DiscIdentity disc, ReadSpeed speed) => Target.ReadSpeedMeasured(disc, speed);

    public void ActivityReported(DiscIdentity disc, Activity activity) => Target.ActivityReported(disc, activity);

    public void ReadingPaused(DiscIdentity disc, WaitingReason reason) => Target.ReadingPaused(disc, reason);

    public void ReadingResumed(DiscIdentity disc) => Target.ReadingResumed(disc);

    public void ReadAgainGotNothing(DiscIdentity disc, int trackNumber) => Target.ReadAgainGotNothing(disc, trackNumber);

    public void ItemEncoding(ItemRef item) => Target.ItemEncoding(item);

    public void CleaningOffered(DiscIdentity disc) => Target.CleaningOffered(disc);

    public void ItemFlagged(ItemRef item) => Target.ItemFlagged(item);

    public void ItemFailed(ItemRef item, string detail) => Target.ItemFailed(item, detail);

    public void PlacementHeld(DiscIdentity disc, LibraryErrorKind reason) => Target.PlacementHeld(disc, reason);

    public void PlacementResumed(DiscIdentity disc) => Target.PlacementResumed(disc);

    public void FilesPartNeedsName(DiscIdentity disc) => Target.FilesPartNeedsName(disc);

    public void PartComplete(DiscIdentity disc, PartKind part) => Target.PartComplete(disc, part);

    public void ItemPlaced(DiscIdentity disc, ItemRef item) => Target.ItemPlaced(disc, item);

    public void RipCheckChanged(DiscIdentity disc) => Target.RipCheckChanged(disc);

    public void StageChanged(DiscIdentity disc, StageProgress progress) => Target.StageChanged(disc, progress);
}

/// <summary>Runs <paramref name="viewChanged"/> after each view change; everything else passes through.</summary>
internal sealed class ObservedSessionEvents(ISessionEvents inner, Action viewChanged) : ISessionEvents
{
    public void ViewChanged()
    {
        viewChanged();
        inner.ViewChanged();
    }

    public void ShowNotification(NotificationRequest request) => inner.ShowNotification(request);

    public void PlaySound(SoundKind sound) => inner.PlaySound(sound);

    public void OpenNamingQuestion(NamingQuestion question) => inner.OpenNamingQuestion(question);

    public void CloseNamingQuestion() => inner.CloseNamingQuestion();

    public void BringToFront() => inner.BringToFront();
}

/// <summary>The computer's facts with the local data folder moved elsewhere.</summary>
internal sealed class RelocatedSystemInfo(ISystemInfo inner, string localDataFolder) : ISystemInfo
{
    public string AppName => inner.AppName;

    public string AppVersion => inner.AppVersion;

    public string WindowsVersion => inner.WindowsVersion;

    public int LogicalProcessorCount => inner.LogicalProcessorCount;

    public string UserProfileFolder => inner.UserProfileFolder;

    public string LocalDataFolder => localDataFolder;
}
