using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>Deep equality of two disc descriptions (records holding lists and byte arrays do not compare by content).</summary>
internal static class DescriptionAssert
{
    public static void Identical(DiscDescription expected, DiscDescription actual)
    {
        Part(expected.Drive, actual.Drive, (e, a) => Assert.Equal(e, a));
        Part(expected.Volume, actual.Volume, (e, a) => Assert.Equal(e, a));
        Part(expected.TableOfContents, actual.TableOfContents, (e, a) =>
        {
            Assert.Equal(e.Sessions, a.Sessions);
            Assert.Equal(e.Tracks, a.Tracks);
            Assert.Equal(e.RawBytes, a.RawBytes);
        });
        Part(expected.OnDiscText, actual.OnDiscText, (e, a) =>
        {
            Assert.Equal(e.RawPacks, a.RawPacks);
            Assert.Equal(e.Decoded.AlbumTitle, a.Decoded.AlbumTitle);
            Assert.Equal(e.Decoded.AlbumArtist, a.Decoded.AlbumArtist);
            Assert.Equal(e.Decoded.Tracks, a.Decoded.Tracks);
        });
        Part(expected.FileListing, actual.FileListing, (e, a) =>
        {
            Assert.Equal(e.Entries, a.Entries);
            Assert.Equal(e.OmittedCount, a.OmittedCount);
        });
    }

    private static void Part<T>(DescriptionPart<T> expected, DescriptionPart<T> actual, Action<T, T> sameValue)
    {
        Assert.Equal(expected.Status, actual.Status);
        Assert.Equal(expected.Error, actual.Error);
        if (expected.Value is null)
        {
            Assert.Null(actual.Value);
        }
        else
        {
            Assert.NotNull(actual.Value);
            sameValue(expected.Value, actual.Value!);
        }
    }
}
