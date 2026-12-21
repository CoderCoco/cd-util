using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming.Fakes;

internal sealed class FakeSystemInfo : ISystemInfo
{
    public string AppName { get; set; } = "DiscTaker";
    public string AppVersion { get; set; } = "4.5.6";
    public string WindowsVersion => "10.0.26200";
    public int LogicalProcessorCount => 8;
    public string UserProfileFolder => @"C:\Users\someone";
    public string LocalDataFolder => @"C:\Users\someone\AppData\Local\DiscTaker";
}
