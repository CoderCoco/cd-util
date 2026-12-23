namespace CdUtil.Core.Naming;

/// <summary>The width and height a JPEG or PNG picture states for itself.</summary>
internal static class PictureSize
{
    public static (int Width, int Height)? Of(ReadOnlySpan<byte> picture)
    {
        if (picture.Length >= 24 && picture[0] == 0x89 && picture[1] == 'P' && picture[2] == 'N' && picture[3] == 'G')
        {
            return (Big(picture, 16, 4), Big(picture, 20, 4));
        }

        if (picture.Length < 4 || picture[0] != 0xFF || picture[1] != 0xD8)
        {
            return null;
        }

        // Segment by segment until the one that starts the frame.
        for (var at = 2; at + 9 <= picture.Length;)
        {
            if (picture[at] != 0xFF)
            {
                return null;
            }

            var marker = picture[at + 1];
            if (marker == 0xFF)
            {
                at++;
                continue;
            }

            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                return (Big(picture, at + 7, 2), Big(picture, at + 5, 2));
            }

            at += 2 + Big(picture, at + 2, 2);
        }

        return null;
    }

    private static int Big(ReadOnlySpan<byte> bytes, int at, int length)
    {
        var value = 0;
        for (var i = 0; i < length; i++)
        {
            value = (value << 8) | bytes[at + i];
        }

        return value;
    }
}
