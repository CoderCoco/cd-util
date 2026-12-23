using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Reading again a disc with flagged tracks that match other rips.</summary>
public class RepairedRereadTests
{
    private static readonly FlaggedRegion Old = new(FlaggedRegionKind.Unchecked, 26, 26, false);

    private static RipRig Finished(TrackVerdictKind kind)
    {
        var rig = new RipRig().Tracks(1300, 1300);
        rig.PutRecord(true, Item(1, ItemState.Placed), Item(2, ItemState.Placed, new[] { Old }) with
        {
            Verdict = new TrackVerdict(kind, 7),
            SoundsFine = kind == TrackVerdictKind.Matches,
        });
        return rig;
    }

    // @spec RIP-121
    [Fact]
    public async Task Trying_those_again_leaves_a_repaired_track_alone()
    {
        var rig = Finished(TrackVerdictKind.Matches);

        await rig.Finish(rig.Read(rig.Context(ReadMode.TryThoseAgain)));

        Assert.All(Enumerable.Range(0, 2600), s => Assert.Equal(0, rig.Drive.SectorReadCount(s)));
        Assert.True(rig.ItemOf(2).SoundsFine);
    }

    // @spec RIP-191
    [Fact]
    public async Task Ripping_again_clears_what_was_said_of_the_old_audio()
    {
        var rig = Finished(TrackVerdictKind.Matches);

        await rig.Finish(rig.Read(rig.Context(ReadMode.RipAgain)));
        await rig.Until(() => rig.Regions(2).Count == 0, "the regions to be replaced");

        Assert.False(rig.ItemOf(2).SoundsFine);
    }

    // @spec RIP-251
    [Fact]
    public async Task Trying_those_again_leaves_a_track_said_to_sound_fine_alone()
    {
        var rig = Finished(TrackVerdictKind.Differs);
        await rig.Record.UpdateAsync(
            Disc,
            e => e with { Parts = new[] { e.Parts[0] with { Items = e.Parts[0].Items.Select(i => i with { SoundsFine = true }).ToArray() } } },
            CancellationToken.None);

        await rig.Finish(rig.Read(rig.Context(ReadMode.TryThoseAgain)));

        Assert.All(Enumerable.Range(0, 2600), s => Assert.Equal(0, rig.Drive.SectorReadCount(s)));
    }

    // @spec SES-299
    [Fact]
    public async Task Ripping_again_drops_the_ratings_and_splits_of_the_old_audio()
    {
        var rig = Finished(TrackVerdictKind.Differs);
        await rig.Record.UpdateAsync(
            Disc,
            e => e with
            {
                Parts = new[]
                {
                    e.Parts[0] with
                    {
                        Items = e.Parts[0].Items.Select(i => i with
                        {
                            Heard = new[] { HeardSection.Rated(0, 60, 4) },
                            Splits = new[] { new SectionSplit(0, 200, new[] { 60 }) },
                        }).ToArray(),
                    },
                },
            },
            CancellationToken.None);

        await rig.Finish(rig.Read(rig.Context(ReadMode.RipAgain)));
        await rig.Until(() => rig.Regions(2).Count == 0, "the regions to be replaced");

        Assert.Null(rig.ItemOf(2).Heard);
        Assert.Null(rig.ItemOf(2).Splits);
    }
}
