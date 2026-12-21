using System.Text;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>
/// Builds raw CD-Text as a drive returns it: 18-byte packs (type, track, sequence, block and
/// character position, 12 bytes of text, CRC-16), with title (0x80) and performer (0x81) packs
/// followed by the three size-information (0x8F) packs that name the block's character set.
/// </summary>
internal static class CdTextPacks
{
    public const byte Iso8859_1 = 0x00;
    public const byte Ascii = 0x01;
    public const byte MsJis = 0x80;
    public const byte Korean = 0x81;
    public const byte MandarinChinese = 0x82;

    /// <summary>Single-byte text: index 0 of each pair list is the album, index n is track n.</summary>
    public static byte[] SingleByte(byte characterSet, string albumTitle, string albumArtist, params (string Title, string Artist)[] tracks)
    {
        var latin1 = Encoding.Latin1;
        var titles = new List<byte[]> { latin1.GetBytes(albumTitle) };
        var performers = new List<byte[]> { latin1.GetBytes(albumArtist) };
        foreach (var (title, artist) in tracks)
        {
            titles.Add(latin1.GetBytes(title));
            performers.Add(latin1.GetBytes(artist));
        }

        return Build(characterSet, doubleByte: false, titles, performers);
    }

    /// <summary>Text given as raw bytes per string: index 0 is the album, index n is track n.</summary>
    public static byte[] Build(byte characterSet, bool doubleByte, IReadOnlyList<byte[]> titles, IReadOnlyList<byte[]> performers)
    {
        var packs = new List<byte[]>();
        var counts = new byte[16];
        AddTextPacks(packs, counts, 0x80, doubleByte, titles);
        AddTextPacks(packs, counts, 0x81, doubleByte, performers);

        counts[0x0F] = 3;
        var size = new byte[36];
        size[0] = characterSet;
        size[1] = 1;
        size[2] = (byte)(titles.Count - 1);
        size[3] = 0;
        Array.Copy(counts, 0, size, 4, 16);
        size[20] = (byte)(packs.Count + 2);
        size[28] = 0x09;
        for (var i = 0; i < 3; i++)
        {
            var pack = new byte[18];
            pack[0] = 0x8F;
            pack[1] = (byte)i;
            pack[2] = (byte)packs.Count;
            pack[3] = 0;
            Array.Copy(size, i * 12, pack, 4, 12);
            AddCrc(pack);
            packs.Add(pack);
        }

        return packs.SelectMany(p => p).ToArray();
    }

    private static void AddTextPacks(List<byte[]> packs, byte[] counts, byte type, bool doubleByte, IReadOnlyList<byte[]> strings)
    {
        var width = doubleByte ? 2 : 1;
        var stream = new List<(byte Value, int Track, int CharPosition)>();
        for (var track = 0; track < strings.Count; track++)
        {
            var terminated = strings[track].Concat(new byte[width]).ToArray();
            for (var i = 0; i < terminated.Length; i++)
            {
                stream.Add((terminated[i], track, i / width));
            }
        }

        for (var offset = 0; offset < stream.Count; offset += 12)
        {
            var pack = new byte[18];
            pack[0] = type;
            pack[1] = (byte)stream[offset].Track;
            pack[2] = (byte)packs.Count;
            pack[3] = (byte)((doubleByte ? 0x80 : 0x00) | Math.Min(stream[offset].CharPosition, 15));
            for (var i = 0; i < 12 && offset + i < stream.Count; i++)
            {
                pack[4 + i] = stream[offset + i].Value;
            }

            AddCrc(pack);
            packs.Add(pack);
            counts[type - 0x80]++;
        }
    }

    private static void AddCrc(byte[] pack)
    {
        ushort crc = 0;
        for (var i = 0; i < 16; i++)
        {
            crc ^= (ushort)(pack[i] << 8);
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }

        crc = (ushort)~crc;
        pack[16] = (byte)(crc >> 8);
        pack[17] = (byte)(crc & 0xFF);
    }
}
