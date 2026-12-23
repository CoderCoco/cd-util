using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class RepairViewTests
{
    private const string Question = "Stop reading this disc? Spots not yet settled will be saved as they are and flagged.";

    private static readonly LibraryFile Flac = new(LibraryTree.Flac, @"FLAC\A\B\01 Song.flac");

    private static StageProgress Stage(
        ReadStage stage, int round = 0, RepairStatus repair = RepairStatus.NotNeeded, bool repairing = false) =>
        new(stage, round, TracksRead: 4, TracksTotal: 10, TracksLeft: 2, UnsettledSpots: 37, repair,
            ReadsDone: 1, ReadsLeft: 1, Repairing: repairing);

    private static SessionView Reading(StageProgress? stage, bool canStop = false) =>
        Views.MainView() with { Now = Views.Now("Album") with { Stage = stage, CanStopHere = canStop } };

    private static WindowHarness Showing(SessionView view)
    {
        var h = new WindowHarness();
        h.Show(view);
        return h;
    }

    private static DashboardTile TimeTile(TimeSpan left, bool atMost)
    {
        var figures = new DiscFigures(TimeSpan.FromSeconds(60), left, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 0, 0, 0, null)
        {
            TimeLeftIsAtMost = atMost,
        };
        var h = Showing(Views.MainView() with { Now = Views.Now("Album") with { Figures = figures } });
        return h.Window.Main.Dashboard.TimeTile!;
    }

    private static readonly RebuiltInfo Rebuilt = new(7, 1234, new[] { new RecoveredRegion(75 * 60, 75) }, 0.999);

    private static ItemView RebuiltTrack(params string[] asRead) =>
        Views.Track(1, "Song", ItemDisplayState.PlacedChecked) with
        {
            Rebuilt = Rebuilt,
            AsReadFiles = asRead,
            Audio = new TrackAudio(75 * 200, new[] { Flac }, @"I:\"),
        };

    private static (WindowHarness H, FinishedDiscViewModel Disc) Finished(ItemView item)
    {
        var h = Showing(Views.MainView() with
        {
            Finished = new[] { new FinishedEntry(Views.Disc, "Disc", DateTimeOffset.UnixEpoch, new[] { item }) },
        });
        var disc = h.Window.Main.FinishedDiscs[0];
        disc.SelectedTrack = disc.Tracks[0];
        return (h, disc);
    }

    // @spec UI-235
    [Theory]
    [InlineData(ReadStage.FirstRead, 0, false, "Reading every track — 4 of 10")]
    [InlineData(ReadStage.SecondRead, 0, false, "Second read — 2 of 10 tracks left")]
    [InlineData(ReadStage.Rounds, 2, false, "Re-reading 37 spots — round 2 of up to 8")]
    [InlineData(ReadStage.Finish, 0, true, "Repairing")]
    [InlineData(ReadStage.Finish, 0, false, "Saving")]
    public void The_stage_line_names_the_stage_and_what_is_left(ReadStage stage, int round, bool repairing, string line)
    {
        var h = Showing(Reading(Stage(stage, round, repairing: repairing)));

        Assert.Equal(line, h.Window.Main.StageLine);
    }

    // @spec UI-235
    [Theory]
    [InlineData(RepairStatus.NotNeeded, "not needed")]
    [InlineData(RepairStatus.Rebuilt, "rebuilt")]
    [InlineData(RepairStatus.NotYetPossible, "not yet possible")]
    [InlineData(RepairStatus.NotAvailable, "not available for this disc")]
    public void The_repair_outcome_is_beside_it(RepairStatus status, string words)
    {
        var h = Showing(Reading(Stage(ReadStage.SecondRead, repair: status)));

        Assert.Equal($"Repair: {words}", h.Window.Main.RepairLine);
    }

    // @spec UI-235
    [Fact]
    public void Without_a_stage_there_are_no_lines()
    {
        var h = Showing(Reading(null));

        Assert.Null(h.Window.Main.StageLine);
        Assert.Null(h.Window.Main.RepairLine);
    }

    // @spec UI-236
    [Theory]
    [InlineData(241, false, "about 5 min left")]
    [InlineData(241, true, "at most 5 min left")]
    [InlineData(3900, false, "about 1 h 5 min left")]
    [InlineData(10000, true, "at most 2 h 47 min left")]
    public void The_time_left_is_about_or_at_most_in_hours_from_an_hour(int seconds, bool atMost, string words)
    {
        Assert.Equal(words, TimeTile(TimeSpan.FromSeconds(seconds), atMost).Detail);
    }

    // @spec UI-236
    [Fact]
    public void The_time_left_is_under_the_name_while_the_disc_is_read_in_stages()
    {
        var figures = new DiscFigures(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(10000), 0, 0, 0, TimeSpan.Zero,
            OutputFormats.Both, 0, 0, 0, 0, 0, null)
        {
            TimeLeftIsAtMost = true,
        };
        var view = Reading(Stage(ReadStage.Rounds, 1));
        var h = Showing(view with { Now = view.Now! with { Figures = figures } });

        Assert.Equal("at most 2 h 47 min left", h.Window.Main.TimeLeftLine);

        h.Show(view with { Now = view.Now! with { Stage = null, Figures = figures } });

        Assert.Null(h.Window.Main.TimeLeftLine);
    }

    // @spec UI-229
    [Fact]
    public async Task Stopping_here_asks_first_and_tells_session_only_on_stop()
    {
        var h = Showing(Reading(Stage(ReadStage.Rounds, 1), canStop: true));
        Assert.True(h.Window.Main.CanStopHere);
        Assert.Null(h.Window.Main.StopHereQuestion);

        h.Window.Main.AskStopHere();
        Assert.Equal(Question, h.Window.Main.StopHereQuestion);
        h.Window.Main.CancelStopHere();
        await h.Window.Main.ConfirmStopHereAsync();
        Assert.Equal(0, h.Session.StopHereCalls);

        h.Window.Main.AskStopHere();
        await h.Window.Main.ConfirmStopHereAsync();

        Assert.Equal(1, h.Session.StopHereCalls);
        Assert.Null(h.Window.Main.StopHereQuestion);
    }

    // @spec UI-229
    [Fact]
    public async Task The_question_is_withdrawn_when_stopping_is_no_longer_offered()
    {
        var h = Showing(Reading(Stage(ReadStage.Rounds, 1), canStop: true));
        h.Window.Main.AskStopHere();

        h.Show(Reading(Stage(ReadStage.Finish)));
        await h.Window.Main.ConfirmStopHereAsync();

        Assert.False(h.Window.Main.CanStopHere);
        Assert.Null(h.Window.Main.StopHereQuestion);
        Assert.Equal(0, h.Session.StopHereCalls);
    }

    // @spec UI-230
    [Fact]
    public void A_placed_track_still_being_checked_says_so()
    {
        var item = Views.Track(1, "Song", ItemDisplayState.PlacedNotChecked) with { StillChecking = true };

        var h = Showing(Views.MainView() with { Now = Views.Now("Album", item) });

        Assert.Equal("saved, still checking", h.Window.Main.Items[0].StateText);
    }

    // @spec UI-231
    [Fact]
    public void A_rebuilt_track_says_so_with_its_rips_and_what_was_changed()
    {
        var (_, disc) = Finished(RebuiltTrack());

        var row = disc.Tracks[0];

        Assert.Equal("rebuilt", row.StateText);
        Assert.Equal("matches 7 other rips", row.RipText);
        Assert.Equal("1,234 samples changed in 1 place · 99.9% left as read", row.RebuiltText);
    }

    // @spec UI-232
    [Fact]
    public void Each_rebuilt_place_can_be_heard_as_read_and_rebuilt()
    {
        var (h, disc) = Finished(RebuiltTrack(@"C:\work\asread01.wav"));
        var clips = disc.Tracks[0].ClipsUnder;
        Assert.Equal(new[] { "As read", "Rebuilt" }, clips.Select(c => c.Label));

        clips[0].Toggle();
        clips[1].Toggle();

        Assert.Equal(
            new[]
            {
                (@"C:\work\asread01.wav", TimeSpan.Zero, TimeSpan.FromSeconds(11)),
                (@"I:\FLAC\A\B\01 Song.flac", TimeSpan.FromSeconds(55), TimeSpan.FromSeconds(66)),
            },
            h.Player.Plays);
    }

    // @spec UI-232
    [Fact]
    public void Without_the_as_read_audio_only_the_rebuilt_clip_is_offered()
    {
        var (_, disc) = Finished(RebuiltTrack());

        Assert.Equal(new[] { "Rebuilt" }, disc.Tracks[0].ClipsUnder.Select(c => c.Label));
    }

    // @spec UI-233
    [Fact]
    public void The_disc_map_marks_rebuilt_places_and_names_them()
    {
        const int total = 200_000;
        var map = new DiscMap(new[] { new DiscMapTrack(1, 0) }, new[]
        {
            new DiscMapRun(0, DiscMapStatus.Agreed),
            new DiscMapRun(90_000, DiscMapStatus.Rebuilt),
            new DiscMapRun(90_001, DiscMapStatus.Agreed),
        }, total);

        var strokes = DiscMapGeometry.Strokes(map, 1000);

        Assert.Contains(strokes, s => s.Status == DiscMapStatus.Rebuilt);
    }

    // @spec UI-234
    [Fact]
    public async Task The_setting_shows_and_sets_repair_and_says_when_a_change_applies()
    {
        var h = Showing(Views.MainView());
        Assert.True(h.Window.Main.Repair);
        Assert.Null(h.Window.Main.RepairNote);

        h.Show(Views.MainView() with { Repair = false, DiscBeingRead = true });

        Assert.False(h.Window.Main.Repair);
        Assert.Equal("Takes effect from the next disc", h.Window.Main.RepairNote);
        await h.Window.Main.SetRepairAsync(true);
        Assert.Equal(new[] { true }, h.Session.RepairRequests);
    }
}
