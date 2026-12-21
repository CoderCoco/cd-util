using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics.Fakes;

internal sealed class FakeSystemInfo : ISystemInfo
{
    public string AppName { get; set; } = "CdUtil";
    public string AppVersion { get; set; } = "9.8.7-test";
    public string WindowsVersion { get; set; } = "Windows 10.0.99999 TestBuild";
    public int LogicalProcessorCount { get; set; } = 4;
    public string UserProfileFolder { get; set; } = @"C:\Users\tester";
    public string LocalDataFolder { get; set; } = @"C:\Users\tester\AppData\Local\CdUtil";
}
