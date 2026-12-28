using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The spots offered once a disc is out.</summary>
public class ListenAfterEjectTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");

    private static ItemView Track(int number, params int[] spots) =>
        Views.Track(
                number, $"Song {number}", spots.Length == 0 ? ItemDisplayState.PlacedChecked : ItemDisplayState.Flagged, null,
                spots.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s, 26, false)).ToArray())
            with { Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\") };

    private static FinishedEntry Entry(DiscIdentity disc, string name, params ItemView[] items) =>
        new(disc, name, DateTimeOffset.UnixEpoch, items);

    private static SessionView Out(params FinishedEntry[] finished) => Views.MainView() with { Finished = finished };

    // @spec UI-416
    [Theory]
    [InlineData(true, TrackVerdictKind.Matches, "Repaired spots")]
    [InlineData(true, TrackVerdictKind.Differs, "Spots to check")]
    [InlineData(false, TrackVerdictKind.Matches, "Spots to check")]
    public void The_spots_are_headed_by_whether_any_still_need_an_ear(bool repaired, TrackVerdictKind verdict, string heading)
    {
        var h = new WindowHarness();
        var sound = Track(1, 750) with { Rebuilt = Rebuilt, Verdict = new TrackVerdict(TrackVerdictKind.Matches, 244) };
        var other = Track(2, 750) with { Rebuilt = repaired ? Rebuilt : null, Verdict = new TrackVerdict(verdict, 244) };

        h.Show(Out(Entry(Views.Disc, "Mine", sound, other)));

        Assert.Equal(heading, h.Window.Main.Listen!.Title);
    }

    private static readonly RebuiltInfo Rebuilt = new(244, 10, new[] { new RecoveredRegion(750, 26) }, 0.1);

    // @spec UI-252
    [Fact]
    public void The_spots_of_the_disc_that_left_are_offered()
    {
        var h = new WindowHarness();
        var items = new[] { Track(1), Track(2, 750, 7500) };
        var mine = Entry(Views.Disc, "Mine", items);
        var newer = Entry(new DiscIdentity("newer"), "Newer", Track(1, 750));
        h.Show(Views.MainView() with { Now = Views.Now("Mine", items), Finished = new[] { newer, mine } });
        Assert.Null(h.Window.Main.Listen);

        h.Show(Out(newer, mine));

        var card = h.Window.Main.Listen!;
        Assert.Equal("Mine", card.Name);
        var track = Assert.Single(card.Tracks);
        Assert.Equal("02  Song 2", track.Heading);
        Assert.Equal(2, track.Clips.Count);
        Assert.All(track.Clips, c => Assert.True(c.IsEnabled));
    }

    // @spec UI-252
    [Fact]
    public void Nothing_is_offered_after_a_disc_with_nothing_to_hear()
    {
        var h = new WindowHarness();
        var items = new[] { Track(1) };
        var older = Entry(new DiscIdentity("older"), "Older", Track(1, 750));
        h.Show(Views.MainView() with { Now = Views.Now("Clean", items) });

        h.Show(Out(Entry(Views.Disc, "Clean", items), older));

        Assert.Null(h.Window.Main.Listen);
    }

    // @spec UI-252
    [Fact]
    public void After_starting_the_newest_disc_with_something_to_hear_is_offered()
    {
        var h = new WindowHarness();

        h.Show(Out(Entry(new DiscIdentity("clean"), "Clean", Track(1)), Entry(Views.Disc, "Older", Track(1, 750))));

        Assert.Equal("Older", h.Window.Main.Listen!.Name);
    }
}
