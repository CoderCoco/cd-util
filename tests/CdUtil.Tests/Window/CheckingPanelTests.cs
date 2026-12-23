using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class CheckingPanelTests
{
    private static ItemView Item(int number, bool checking, bool matches = false) =>
        Views.Track(number, "Song", ItemDisplayState.PlacedNotChecked) with
        {
            StillChecking = checking,
            Verdict = matches ? new TrackVerdict(TrackVerdictKind.Matches, 100) : new TrackVerdict(TrackVerdictKind.Differs),
        };

    /// <summary>Twelve tracks, of which 7, 8 and 10 to 12 are still being checked.</summary>
    private static ItemView[] Items() => Enumerable.Range(1, 12)
        .Select(n => n is 7 or 8 or >= 10 ? Item(n, checking: true) : Item(n, checking: false, matches: true))
        .ToArray();

    private static StageProgress Stage(
        ReadStage stage, int round = 0, RepairStatus repair = RepairStatus.NotNeeded, bool repairing = false) =>
        new(stage, round, TracksRead: 12, TracksTotal: 12, TracksLeft: 4, UnsettledSpots: 37, repair,
            ReadsDone: 1, ReadsLeft: 3, Repairing: repairing);

    private static SessionView View(
        StageProgress stage, int placed = 12, bool found = true, ItemView[]? items = null)
    {
        var now = Views.Now("Album", items ?? Items()) with
        {
            Stage = stage,
            CanStopHere = true,
            Ring = new DiscRing(Array.Empty<RingSegment>(), 100, placed, 12),
            RipLookup = found ? new RipLookupResult(RipLookupOutcome.Found) : null,
            Step = new CurrentStep(StepKind.Checking, 8, null, null, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
        };
        return Views.MainView() with { Now = now };
    }

    private static MainViewModel Show(SessionView view)
    {
        var h = new WindowHarness();
        h.Show(view);
        return h.Window.Main;
    }

    private static CheckingPanel Panel(SessionView view) => Show(view).Checking!;

    // @spec UI-235, UI-239
    [Fact]
    public void The_panel_takes_the_stage_lines_place_after_the_first_read()
    {
        var first = Show(View(Stage(ReadStage.FirstRead)));
        Assert.Null(first.Checking);
        Assert.NotNull(first.StageLine);

        var second = Show(View(Stage(ReadStage.SecondRead)));
        Assert.NotNull(second.Checking);
        Assert.Null(second.StageLine);
        Assert.Null(second.TimeLeftLine);
        Assert.Null(second.RepairLine);
    }

    // @spec UI-240, UI-241, UI-246
    [Fact]
    public void It_says_the_music_is_saved_and_that_the_disc_may_be_ejected()
    {
        var panel = Panel(View(Stage(ReadStage.SecondRead)));

        Assert.Equal("All 12 tracks are saved to your library", panel.Headline);
        Assert.Equal(
            "Now double-checking the 5 that don't match other people's copies. You can eject any time.", panel.Explanation);
        Assert.Equal(
            "If you eject or put in another disc, the saved files stay as they are, and checking carries on when this disc is back.",
            panel.Footer);
    }

    // @spec UI-240, UI-241, UI-246
    [Fact]
    public void With_files_still_to_be_saved_it_says_how_many_are_and_nothing_of_ejecting()
    {
        var panel = Panel(View(Stage(ReadStage.SecondRead), placed: 9, found: false));

        Assert.Equal("9 of 12 tracks saved so far", panel.Headline);
        Assert.Equal("Now reading them again to check them.", panel.Explanation);
        Assert.Null(panel.Footer);
    }

    // @spec UI-242, UI-243
    [Fact]
    public void In_the_second_read_that_step_is_current_and_the_bad_spots_are_still_to_come()
    {
        var steps = Panel(View(Stage(ReadStage.SecondRead))).Steps;

        Assert.Equal(
            new[]
            {
                new CheckingStep("Read and save every track", CheckingStepState.Done),
                new CheckingStep("Read the ones that don't match again — track 8, 4 left", CheckingStepState.Current, 0.25),
                new CheckingStep("Re-read the bad spots (up to 8 rounds)", CheckingStepState.ToCome),
                new CheckingStep("Finish", CheckingStepState.ToCome),
            },
            steps);
    }

    // @spec UI-242, UI-243
    [Fact]
    public void In_the_rounds_the_bad_spots_step_says_the_round_and_what_is_left()
    {
        var steps = Panel(View(Stage(ReadStage.Rounds, 3), found: false)).Steps;

        Assert.Equal(new CheckingStep("Read every track again", CheckingStepState.Done), steps[1]);
        Assert.Equal(
            new CheckingStep("Re-read the bad spots — round 3 of up to 8, 37 spots left", CheckingStepState.Current, 0.25),
            steps[2]);
    }

    // @spec UI-241, UI-242
    [Fact]
    public void Tracks_that_match_a_single_rip_are_said_to_be_read_again_for_that()
    {
        var items = Items().Select(i => i with { Verdict = new TrackVerdict(TrackVerdictKind.Matches, 1) }).ToArray();

        var panel = Panel(View(Stage(ReadStage.SecondRead), items: items));

        Assert.Equal(
            "Now reading 5 tracks again, because only one other rip matches them. You can eject any time.", panel.Explanation);
        Assert.StartsWith("Read the ones with only one match again", panel.Steps[1].Text);
    }

    // @spec UI-241, UI-242
    [Fact]
    public void Tracks_that_differ_and_tracks_with_a_single_match_are_both_counted()
    {
        var items = Items().Select(i => i.TrackNumber == 7
            ? i with { Verdict = new TrackVerdict(TrackVerdictKind.Matches, 1) } : i).ToArray();

        var panel = Panel(View(Stage(ReadStage.SecondRead), items: items));

        Assert.StartsWith(
            "Now double-checking the 4 that don't match other people's copies, and the 1 that only one other rip matches.",
            panel.Explanation);
        Assert.StartsWith("Read the unconfirmed ones again", panel.Steps[1].Text);
    }

    // @spec UI-241
    [Fact]
    public void With_nothing_left_to_check_it_says_it_is_finishing()
    {
        var items = Items().Select(i => i with { StillChecking = false }).ToArray();

        Assert.Equal("Finishing up. You can eject any time.", Panel(View(Stage(ReadStage.Finish), items: items)).Explanation);
    }

    // @spec UI-241, UI-242, UI-243
    [Fact]
    public void A_disc_that_is_in_no_database_hears_nothing_of_matching_or_repair()
    {
        var items = Items().Select(i => i with { Verdict = null }).ToArray();

        var panel = Panel(View(Stage(ReadStage.SecondRead), found: false, items: items));

        var said = string.Join(" ", new[] { panel.Headline, panel.Explanation, panel.Matching, panel.StillChecking, panel.Repair, panel.Footer }
            .Concat(panel.Steps.Select(s => s.Text)));
        Assert.DoesNotContain("match", said);
        Assert.DoesNotContain("Repair", said);
        Assert.DoesNotContain("other people", said);
    }

    // @spec UI-251
    [Fact]
    public void With_only_spots_that_stall_the_drive_left_no_round_is_given()
    {
        var steps = Panel(View(Stage(ReadStage.Rounds, 1) with { OnlyStallingSpots = true })).Steps;

        Assert.Equal(new CheckingStep("Trying the spots that stall the drive: 37 left", CheckingStepState.Current), steps[2]);
    }

    // @spec UI-244
    [Fact]
    public void It_lists_the_tracks_that_match_and_those_still_being_checked()
    {
        var panel = Panel(View(Stage(ReadStage.SecondRead)));

        Assert.Equal("7 match: tracks 1–6 and 9", panel.Matching);
        Assert.Equal("Still checking: tracks 7, 8 and 10–12", panel.StillChecking);
    }

    // @spec UI-260, UI-261
    [Fact]
    public void A_repair_being_tried_is_a_step_of_its_own_with_how_far_it_has_got()
    {
        var stage = Stage(ReadStage.SecondRead, repairing: true) with { Trying = new RepairProgress(2, 5, 0.3) };

        var panel = Panel(View(stage));

        Assert.Equal("Work out a repair from other copies — copy 2 of 5", panel.Steps[2].Text);
        Assert.Equal(
            new[] { CheckingStepState.Done, CheckingStepState.Done, CheckingStepState.Current, CheckingStepState.ToCome, CheckingStepState.ToCome },
            panel.Steps.Select(s => s.State));
        Assert.Equal(0.3, panel.Steps[2].Share);
        Assert.Equal("Repairing\n30%", panel.Ring);
    }

    // @spec UI-245
    [Theory]
    [InlineData(RepairStatus.NotNeeded, false, null)]
    [InlineData(RepairStatus.NotNeeded, true, null)] // it has a step of its own
    [InlineData(RepairStatus.Rebuilt, false, "Repair from other copies: repaired")]
    [InlineData(RepairStatus.NotYetPossible, false, "The repair from other copies could not fix it yet. Nothing was changed, and it will try again.")]
    [InlineData(RepairStatus.NotAvailable, false, "Repair from other copies: not available for this disc")]
    public void The_repair_is_spoken_of_only_when_there_is_something_to_say(RepairStatus status, bool repairing, string? line)
    {
        Assert.Equal(line, Panel(View(Stage(ReadStage.SecondRead, repair: status, repairing: repairing))).Repair);
    }

    // @spec UI-250
    [Theory]
    [InlineData(ReadStage.SecondRead, "The repair from other copies could not fix it yet. Nothing was changed, and it will try again.")]
    [InlineData(ReadStage.Rounds, "The repair from other copies could not fix it yet. Nothing was changed, and it will try again.")]
    [InlineData(ReadStage.Finish, "The repair from other copies could not fix it. Nothing was changed.")]
    public void A_repair_that_fell_short_promises_another_only_where_one_is_coming(ReadStage stage, string line)
    {
        Assert.Equal(line, Panel(View(Stage(stage, repair: RepairStatus.NotYetPossible))).Repair);
    }

    // @spec UI-236
    [Fact]
    public void The_time_left_goes_with_the_current_step()
    {
        var view = View(Stage(ReadStage.Rounds, 1));
        var figures = new DiscFigures(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5), 0, 0, 0, TimeSpan.Zero,
            OutputFormats.Both, 0, 0, 0, 0, 0, null) { TimeLeftIsAtMost = true };

        var steps = Panel(view with { Now = view.Now! with { Figures = figures } }).Steps;

        Assert.Equal(new[] { null, null, "at most 5 min left", null }, steps.Select(s => s.TimeLeft));
    }

    // @spec UI-247
    [Fact]
    public void The_ring_counts_the_tracks_checked()
    {
        Assert.Equal("7 of 12\nchecked", Show(View(Stage(ReadStage.SecondRead))).RingPercentText);
        Assert.Null(Show(View(Stage(ReadStage.SecondRead))).RingCountText);
    }
}
