using CdUtil.Core.Contracts;
using CdUtil.Tests.DiscHandlers.Fakes;

namespace CdUtil.Tests.DiscHandlers;

public class PresenceGuardTests
{
    private static readonly TimeSpan FiveSeconds = TimeSpan.FromSeconds(5);

    private static FakeDisc Unanswering()
    {
        var disc = Discs.ExampleAudioCd();
        disc.TocFailure = new DriveFailure(DriveFailureKind.Unresponsive, 121, DriveProbeResult.HealthCheckFailed);
        return disc;
    }

    // @spec DISC-050
    [Fact]
    public void Returns_when_the_same_disc_is_back_and_answering() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Eject();
        var wait = p.Wait();
        await TestLoop.SettleAsync();
        Assert.False(wait.IsCompleted);

        _ = p.Offer(Discs.ExampleAudioCd());

        Assert.Equal(PresenceOutcome.Returned, await p.Harness.Until(wait));
        Assert.NotEmpty(p.Drive.CallsOf("CheckHealth"));
    });

    // @spec DISC-051
    [Fact]
    public void Is_superseded_after_two_agreeing_readings_of_another_disc_5_seconds_apart() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Eject();
        var wait = p.Wait();
        await TestLoop.SettleAsync();
        var inserted = p.Clock.Now;

        _ = p.Offer(Discs.OtherAudioCd());
        var outcome = await p.Harness.Until(wait);

        Assert.Equal(PresenceOutcome.Superseded, outcome);
        Assert.True(p.Clock.Now - inserted >= FiveSeconds);
        var readings = p.Drive.CallsOf("ReadToc").Where(c => c.At >= inserted).Select(c => c.At).Distinct().ToList();
        Assert.True(readings.Count >= 2);
        Assert.Equal(FiveSeconds, readings[^1] - readings[^2]);
    });

    // @spec DISC-051
    [Fact]
    public void Readings_that_disagree_do_not_supersede() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Eject();
        var wait = p.Wait();
        await TestLoop.SettleAsync();
        var inserted = p.Clock.Now;
        _ = p.Offer(Discs.OtherAudioCd());
        await TestLoop.SettleAsync();
        await p.Harness.UntilAsync(() => p.Drive.CallsOf("ReadToc").Any(c => c.At >= inserted));
        var swapped = p.Clock.Now;
        p.Drive.Media = Discs.ThirdAudioCd();

        await p.Clock.AdvanceAsync(FiveSeconds);
        Assert.False(wait.IsCompleted);

        Assert.Equal(PresenceOutcome.Superseded, await p.Harness.Until(wait));
        Assert.True(p.Clock.Now - swapped >= FiveSeconds + FiveSeconds);
    });

    // @spec DISC-052
    [Fact]
    public void A_superseding_disc_is_announced_as_newly_arrived() => TestLoop.Run(async () =>
    {
        var other = await Harness.IdentityOfAsync(Discs.OtherAudioCd());
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Eject();
        var wait = p.Wait();
        _ = p.Offer(Discs.OtherAudioCd());
        Assert.Equal(PresenceOutcome.Superseded, await p.Harness.Until(wait));

        p.Handler.Reading.SetResult(new PartReadResult(PartReadEnd.Superseded, null));
        await p.Harness.UntilAsync(() => p.NewDiscs.Count > 0);

        Assert.Equal(other, Assert.Single(p.NewDiscs).Identity);
    });

    // @spec DISC-053
    [Fact]
    public void Is_cancelled_when_the_app_begins_closing() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Eject();
        var wait = p.Wait();
        await TestLoop.SettleAsync();

        p.Closing.Cancel();

        Assert.Equal(PresenceOutcome.Cancelled, await p.Harness.Until(wait));
    });

    // @spec DISC-054
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Waits_without_limit_while_the_drive_is_absent_or_empty(bool driveLost) => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        if (driveLost) p.Harness.Drives.LoseDrive(p.Drive);
        else p.Eject();
        var wait = p.Wait();

        await p.Clock.AdvanceAsync(TimeSpan.FromHours(2));
        Assert.False(wait.IsCompleted);

        if (driveLost)
        {
            p.Harness.Drives.ReattachDrive(p.Drive);
            _ = p.Service.MediaArrivedAsync(Harness.Key, p.Clock.Now, CancellationToken.None);
        }
        else
        {
            _ = p.Offer(Discs.ExampleAudioCd());
        }

        Assert.Equal(PresenceOutcome.Returned, await p.Harness.Until(wait));
    });

    // @spec DISC-055
    [Fact]
    public void Retries_an_unreadable_identity_every_5_seconds() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        var disc = Unanswering();
        p.Drive.Media = disc;
        var start = p.Clock.Now;
        var wait = p.Wait();

        await p.Clock.AdvanceAsync(TimeSpan.FromSeconds(30));

        var tries = p.Drive.CallsOf("ReadToc", "CheckHealth").Where(c => c.At >= start).Select(c => c.At).Distinct().ToList();
        Assert.True(tries.Count >= 6);
        Assert.All(tries.Zip(tries.Skip(1)), pair => Assert.Equal(FiveSeconds, pair.Second - pair.First));

        disc.TocFailure = null;
        Assert.Equal(PresenceOutcome.Returned, await p.Harness.Until(wait));
    });

    // @spec DISC-056
    [Fact]
    public void Gives_up_after_3_minutes_of_unreadable_media() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Drive.Media = Unanswering();
        var wait = p.Wait();

        await p.Clock.AdvanceAsync(TimeSpan.FromSeconds(174));
        Assert.False(wait.IsCompleted);
        await p.Clock.AdvanceAsync(TimeSpan.FromSeconds(12));

        Assert.True(wait.IsCompleted);
        Assert.Equal(PresenceOutcome.GaveUp, await wait);
    });

    // @spec DISC-056
    [Fact]
    public void The_3_minutes_start_again_after_the_drive_was_empty() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Drive.Media = Unanswering();
        var wait = p.Wait();
        await p.Clock.AdvanceAsync(TimeSpan.FromMinutes(2));
        p.Eject();
        await p.Clock.AdvanceAsync(TimeSpan.FromMinutes(10));

        _ = p.Offer(Unanswering());
        await p.Clock.AdvanceAsync(TimeSpan.FromMinutes(2));
        Assert.False(wait.IsCompleted);

        Assert.Equal(PresenceOutcome.GaveUp, await p.Harness.Until(wait, TimeSpan.FromSeconds(70)));
    });

    // @spec DISC-057
    [Fact]
    public void Media_arriving_during_a_wait_is_taken_by_the_guard_not_treated_as_new() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Eject();
        var wait = p.Wait();
        await TestLoop.SettleAsync();

        var arrived = await p.Harness.Until(p.Offer(Discs.ExampleAudioCd()));

        Assert.Null(arrived);
        Assert.Equal(PresenceOutcome.Returned, await p.Harness.Until(wait));
        Assert.Empty(p.NewDiscs);
    });

    // @spec DISC-058
    [Fact]
    public void After_giving_up_the_media_in_the_drive_is_announced_as_newly_arrived() => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Drive.Media = Unanswering();
        Assert.Equal(PresenceOutcome.GaveUp, await p.Harness.Until(p.Wait()));

        p.Handler.Reading.SetResult(new PartReadResult(PartReadEnd.GaveUp, null));
        await p.Harness.UntilAsync(() => p.NewDiscs.Count > 0);

        var arrived = Assert.Single(p.NewDiscs);
        Assert.Null(arrived.Identity);
        Assert.Equal(GatherStatus.Failed, arrived.Description.TableOfContents.Status);
    });

    // @spec DISC-059
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lost_drive_or_removed_disc_reaches_a_paused_handler_as_a_drop(bool driveLost) => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        var drops = 0;
        p.Guard.Dropped += (_, _) => drops++;

        if (driveLost) p.Harness.Drives.LoseDrive(p.Drive);
        else p.Eject();
        await TestLoop.SettleAsync();

        Assert.Equal(1, drops);
        Assert.Empty(p.Drive.CallsOf("ReadAudio", "ReadFile"));
    });

    // @spec DISC-060
    [Theory]
    [InlineData("same", true)]
    [InlineData("different", false)]
    [InlineData("unreadable", false)]
    public void Confirms_the_disc_before_reading_resumes(string inDrive, bool confirmed) => TestLoop.Run(async () =>
    {
        var p = await Processing.StartAsync(Discs.ExampleAudioCd());
        p.Drive.Media = inDrive switch
        {
            "same" => Discs.ExampleAudioCd(),
            "different" => Discs.OtherAudioCd(),
            _ => Unanswering(),
        };

        var result = await p.Harness.Until(p.Guard.ConfirmDiscAsync(CancellationToken.None));

        Assert.Equal(confirmed, result);
    });
}
