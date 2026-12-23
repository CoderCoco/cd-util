using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The one status of a track's row while its disc is read, and the line above the rows.</summary>
public class RowStatusTests
{
    private static readonly TrackVerdict Differs = new(TrackVerdictKind.Differs) { Compared = 240 };
    private static readonly TrackVerdict Once = new(TrackVerdictKind.Matches, 1);
    private static readonly RipLookupResult Found = new(RipLookupOutcome.Found);

    private static StageProgress Stage(ReadStage stage, bool repairing = false) =>
        new(stage, 1, 4, 13, 2, 3, RepairStatus.NotNeeded, 1, 1, repairing);

    private static ItemView Track(
        int number, TrackVerdict? verdict = null, bool checking = true,
        ItemDisplayState state = ItemDisplayState.PlacedNotChecked, double? percent = null, params FlaggedRegion[] regions) =>
        Views.Track(number, "Song", state, percent, regions) with
        {
            Verdict = verdict,
            StillChecking = checking,
            Audio = new TrackAudio(1000, Array.Empty<LibraryFile>(), null),
        };

    private static (WindowHarness H, SessionView View) Show(
        StageProgress? stage, RipLookupResult? lookup, int? step, params ItemView[] items)
    {
        var now = Views.Now("Album", items) with { Stage = stage, RipLookup = lookup };
        if (step is { } track)
        {
            now = now with { Step = new CurrentStep(StepKind.Checking, track, null, null, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch) };
        }

        var view = Views.MainView() with { Now = now };
        var h = new WindowHarness();
        h.Show(view);
        return (h, view);
    }

    private static ItemViewModel Row(StageProgress? stage, ItemView item, RipLookupResult? lookup = null, int? step = null) =>
        Show(stage, lookup ?? Found, step, item).H.Window.Main.Items[0];

    // @spec UI-230, UI-570, UI-575
    [Fact]
    public void A_saved_track_that_differs_says_it_will_be_read_again_and_nothing_else()
    {
        var row = Row(Stage(ReadStage.SecondRead), Track(1, Differs, regions: new FlaggedRegion(FlaggedRegionKind.Unreadable, 75, 75, false, 0)));

        Assert.Equal("will read again", row.StateText);
        Assert.Equal(RowTone.Waiting, row.Tone);
        Assert.Null(row.RipText);
        Assert.Null(row.SpotsText);
        Assert.Empty(row.RowRegions);
        Assert.Equal("Differs from other rips (compared with 240), so it will be read again.", row.Hover);
    }

    // @spec UI-230
    [Fact]
    public void The_spots_of_a_waiting_track_are_listed_while_its_row_is_selected()
    {
        var (h, _) = Show(Stage(ReadStage.Rounds), Found, null,
            Track(1, Differs, state: ItemDisplayState.Flagged, regions: new FlaggedRegion(FlaggedRegionKind.Unreadable, 75, 75, false, 0)));
        var row = h.Window.Main.Items[0];
        Assert.Empty(row.RegionsUnder);

        h.Window.Main.SelectedItem = row;

        Assert.Single(row.RegionsUnder);
    }

    // @spec UI-570, UI-575
    [Fact]
    public void A_track_one_rip_matches_says_so_and_that_it_will_be_read_again()
    {
        var row = Row(Stage(ReadStage.SecondRead), Track(1, Once));

        Assert.Equal("matched 1 rip, will read again", row.StateText);
        Assert.Equal("Matches 1 other rip; it takes 2 to be sure, so it will be read again.", row.Hover);
    }

    // @spec UI-570, UI-575
    [Theory]
    [InlineData(RipLookupOutcome.NotInDatabase, "This disc is not in the rip database, so it will be read again.")]
    [InlineData(RipLookupOutcome.NoAnswer, "The rip database gave no answer, so it will be read again.")]
    public void With_no_other_rips_to_compare_with_it_will_be_read_again(RipLookupOutcome outcome, string hover)
    {
        var row = Row(Stage(ReadStage.FirstRead), Track(1, new TrackVerdict(TrackVerdictKind.CannotCompare)), new RipLookupResult(outcome));

        Assert.Equal("will read again", row.StateText);
        Assert.Equal(hover, row.Hover);
    }

    // @spec UI-571
    [Fact]
    public void The_track_the_second_read_is_on_says_reading_again_with_how_far_it_is()
    {
        var stage = Stage(ReadStage.SecondRead) with
        {
            SecondReads = new Dictionary<int, SecondReadSoFar> { [1] = new(250, Array.Empty<UnsettledRange>()) },
        };

        var row = Row(stage, Track(1, Differs), step: 1);

        Assert.Equal("reading again", row.StateText);
        Assert.Equal(25, row.Percent);
        Assert.Equal(RowTone.Waiting, row.Tone);
    }

    // @spec UI-571
    [Fact]
    public void A_track_whose_bad_spot_is_being_read_says_reading_again()
    {
        var row = Row(Stage(ReadStage.Rounds), Track(1, Differs), step: 1);

        Assert.Equal("reading again", row.StateText);
        Assert.Null(row.Percent);
    }

    // @spec UI-572
    [Fact]
    public void A_second_read_that_left_no_spot_says_read_twice()
    {
        var stage = Stage(ReadStage.SecondRead) with
        {
            SecondReads = new Dictionary<int, SecondReadSoFar> { [1] = new(1000, Array.Empty<UnsettledRange>()) },
        };

        Assert.Equal("read twice", Row(stage, Track(1, Differs), step: 2).StateText);
    }

    // @spec UI-572
    [Fact]
    public void A_second_read_that_left_a_spot_will_be_read_again()
    {
        var stage = Stage(ReadStage.SecondRead) with
        {
            SecondReads = new Dictionary<int, SecondReadSoFar> { [1] = new(1000, new[] { new UnsettledRange(5, 5) }) },
        };

        Assert.Equal("will read again", Row(stage, Track(1, Differs)).StateText);
    }

    // @spec UI-572
    [Theory]
    [InlineData(ReadStage.Rounds, true, "trying a repair")]
    [InlineData(ReadStage.Finish, false, "finishing up")]
    public void No_reading_again_is_promised_during_a_repair_or_at_the_finish(ReadStage stage, bool repairing, string words)
    {
        var row = Row(Stage(stage, repairing), Track(1, Differs));

        Assert.Equal(words, row.StateText);
        Assert.DoesNotContain("read again", row.Hover);
    }

    // @spec UI-572
    [Fact]
    public async Task Once_stopping_here_is_confirmed_the_rows_say_finishing_up()
    {
        var (h, view) = Show(Stage(ReadStage.Rounds), Found, null, Track(1, Differs));
        view = view with { Now = view.Now! with { CanStopHere = true } };
        h.Show(view);
        h.Window.Main.AskStopHere();
        await h.Window.Main.ConfirmStopHereAsync();

        h.Show(view);

        Assert.Equal("finishing up", h.Window.Main.Items[0].StateText);
    }

    // @spec UI-573
    [Theory]
    [InlineData(true, "comparing")]
    [InlineData(false, "not checked yet")]
    public void In_the_first_read_a_track_without_a_verdict_promises_nothing(bool found, string words)
    {
        var (h, _) = Show(Stage(ReadStage.FirstRead), found ? Found : null, null, Track(1));

        Assert.Equal(words, h.Window.Main.Items[0].StateText);
    }

    // @spec UI-574, UI-575
    [Fact]
    public void Off_the_read_in_stages_an_unsettled_track_says_it_is_not_fully_checked()
    {
        var row = Row(null, Track(1, Differs));

        Assert.Equal("saved, not fully checked", row.StateText);
        Assert.Null(row.RipText);
        Assert.Equal("Differs from other rips (compared with 240). It is not being read now.", row.Hover);
    }

    // @spec UI-577, UI-575
    [Theory]
    [InlineData(TrackVerdictKind.Matches, "matched", RowTone.Good, "Matches 236 other rips.")]
    [InlineData(TrackVerdictKind.Differs, "not matched", RowTone.Shown, "Differs from other rips (compared with 240).")]
    public void A_track_done_with_while_the_disc_is_read_has_one_status(
        TrackVerdictKind kind, string words, RowTone tone, string hover)
    {
        var verdict = kind == TrackVerdictKind.Matches ? new TrackVerdict(kind, 236) : Differs;

        var row = Row(Stage(ReadStage.SecondRead), Track(1, verdict, checking: false, state: ItemDisplayState.PlacedChecked));

        Assert.Equal(words, row.StateText);
        Assert.Equal(tone, row.Tone);
        Assert.Null(row.RipText);
        Assert.Equal(hover, row.Hover);
    }

    // @spec UI-185
    [Fact]
    public void The_warning_that_a_track_differs_comes_once_the_disc_is_done()
    {
        var row = Row(null, Track(1, Differs, checking: false, state: ItemDisplayState.PlacedChecked));

        Assert.Equal("differs from other rips", row.RipText);
    }

    // @spec UI-576
    [Fact]
    public void The_line_above_the_tracks_counts_read_matched_and_to_be_read_again()
    {
        var (h, _) = Show(Stage(ReadStage.FirstRead), Found, null,
            Track(1, Differs), Track(2, Differs), Track(3, Once),
            Track(4, new TrackVerdict(TrackVerdictKind.Matches, 236), checking: false, state: ItemDisplayState.PlacedChecked),
            Track(5, checking: false, state: ItemDisplayState.Reading, percent: 74),
            Track(6, checking: false, state: ItemDisplayState.NotStarted));

        Assert.Equal("4 of 6 read · 1 matched · 3 to read again", h.Window.Main.RipLine);
    }

    // @spec UI-576
    [Fact]
    public void The_line_leads_with_a_disc_that_is_not_in_the_database()
    {
        var (h, _) = Show(Stage(ReadStage.Finish), new RipLookupResult(RipLookupOutcome.NotInDatabase), null, Track(1));

        Assert.Equal("Not in the rip database · 1 of 1 read · finishing up", h.Window.Main.RipLine);
    }

    // @spec UI-230
    [Fact]
    public void A_row_takes_new_words_when_only_the_stage_has_changed()
    {
        var (h, view) = Show(Stage(ReadStage.SecondRead), Found, null, Track(1, Differs));
        var row = h.Window.Main.Items[0];
        var raised = new List<string?>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        h.Show(view with { Now = view.Now! with { Stage = Stage(ReadStage.Rounds, repairing: true) } });

        Assert.Equal("trying a repair", row.StateText);
        Assert.Contains(nameof(ItemViewModel.StateText), raised);
        Assert.Contains(nameof(ItemViewModel.Hover), raised);
    }
}
