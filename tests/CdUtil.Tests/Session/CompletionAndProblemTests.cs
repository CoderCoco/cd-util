using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class CompletionAndProblemTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static SessionHarness Read(TestDisc disc)
    {
        var h = SessionHarness.Reading(disc);
        h.Named(disc);
        h.ReadToEnd(disc);
        h.TakeOut();
        return h;
    }

    // @spec SES-080
    [Fact]
    public void A_disc_with_everything_placed_becomes_finished_without_a_sound()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = Read(disc);

        h.CompleteDisc(disc);

        Assert.Equal(disc.Id, Assert.Single(h.View.Finished).Disc);
        Assert.Empty(h.View.Finishing);
        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
        Assert.Empty(h.View.Problems);
    }

    // @spec SES-081
    [Fact]
    public void A_disc_with_failed_items_is_a_problem_naming_the_album_and_count_with_Try_again()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = Read(disc);

        h.CompleteDisc(disc, failed: 2);

        var problem = Assert.Single(h.View.Problems);
        Assert.Equal(disc.Id, problem.Disc);
        Assert.Contains("Parklife", problem.Reason);
        Assert.Contains("2", problem.Reason);
        Assert.True(problem.CanTryAgain);
        Assert.Equal(new[] { SoundKind.Done, SoundKind.Problem }, h.Events.Sounds);
        Assert.Equal(problem.Reason, h.Events.Notifications.Last().Text);
    }

    // @spec SES-082
    [Theory]
    [InlineData(PartKind.AudioTracks)]
    [InlineData(PartKind.AudioFiles)]
    public void Try_again_reruns_encoding_and_placement_without_the_disc(PartKind kind)
    {
        var disc = kind == PartKind.AudioTracks ? TestDisc.AudioCd("disc-A") : TestDisc.FileDisc("disc-A");
        var h = Read(disc);
        h.CompleteDisc(disc, failed: 1);

        h.Act(() => h.Session.TryAgainAsync(disc.Id, None));

        var reader = kind == PartKind.AudioTracks ? h.Rip.TriedAgain : h.Copy.TriedAgain;
        Assert.Equal(disc.Id, Assert.Single(reader));
        Assert.Single(h.Handlers.ProcessCalls);
    }

    // @spec SES-084
    [Fact]
    public void Try_again_that_leaves_nothing_failed_clears_the_problem()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = Read(disc);
        h.CompleteDisc(disc, failed: 1);
        h.Rip.HoldTryAgain = true;
        h.Act(() => h.Session.TryAgainAsync(disc.Id, None));

        h.Change(disc, e => e.Move(ItemState.Failed, ItemState.Placed));
        h.Raise(() => h.Rip.FinishTryAgain());
        h.Raise(() => h.Handlers.RaiseDiscComplete(disc.Id));

        Assert.Empty(h.View.Problems);
        Assert.Null(h.Records.Get(disc.Id)!.Problem);
    }

    // @spec SES-090
    [Fact]
    public void Listing_a_disc_with_no_record_does_each_step_exactly_once()
    {
        var h = SessionHarness.Started();

        h.Insert(TestDisc.Unclaimed("disc-X", "Unrecognised disc layout"));

        Assert.Equal("Unrecognised disc layout", Assert.Single(h.Diagnostics.Reports).Reason);
        var entry = Assert.Single(h.Records.ProblemEntries);
        Assert.Equal("Unrecognised disc layout", entry.Reason);
        Assert.Equal(h.Diagnostics.ReportPaths.Single(), entry.ReportPath);
        Assert.Equal(new[] { SoundKind.Problem }, h.Events.Sounds);
        Assert.Equal("Unrecognised disc layout", Assert.Single(h.Events.Notifications).Text);
        Assert.Equal(1, h.Drive.Ejects);
        Assert.Single(h.View.Problems);
    }

    // @spec SES-090
    [Fact]
    public void Listing_a_recorded_disc_records_the_reason_and_report_on_its_entry()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);

        h.EndReading(disc, DiscReadEnd.Problem, "Could not write the working file");

        var problem = h.Records.Get(disc.Id)!.Problem!;
        Assert.Equal("Could not write the working file", problem.Reason);
        Assert.Equal(h.Diagnostics.ReportPaths.Single(), problem.ReportPath);
        Assert.Equal(new[] { SoundKind.Problem }, h.Events.Sounds);
        Assert.Single(h.Events.Notifications);
        Assert.Equal(1, h.Drive.Ejects);
        Assert.Single(h.View.Problems);
    }

    // @spec SES-090
    [Fact]
    public void Listing_a_disc_that_is_no_longer_in_the_drive_leaves_the_tray_alone()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = Read(disc);
        var ejects = h.Drive.Ejects;

        h.CompleteDisc(disc, failed: 1);

        Assert.Single(h.Diagnostics.Reports);
        Assert.Equal(ejects, h.Drive.Ejects);
    }

    // @spec SES-091
    [Fact]
    public void A_disc_the_drive_gave_up_on_is_a_problem_and_stays_reading()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        h.Change(disc, e => e.Items(PartKind.AudioTracks, ItemState.Read, ItemState.Reading, ItemState.Pending));

        h.EndReading(disc, DiscReadEnd.GaveUp);

        Assert.Equal(disc.Id, Assert.Single(h.View.Problems).Disc);
        var entry = h.Records.Get(disc.Id)!;
        Assert.Equal(DiscState.Reading, entry.State);
        Assert.Equal(ItemState.Read, entry.States()[0]);
        Assert.Empty(h.Working.Deleted);
    }

    // @spec SES-092
    [Fact]
    public void A_disc_whose_handler_stopped_with_an_error_is_listed_as_a_problem()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);

        h.EndReading(disc, DiscReadEnd.Problem, "Could not write the working file");

        var problem = Assert.Single(h.View.Problems);
        Assert.Equal(disc.Id, problem.Disc);
        Assert.Equal("Could not write the working file", problem.Reason);
    }

    // @spec SES-093
    [Fact]
    public void Listing_a_disc_again_replaces_its_problem_entry()
    {
        var h = SessionHarness.Started();
        h.Insert(TestDisc.Unclaimed("disc-X", "Unrecognised disc layout"));
        h.TakeOut();

        h.Insert(TestDisc.Unclaimed("disc-X", "No music found on this disc"));

        Assert.Equal("No music found on this disc", Assert.Single(h.View.Problems).Reason);
        Assert.Single(h.Records.ProblemEntries);
    }
}
