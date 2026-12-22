using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>A pick that fails after its naming question has been closed.</summary>
public class LatePickFailedTests
{
    private const string StillNeedsName = "Couldn't get the album details for this disc. It still needs a name.";

    private static readonly NamingCandidate One = new("release-1", "Blur", "Parklife", 1994, 3);
    private static readonly NamingCandidate Two = new("release-2", "Blur", "Parklife (reissue)", 2012, 3);
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-late-pick");

    /// <summary>A pick from the disc's question, still being fetched.</summary>
    private static (SessionHarness H, TaskCompletionSource<bool> Held) Picking()
    {
        var h = SessionHarness.Reading(Disc);
        h.NamingBecomes(Disc, PartKind.AudioTracks, new PartNaming(NamingStatus.NeedsName, null, new[] { One, Two }, false));
        h.Act(() => h.Session.OpenNamingQuestion(Disc.Id, PartKind.AudioTracks));
        var held = new TaskCompletionSource<bool>();
        h.Naming.HeldPick = held;
        h.Act(() => (Task)h.Session.ChooseAsync(One, CancellationToken.None));
        h.Naming.HeldPick = null;
        return (h, held);
    }

    private static IEnumerable<NotificationRequest> Told(SessionHarness h) =>
        h.Events.Notifications.Where(n => n.Text == StillNeedsName);

    // @spec SES-133
    [Fact]
    public void A_pick_that_fails_after_Later_shows_a_needs_a_name_notification_for_the_disc()
    {
        var (h, held) = Picking();
        h.Act(() => h.Session.Later());
        var before = h.Events.Notifications.Count;

        h.Act(() => held.SetResult(false));

        var told = Assert.Single(h.Events.Notifications.Skip(before));
        Assert.Equal(new NotificationRequest(NotificationKind.NeedsName, StillNeedsName, Disc.Id), told);
        Assert.Null(h.View.OpenQuestion);
    }

    // @spec SES-139
    [Fact]
    public void The_notification_for_a_pick_that_fails_after_Later_plays_the_needs_a_name_sound()
    {
        var (h, held) = Picking();
        h.Act(() => h.Session.Later());
        var before = h.Events.Sounds.Count;

        h.Act(() => held.SetResult(false));

        Assert.Equal(new[] { SoundKind.NeedsName }, h.Events.Sounds.Skip(before));
    }

    // @spec SES-133
    [Fact]
    public void A_pick_that_succeeds_after_Later_shows_no_such_notification()
    {
        var (h, held) = Picking();
        h.Act(() => h.Session.Later());

        h.Act(() => held.SetResult(true));

        Assert.Empty(Told(h));
    }

    // @spec SES-133
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void No_notification_when_the_person_has_since_given_another_answer_for_the_part(bool picked)
    {
        var (h, held) = Picking();
        h.Act(() => h.Session.Later());
        h.Act(() => h.Session.OpenNamingQuestion(Disc.Id, PartKind.AudioTracks));
        if (picked)
        {
            h.Act(() => (Task)h.Session.ChooseAsync(Two, CancellationToken.None));
        }
        else
        {
            h.Act(() => h.Session.UseThisNameAnywayAsync("Parklife", "Blur", CancellationToken.None));
        }

        h.Act(() => held.SetResult(false));

        Assert.Empty(Told(h));
    }

    // @spec SES-133
    [Fact]
    public void No_notification_when_a_retried_lookup_has_since_named_the_part()
    {
        var (h, held) = Picking();
        h.Act(() => h.Session.Later());
        h.NamingBecomes(Disc, PartKind.AudioTracks, Names.Confident());

        h.Act(() => held.SetResult(false));

        Assert.Empty(Told(h));
    }

    // @spec SES-137
    [Theory]
    [InlineData(NamingStatus.Confident, NamingSource.OnDiscText)]
    [InlineData(NamingStatus.ByPerson, NamingSource.Online)]
    public void No_notification_when_the_disc_has_been_given_a_name_by_another_route(NamingStatus status, NamingSource source)
    {
        var (h, held) = Picking();
        h.Act(() => h.Session.Later());
        h.NamingBecomes(Disc, PartKind.AudioTracks, Names.Confident(source: source) with { Status = status });

        h.Act(() => held.SetResult(false));

        Assert.Empty(Told(h));
    }

    // @spec SES-138
    [Fact]
    public void The_notification_is_not_shown_again_while_the_disc_still_needs_a_name()
    {
        var (h, held) = Picking();
        h.Act(() => h.Session.Later());
        h.Act(() => held.SetResult(false));

        var again = new TaskCompletionSource<bool>();
        h.Act(() => h.Session.OpenNamingQuestion(Disc.Id, PartKind.AudioTracks));
        h.Naming.HeldPick = again;
        h.Act(() => (Task)h.Session.ChooseAsync(Two, CancellationToken.None));
        h.Act(() => h.Session.Later());
        h.Act(() => again.SetResult(false));

        Assert.Single(Told(h));
    }
}
