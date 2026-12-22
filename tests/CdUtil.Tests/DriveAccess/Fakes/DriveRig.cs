using CdUtil.Core.Contracts;
using CdUtil.Core.DriveAccess;

namespace CdUtil.Tests.DriveAccess.Fakes;

/// <summary>Drive access wired to the fake device layer and the fake clock.</summary>
public sealed class DriveRig
{
    public const string Vendor = "HL-DT-ST";
    public const string Product = "DVDRAM GP65NB60";
    public const string Firmware = "RF01";

    public FakeClock Clock { get; } = new();
    public FakeDeviceLayer Layer { get; } = new();

    /// <summary>A drive that exists but is not attached yet.</summary>
    public static FakeDevice NewDrive(char letter = 'E', string? serial = "SN-0001", string vendor = Vendor, string product = Product, string firmware = Firmware)
        => new(letter, vendor, product, firmware, serial);

    public FakeDevice AttachDrive(char letter = 'E', string? serial = "SN-0001", string vendor = Vendor, string product = Product, string firmware = Firmware)
        => Layer.Attach(NewDrive(letter, serial, vendor, product, firmware));

    public RecordingDiagnostics Diagnostics { get; } = new();

    public OpticalDrives CreateDrives() => new(Layer, Clock, Diagnostics);

    /// <summary>Drive access with one attached drive holding a disc, and that drive opened by key.</summary>
    public (FakeDevice Device, IOpticalDrive Drive) OpenSingleDrive()
    {
        var device = AttachDrive('E', "SN-0001");
        var drives = CreateDrives();
        return (device, drives.Open(new DriveKey("SN-0001"), 'E'));
    }
}
