using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class MainViewTests
{
    private static readonly DateTimeOffset Inserted = new(2026, 12, 21, 15, 42, 0, TimeSpan.Zero);

    // @spec UI-020
    [Theory]
    [InlineData("Reading", StatusTone.Working)]
    [InlineData("Needs a name — check the label", StatusTone.WaitingOnPerson)]
    [InlineData("Drive disconnected", StatusTone.Problem)]
    public void The_status_line_states_sessions_one_state_in_words_with_its_tone(string text, StatusTone tone)
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { Status = new StatusLine(text, tone, null) });

        Assert.Equal(text, h.Window.Main.StatusText);
        Assert.Equal(tone, h.Window.Main.StatusTone);
    }

    // @spec UI-030
    [Fact]
    public void A_save_drive_message_is_a_banner_shown_alongside_the_status_line()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with
        {
            Status = new StatusLine("Reading", StatusTone.Working, null),
            SaveDriveMessage = new SaveDriveMessage(SaveDriveCondition.Disconnected, "Save drive disconnected"),
        });

        Assert.Equal("Save drive disconnected", h.Window.Main.SaveDriveBanner);
        Assert.Equal("Reading", h.Window.Main.StatusText);
        Assert.Equal(StatusTone.Working, h.Window.Main.StatusTone);
    }

    // @spec UI-030
    [Fact]
    public void The_banner_goes_when_session_gives_no_save_drive_message()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { SaveDriveMessage = new SaveDriveMessage(SaveDriveCondition.Full, "Save drive full") });
        Assert.Equal("Save drive full", h.Window.Main.SaveDriveBanner);

        h.Show(Views.MainView());

        Assert.Null(h.Window.Main.SaveDriveBanner);
    }

    // @spec UI-021
    [Fact]
    public void Shows_the_selected_drive_the_save_folder_its_free_space_and_discs_remaining()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with
        {
            SelectedDrive = Views.Drive('F', "ASUS", "BW-16D1HT", true, "serial-asus"),
            SaveFolder = new SaveFolder(@"I:\", 0x1234ABCD),
            SaveFolderSpace = new SaveFolderSpace(true, "SANDISK USB", 212_000_000_000, 470),
        });

        Assert.Equal('F', h.Window.Main.SelectedDriveLetter);
        Assert.Equal(@"I:\", h.Window.Main.SaveFolderPath);
        Assert.Equal(212_000_000_000, h.Window.Main.FreeBytes);
        Assert.Equal(470, h.Window.Main.EstimatedDiscsRemaining);
    }

    // @spec UI-022
    [Fact]
    public void Shows_the_disc_being_read_by_name_with_each_track_and_its_state()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with
        {
            DiscBeingRead = true,
            Now = Views.Now(
                "Artist – Album (1998)",
                Views.Track(1, "First", ItemDisplayState.PlacedChecked),
                Views.Track(2, "Second", ItemDisplayState.Checking, 71),
                Views.Track(3, "Third", ItemDisplayState.NotStarted)),
        });

        Assert.Equal("Artist – Album (1998)", h.Window.Main.DiscName);
        var items = h.Window.Main.Items;
        Assert.Equal(new int?[] { 1, 2, 3 }, items.Select(i => i.TrackNumber));
        Assert.Equal(new[] { "First", "Second", "Third" }, items.Select(i => i.Title));
        Assert.Equal(
            new[] { ItemDisplayState.PlacedChecked, ItemDisplayState.Checking, ItemDisplayState.NotStarted },
            items.Select(i => i.State));
    }

    // @spec UI-022
    [Theory]
    [InlineData(ItemDisplayState.NotStarted)]
    [InlineData(ItemDisplayState.Reading)]
    [InlineData(ItemDisplayState.Checking)]
    [InlineData(ItemDisplayState.Read)]
    [InlineData(ItemDisplayState.Encoding)]
    [InlineData(ItemDisplayState.PlacedChecked)]
    [InlineData(ItemDisplayState.PlacedNotChecked)]
    [InlineData(ItemDisplayState.Flagged)]
    [InlineData(ItemDisplayState.Unreadable)]
    [InlineData(ItemDisplayState.Failed)]
    public void A_track_shows_the_state_session_gives_it(ItemDisplayState state)
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { Now = Views.Now("Album", Views.Track(1, "First", state)) });

        Assert.Equal(state, Assert.Single(h.Window.Main.Items).State);
    }

    // @spec UI-022
    [Fact]
    public void Shows_no_disc_when_none_is_being_read()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView());

        Assert.Null(h.Window.Main.DiscName);
        Assert.Empty(h.Window.Main.Items);
    }

    // @spec UI-023
    [Theory]
    [InlineData(ItemDisplayState.Reading, 12.5)]
    [InlineData(ItemDisplayState.Checking, 71)]
    public void A_track_being_read_or_checked_shows_its_percentage(ItemDisplayState state, double percent)
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { DiscBeingRead = true, Now = Views.Now("Album", Views.Track(2, "Second", state, percent)) });

        Assert.Equal(percent, Assert.Single(h.Window.Main.Items).Percent);
    }

    // @spec UI-024
    [Fact]
    public void A_flagged_track_shows_the_kind_and_time_position_of_each_flagged_region()
    {
        var h = new WindowHarness();
        // 2:31 into the track is 151 seconds, at 75 sectors a second.
        var first = new FlaggedRegion(FlaggedRegionKind.Disagreement, 151 * 75, 30, false);
        var second = new FlaggedRegion(FlaggedRegionKind.Unreadable, 200 * 75, 75, true);

        h.Show(Views.MainView() with
        {
            Now = Views.Now("Album", Views.Track(4, "Fourth", ItemDisplayState.Flagged, null, first, second)),
        });

        var regions = Assert.Single(h.Window.Main.Items).FlaggedRegions;
        Assert.Equal(2, regions.Count);
        Assert.Equal(FlaggedRegionKind.Disagreement, regions[0].Kind);
        Assert.Equal(new TimeSpan(0, 2, 31), regions[0].Position);
        Assert.Equal(FlaggedRegionKind.Unreadable, regions[1].Kind);
        Assert.Equal(new TimeSpan(0, 3, 20), regions[1].Position);
    }

    // @spec UI-129
    [Theory]
    [InlineData(10, "pieced together from 10 reads at 2:31.0")]
    [InlineData(2, "pieced together from 2 reads at 2:31.0")]
    [InlineData(0, "reads disagreed at 2:31.0")]
    public void A_disagreement_region_built_by_vote_says_how_many_reads_it_was_pieced_from(int voted, string text)
    {
        var h = new WindowHarness();
        var region = new FlaggedRegion(FlaggedRegionKind.Disagreement, 151 * 75, 26, false, voted);

        h.Show(Views.MainView() with { Now = Views.Now("Album", Views.Track(4, "Fourth", ItemDisplayState.Flagged, null, region)) });

        Assert.Equal(text, Assert.Single(Assert.Single(h.Window.Main.Items).FlaggedRegions).Text);
    }

    // @spec UI-025
    [Fact]
    public void A_placed_but_unchecked_track_has_a_mark_unlike_a_checked_tracks_and_a_flagged_tracks()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with
        {
            Verify = false,
            Now = Views.Now(
                "Album",
                Views.Track(1, "First", ItemDisplayState.PlacedNotChecked),
                Views.Track(2, "Second", ItemDisplayState.PlacedChecked),
                Views.Track(3, "Third", ItemDisplayState.Flagged)),
        });

        var items = h.Window.Main.Items;
        Assert.Equal("○", items[0].Mark);
        Assert.Equal("✔", items[1].Mark);
        Assert.Equal("⚠", items[2].Mark);
    }

    // @spec UI-031
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_placed_copied_file_shows_as_placed_and_checked_whatever_the_verify_setting(bool verify)
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with
        {
            Verify = verify,
            Now = Views.Now("Mix disc", Views.File("song.mp3", ItemDisplayState.PlacedChecked)),
        });

        var file = Assert.Single(h.Window.Main.Items);
        Assert.Equal(ItemDisplayState.PlacedChecked, file.State);
        Assert.Equal("✔", file.Mark);
    }

    // @spec UI-026
    [Fact]
    public void Each_of_the_five_lists_shows_as_a_count()
    {
        var h = new WindowHarness();

        h.Show(WithLists(finishing: 1, needsName: 2, problems: 3, unfinished: 4, finished: 5));

        Assert.Equal(1, h.Window.Main.FinishingCount);
        Assert.Equal(2, h.Window.Main.NeedsNameCount);
        Assert.Equal(3, h.Window.Main.ProblemsCount);
        Assert.Equal(4, h.Window.Main.UnfinishedCount);
        Assert.Equal(5, h.Window.Main.FinishedCount);
        Assert.Null(h.Window.Main.OpenedList);
    }

    // @spec UI-026
    [Theory]
    [InlineData(MainList.Finishing)]
    [InlineData(MainList.NeedsName)]
    [InlineData(MainList.Problems)]
    [InlineData(MainList.Unfinished)]
    [InlineData(MainList.Finished)]
    public void A_count_opens_its_list_in_place(MainList list)
    {
        var h = new WindowHarness();
        var view = WithLists(finishing: 1, needsName: 2, problems: 3, unfinished: 4, finished: 5);
        h.Show(view);

        h.Window.Main.OpenList(list);

        Assert.Equal(list, h.Window.Main.OpenedList);
        Assert.Equal(view.Finishing, h.Window.Main.Finishing);
        Assert.Equal(view.NeedsName, h.Window.Main.NeedsName);
        Assert.Equal(view.Problems, h.Window.Main.Problems);
        Assert.Equal(view.Unfinished, h.Window.Main.Unfinished);
        Assert.Equal(view.Finished, h.Window.Main.Finished);
    }

    // @spec UI-027
    [Theory]
    [InlineData(0, 0, false, false)]
    [InlineData(2, 0, true, false)]
    [InlineData(0, 1, false, true)]
    [InlineData(1, 1, true, true)]
    public void A_needs_a_name_or_problems_count_above_zero_is_emphasised(
        int needsName, int problems, bool needsNameEmphasised, bool problemsEmphasised)
    {
        var h = new WindowHarness();

        h.Show(WithLists(finishing: 3, needsName: needsName, problems: problems, unfinished: 3, finished: 3));

        Assert.Equal(needsNameEmphasised, h.Window.Main.NeedsNameEmphasised);
        Assert.Equal(problemsEmphasised, h.Window.Main.ProblemsEmphasised);
    }

    // @spec UI-028
    [Fact]
    public void Settings_show_verify_and_eject_when_read_as_session_has_them()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { Verify = false, EjectWhenRead = true });
        Assert.False(h.Window.Main.Verify);
        Assert.True(h.Window.Main.EjectWhenRead);

        h.Show(Views.MainView() with { Verify = true, EjectWhenRead = false });
        Assert.True(h.Window.Main.Verify);
        Assert.False(h.Window.Main.EjectWhenRead);
    }

    // @spec UI-028
    [Fact]
    public async Task Settings_offer_verify_and_eject_when_read()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView());

        await h.Window.Main.SetVerifyAsync(false);
        await h.Window.Main.SetEjectWhenReadAsync(false);

        Assert.Equal(new[] { false }, h.Session.VerifyRequests);
        Assert.Equal(new[] { false }, h.Session.EjectWhenReadRequests);
    }

    // @spec UI-028
    [Fact]
    public void Settings_offer_changing_the_drive_and_save_folder()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { DiscBeingRead = false });

        Assert.True(h.Window.Main.CanChangeDriveAndSaveFolder);
        Assert.Null(h.Window.Main.ChangeDriveAndSaveFolderDisabledReason);

        h.Window.Main.ChangeDriveAndSaveFolder();

        Assert.Equal(1, h.Session.RequestSetupCalls);
    }

    // @spec UI-028
    [Fact]
    public void Settings_offer_opening_the_reports_folder()
    {
        var h = new WindowHarness();
        h.Diagnostics.ReportsFolder = @"C:\Users\someone\AppData\Local\CdUtil\reports";
        h.Show(Views.MainView());

        h.Window.Main.OpenReportsFolder();

        Assert.Equal(new[] { @"C:\Users\someone\AppData\Local\CdUtil\reports" }, h.Shell.OpenedFolders);
    }

    // @spec UI-028
    [Fact]
    public void Settings_offer_opening_the_log_folder()
    {
        var h = new WindowHarness();
        h.Diagnostics.LogFolder = @"C:\Users\someone\AppData\Local\CdUtil\logs";
        h.Show(Views.MainView());

        h.Window.Main.OpenLogFolder();

        Assert.Equal(new[] { @"C:\Users\someone\AppData\Local\CdUtil\logs" }, h.Shell.OpenedFolders);
    }

    // @spec UI-583
    [Fact]
    public void The_log_being_written_can_be_opened()
    {
        var h = new WindowHarness();
        h.Diagnostics.LogFolder = @"C:\Users\someone\AppData\Local\CdUtil\logs";
        h.Show(Views.MainView());

        h.Window.Main.OpenCurrentLog();

        Assert.Equal(new[] { @"C:\Users\someone\AppData\Local\CdUtil\logs\cdutil.log" }, h.Shell.OpenedFiles);
        Assert.Empty(h.Shell.OpenedFolders);
    }

    // @spec UI-029
    [Fact]
    public void While_a_disc_is_being_read_changing_the_drive_and_save_folder_is_disabled_with_a_reason()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { DiscBeingRead = true });

        Assert.False(h.Window.Main.CanChangeDriveAndSaveFolder);
        Assert.False(string.IsNullOrWhiteSpace(h.Window.Main.ChangeDriveAndSaveFolderDisabledReason));

        h.Window.Main.ChangeDriveAndSaveFolder();

        Assert.Equal(0, h.Session.RequestSetupCalls);
    }

    // @spec UI-032
    [Fact]
    public void While_a_disc_is_being_read_the_verify_setting_says_a_change_takes_effect_from_the_next_disc()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { DiscBeingRead = true });

        Assert.Contains("next disc", h.Window.Main.VerifyNote, StringComparison.OrdinalIgnoreCase);
    }

    // @spec UI-032
    [Fact]
    public void With_no_disc_being_read_the_verify_setting_carries_no_note()
    {
        var h = new WindowHarness();

        h.Show(Views.MainView() with { DiscBeingRead = false });

        Assert.Null(h.Window.Main.VerifyNote);
    }

    private static SessionView WithLists(int finishing, int needsName, int problems, int unfinished, int finished)
    {
        static DiscIdentity Id(string list, int i) => new($"{list}-{i}");

        return Views.MainView() with
        {
            Finishing = Enumerable.Range(1, finishing)
                .Select(i => new FinishingEntry(Id("finishing", i), $"Finishing {i}", i)).ToArray(),
            NeedsName = Enumerable.Range(1, needsName)
                .Select(i => new NeedsNameEntry(
                    Id("needs-name", i), PartKind.AudioTracks, 10 + i, TimeSpan.FromMinutes(40 + i), Inserted,
                    new SuggestedText(null, null))).ToArray(),
            Problems = Enumerable.Range(1, problems)
                .Select(i => new ProblemView(Id("problem", i), Inserted, $"Problem {i}", null, false)).ToArray(),
            Unfinished = Enumerable.Range(1, unfinished)
                .Select(i => new UnfinishedEntry(Id("unfinished", i), $"Unfinished {i}", Inserted)).ToArray(),
            Finished = Enumerable.Range(1, finished)
                .Select(i => new FinishedEntry(Id("finished", i), $"Finished {i}", Inserted, Array.Empty<ItemView>())).ToArray(),
        };
    }
}
