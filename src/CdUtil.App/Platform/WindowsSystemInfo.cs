using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>Facts about this app and this computer.</summary>
// @spec NAME-081, DIAG-002
public sealed class WindowsSystemInfo : ISystemInfo
{
    private const string Name = "CdUtil";

    public string AppName => Name;

    public string AppVersion { get; } = ReadVersion();

    public string WindowsVersion => RuntimeInformation.OSDescription;

    public int LogicalProcessorCount => Environment.ProcessorCount;

    public string UserProfileFolder => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public string LocalDataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);

    /// <summary>Without the "+commit" the build may append: requests carry name and version only.</summary>
    private static string ReadVersion()
    {
        var assembly = typeof(WindowsSystemInfo).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? "0.0.0";
        return version.Split('+')[0];
    }
}
