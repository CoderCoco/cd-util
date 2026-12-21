using System.IO;
using System.Text;

namespace CdUtil.App.Media;

/// <summary>
/// TagLib leaves four ID3v2.3 frames out when it saves a tag. While a tag is being added to,
/// they go under private names, which it keeps as they are, and get their own names back after.
/// </summary>
internal static class Id3v23FrameShield
{
    private static readonly (string Name, string Shielded)[] Frames =
        [("EQUA", "XQ01"), ("RVAD", "XQ02"), ("TRDA", "XQ03"), ("TSIZ", "XQ04")];

    public static void Apply(string filePath) => Rename(filePath, restore: false);

    public static void Remove(string filePath) => Rename(filePath, restore: true);

    // Names are the same length, so only those four bytes of each frame change.
    private static void Rename(string filePath, bool restore)
    {
        using var file = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        Span<byte> header = stackalloc byte[10];
        if (file.ReadAtLeast(header, 10, throwOnEndOfStream: false) < 10 || !header[..3].SequenceEqual("ID3"u8)
            || header[3] != 3 || (header[5] & 0x80) != 0) // unsynchronised tags are not walked
            return;

        var end = 10L + (header[6] << 21 | header[7] << 14 | header[8] << 7 | header[9]);
        var at = 10L;
        Span<byte> frame = stackalloc byte[10];
        if ((header[5] & 0x40) != 0) // an extended header comes first
        {
            if (file.ReadAtLeast(frame[..4], 4, throwOnEndOfStream: false) < 4)
                return;
            at += 4 + Size(frame);
        }

        while (at + 10 <= end)
        {
            file.Position = at;
            if (file.ReadAtLeast(frame, 10, throwOnEndOfStream: false) < 10 || frame[0] == 0)
                return;

            var name = Encoding.ASCII.GetString(frame[..4]);
            foreach (var (original, shielded) in Frames)
            {
                if (name != (restore ? shielded : original))
                    continue;
                file.Position = at;
                file.Write(Encoding.ASCII.GetBytes(restore ? original : shielded));
            }

            at += 10 + Size(frame[4..]);
        }
    }

    private static long Size(ReadOnlySpan<byte> bytes) =>
        (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
}
