using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics;

/// <summary>
/// Compares two disc descriptions member by member, because records holding lists and byte
/// arrays compare those by reference.
/// </summary>
internal static class DescriptionAssert
{
    public static void Same(DiscDescription expected, DiscDescription actual)
    {
        Assert.NotNull(actual);

        Part(expected.Drive, actual.Drive, "Drive", (e, a) => Assert.Equal(e, a));
        Part(expected.Volume, actual.Volume, "Volume", (e, a) => Assert.Equal(e, a));
        Part(expected.TableOfContents, actual.TableOfContents, "TableOfContents", (e, a) =>
        {
            Assert.Equal(e.Sessions.ToArray(), a.Sessions.ToArray());
            Assert.Equal(e.Tracks.ToArray(), a.Tracks.ToArray());
            Assert.Equal(e.RawBytes, a.RawBytes);
        });
        Part(expected.OnDiscText, actual.OnDiscText, "OnDiscText", (e, a) =>
        {
            Assert.Equal(e.RawPacks, a.RawPacks);
            Assert.Equal(e.Decoded.AlbumTitle, a.Decoded.AlbumTitle);
            Assert.Equal(e.Decoded.AlbumArtist, a.Decoded.AlbumArtist);
            Assert.Equal(e.Decoded.Tracks.ToArray(), a.Decoded.Tracks.ToArray());
        });
        Part(expected.FileListing, actual.FileListing, "FileListing", (e, a) =>
        {
            Assert.Equal(e.Entries.ToArray(), a.Entries.ToArray());
            Assert.Equal(e.OmittedCount, a.OmittedCount);
        });
    }

    private static void Part<T>(DescriptionPart<T> expected, DescriptionPart<T> actual, string name, Action<T, T> sameValue)
        where T : class
    {
        Assert.True(actual is not null, name + " part is missing");
        Assert.True(expected.Status == actual!.Status, $"{name}: expected status {expected.Status}, was {actual.Status}");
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
