using System.Buffers.Binary;
using System.Text;

namespace CdUtil.App.Platform;

/// <summary>
/// The bytes exchanged with the CD-ROM and storage drivers: control codes, request buffers and
/// response decoding, following ntddcdrm.h and ntddstor.h.
/// </summary>
public static class DeviceProtocol
{
    private const uint CdRomDevice = 0x02;
    private const uint MassStorageDevice = 0x2D;
    private const uint Buffered = 0;
    private const uint OutDirect = 2;
    private const uint AnyAccess = 0;
    private const uint ReadAccess = 1;

    public const uint IoctlCdromReadTocEx = (CdRomDevice << 16) | (ReadAccess << 14) | (0x0015 << 2) | Buffered;
    public const uint IoctlCdromRawRead = (CdRomDevice << 16) | (ReadAccess << 14) | (0x000F << 2) | OutDirect;
    public const uint IoctlCdromSetSpeed = (CdRomDevice << 16) | (ReadAccess << 14) | (0x0018 << 2) | Buffered;
    public const uint IoctlCdromGetPerformance = (CdRomDevice << 16) | (ReadAccess << 14) | (0x001C << 2) | Buffered;
    public const uint IoctlStorageCheckVerify2 = (MassStorageDevice << 16) | (AnyAccess << 14) | (0x0200 << 2) | Buffered;
    public const uint IoctlStorageEjectMedia = (MassStorageDevice << 16) | (ReadAccess << 14) | (0x0202 << 2) | Buffered;
    public const uint IoctlStorageQueryProperty = (MassStorageDevice << 16) | (AnyAccess << 14) | (0x0500 << 2) | Buffered;
    public const uint IoctlStorageGetDeviceNumber = (MassStorageDevice << 16) | (AnyAccess << 14) | (0x0420 << 2) | Buffered;

    public const int AudioSectorBytes = 2352;
    public const int FullTocBufferBytes = 4096;
    public const int CdTextBufferBytes = 4 + (2048 * CdTextPackBytes);

    /// <summary>Room for a CDROM_PERFORMANCE_HEADER and 32 nominal performance descriptors.</summary>
    public const int PerformanceBufferBytes = PerformanceHeaderBytes + (32 * PerformanceDescriptorBytes);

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
