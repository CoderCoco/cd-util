using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class CleaningTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("one");

    private static void Offer(SessionHarness h)
    {
        h.Change(Disc, e => e with { Cleaning = new CleaningAsk(false, Array.Empty<int>(), Array.Empty<int>()) });
        h.Pipeline(events => events.CleaningOffered(Disc.Id));
    }

    // @spec SES-225, SES-226
    [Fact]
    public void A_struggling_disc_is_offered_for_cleaning()
    {
        var h = SessionHarness.Reading(Disc);

        Offer(h);

        Assert.True(h.View.Now!.CleaningOffered);
    }

    // @spec SES-227, SES-228
    [Fact]
    public void Taking_up_the_offer_stops_the_reading_and_ejects_the_disc()
    {
        var h = SessionHarness.Reading(Disc);
        Offer(h);

        h.Act(() => h.Session.EjectToCleanAsync(None));

        Assert.Equal(Disc.Id, Assert.Single(h.Rip.SetAside));
        Assert.Equal(new[] { 2 }, h.View.ToClean!.Unreadable);
        Assert.Contains(h.Events.Notifications, n => n.Text.StartsWith("Please clean", StringComparison.Ordinal));
        Assert.True(h.Drive.Ejects > 0);
    }

    // @spec SES-228
    [Fact]
    public void A_reading_that_ends_for_cleaning_ejects_the_disc_and_says_so_until_one_is_put_in()
    {
        var h = SessionHarness.Reading(Disc);
        h.Change(Disc, e => e with { Cleaning = new CleaningAsk(true, new[] { 1 }, Array.Empty<int>()) });

        h.EndReading(Disc, DiscReadEnd.SetAsideToClean);

        Assert.NotNull(h.View.ToClean);
        Assert.True(h.Drive.Ejects > 0);

        h.TakeOut();
        Assert.NotNull(h.View.ToClean);
        h.Insert(Disc);
        Assert.Null(h.View.ToClean);
    }

    // @spec SES-229
    [Fact]
    public void Turning_the_offer_down_leaves_the_disc_being_read()
    {
        var h = SessionHarness.Reading(Disc);
        Offer(h);

        h.Act(() => h.Session.CarryOnWithoutCleaningAsync(None));

        Assert.False(h.View.Now!.CleaningOffered);
        Assert.Empty(h.Rip.SetAside);
        Assert.Equal(0, h.Drive.Ejects);
    }
}
