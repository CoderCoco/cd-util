using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>Decodes raw CD-Text packs (18 bytes each) into album and track text.</summary>
public static class CdTextDecoder
{
    private const int PackSize = 18;
    private const int TextOffset = 4;
    private const int TextLength = 12;
    private const byte TitlePack = 0x80;
    private const byte PerformerPack = 0x81;
    private const byte SizePack = 0x8F;
    private const byte Iso8859_1 = 0x00;
    private const byte Ascii = 0x01;

    /// <summary>Takes the first language block written in ASCII or ISO 8859-1; without one there is no text.</summary>
    // @spec DISC-016
    public static DecodedCdText Decode(byte[] rawPacks)
    {
        var packs = rawPacks.Chunk(PackSize).Where(p => p.Length == PackSize).ToList();
        var block = packs
            .Where(p => p[0] is TitlePack or PerformerPack && (p[3] & 0x80) == 0)
            .Select(Block)
            .Distinct()
            .Order()
            .Cast<int?>()
            .FirstOrDefault(b => IsSingleByteLatin(packs, b!.Value));
        if (block is null)
        {
            return new DecodedCdText(null, null, Array.Empty<DecodedCdTextTrack>());
        }

        var chosen = packs.Where(p => Block(p) == block && (p[3] & 0x80) == 0).ToList();
        var titles = Strings(chosen, TitlePack);
        var performers = Strings(chosen, PerformerPack);
        var tracks = titles.Keys.Union(performers.Keys)
            .Where(n => n > 0)
            .Order()
            .Select(n => new DecodedCdTextTrack(n, titles.GetValueOrDefault(n), performers.GetValueOrDefault(n)))
            .ToList();
        return new DecodedCdText(titles.GetValueOrDefault(0), performers.GetValueOrDefault(0), tracks);
    }

    private static int Block(byte[] pack) => (pack[3] >> 4) & 0x07;

    /// <summary>The character set is in the first size pack of a block; a block without one is ISO 8859-1.</summary>
    private static bool IsSingleByteLatin(List<byte[]> packs, int block)
    {
        var size = packs.FirstOrDefault(p => p[0] == SizePack && p[1] == 0 && Block(p) == block);
        return size is null || size[TextOffset] is Iso8859_1 or Ascii;
    }

    /// <summary>The strings of one pack type by track number; 0 is the album.</summary>
    private static Dictionary<int, string> Strings(List<byte[]> packs, byte type)
    {
        var bytes = new SortedDictionary<int, List<byte>>();
        foreach (var pack in packs.Where(p => p[0] == type).OrderBy(p => p[2]))
        {
            // Each pack names the track its first character belongs to; every NUL moves to the next.
            var track = pack[1] & 0x7F;
            foreach (var value in pack.AsSpan(TextOffset, TextLength))
            {
                if (value == 0)
                {
                    track++;
                    continue;
                }

                if (!bytes.TryGetValue(track, out var text))
                {
                    bytes[track] = text = new List<byte>();
                }

                text.Add(value);
            }
        }

        var strings = new Dictionary<int, string>();
        foreach (var (track, text) in bytes.Where(b => b.Key <= 99))
        {
            var value = Encoding.Latin1.GetString(text.ToArray());

            // A lone tab means "the same as the previous track".
            if (value == "\t" && !strings.TryGetValue(track - 1, out value!))
            {
                continue;
            }

            strings[track] = value;
        }

        return strings;
    }
}
