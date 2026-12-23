using System.Text;
using System.Text.RegularExpressions;

namespace CdUtil.App.Platform;

// READ SUB-CHANNEL: the media catalog number and a track's ISRC.
public static partial class DeviceProtocol
{
    public const uint IoctlCdromReadQChannel = (CdRomDevice << 16) | (ReadAccess << 14) | (0x000B << 2) | Buffered;

    /// <summary>The reply: a 4-byte header, the format, three bytes, the valid bit, then 15 characters.</summary>
    public const int QChannelBufferBytes = 24;

    private const int ValidAt = 8;
    private const int CodeAt = 9;
    private const byte MediaCatalogFormat = 2;
    private const byte IsrcFormat = 3;

    public static byte[] MediaCatalogRequest() => [MediaCatalogFormat, 0];

    public static byte[] IsrcRequest(int trackNumber) => [IsrcFormat, (byte)trackNumber];

    // @spec DRIVE-073
    public static string? MediaCatalogNumber(byte[] response)
        => Code(response, 13) is { } code && code.All(char.IsAsciiDigit) && code.Any(c => c != '0') ? code : null;

    // @spec DRIVE-073
    public static string? Isrc(byte[] response)
        => Code(response, 12) is { } code && Regex.IsMatch(code, "^[A-Z]{2}[A-Z0-9]{3}[0-9]{7}$") ? code : null;

    private static string? Code(byte[] response, int length)
        => response.Length >= CodeAt + length && (response[ValidAt] & 0x80) != 0
            ? Encoding.ASCII.GetString(response, CodeAt, length)
            : null;
}
