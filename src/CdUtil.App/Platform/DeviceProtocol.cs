using System.Buffers.Binary;
using System.Text;
using CdUtil.Core.DriveAccess;

namespace CdUtil.App.Platform;

/// <summary>
/// The bytes exchanged with the CD-ROM and storage drivers: control codes, request buffers and
/// response decoding, following ntddcdrm.h, ntddstor.h and ntddscsi.h.
/// </summary>
public static partial class DeviceProtocol
{
    private const uint CdRomDevice = 0x02;
    private const uint MassStorageDevice = 0x2D;
    private const uint Buffered = 0;
    private const uint OutDirect = 2;
    private const uint AnyAccess = 0;
    private const uint ReadAccess = 1;
    private const uint WriteAccess = 2;
    private const uint ControllerDevice = 0x04;

    public const uint IoctlCdromReadTocEx = (CdRomDevice << 16) | (ReadAccess << 14) | (0x0015 << 2) | Buffered;
    public const uint IoctlCdromRawRead = (CdRomDevice << 16) | (ReadAccess << 14) | (0x000F << 2) | OutDirect;
    public const uint IoctlCdromSetSpeed = (CdRomDevice << 16) | (ReadAccess << 14) | (0x0018 << 2) | Buffered;
    public const uint IoctlCdromGetPerformance = (CdRomDevice << 16) | (ReadAccess << 14) | (0x001C << 2) | Buffered;
    public const uint IoctlScsiPassThrough = (ControllerDevice << 16) | ((ReadAccess | WriteAccess) << 14) | (0x0401 << 2) | Buffered;
    public const uint IoctlStorageCheckVerify2 = (MassStorageDevice << 16) | (AnyAccess << 14) | (0x0200 << 2) | Buffered;
    public const uint IoctlStorageEjectMedia = (MassStorageDevice << 16) | (ReadAccess << 14) | (0x0202 << 2) | Buffered;
    public const uint IoctlStorageQueryProperty = (MassStorageDevice << 16) | (AnyAccess << 14) | (0x0500 << 2) | Buffered;
    public const uint IoctlStorageGetDeviceNumber = (MassStorageDevice << 16) | (AnyAccess << 14) | (0x0420 << 2) | Buffered;

    public const int AudioSectorBytes = 2352;
    public const int FullTocBufferBytes = 4096;
    public const int CdTextBufferBytes = 4 + (2048 * CdTextPackBytes);

    /// <summary>Room for a CDROM_PERFORMANCE_HEADER and 32 nominal performance descriptors.</summary>
    public const int PerformanceBufferBytes = PerformanceHeaderBytes + (32 * PerformanceDescriptorBytes);

    // SCSI_PASS_THROUGH as laid out on x64 (the app's only target): DataBufferOffset is a
    // ULONG_PTR aligned to 8 bytes at 24, the CDB starts at 36 and the size rounds up to 56.
    private const int PassThroughBytes = 56;
    private const int SenseBytes = 32;
    private const int CapabilitiesBytes = 256;
    private const int PassThroughDataAt = PassThroughBytes + SenseBytes;
    private const byte ScsiDataIn = 1;
    private const uint PassThroughSeconds = 8;
    private const byte ModeSense10 = 0x5A;
    private const byte CapabilitiesPage = 0x2A;
    private const byte ModeSelect10 = 0x55;
    private const byte PageFormat = 0x10;
    private const byte ErrorRecoveryPage = 0x01;
    private const byte DisableBlockDescriptors = 0x08;
    private const byte ScsiDataOut = 0;
    private const int ModeHeaderBytes = 8;
    private const int MaxReadSpeedAt = 8;

    private const int PerformanceHeaderBytes = 8;
    private const int PerformanceDescriptorBytes = 16;
    private const int CdTextPackBytes = 18;
    private const int RawReadOffsetUnit = 2048;
    private const int CddaTrackMode = 2;

    private const uint StatusSuccess = 0x00000000;
    private const uint StatusVerifyRequired = 0x80000016;
    private const uint StatusNoMediaInDevice = 0xC0000013;
    private const uint StatusUnrecognizedMedia = 0xC0000014;
    private const uint StatusCrcError = 0xC000003F;
    private const uint StatusNoMedia = 0xC0000178;

    /// <summary>CDROM_READ_TOC_EX: full TOC, MSF addresses, starting at session 1.</summary>
    public static byte[] FullTocRequest() => [0x80 | 0x02, 1, 0, 0];

    /// <summary>CDROM_READ_TOC_EX: CD-Text.</summary>
    public static byte[] CdTextRequest() => [0x05, 0, 0, 0];

    /// <summary>RAW_READ_INFO. The offset counts 2048 bytes per sector although 2352 come back.</summary>
    public static byte[] RawReadRequest(int startSector, int sectorCount)
    {
        var request = new byte[16];
        BinaryPrimitives.WriteInt64LittleEndian(request, (long)startSector * RawReadOffsetUnit);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(8), sectorCount);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(12), CddaTrackMode);
        return request;
    }

    /// <summary>CDROM_SET_SPEED: CdromSetSpeed, default rotation; 0xFFFF means the drive's best.</summary>
    public static byte[] SetSpeedRequest(int kbPerSec)
    {
        var request = new byte[12];
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4), (ushort)Math.Clamp(kbPerSec, 0, ushort.MaxValue));
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(6), ushort.MaxValue);
        return request;
    }

    /// <summary>
    /// CDROM_PERFORMANCE_REQUEST for the nominal read performance: five 32-bit values,
    /// CdromPerformanceRequest, CdromReadPerformance, CdromNominalPerformance,
    /// Cdrom10Nominal20Exceptions (each 1 in ntddcdrm.h) and a starting address of 0.
    /// </summary>
    public static byte[] ReadPerformanceRequest()
    {
        var request = new byte[20];
        for (var field = 0; field < 4; field++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(field * 4), 1);
        }

        return request;
    }

    /// <summary>
    /// The fastest speed in kB/s named by a CDROM_PERFORMANCE_HEADER and its
    /// CDROM_NOMINAL_PERFORMANCE_DESCRIPTORs (all big-endian), or null when it names none. A
    /// drive's speed varies across the disc, so both ends of every extent are considered.
    /// </summary>
    public static int? MaxReadSpeedKbPerSec(byte[] response)
    {
        // Bit 0 of byte 4 (Except) says the descriptors are exceptions, which hold no speeds.
        if (response.Length < PerformanceHeaderBytes || (response[4] & 0x01) != 0)
        {
            return null;
        }

        // The stated length leaves out its own 4 bytes and may exceed what was returned.
        var end = (int)Math.Min(response.Length, BinaryPrimitives.ReadUInt32BigEndian(response) + 4L);
        uint fastest = 0;
        for (var at = PerformanceHeaderBytes; at + PerformanceDescriptorBytes <= end; at += PerformanceDescriptorBytes)
        {
            fastest = Math.Max(fastest, BinaryPrimitives.ReadUInt32BigEndian(response.AsSpan(at + 4)));
            fastest = Math.Max(fastest, BinaryPrimitives.ReadUInt32BigEndian(response.AsSpan(at + 12)));
        }

        return fastest == 0 ? null : (int)Math.Min(fastest, int.MaxValue);
    }

    /// <summary>
    /// A SCSI_PASS_THROUGH asking, data in, for the current values of mode page 2Ah with
    /// MODE SENSE(10), followed by room for the sense data and the page.
    /// </summary>
    // @spec DRIVE-055
    public static byte[] ModeSensePassThroughRequest()
    {
        var request = new byte[PassThroughDataAt + CapabilitiesBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(request, PassThroughBytes);
        request[6] = 10; // CdbLength
        request[7] = SenseBytes;
        request[8] = ScsiDataIn;
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(12), CapabilitiesBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(16), PassThroughSeconds);
        BinaryPrimitives.WriteUInt64LittleEndian(request.AsSpan(24), PassThroughDataAt);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(32), PassThroughBytes);
        request[36] = ModeSense10;
        request[38] = CapabilitiesPage;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(43), CapabilitiesBytes);
        return request;
    }

    /// <summary>
    /// The maximum read speed in kB/s in what IOCTL_SCSI_PASS_THROUGH returned for
    /// <see cref="ModeSensePassThroughRequest"/>: the big-endian value at offset 8 of page 2Ah,
    /// which follows the mode parameter header and any block descriptors.
    /// </summary>
    // @spec DRIVE-053, DRIVE-054
    public static BestReadSpeedAnswer PassThroughAnswer(byte[] response)
    {
        var missing = new BestReadSpeedAnswer(null, "no capabilities page in the answer");
        if (response.Length < PassThroughBytes)
        {
            return missing;
        }

        if (Refusal(response) is { } refusal)
        {
            return new BestReadSpeedAnswer(null, refusal);
        }

        var transferred = (int)Math.Min(
            BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(12)),
            (uint)Math.Max(0, response.Length - PassThroughDataAt));
        if (transferred < ModeHeaderBytes)
        {
            return missing;
        }

        var data = response.AsSpan(PassThroughDataAt, transferred);

        // The stated mode data length leaves out its own 2 bytes.
        var end = Math.Min(data.Length, BinaryPrimitives.ReadUInt16BigEndian(data) + 2);
        var page = ModeHeaderBytes + BinaryPrimitives.ReadUInt16BigEndian(data[6..]);
        if (page + MaxReadSpeedAt + 2 > end
            || (data[page] & 0x3F) != CapabilitiesPage
            || data[page + 1] < MaxReadSpeedAt)
        {
            return missing;
        }

        var speed = BinaryPrimitives.ReadUInt16BigEndian(data[(page + MaxReadSpeedAt)..]);
        return speed == 0
            ? new BestReadSpeedAnswer(null, "the drive states a speed of zero")
            : new BestReadSpeedAnswer(speed, null);
    }

    /// <summary>A MODE SENSE(10) pass-through for the read error recovery page, data in.</summary>
    // @spec DRIVE-055
    public static byte[] ErrorRecoverySenseRequest(ModePageValues values)
    {
        var request = ModeSensePassThroughRequest();
        request[37] = DisableBlockDescriptors;
        var control = values switch { ModePageValues.Changeable => 1, ModePageValues.Default => 2, _ => 0 };
        request[38] = (byte)((control << 6) | ErrorRecoveryPage);
        return request;
    }

    /// <summary>
    /// A MODE SELECT(10) pass-through carrying the read error recovery page: page format, and the
    /// save-pages bit off so nothing is kept in the drive's own memory.
    /// </summary>
    // @spec DRIVE-055, DRIVE-059
    public static byte[] ErrorRecoverySelectRequest(byte[] page)
    {
        var length = ModeHeaderBytes + page.Length;
        var request = new byte[PassThroughDataAt + length];
        BinaryPrimitives.WriteUInt16LittleEndian(request, PassThroughBytes);
        request[6] = 10; // CdbLength
        request[7] = SenseBytes;
        request[8] = ScsiDataOut;
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(12), (uint)length);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(16), PassThroughSeconds);
        BinaryPrimitives.WriteUInt64LittleEndian(request.AsSpan(24), PassThroughDataAt);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(32), PassThroughBytes);
        request[36] = ModeSelect10;
        request[37] = PageFormat;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(43), (ushort)length);

        // The mode parameter header stays zero; the page's "can be saved" bit is not ours to send.
        page.CopyTo(request, PassThroughDataAt + ModeHeaderBytes);
        request[PassThroughDataAt + ModeHeaderBytes] &= 0x3F;
        return request;
    }

    /// <summary>The read error recovery page in what MODE SENSE returned, from its page code byte.</summary>
    public static ModePageAnswer ErrorRecoveryAnswer(byte[] response)
    {
        var missing = new ModePageAnswer(null, "no error recovery page in the answer");
        if (response.Length < PassThroughBytes)
        {
            return missing;
        }

        if (Refusal(response) is { } refusal)
        {
            return new ModePageAnswer(null, refusal);
        }

        var transferred = (int)Math.Min(
            BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(12)),
            (uint)Math.Max(0, response.Length - PassThroughDataAt));
        if (transferred < ModeHeaderBytes)
        {
            return missing;
        }

        var data = response.AsSpan(PassThroughDataAt, transferred);
        var end = Math.Min(data.Length, BinaryPrimitives.ReadUInt16BigEndian(data) + 2);
        var at = ModeHeaderBytes + BinaryPrimitives.ReadUInt16BigEndian(data[6..]);
        if (at + 2 > end || (data[at] & 0x3F) != ErrorRecoveryPage || at + 2 + data[at + 1] > end)
        {
            return missing;
        }

        return new ModePageAnswer(data.Slice(at, 2 + data[at + 1]).ToArray(), null);
    }

    /// <summary>What the drive said against a passed-through command, or null when it took it.</summary>
    public static string? Refusal(byte[] response)
    {
        if (response.Length < PassThroughBytes)
        {
            return "Windows returned no status";
        }

        var status = response[2];
        if (status == 0)
        {
            return null;
        }

        var sense = response.Length >= PassThroughBytes + 14
            ? $", sense {response[PassThroughBytes + 2] & 0x0F:X}/{response[PassThroughBytes + 12]:X2}/{response[PassThroughBytes + 13]:X2}"
            : "";
        return $"the drive answered SCSI status 0x{status:X2}{sense}";
    }

    /// <summary>STORAGE_PROPERTY_QUERY for StorageDeviceProperty, standard query.</summary>
    public static byte[] DeviceDescriptorQuery() => new byte[12];

    /// <summary>The response with its header, cut to the length the header states.</summary>
    public static byte[] TrimFullToc(byte[] response)
        => response.Length < 2
            ? response
            : response[..Math.Min(response.Length, BinaryPrimitives.ReadUInt16BigEndian(response) + 2)];

    /// <summary>The 18-byte packs of a CD-Text response, without its 4-byte header.</summary>
    public static byte[] CdTextPacks(byte[] response)
    {
        var bytes = TrimFullToc(response).Length - 4;
        return bytes < CdTextPackBytes ? [] : response[4..(4 + (bytes / CdTextPackBytes * CdTextPackBytes))];
    }

    /// <summary>The strings of a STORAGE_DEVICE_DESCRIPTOR, trimmed; a blank serial number is null.</summary>
    public static (string Vendor, string Product, string Revision, string? Serial) ParseDescriptor(byte[] response)
    {
        var serial = TextAt(response, 24);
        return (TextAt(response, 12), TextAt(response, 16), TextAt(response, 20), serial.Length == 0 ? null : serial);
    }

    /// <summary>
    /// Whether a drive holds a disc, from the NTSTATUS of IOCTL_STORAGE_CHECK_VERIFY2. A status
    /// that says neither (busy, spinning up, resetting) keeps what was last known. The NTSTATUS is
    /// needed because Win32 reports "no disc" and "not ready yet" with the same error code.
    /// </summary>
    public static bool MediaPresent(uint status, bool lastKnown)
        => status switch
        {
            StatusSuccess or StatusVerifyRequired or StatusUnrecognizedMedia or StatusCrcError => true,
            StatusNoMediaInDevice or StatusNoMedia => false,
            _ => lastKnown,
        };

    /// <summary>Whether an error says the drive or driver refuses the request as such.</summary>
    public static bool IsRefusal(int error)
        => error is NativeMethods.ErrorInvalidFunction or NativeMethods.ErrorNotSupported or NativeMethods.ErrorInvalidParameter;

    private static string TextAt(byte[] response, int offsetField)
    {
        if (response.Length < offsetField + 4)
        {
            return "";
        }

        var at = BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(offsetField));
        if (at <= 0 || at >= response.Length)
        {
            return "";
        }

        var end = Array.IndexOf(response, (byte)0, at);
        return Encoding.ASCII.GetString(response, at, (end < 0 ? response.Length : end) - at).Trim();
    }
}
