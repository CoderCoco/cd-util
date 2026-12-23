using System.IO;
using CdUtil.App.Shell;
using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;

namespace CdUtil.App.Composition;

/// <summary>
/// What <see cref="CompositionRoot"/> may be given in place of the real thing. Anything left
/// null is the real adapter. The root disposes whatever it uses, given or made.
/// </summary>
public sealed record CompositionOptions
{
    /// <summary>Environment variable that moves settings, records, logs and working files.</summary>
    public const string DataFolderVariable = "CDUTIL_DATA_DIR";

    /// <summary>Null for <c>%LOCALAPPDATA%\CdUtil</c>.</summary>
    public string? DataFolder { get; init; }

    public string SingleInstanceName { get; init; } = "CdUtil.SingleInstance";

    /// <summary>The pipe an assistant asks over; as with the notifier, null means none.</summary>
    public string? AssistantPipeName { get; init; }

    public IOpticalDeviceLayer? DeviceLayer { get; init; }

    public IFileSystem? FileSystem { get; init; }

    public IMicrophone? Microphone { get; init; }

    public ISpeechModel? SpeechModel { get; init; }

    public IHttpTransport? HttpTransport { get; init; }

    public IAudioPlayer? AudioPlayer { get; init; }

    /// <summary>
    /// Unlike the others, null means none: the root registers nothing with Windows unless it
    /// is given a notifier, so that only the app itself does.
    /// </summary>
    public IAppNotifier? Notifier { get; init; }

    public static CompositionOptions FromEnvironment() =>
        Environment.GetEnvironmentVariable(DataFolderVariable) is { Length: > 0 } folder
            ? new CompositionOptions { DataFolder = Path.GetFullPath(folder) }
            : new CompositionOptions();
}
