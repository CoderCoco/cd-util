using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

public class ReadingCompleteTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private const string NeedsNameText = "Needs a name — check the label";
    private const string CouldNotLookUpText = "Couldn't look this one up — check the label";
    private const string OpenTrayText = "Open the tray and take the disc out";

    private static SessionHarness ReadingWith(TestDisc disc, PartNaming naming, bool eject = true)
    {
        var h = SessionHarness.Started();
        h.Act(() => h.Session.SetEjectWhenReadAsync(eject, None));
        h.Insert(disc);
        foreach (var part in disc.Parts)
        {
            h.NamingBecomes(disc, part.Kind, naming);
        }

        return h;
    }

    internal static SessionHarness ReadWith(TestDisc disc, PartNaming naming, bool eject = true)
    {
        var h = ReadingWith(disc, naming, eject);
        h.ReadToEnd(disc);
        return h;
    }

    private static void ReadSecondDisc(SessionHarness h, TestDisc second)
    {
        h.TakeOut();
        h.Insert(second);
        h.NamingBecomes(second, PartKind.AudioTracks, Names.NeedsName());
        h.ReadToEnd(second);
    }

    // @spec SES-060
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void A_named_clean_disc_plays_done_names_the_album_and_ejects_if_eject_is_on(bool eject, int expectedEjects)
    {
        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.Confident(), eject);

        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
        Assert.Equal("Blur – Parklife is read. Next disc.", h.Events.Notifications.Single().Text);
        Assert.Equal(expectedEjects, h.Drive.Ejects);
    }

    // @spec SES-359, HEAVY-021
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void Each_ask_of_the_tray_to_open_is_logged_with_what_came_of_it(bool stuck, int asks)
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingWith(disc, Names.Confident());
        if (stuck) h.Drive.EjectResults.Enqueue(FakeOpticalDrive.TrayStuck);

        h.ReadToEnd(disc);

        if (stuck) h.Advance(TimeSpan.FromSeconds(10));
        var lines = h.Diagnostics.LogLines.Select(l => l.Message).ToList();
        Assert.Equal(asks, lines.Count(m => m == "Asked the tray to open"));
        Assert.Single(lines, m => m.StartsWith("The tray opened after "));
        Assert.Equal(asks - 1, lines.Count(m => m.StartsWith("The tray did not open after ")));
        Assert.Equal(asks, h.Heavy.TraysAsked);
    }

    // @spec NAME-109, UI-159
    [Fact]
    public void The_question_carries_the_cause_recorded_for_a_lookup_without_an_answer()
    {
        var cause = new LookupFailure(LookupFailureCause.SiteError, 503);

        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.Awaiting with { Failure = cause });

        Assert.Equal(cause, h.Events.QuestionOnScreen!.Failure);
    }

    // A lookup Session has stopped waiting for has not answered in time.
    // @spec NAME-109, UI-159
    [Fact]
    public void The_question_about_a_lookup_still_running_says_it_timed_out()
    {
        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.LookingUp);
        h.Advance(TimeSpan.FromSeconds(10));

        Assert.True(h.Events.QuestionOnScreen!.CouldNotLookUp);
        Assert.Equal(new LookupFailure(LookupFailureCause.TimedOut), h.Events.QuestionOnScreen!.Failure);
    }

    // @spec UI-173
    [Fact]
    public void The_question_about_a_lookup_recorded_without_a_cause_carries_none()
    {
        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.Awaiting);

        Assert.True(h.Events.QuestionOnScreen!.CouldNotLookUp);
        Assert.Null(h.Events.QuestionOnScreen!.Failure);
    }

    // @spec SES-061
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void A_named_disc_with_flagged_and_unreadable_tracks_says_how_many_need_checking(bool eject, int expectedEjects)
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingWith(disc, Names.Confident(), eject);
        h.Change(disc, e => e.Items(PartKind.AudioTracks, ItemState.Read, ItemState.Read, ItemState.Unreadable).Flagged(PartKind.AudioTracks, 0));

        h.EndReading(disc, DiscReadEnd.ReadingComplete);

        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
        var text = h.Events.Notifications.Single().Text;
        Assert.Contains("Blur – Parklife", text);
        Assert.Contains("2 need checking", text);
        Assert.Equal(expectedEjects, h.Drive.Ejects);
    }

    // @spec SES-062
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_disc_that_needs_a_name_plays_needs_a_name_and_always_ejects(bool eject)
    {
        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.NeedsName(), eject);

        Assert.Equal(new[] { SoundKind.NeedsName }, h.Events.Sounds);
        Assert.Equal(NeedsNameText, h.Events.Notifications.Single().Text);
        Assert.Equal(1, h.Drive.Ejects);
    }

    // @spec SES-063
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_disc_whose_lookup_got_no_answer_is_asked_about_as_it_ejects(bool eject)
    {
        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.Awaiting, eject);

        Assert.Equal(new[] { SoundKind.NeedsName }, h.Events.Sounds);
        Assert.Equal(CouldNotLookUpText, h.Events.Notifications.Single().Text);
        Assert.Equal(1, h.Drive.Ejects);
        Assert.True(h.Events.QuestionOnScreen!.CouldNotLookUp);
    }

    // @spec SES-064
    [Fact]
    public void A_disc_nothing_could_be_read_from_is_a_problem_with_only_the_problem_sound()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingWith(disc, Names.NeedsName());
        h.Change(disc, e => e.AllItems(ItemState.Unreadable));

        h.EndReading(disc, DiscReadEnd.ReadingComplete);

        Assert.Equal(new[] { SoundKind.Problem }, h.Events.Sounds);
        var problem = Assert.Single(h.View.Problems);
        Assert.Equal(disc.Id, problem.Disc);
        Assert.Contains("read", problem.Reason, StringComparison.OrdinalIgnoreCase);
    }

    // @spec SES-065
    [Fact]
    public void Done_needs_a_name_and_problem_are_three_different_sounds()
    {
        var first = TestDisc.AudioCd("disc-A");
        var h = ReadWith(first, Names.Confident());
        ReadSecondDisc(h, TestDisc.AudioCd("disc-B"));
        h.TakeOut();
        h.Insert(TestDisc.Unclaimed("disc-X", "Unrecognised disc layout"));

        Assert.Equal(new[] { SoundKind.Done, SoundKind.NeedsName, SoundKind.Problem }, h.Events.Sounds);
    }

    // @spec SES-066
    [Fact]
    public void Waits_for_a_lookup_still_running_before_signalling()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        h.ReadToEnd(disc);
        h.Advance(TimeSpan.FromSeconds(9));

        Assert.Empty(h.Events.Sounds);
        Assert.Empty(h.Events.Notifications);
        Assert.Equal(0, h.Drive.Ejects);

        h.Named(disc);

        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
        Assert.Equal(1, h.Drive.Ejects);
    }

    // @spec SES-058
    [Fact]
    public void A_lookup_still_running_10_seconds_after_reading_completed_counts_as_no_answer()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        h.ReadToEnd(disc);

        h.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(new[] { SoundKind.NeedsName }, h.Events.Sounds);
        Assert.Equal(CouldNotLookUpText, h.Events.Notifications.Single().Text);
        Assert.Equal(1, h.Drive.Ejects);
    }

    // @spec SES-059
    [Fact]
    public void A_disc_named_from_its_own_text_is_signalled_without_waiting_for_year_and_cover()
    {
        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.Confident(source: NamingSource.OnDiscText));

        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
        Assert.Equal(1, h.Drive.Ejects);
        Assert.Empty(h.Events.OpenedQuestions);
    }

    // @spec SES-067
    [Fact]
    public void Opens_the_question_in_front_for_the_disc_that_just_came_out()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadWith(disc, Names.NeedsName());

        var question = h.Events.QuestionOnScreen!;
        Assert.Equal(disc.Id, question.Disc);
        Assert.Equal(NamingQuestionOrigin.DiscJustCameOut, question.Origin);
        Assert.Equal(3, question.ItemCount);
        Assert.Equal(TimeSpan.FromMinutes(9), question.TotalLength);
    }

    // @spec SES-068
    [Fact]
    public void Shows_one_question_at_a_time_and_it_is_for_the_latest_disc()
    {
        var second = TestDisc.AudioCd("disc-B");
        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.NeedsName());

        ReadSecondDisc(h, second);

        Assert.Equal(second.Id, h.Events.QuestionOnScreen!.Disc);
        Assert.Equal(second.Id, h.View.OpenQuestion!.Disc);
    }

    // @spec SES-079
    [Theory]
    [InlineData(1, 2, "Blur – Parklife – Disc 1 of 2")]
    [InlineData(2, null, "Blur – Parklife – Disc 2")]
    [InlineData(1, 1, "Blur – Parklife")]
    public void A_disc_of_a_set_is_named_with_its_number(int? number, int? count, string expected)
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadWith(disc, Names.NeedsName());
        var result = new NamingResult("Blur", "Parklife", null, number, count, Array.Empty<NamedTrack>(), null, NamingSource.ByPerson, null);
        h.NamingBecomes(disc, PartKind.AudioTracks, Names.Confident("Blur", "Parklife") with { AppliedResult = result });

        Assert.Equal(expected, Assert.Single(h.View.Finishing).Name);
    }

    // @spec SES-069
    [Fact]
    public void A_replaced_question_keeps_what_was_typed_and_leaves_its_disc_in_the_list()
    {
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = ReadWith(first, Names.NeedsName());
        h.Act(() => h.Session.SetQuestionText("Parkl", "Blu"));

        ReadSecondDisc(h, second);

        Assert.Contains(h.View.NeedsName, n => n.Disc == first.Id);

        h.Act(() => h.Session.OpenNamingQuestion(first.Id, PartKind.AudioTracks));

        Assert.Equal(first.Id, h.Events.QuestionOnScreen!.Disc);
        Assert.Equal("Parkl", h.Events.QuestionOnScreen!.AlbumText);
        Assert.Equal("Blu", h.Events.QuestionOnScreen!.ArtistText);
        Assert.Contains(h.View.NeedsName, n => n.Disc == second.Id);
    }

    // @spec SES-070
    [Fact]
    public void Later_closes_the_question_and_leaves_the_disc_in_the_needs_a_name_list()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadWith(disc, Names.NeedsName());

        h.Act(() => h.Session.Later());

        Assert.Null(h.Events.QuestionOnScreen);
        Assert.Null(h.View.OpenQuestion);
        Assert.Equal(disc.Id, Assert.Single(h.View.NeedsName).Disc);
    }

    // @spec SES-071
    [Fact]
    public void The_next_disc_is_started_while_a_question_is_open()
    {
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = ReadWith(first, Names.NeedsName());
        h.TakeOut();

        h.Insert(second);

        Assert.Equal(second.Id, h.Handlers.ProcessCalls.Last().Disc);
        Assert.Equal(first.Id, h.Events.QuestionOnScreen!.Disc);
    }

    // @spec SES-072
    [Fact]
    public void A_confident_retry_withdraws_the_unanswered_question()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadWith(disc, Names.Awaiting);
        Assert.NotNull(h.Events.QuestionOnScreen);

        h.Named(disc);

        Assert.Null(h.Events.QuestionOnScreen);
        Assert.Null(h.View.OpenQuestion);
        Assert.Empty(h.View.NeedsName);
        Assert.Contains("Parklife", Assert.Single(h.View.Finishing).Name);
    }

    // @spec SES-073
    [Fact]
    public void Says_a_disc_will_need_a_name_while_it_is_still_being_read()
    {
        var h = ReadingWith(TestDisc.AudioCd("disc-A"), Names.NeedsName());

        Assert.Contains("This disc will need a name when it finishes", h.Shown);
        Assert.Empty(h.Events.OpenedQuestions);
    }

    // @spec SES-074
    [Fact]
    public void Asks_the_tray_to_open_once_more_after_2_seconds()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingWith(disc, Names.Confident());
        h.Drive.EjectResults.Enqueue(FakeOpticalDrive.TrayStuck);

        h.ReadToEnd(disc);
        h.Advance(TimeSpan.FromSeconds(1.9));
        Assert.Equal(1, h.Drive.Ejects);

        h.Advance(TimeSpan.FromSeconds(0.1));

        Assert.Equal(2, h.Drive.Ejects);
        Assert.DoesNotContain(h.Shown, l => l.Contains(OpenTrayText));
    }

    // @spec SES-074
    [Fact]
    public void Says_to_open_the_tray_when_it_still_will_not_open_and_carries_on()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingWith(disc, Names.Confident());
        h.Drive.EjectResults.Enqueue(FakeOpticalDrive.TrayStuck);
        h.Drive.EjectResults.Enqueue(FakeOpticalDrive.TrayStuck);

        h.ReadToEnd(disc);
        h.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(2, h.Drive.Ejects);
        Assert.Contains(h.Events.Notifications, n => n.Text.Contains(OpenTrayText));
        Assert.Contains(h.Shown, l => l.Contains(OpenTrayText));
        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
        Assert.False(h.View.DiscBeingRead);
    }

    // @spec SES-075
    [Fact]
    public void With_eject_off_shows_the_read_disc_as_removable_until_it_is_taken_out()
    {
        var h = ReadWith(TestDisc.AudioCd("disc-A"), Names.Confident(), eject: false);
        Assert.Contains(h.Shown, l => l.Contains("Read — can be removed"));

        h.TakeOut();

        Assert.DoesNotContain(h.Shown, l => l.Contains("Read — can be removed"));
    }

    // @spec SES-076
    [Fact]
    public void States_the_folder_actually_used_when_a_suffix_was_added()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingWith(disc, Names.Confident());
        h.Raise(() => h.Library.RaiseAlbumFolderSuffixed(disc.Id, "Parklife (2)"));

        h.ReadToEnd(disc);

        Assert.Contains(h.Events.Notifications, n => n.Text.Contains("Parklife (2)"));
        Assert.Contains(h.Shown, l => l.Contains("Parklife (2)"));
    }

    // @spec SES-076
    [Fact]
    public void A_suffix_added_after_the_read_notification_is_shown_in_the_main_view_only()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingWith(disc, Names.Confident());
        h.ReadToEnd(disc);
        var notifications = h.Events.Notifications.Count;

        h.Raise(() => h.Library.RaiseAlbumFolderSuffixed(disc.Id, "Parklife (2)"));

        Assert.Equal(notifications, h.Events.Notifications.Count);
        Assert.Contains(h.Shown, l => l.Contains("Parklife (2)"));
    }

    // @spec SES-134
    [Fact]
    public void Keeps_the_suffixed_folder_in_the_disc_record()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = ReadingWith(disc, Names.Confident());

        h.Raise(() => h.Library.RaiseAlbumFolderSuffixed(disc.Id, "Parklife (2)"));

        Assert.Equal("Parklife (2)", h.Records.Get(disc.Id)!.SuffixedAlbumFolder);
    }

    // @spec SES-134
    [Theory]
    [InlineData(ItemState.Read)]
    [InlineData(ItemState.Placed)]
    public void States_the_recorded_folder_in_the_discs_entry_after_a_restart(ItemState state)
    {
        var h = new SessionHarness();
        h.Records.Put(TestDisc.AudioCd("disc-A").Record().AllItems(state).NamingOfAllParts(Names.Confident())
            with { SuffixedAlbumFolder = "Parklife (2)" });

        h.Start();

        var names = h.View.Finishing.Select(f => f.Name).Concat(h.View.Finished.Select(f => f.Name));
        Assert.Contains("Parklife (2)", Assert.Single(names));
    }

    // @spec SES-077
    [Theory]
    [InlineData(NamingStatus.AwaitingAnswer, NamingStatus.NeedsName, NeedsNameText)]
    [InlineData(NamingStatus.NeedsName, NamingStatus.Confident, NeedsNameText)]
    [InlineData(NamingStatus.Confident, NamingStatus.AwaitingAnswer, CouldNotLookUpText)]
    [InlineData(NamingStatus.Confident, NamingStatus.Confident, "Blur – Parklife is read. Next disc.")]
    public void A_two_part_disc_is_signalled_by_its_most_unsettled_part(NamingStatus tracks, NamingStatus files, string expected)
    {
        var disc = TestDisc.Both("disc-A");
        var h = SessionHarness.Reading(disc);
        h.NamingBecomes(disc, PartKind.AudioTracks, As(tracks));
        h.NamingBecomes(disc, PartKind.AudioFiles, As(files));

        h.ReadToEnd(disc);

        Assert.Equal(expected, h.Events.Notifications.Single().Text);

        static PartNaming As(NamingStatus status) => status switch
        {
            NamingStatus.NeedsName => Names.NeedsName(),
            NamingStatus.AwaitingAnswer => Names.Awaiting,
            _ => Names.Confident(),
        };
    }

    // @spec SES-077
    [Fact]
    public void An_arriving_two_part_disc_with_one_unanswered_lookup_has_it_retried()
    {
        var disc = TestDisc.Both("disc-A");
        var h = new SessionHarness();
        h.Records.Put(disc.Record().AllItems(ItemState.Placed)
            .Naming(PartKind.AudioTracks, Names.Confident())
            .Naming(PartKind.AudioFiles, Names.Awaiting));
        h.Start();
        h.Naming.HoldRetries = true;

        h.Insert(disc);

        Assert.Contains("Looking this disc up", h.Shown);
    }

    // @spec SES-078
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Asks_about_the_audio_tracks_first_and_then_the_files(bool later)
    {
        var disc = TestDisc.Both("disc-A");
        var h = ReadWith(disc, Names.NeedsName());

        Assert.Equal(PartKind.AudioTracks, h.Events.QuestionOnScreen!.Part);
        Assert.True(h.Events.QuestionOnScreen!.DiscHasBothParts);
        Assert.Single(h.Events.OpenedQuestions);

        if (later)
        {
            h.Act(() => h.Session.Later());
        }
        else
        {
            h.Act(() => h.Session.UseThisNameAnywayAsync("Parklife", "Blur", None));
        }

        Assert.Equal(PartKind.AudioFiles, h.Events.QuestionOnScreen!.Part);
        Assert.Equal(disc.Id, h.Events.QuestionOnScreen!.Disc);
    }

    // @spec SES-079
    [Fact]
    public void Names_a_two_part_disc_by_its_audio_tracks_album()
    {
        var disc = TestDisc.Both("disc-A");
        var h = SessionHarness.Reading(disc);
        h.NamingBecomes(disc, PartKind.AudioTracks, Names.Confident("Blur", "Parklife"));
        h.NamingBecomes(disc, PartKind.AudioFiles, Names.Confident("Pulp", "Different Class"));

        h.ReadToEnd(disc);

        Assert.Equal("Blur – Parklife is read. Next disc.", h.Events.Notifications.Single().Text);
    }

    // @spec SES-079
    [Fact]
    public void Names_a_disc_without_audio_tracks_by_its_files_album()
    {
        var h = ReadWith(TestDisc.FileDisc("disc-A"), Names.Confident("Pulp", "Different Class"));

        Assert.Equal("Pulp – Different Class is read. Next disc.", h.Events.Notifications.Single().Text);
    }

    // @spec SES-079
    [Fact]
    public void Names_a_disc_whose_track_part_has_no_name_by_its_files_album()
    {
        var disc = TestDisc.Both("disc-A");
        var h = SessionHarness.Reading(disc);
        h.NamingBecomes(disc, PartKind.AudioTracks, Names.NotApplicable);
        h.NamingBecomes(disc, PartKind.AudioFiles, Names.Confident("Pulp", "Different Class"));

        h.ReadToEnd(disc);

        Assert.Equal("Pulp – Different Class is read. Next disc.", h.Events.Notifications.Single().Text);
    }

    // @spec SES-083
    [Fact]
    public void States_how_many_items_were_not_examined_when_the_listing_was_capped()
    {
        var h = ReadWith(TestDisc.FileDisc("disc-A", omitted: 137), Names.Confident());

        Assert.Contains("137", h.Events.Notifications.Single().Text);
        Assert.Contains(h.Shown, l => l.Contains("137"));
    }
}
