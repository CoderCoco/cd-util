using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Spots and patches that stall the drive are given up early, and can be read deeply by hand.</summary>
public class StallingSpotTests
{
    private const int Spot = 520; // the chunk holding sector Bad
    private const int Bad = 540;

    private static RipRig Rig()
    {
        var rig = new RipRig().Insert(verify: true, 2000);
        rig.Drive.VarySector(Bad, fromRead: 2, toRead: 3);
        return rig;
    }

    /// <summary>Every read of the spot from the given one on fails slowly.</summary>
    private static void StallFrom(RipRig rig, int sector, int fromRead)
    {
        rig.Drive.FailSector(sector, DriveFailureKind.Unreadable, fromRead);
        rig.Drive.UnreadableDuration = (start, count) =>
            start <= sector && sector < start + count ? TimeSpan.FromSeconds(30) : TimeSpan.Zero;
    }

    // @spec RIP-266
    [Fact]
    public async Task A_spot_that_stalls_the_drive_twice_is_given_up()
    {
        var rig = Rig();
        StallFrom(rig, Bad, fromRead: 3);

        await rig.ReadToEnd();

        Assert.Equal(4, rig.Drive.SectorReadCount(Bad));
        var region = Assert.Single(rig.Regions(1));
        Assert.Equal((FlaggedRegionKind.Unchecked, Spot, true), (region.Kind, region.StartSector, region.Stalled));
    }

    // @spec RIP-267, RIP-268
    [Fact]
    public async Task Three_stalls_close_together_give_up_the_whole_patch()
    {
        var rig = new RipRig().Insert(verify: true, 2000);
        var bad = new[] { 540, 566, 592, 618 };
        foreach (var sector in bad)
        {
            rig.Drive.VarySector(sector, fromRead: 2, toRead: 2);
            rig.Drive.FailSector(sector, DriveFailureKind.Unreadable, fromRead: 3);
        }
        rig.Drive.UnreadableDuration = (start, count) =>
            bad.Any(s => start <= s && s < start + count) ? TimeSpan.FromSeconds(30) : TimeSpan.Zero;

        await rig.ReadToEnd();

        // One stall each for the first three, and the fourth is not asked for again.
        Assert.Equal(2, rig.Drive.SectorReadCount(618));
        Assert.All(rig.Regions(1), r => Assert.True(r.Stalled));
        Assert.Equal(4 * 26, rig.Regions(1).Sum(r => r.LengthSectors));
    }

    /// <summary>A finished disc with a given-up spot, asked to be read deeply, the drive now as given.</summary>
    private static async Task<RipRig> DeepAsked(Action<RipRig> drive)
    {
        var rig = Rig();
        StallFrom(rig, Bad, fromRead: 3);
        await rig.ReadToEnd();
        await rig.Until(() => rig.ItemOf(1).State == ItemState.Placed, "the track to be placed");
        rig.Drive.ClearRules();
        rig.Drive.UnreadableDuration = null;
        drive(rig);
        rig.Fs.Seed($@"{Save.Path}\{FakeLibrary.PathFor(1, AudioFormat.Flac)}", rig.Library.Files[(1, AudioFormat.Flac)]);
        rig.Drive.Reads.Clear();
        var item = rig.ItemOf(1);
        rig.PutRecord(true, item with { ReadingAgain = new TrackReadAgain(item.RecoveredRegions, item.HardToReadRegions, Deep: true) });
        return rig;
    }

    // @spec RIP-269, RIP-270
    [Fact]
    public async Task A_deep_read_asks_for_the_given_up_part_alone_and_keeps_what_it_settles()
    {
        var rig = await DeepAsked(_ => { });

        await rig.ReadToEnd(rig.Context(ReadMode.TrackAgain));
        await rig.Until(() => rig.ItemOf(1).ReadingAgain is null, "the track to be placed again");

        Assert.Empty(rig.Regions(1));
        // Apart from the reads elsewhere that empty the drive's cache, only the spot is read.
        Assert.InRange(rig.Drive.SectorReadCount(Bad), 1, 8);
        var saved = FakeFlacEncoder.Payload(rig.Library.Files[(1, AudioFormat.Flac)]);
        Assert.Equal(SectorOf(Truth(0, 2000), Bad), SectorOf(saved, Bad));
    }

    // @spec RIP-270, RIP-271
    [Fact]
    public async Task A_deep_read_goes_on_past_two_stalls_and_keeps_the_old_files_when_it_gets_nothing()
    {
        var rig = await DeepAsked(r => StallFrom(r, Bad, fromRead: 1));
        var before = rig.ItemOf(1);

        await rig.ReadToEnd(rig.Context(ReadMode.TrackAgain));

        Assert.True(rig.Drive.SectorReadCount(Bad) >= 2);
        Assert.Null(rig.ItemOf(1).ReadingAgain);
        Assert.Equal(before.FlaggedRegions, rig.Regions(1));
        Assert.Equal(before.LibraryFiles, rig.ItemOf(1).LibraryFiles);
    }

    // @spec NAME-147
    [Fact]
    public void Audio_given_up_after_stalls_counts_as_damaged()
    {
        var stalled = new FlaggedRegion(FlaggedRegionKind.Unchecked, 0, 800, false, Stalled: true);

        Assert.Equal(800, Damage.Sectors(new[] { stalled }, null, soundsFine: false));
        Assert.Equal(0, Damage.Sectors(new[] { stalled with { Stalled = false } }, null, soundsFine: false));
    }
}
