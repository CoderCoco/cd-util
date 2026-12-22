using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Making only the formats a disc's record calls for.</summary>
public class OutputFormatTests
{
    private static readonly FlaggedRegion Old = new(FlaggedRegionKind.Unchecked, 26, 26, false);

    private static AudioFormat Only(OutputFormats formats) => formats == OutputFormats.Mp3 ? AudioFormat.Mp3 : AudioFormat.Flac;

    // @spec RIP-083, RIP-086, RIP-147
    [Theory]
    [InlineData(OutputFormats.Mp3)]
    [InlineData(OutputFormats.Flac)]
    public async Task Makes_only_the_discs_format_for_every_track_and_places_the_track(OutputFormats formats)
    {
        var rig = new RipRig { Formats = formats }.Insert(verify: false, 60, 60);
        var format = Only(formats);

        await rig.ReadToEnd();
        await rig.Until(() => !rig.Fs.FileExists(Pcm(1)) && !rig.Fs.FileExists(Pcm(2)), "the working audio to be deleted");

        Assert.Equal(format == AudioFormat.Mp3 ? 2 : 0, rig.Mp3.Encodes);
        Assert.Equal(format == AudioFormat.Flac ? 2 : 0, rig.Flac.Encodes);
        Assert.Equal(format == AudioFormat.Flac ? 2 : 0, rig.Flac.Decodes);
        Assert.Equal(new[] { format, format }, rig.Library.Attempts.Select(a => a.Format));
        Assert.Equal(2, rig.Naming.Tagged.Count);
        foreach (var track in new[] { 1, 2 })
        {
            Assert.Equal(ItemState.Placed, rig.ItemOf(track).State);
            Assert.Equal(FakeLibrary.PathFor(track, format), Assert.Single(rig.ItemOf(track).LibraryFiles).RelativePath);
        }
    }

    // @spec RIP-148
    [Theory]
    [InlineData(OutputFormats.Mp3, ReadMode.RipAgain)]
    [InlineData(OutputFormats.Flac, ReadMode.RipAgain)]
    [InlineData(OutputFormats.Mp3, ReadMode.TryThoseAgain)]
    public async Task Reading_again_with_fewer_formats_leaves_the_other_formats_file(OutputFormats formats, ReadMode mode)
    {
        var rig = new RipRig { Formats = formats }.Tracks(60);
        rig.PutRecord(false, Item(1, ItemState.Placed, Old));
        var format = Only(formats);

        await rig.Finish(rig.Read(rig.Context(mode)));
        await rig.Until(() => rig.Library.Placements(1, format) == 1 && rig.ItemOf(1).FlaggedRegions.Count == 0, "the replacement");
        await rig.Settle();

        Assert.Equal(new[] { format }, rig.Library.Attempts.Select(a => a.Format));
        Assert.Equal(
            Item(1, ItemState.Placed).LibraryFiles.OrderBy(f => f.Tree),
            rig.ItemOf(1).LibraryFiles.OrderBy(f => f.Tree));
    }

    // @spec RIP-094
    [Theory]
    [InlineData(OutputFormats.Mp3)]
    [InlineData(OutputFormats.Flac)]
    public async Task Trying_again_makes_only_the_discs_format(OutputFormats formats)
    {
        var rig = new RipRig { Formats = formats }.Insert(verify: false, 60);
        rig.Library.Failure = _ => LibraryErrorKind.Other;
        await rig.ReadToEnd();
        rig.Library.Failure = null;
        var format = Only(formats);

        await rig.Finish(rig.Pipeline.TryFailedAgainAsync(Disc, CancellationToken.None));
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "the retried track to be placed");

        Assert.All(rig.Library.Attempts, a => Assert.Equal(format, a.Format));
        Assert.Equal(1, rig.Library.Placements(1, format));
        Assert.Single(rig.ItemOf(1).LibraryFiles);
    }
}
