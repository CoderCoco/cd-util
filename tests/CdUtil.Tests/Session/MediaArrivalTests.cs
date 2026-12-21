using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class MediaArrivalTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static SessionHarness StartedWithRecord(TestDisc disc, Func<DiscRecordEntry, DiscRecordEntry> change)
    {
        var h = new SessionHarness();
        h.Records.Put(change(disc.Record()));
        return h.Start();
    }

    private static DiscRecordEntry FinishedAndNamed(DiscRecordEntry e) =>
        e.AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident());

    // @spec SES-020
    [Fact]
    public void Has_only_one_disc_being_read_when_another_disc_replaces_the_one_being_read()
    {
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = SessionHarness.Reading(first);
        h.TakeOut();

        h.PlaceInDrive(second);
        h.EndReading(first, DiscReadEnd.Superseded);
        h.Raise(() => h.Handlers.RaiseNewDiscArrived(second.Arrived));

        Assert.Equal(second.Id, h.Handlers.ProcessCalls.Last().Disc);
        Assert.Equal(1, h.Handlers.MaxRunningAtOnce);
        Assert.Equal(second.Id, h.View.Now!.Disc);
    }

    // @spec SES-021
    [Fact]
    public void A_disc_already_read_finishes_while_the_next_disc_is_being_read()
    {
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = SessionHarness.Reading(first);
        h.Named(first);
        h.ReadToEnd(first);
        h.TakeOut();
        h.Insert(second);

        h.CompleteDisc(first);

        Assert.Contains(h.View.Finished, f => f.Disc == first.Id);
        Assert.False(h.Handlers.RunningFor(second.Id)!.Token.IsCancellationRequested);
        Assert.True(h.View.DiscBeingRead);
    }

    // @spec SES-030
    [Fact]
    public void A_disc_never_seen_is_checked_for_room_then_recorded_then_started()
    {
        var h = SessionHarness.Started();

        h.Insert(TestDisc.AudioCd("disc-A"));

        var check = h.Log.IndexOf("Library.CheckRoom");
        var create = h.Log.IndexOf("Records.Create:disc-A");
        var process = h.Log.IndexOf("Handlers.Process:disc-A:Normal");
        Assert.True(check >= 0 && create > check && process > create, string.Join(", ", h.Log));
    }

    // @spec SES-031
    [Fact]
    public void A_disc_recorded_as_reading_is_resumed_and_loses_its_problem_and_set_aside_mark()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = StartedWithRecord(disc, e => e with
        {
            SetAside = true,
            Problem = new DiscProblem("The drive gave up", e.FirstInserted, @"C:\LocalData\reports\old.txt"),
        });
        Assert.Single(h.View.Problems);

        h.Insert(disc);

        Assert.Equal(disc.Id, h.Handlers.ProcessCalls.Single().Disc);
        Assert.Equal(ReadMode.Normal, h.Handlers.ProcessCalls.Single().Mode);
        Assert.Empty(h.Records.Created);
        Assert.Null(h.Records.Get(disc.Id)!.Problem);
        Assert.False(h.Records.Get(disc.Id)!.SetAside);
        Assert.Empty(h.View.Problems);
    }

    // @spec SES-032
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void A_disc_already_read_is_not_read_and_the_tray_opens_if_eject_is_on(bool eject, int expectedEjects)
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Settings.Current = h.Settings.Current! with { EjectWhenRead = eject };
        h.Records.Put(disc.Record().AllItems(ItemState.Read).NamingOfAllParts(Names.Confident()));
        h.Start();

        h.Insert(disc);

        Assert.Contains("Already read, finishing files", h.Shown);
        Assert.Empty(h.Handlers.ProcessCalls);
        Assert.Equal(expectedEjects, h.Drive.Ejects);
    }

    // @spec SES-033
    [Fact]
    public void A_finished_disc_with_nothing_to_check_shows_when_it_was_ripped_and_offers_Rip_again()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = StartedWithRecord(disc, FinishedAndNamed);

        h.Insert(disc);

        var message = Assert.Single(h.Shown, l => l.StartsWith("Already ripped on "));
        Assert.DoesNotContain("need checking", message);
        Assert.Equal(new[] { DiscAction.RipAgain }, h.OfferedActions);
        Assert.Equal(0, h.Drive.Ejects);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-128
    [Fact]
    public void Writes_the_date_in_the_message_in_the_system_short_date_format()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = StartedWithRecord(disc, FinishedAndNamed);

        h.Insert(disc);

        var message = Assert.Single(h.Shown, l => l.StartsWith("Already ripped on "));
        Assert.Contains(new DateTime(2026, 3, 1).ToString("d"), message);
    }

    // @spec SES-034
    [Fact]
    public void A_finished_disc_with_flagged_and_unreadable_tracks_says_how_many_need_checking()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = StartedWithRecord(disc, e => FinishedAndNamed(e)
            .Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Placed, ItemState.Unreadable)
            .Flagged(PartKind.AudioTracks, 0));

        h.Insert(disc);

        Assert.Single(h.Shown, l => l.StartsWith("Already ripped on ") && l.Contains(" — 2 need checking"));
        Assert.Contains(DiscAction.TryThoseAgain, h.OfferedActions);
        Assert.Contains(DiscAction.RipAgain, h.OfferedActions);
        Assert.Equal(0, h.Drive.Ejects);
    }

    // @spec SES-043
    [Fact]
    public void A_finished_disc_with_failed_tracks_says_how_many_could_not_be_saved_and_offers_Try_again()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = StartedWithRecord(disc, e => FinishedAndNamed(e)
            .Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Failed, ItemState.Failed));

        h.Insert(disc);

        Assert.Contains(h.Shown, l => l.Contains("2 could not be saved"));
        Assert.Contains(h.Shown, l => l.Contains("Already ripped on "));
        Assert.Contains(DiscAction.TryAgain, h.OfferedActions);
    }

    private static SessionHarness AwaitingDiscWithHeldRetry(TestDisc disc)
    {
        var h = StartedWithRecord(disc, e => e.AllItems(ItemState.Placed).NamingOfAllParts(Names.Awaiting));
        h.Naming.HoldRetries = true;
        h.Insert(disc);
        return h;
    }

    // @spec SES-035
    [Fact]
    public void A_disc_with_an_unanswered_lookup_has_it_retried_and_shows_that_it_is_being_looked_up()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = AwaitingDiscWithHeldRetry(disc);

        Assert.Contains((RetryTrigger.DiscInserted, (DiscIdentity?)disc.Id), h.Naming.RetryCalls);
        Assert.Contains("Looking this disc up", h.Shown);
        h.Advance(TimeSpan.FromSeconds(9));
        Assert.Contains("Looking this disc up", h.Shown);
        Assert.Empty(h.Events.OpenedQuestions);
    }

    // @spec SES-035
    [Fact]
    public void Once_the_retried_lookup_answers_the_disc_is_shown_as_already_ripped()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = AwaitingDiscWithHeldRetry(disc);

        h.Advance(TimeSpan.FromSeconds(3));
        h.Named(disc);
        h.Raise(() => h.Naming.FinishRetries());

        Assert.DoesNotContain("Looking this disc up", h.Shown);
        Assert.Contains(h.Shown, l => l.StartsWith("Already ripped on "));
        Assert.Null(h.Events.QuestionOnScreen);
    }

    // @spec SES-044
    [Fact]
    public void A_retried_lookup_with_no_answer_after_10_seconds_opens_the_could_not_look_up_question()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = AwaitingDiscWithHeldRetry(disc);

        h.Advance(TimeSpan.FromSeconds(10));

        var question = h.Events.QuestionOnScreen!;
        Assert.Equal(disc.Id, question.Disc);
        Assert.True(question.CouldNotLookUp);
        Assert.Equal(NamingStatus.AwaitingAnswer, h.Records.Get(disc.Id)!.NamingOf(PartKind.AudioTracks).Status);
    }

    // @spec SES-036
    [Fact]
    public void A_finished_disc_that_needs_a_name_opens_the_question_as_well_as_showing_it_was_ripped()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = StartedWithRecord(disc, e => e.AllItems(ItemState.Placed).NamingOfAllParts(Names.NeedsName()));

        h.Insert(disc);

        Assert.Equal(disc.Id, h.Events.QuestionOnScreen!.Disc);
        Assert.Equal(PartKind.AudioTracks, h.Events.QuestionOnScreen!.Part);
        Assert.Contains(h.Shown, l => l.StartsWith("Already ripped on "));
        Assert.Contains(DiscAction.RipAgain, h.OfferedActions);
    }

    // @spec SES-036
    [Fact]
    public void A_read_disc_that_needs_a_name_opens_the_question_as_well_as_showing_it_is_finishing()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = StartedWithRecord(disc, e => e.AllItems(ItemState.Read).NamingOfAllParts(Names.NeedsName()));

        h.Insert(disc);

        Assert.Equal(disc.Id, h.Events.QuestionOnScreen!.Disc);
        Assert.Contains("Already read, finishing files", h.Shown);
    }

    // @spec SES-037
    [Fact]
    public void A_disc_listed_as_a_problem_that_a_handler_now_claims_is_treated_as_never_seen()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.ProblemEntries.Add(new ProblemEntry(h.Clock.Now, "Unrecognised disc layout", null, disc.Id));
        h.Start();
        Assert.Single(h.View.Problems);

        h.Insert(disc);

        Assert.Single(h.Handlers.MediaArrivedCalls);
        Assert.Equal(disc.Id, h.Records.Created.Single().Identity);
        Assert.Equal(disc.Id, h.Handlers.ProcessCalls.Single().Disc);
        Assert.Empty(h.Records.ProblemEntries);
        Assert.Empty(h.View.Problems);
    }

    // @spec SES-038
    [Fact]
    public void A_disc_recorded_by_a_newer_version_is_listed_as_a_problem_and_not_processed()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Started();
        h.Records.FromNewerVersion.Add(disc.Id);

        h.Insert(disc);

        Assert.Equal(disc.Id, Assert.Single(h.View.Problems).Disc);
        Assert.Empty(h.Records.Created);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-039
    [Theory]
    [InlineData("disc-X")]
    [InlineData(null)]
    public void A_disc_no_handler_claims_is_listed_as_a_problem_with_no_record(string? identity)
    {
        var h = SessionHarness.Started();

        h.Insert(TestDisc.Unclaimed(identity, "No music found on this disc"));

        Assert.Equal("No music found on this disc", Assert.Single(h.View.Problems).Reason);
        Assert.Empty(h.Records.Created);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-039
    [Fact]
    public void A_claimed_disc_with_no_identity_is_listed_as_a_problem_with_no_record()
    {
        var h = SessionHarness.Started();
        var claimed = TestDisc.AudioCd("disc-A").Arrived with { Identity = null };
        h.Handlers.InDrive = claimed;
        h.Drives.SetMedia(SessionHarness.DriveK, true);

        h.Raise(() => h.Drives.RaiseMediaArrived(SessionHarness.DriveK, SessionHarness.DriveLetter));

        Assert.Single(h.View.Problems);
        Assert.Empty(h.Records.Created);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-040
    [Fact]
    public void A_disc_already_in_the_drive_when_the_app_starts_is_processed()
    {
        var h = new SessionHarness();
        h.PlaceInDrive(TestDisc.AudioCd("disc-A"));

        h.Start();

        Assert.Equal("disc-A", h.Handlers.ProcessCalls.Single().Disc.Value);
    }

    // @spec SES-040
    [Fact]
    public void A_disc_already_in_the_drive_when_setup_completes_is_processed()
    {
        var h = new SessionHarness().FirstRun();
        h.PlaceInDrive(TestDisc.AudioCd("disc-A"));
        h.Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));
        h.Act(() => h.Session.ConfirmSetupAsync(None));

        Assert.Equal("disc-A", h.Handlers.ProcessCalls.Single().Disc.Value);
    }
}
