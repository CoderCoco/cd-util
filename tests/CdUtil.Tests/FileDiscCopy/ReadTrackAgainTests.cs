using CdUtil.Core.Contracts;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>Reading one audio track again leaves a disc's files alone.</summary>
public sealed class ReadTrackAgainTests
{
    // @spec RIP-174
    [Fact]
    public async Task Copies_nothing_while_one_track_is_read_again()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Small, FullyTagged(1));
        w.SeedRecord();

        var result = await w.ReadAndSettleAsync(ReadMode.TrackAgain);

        Assert.Equal(PartReadEnd.PartRead, result.End);
        Assert.Equal(0, w.Drive.CopiesStarted("a.mp3"));
        Assert.Equal(ItemState.Pending, w.State("a.mp3"));
    }
}
