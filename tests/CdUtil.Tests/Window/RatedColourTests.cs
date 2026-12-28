using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>What the window shows of ratings: marks, words, legends and which buttons remain.</summary>
public class RatedColourTests
{
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, "01.flac");

    private static ItemView Track(params HeardSection[] heard) =>
        Views.Track(
                6, "Long Way Round", ItemDisplayState.Flagged, null,
                new FlaggedRegion(FlaggedRegionKind.Disagreement, 750, 75, false),
                new FlaggedRegion(FlaggedRegionKind.Disagreement, 900, 75, false))
            with
            {
                Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
                Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                Spots = new[] { 750, 900 }.Select(s => new TrackSpot(RingMarkKind.Voted, s, 75)
                {
                    Rating = heard.FirstOrDefault(h => h.Holds(s, 75))?.Rating,
                }).ToArray(),
                Heard = heard,
            };

    private static SessionView View(ItemView item) => Views.MainView() with
    {
        Finished = new[] { new FinishedEntry(Views.Disc, "Mine", DateTimeOffset.UnixEpoch, new[] { item }) },
    };

    private static WindowHarness Shown(ItemView item)
    {
        var h = new WindowHarness();
        h.Show(View(item));
        return h;
    }

    // @spec UI-532, UI-533
    [Fact]
    public void Marks_take_the_rating_of_the_sectors_under_them_and_give_it_back()
    {
        var h = Shown(Track());
        var section = h.Window.Main.DamagedDiscs[0].Tracks[0].RatedSections[0];
        var changed = new List<string?>();
        section.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal(new int?[] { null, null }, section.Marks.Select(m => m.Rating));

        h.Show(View(Track(HeardSection.Rated(750, 75, 4), HeardSection.Rated(900, 75, 1))));

        Assert.Equal(new int?[] { 4, 1 }, section.Marks.Select(m => m.Rating));
        Assert.Equal(new int?[] { 4, 1 }, section.Clip.Marks.Select(m => m.Rating));
        Assert.Contains(nameof(SectionViewModel.Marks), changed);

        h.Show(View(Track()));

        Assert.Equal(new int?[] { null, null }, section.Marks.Select(m => m.Rating));
        Assert.Equal(new int?[] { null, null }, section.Clip.Marks.Select(m => m.Rating));
    }

    // @spec UI-157
    [Fact]
    public void Spots_of_one_kind_are_listed_together()
    {
        var h = Shown(Track(HeardSection.Rated(750, 75, 1), HeardSection.Rated(900, 75, 1)));

        var row = h.Window.Main.FinishedDiscs[0].Tracks[0];
        row.ToggleOpen();
        row.ToggleSpots();

        Assert.Equal(
            new[] { "2 sounds fine to you · 0:10.0, 0:12.0" },
            row.SpotsListed.Select(l => l.Text));
    }

    // @spec UI-534
    [Fact]
    public void A_rated_spot_is_listed_by_its_rating()
    {
        var h = Shown(Track(HeardSection.Rated(750, 75, 4), HeardSection.Rated(900, 75, 1)));

        var row = h.Window.Main.FinishedDiscs[0].Tracks[0];
        row.ToggleOpen();
        row.ToggleSpots();
        var lines = row.SpotsListed;

        Assert.Equal(
            new[] { (RingArcKind.Rated4, "1 Bad · 0:10.0"), (RingArcKind.Fill, "1 sounds fine to you · 0:12.0") },
            lines.Select(l => (l.Kind, l.Text)));
    }

    // @spec UI-537
    [Fact]
    public void A_track_with_sections_has_no_Sounds_fine_button()
    {
        var h = Shown(Track());
        var disc = h.Window.Main.FinishedDiscs[0];
        disc.SelectedTrack = disc.Tracks[0];

        Assert.False(disc.Tracks[0].ShowSoundsFine);
    }

    // @spec UI-531
    [Fact]
    public void The_map_names_ratings_and_lists_each_colour_once()
    {
        Assert.Equal("Bad", DiscMapViewModel.Name(DiscMapStatus.Rated4, false));
        Assert.Equal(RingArcKind.Fill, DiscMapViewModel.ArcKindOf(DiscMapStatus.SoundsFine));
        Assert.Equal(RingArcKind.Rated5, DiscMapViewModel.ArcKindOf(DiscMapStatus.Rated5));
        Assert.Equal(
            new[] { DiscMapStatus.Agreed, DiscMapStatus.Rated2 },
            DiscMapViewModel.Listed(new[] { DiscMapStatus.Rated2, DiscMapStatus.SoundsFine, DiscMapStatus.Agreed }));
        Assert.Equal(new[] { DiscMapStatus.SoundsFine }, DiscMapViewModel.Listed(new[] { DiscMapStatus.SoundsFine }));
    }

    // @spec UI-530, UI-531
    [Fact]
    public void The_ring_names_the_ratings_after_the_spot_kinds()
    {
        var names = new[] { RingMarkKind.Rated2, RingMarkKind.Rated3, RingMarkKind.Rated4, RingMarkKind.Rated5 }
            .Select(k => RingGeometry.Name(RingGeometry.ArcKind(k)));

        Assert.Equal(new[] { "Barely there", "Noticeable", "Bad", "Ruined" }, names);
    }

    // @spec UI-538, UI-539
    [Fact]
    public void The_help_card_is_open_in_its_column_and_folded_above_the_list()
    {
        var guide = new WindowHarness().Window.Main.RatingGuide;
        Assert.True(guide.IsOpen);

        guide.IsPinned = true;
        Assert.False(guide.IsOpen);
        guide.ToggleOpen();
        Assert.True(guide.IsOpen);

        guide.IsPinned = false;
        Assert.True(guide.IsOpen);
    }
}
