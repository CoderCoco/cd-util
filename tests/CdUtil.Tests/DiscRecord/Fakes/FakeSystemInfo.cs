using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRecord.Fakes;

internal sealed class FakeSystemInfo : ISystemInfo
{
    public FakeSystemInfo(string localDataFolder) => LocalDataFolder = localDataFolder;

    public string AppName => "CdUtil";
    public string AppVersion => "1.0.0";
    public string WindowsVersion => "10.0.26200";
    public int LogicalProcessorCount => 4;
    public string UserProfileFolder => @"C:\Users\test";
    public string LocalDataFolder { get; }
}
