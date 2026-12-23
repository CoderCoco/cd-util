using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>Playing the saved audio around a problem spot: clips, their buttons and the disc map.</summary>
public class HearingASpotTests
{
    private const int Second = 75;
    private const int Length = 200 * Second;

    private static readonly DiscIdentity Finished = new("heard");

    private static readonly LibraryFile Mp3 = new(LibraryTree.Mp3, @"Music\A\B\01 Song.mp3");
    private static readonly LibraryFile Flac = new(LibraryTree.Flac, @"FLAC\A\B\01 Song.flac");

    private static TrackAudio Audio(string? folder = @"I:\", params LibraryFile[] files) =>
        new(Length, files.Length == 0 ? new[] { Mp3, Flac } : files, folder);

    private static TrackSpot Spot(double at, double length = 1, RingMarkKind kind = RingMarkKind.Voted) =>
        new(kind, (int)(at * Second), (int)(length * Second));

    private static ItemView Track(int number, TrackAudio? audio, params TrackSpot[] spots) =>
        Views.Track(number, $"Song {number}", ItemDisplayState.PlacedChecked) with { Spots = spots, Audio = audio };

    private static FinishedEntry Entry(params ItemView[] items) =>
        new(Finished, "Blur – Parklife", new DateTimeOffset(2026, 12, 21, 15, 42, 0, TimeSpan.Zero), items);

    /// <summary>A finished disc with its first track selected.</summary>
    private static (WindowHarness H, FinishedDiscViewModel Disc) Selected(params ItemView[] items)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Finished = new[] { Entry(items) } });
        var disc = h.Window.Main.FinishedDiscs[0];
        disc.SelectedTrack = disc.Tracks[0];
        return (h, disc);
    }

    private static IReadOnlyList<ClipViewModel> Clips(params TrackSpot[] spots) =>
        Selected(Track(1, Audio(), spots)).Disc.Tracks[0].ClipsUnder;

    private static (double, double) Stretch(ClipViewModel clip) => (clip.From.TotalSeconds, clip.To.TotalSeconds);

    // @spec UI-177, UI-178
    [Fact]
    public void A_single_spot_is_heard_from_two_seconds_before_to_two_after()
    {
        var clip = Assert.Single(Clips(Spot(151)));

        Assert.Equal((149, 154), Stretch(clip));
        Assert.Equal("▶ 2:29 – 2:34", clip.ButtonText);
    }

    // @spec UI-177
    [Theory]
    [InlineData(64.0 - 1.0 / 75, 1)] // starts just under 4 s after the earlier ends
    [InlineData(64.0, 2)] // exactly 4 s
    public void Spots_less_than_four_seconds_apart_share_a_clip(double secondAt, int clips) =>
        Assert.Equal(clips, Clips(Spot(59), Spot(secondAt)).Count);

    // @spec UI-177, UI-178
    [Fact]
    public void A_cluster_is_one_clip_saying_how_many_spots_it_holds()
    {
        var clips = Clips(Spot(66), Spot(60), Spot(63), Spot(120));

        Assert.Equal(2, clips.Count);
        Assert.Equal((58, 69), Stretch(clips[0]));
        Assert.Equal("▶ 0:58 – 1:09 · 3 spots", clips[0].ButtonText);
        Assert.Equal("▶ 1:58 – 2:03", clips[1].ButtonText);
    }

    // @spec UI-177
    [Fact]
    public void A_spot_inside_a_longer_one_does_not_shorten_its_clip()
    {
        var clip = Assert.Single(Clips(Spot(60, 30), Spot(62), Spot(93)));

        Assert.Equal((58, 96), Stretch(clip));
    }

    // @spec UI-177
    [Fact]
    public void A_clip_never_leaves_the_track()
    {
        var clips = Clips(Spot(2), Spot(198));

        Assert.Equal((0, 5), Stretch(clips[0]));
        Assert.Equal((196, 200), Stretch(clips[1]));
    }

    // @spec UI-177
    [Fact]
    public void Clips_show_under_the_selected_track_of_a_finished_disc_only()
    {
        var (_, disc) = Selected(Track(1, Audio(), Spot(30)), Track(2, Audio(), Spot(30)));

        Assert.Single(disc.Tracks[0].ClipsUnder);
        Assert.Empty(disc.Tracks[1].ClipsUnder);

        disc.SelectedTrack = disc.Tracks[1];

        Assert.Empty(disc.Tracks[0].ClipsUnder);
        Assert.Single(disc.Tracks[1].ClipsUnder);
    }

    private static ItemView Flagged(TrackAudio? audio, params double[] at) =>
        Views.Track(1, "Song 1", ItemDisplayState.Flagged, null,
            at.Select(a => new FlaggedRegion(FlaggedRegionKind.Disagreement, (int)(a * Second), Second, false)).ToArray())
            with { Audio = audio };

    private static ItemViewModel Row(WindowHarness h, ItemView item)
    {
        h.Show(Views.MainView() with { Now = Views.Now("Album", item) });
        return h.Window.Main.Items[0];
    }

    // @spec UI-177, UI-178
    [Fact]
    public void A_row_with_one_flagged_spot_offers_its_clip_without_being_selected()
    {
        var row = Row(new WindowHarness(), Flagged(Audio(), 151));

        Assert.Equal("▶ 2:29 – 2:34", Assert.Single(row.ClipsUnder).ButtonText);
    }

    // @spec UI-177, UI-178
    [Fact]
    public void A_row_with_several_spots_offers_its_clips_while_selected_with_the_list_of_spots()
    {
        var h = new WindowHarness();
        var row = Row(h, Flagged(Audio(), 30, 34, 120));

        Assert.Empty(row.ClipsUnder);
        h.Window.Main.SelectedItem = row;

        Assert.Equal(new[] { "▶ 0:28 – 0:37 · 2 spots", "▶ 1:58 – 2:03" }, row.ClipsUnder.Select(c => c.ButtonText));
    }

    // @spec UI-177
    [Fact]
    public void A_track_without_spots_or_known_audio_offers_no_clip()
    {
        Assert.Empty(Row(new WindowHarness(), Flagged(Audio())).ClipsUnder);
        Assert.Empty(Row(new WindowHarness(), Flagged(null, 30)).ClipsUnder);
    }

    // @spec UI-179
    [Fact]
    public void Pressing_a_clip_plays_that_stretch_of_the_flac_file()
    {
        var (h, disc) = Selected(Track(1, Audio(), Spot(151)));

        disc.Tracks[0].ClipsUnder[0].Toggle();

        Assert.Equal(
            (@"I:\FLAC\A\B\01 Song.flac", TimeSpan.FromSeconds(149), TimeSpan.FromSeconds(154)),
            Assert.Single(h.Player.Plays));
    }

    // @spec UI-179
    [Fact]
    public void Without_a_flac_file_the_mp3_is_played()
    {
        var (h, disc) = Selected(Track(1, Audio(@"E:\Rips", Mp3), Spot(151)));

        disc.Tracks[0].ClipsUnder[0].Toggle();

        Assert.Equal(@"E:\Rips\Music\A\B\01 Song.mp3", Assert.Single(h.Player.Plays).Path);
    }

    // @spec UI-180
    [Fact]
    public void While_playing_the_button_stops_and_the_progress_runs_past_a_mark_at_each_spot()
    {
        var (h, disc) = Selected(Track(1, Audio(), Spot(60), Spot(63, 3)));
        var clip = disc.Tracks[0].ClipsUnder[0];

        clip.Toggle();

        Assert.True(clip.IsPlaying);
        Assert.Equal("■ 0:58 – 1:08 · 2 spots", clip.ButtonText);
        Assert.Equal(
            new[] { new ClipMark(2 / 10.0, 1 / 10.0), new ClipMark(5 / 10.0, 3 / 10.0) },
            clip.Marks,
            new Near());
        Assert.Equal(0, clip.Progress);

        h.Player.MoveTo(63);

        Assert.Equal(0.5, clip.Progress, 9);
    }

    private sealed class Near : IEqualityComparer<ClipMark>
    {
        public bool Equals(ClipMark? a, ClipMark? b) =>
            Math.Abs(a!.Start - b!.Start) < 1e-9 && Math.Abs(a.Length - b.Length) < 1e-9;

        public int GetHashCode(ClipMark mark) => 0;
    }

    // @spec UI-180
    [Fact]
    public void Pressing_the_playing_clip_stops_it()
    {
        var (h, disc) = Selected(Track(1, Audio(), Spot(60)));
        var clip = disc.Tracks[0].ClipsUnder[0];

        clip.Toggle();
        clip.Toggle();

        Assert.False(h.Player.Playing);
        Assert.False(clip.IsPlaying);
        Assert.StartsWith("▶", clip.ButtonText);
        Assert.Single(h.Player.Plays);
    }

    // @spec UI-180
    [Fact]
    public void Starting_another_clip_stops_the_first()
    {
        var (h, disc) = Selected(Track(1, Audio(), Spot(30), Spot(120)));
        var clips = disc.Tracks[0].ClipsUnder;

        clips[0].Toggle();
        clips[1].Toggle();
        h.Player.MoveTo(120.5);

        Assert.Equal(1, h.Player.Stops);
        Assert.False(clips[0].IsPlaying);
        Assert.Equal(0, clips[0].Progress);
        Assert.True(clips[1].IsPlaying);
    }

    // @spec UI-180
    [Fact]
    public void A_clip_played_to_its_end_shows_its_play_button_again()
    {
        var (h, disc) = Selected(Track(1, Audio(), Spot(60)));
        var clip = disc.Tracks[0].ClipsUnder[0];

        clip.Toggle();
        h.Player.End();

        Assert.False(clip.IsPlaying);
        Assert.Equal(0, clip.Progress);
    }

    // @spec UI-180
    [Fact]
    public void A_playing_clip_stays_the_same_button_when_the_view_is_given_again()
    {
        var h = new WindowHarness();
        var item = Flagged(Audio(), 60);
        var clip = Row(h, item).ClipsUnder[0];
        clip.Toggle();

        var row = Row(h, item with { Audio = Audio() });

        Assert.Same(clip, row.ClipsUnder[0]);
        Assert.True(clip.IsPlaying);
    }

    // @spec UI-181
    [Fact]
    public void A_track_not_saved_yet_has_its_buttons_disabled_and_says_so()
    {
        var h = new WindowHarness();
        var clip = Row(h, Flagged(new TrackAudio(Length, Array.Empty<LibraryFile>(), @"I:\"), 60)).ClipsUnder[0];

        Assert.False(clip.IsEnabled);
        Assert.Equal("not saved yet", clip.DisabledReason);
        clip.Toggle();
        Assert.Empty(h.Player.Plays);

        var saved = Row(h, Flagged(Audio(), 60)).ClipsUnder[0];

        Assert.True(saved.IsEnabled);
        Assert.Null(saved.DisabledReason);
    }

    // @spec UI-181
    [Fact]
    public void With_the_save_drive_away_the_buttons_are_disabled_and_say_so()
    {
        var (h, disc) = Selected(Track(1, Audio(folder: null), Spot(60)));
        var clip = disc.Tracks[0].ClipsUnder[0];

        Assert.False(clip.IsEnabled);
        Assert.Equal("the save drive is not connected", clip.DisabledReason);
        clip.Toggle();
        Assert.Empty(h.Player.Plays);
    }

    // @spec UI-183
    [Fact]
    public void A_clip_that_cannot_be_played_says_why_and_can_be_pressed_again()
    {
        var (h, disc) = Selected(Track(1, Audio(), Spot(60)));
        var clip = disc.Tracks[0].ClipsUnder[0];
        h.Player.FailsWith = "the file is not there";

        clip.Toggle();

        Assert.Equal("Couldn't play this: the file is not there", clip.ErrorText);
        Assert.False(clip.IsPlaying);
        Assert.True(clip.IsEnabled);

        h.Player.FailsWith = null;
        clip.Toggle();

        Assert.Null(clip.ErrorText);
        Assert.True(clip.IsPlaying);
    }

    private static readonly DiscSpiral Spiral = DiscSpiral.Of(0, 2 * TrackSectors);

    private const int TrackSectors = 4 * 60 * Second;

    /// <summary>A finished disc of two tracks whose second has spots at 1:00, 1:06 and 3:00.</summary>
    private static (WindowHarness H, DiscMapViewModel Map) MapOfADamagedDisc(TrackAudio audio)
    {
        var spots = new[] { Spot(60, 1, RingMarkKind.MatchedOnReread), Spot(66), Spot(180) };
        var runs = new List<DiscMapRun> { new(0, DiscMapStatus.Agreed) };
        foreach (var spot in spots)
        {
            var status = DiscMapStatus.HardToReadPending + (int)spot.Kind;
            runs.Add(new DiscMapRun(TrackSectors + spot.StartSector, status));
            runs.Add(new DiscMapRun(TrackSectors + spot.StartSector + spot.LengthSectors, DiscMapStatus.Agreed));
        }

        var map = new DiscMap(
            new[] { new DiscMapTrack(1, 0), new DiscMapTrack(2, TrackSectors) }, runs, 2 * TrackSectors);
        var h = new WindowHarness();
        var items = new[]
        {
            Track(1, audio with { LengthSectors = TrackSectors }),
            Track(2, audio with { LengthSectors = TrackSectors }, spots),
        };
        h.Show(Views.MainView() with { Finished = new[] { Entry(items) with { Map = map } } });
        DiscMapViewModel? asked = null;
        h.Window.DiscMapRequested += m => asked = m;
        h.Window.Main.OpenDiscMap(Finished);
        asked!.Resize(600, 600);
        return (h, asked);
    }

    private static MapPoint OnScreen(DiscMapViewModel map, double trackTwoSeconds) =>
        map.View.ToScreen(DiscMapGeometry.PointAt(Spiral, (TrackSectors + trackTwoSeconds * Second) / (2 * TrackSectors)));

    // @spec UI-182
    [Fact]
    public void Clicking_a_spot_on_the_disc_map_plays_the_clip_that_holds_it()
    {
        var (h, map) = MapOfADamagedDisc(Audio());

        map.Click(OnScreen(map, 66.5));

        Assert.Equal(
            (@"I:\FLAC\A\B\01 Song.flac", TimeSpan.FromSeconds(64), TimeSpan.FromSeconds(69)),
            Assert.Single(h.Player.Plays));
        Assert.True(map.Clip!.IsPlaying);
        Assert.Equal("■ 1:04 – 1:09", map.Clip.ButtonText);

        map.Click(OnScreen(map, 180.5));

        Assert.Equal(TimeSpan.FromSeconds(178), h.Player.Plays[1].From);
        Assert.Equal("■ 2:58 – 3:03", map.Clip.ButtonText);
    }

    // @spec UI-182
    [Fact]
    public void Clicking_the_disc_map_away_from_any_spot_plays_nothing()
    {
        var (h, map) = MapOfADamagedDisc(Audio());

        map.Click(OnScreen(map, 120));
        map.Click(new MapPoint(300, 300));
        map.Click(new MapPoint(2, 2));

        Assert.Empty(h.Player.Plays);
        Assert.Null(map.Clip);
    }

    // @spec UI-181, UI-182
    [Fact]
    public void A_spot_clicked_while_the_save_drive_is_away_shows_its_disabled_button()
    {
        var (h, map) = MapOfADamagedDisc(Audio(folder: null));

        map.Click(OnScreen(map, 180.5));

        Assert.Empty(h.Player.Plays);
        Assert.Equal("the save drive is not connected", map.Clip!.DisabledReason);
    }

    // @spec UI-315
    [Fact]
    public async Task A_spot_clicked_on_the_map_of_a_finished_disc_can_be_rated()
    {
        var (h, map) = MapOfADamagedDisc(Audio());
        var entry = h.Session.View.Finished[0];
        h.Show(h.Session.View with
        {
            Finished = new[]
            {
                entry with
                {
                    Items = entry.Items.Select(i => i with
                    {
                        State = ItemDisplayState.Flagged,
                        FlaggedRegions = i.Spots.Where(s => s.Kind == RingMarkKind.Voted)
                            .Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s.StartSector, s.LengthSectors, false)).ToArray(),
                    }).ToArray(),
                },
            },
        });
        Assert.Null(map.Section);

        map.Click(OnScreen(map, 180.5));

        Assert.Same(map.Clip, map.Section!.Clip);
        Assert.True(map.Clip!.IsPlaying);
        await map.Section.RateAsync(2);
        Assert.Equal(2, Assert.Single(h.Session.RatingRequests).Rating);
    }
}
