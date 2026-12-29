using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>Asking to jump ahead in the track being read, or to skip it.</summary>
public class JumpAndSkipSessionTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static SessionHarness OnTrackOne()
    {
        var h = SessionHarness.Reading(Disc);
        h.Pipeline(p => p.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, 1, null), ReadPass.First, 10));
        return h;
    }

    // @spec SES-360
    [Fact]
    public void They_are_offered_while_a_track_is_being_read_and_not_before_or_after()
    {
        var h = SessionHarness.Reading(Disc);
        Assert.False(h.View.Now!.CanPass);

        h.Pipeline(p => p.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, 1, null), ReadPass.First, 10));
        Assert.True(h.View.Now!.CanPass);

        h.ReadToEnd(Disc);
        Assert.False(h.View.Now!.CanPass);
    }

    // @spec SES-361
    [Fact]
    public void Each_asks_the_pipeline_for_the_track_being_read()
    {
        var h = OnTrackOne();

        h.Act(() => h.Session.JumpAheadAsync(None));
        h.Act(() => h.Session.SkipTrackAsync(None));

        Assert.Equal(new[] { (Disc.Id, 1, PassRequest.Jump), (Disc.Id, 1, PassRequest.Skip) }, h.Rip.Passed);
        Assert.Null(h.View.Now!.PassWaiting);
    }

    // @spec SES-362
    [Fact]
    public void The_request_is_shown_as_waiting_until_it_is_acted_on()
    {
        var h = OnTrackOne();
        var acted = new TaskCompletionSource();
        h.Rip.PassDone = acted.Task;

        h.Act(() => h.Session.JumpAheadAsync(None));
        Assert.Equal(PassRequest.Jump, h.View.Now!.PassWaiting);

        h.Act(() => h.Session.SkipTrackAsync(None));
        h.Act(() => h.Session.JumpAheadAsync(None));
        Assert.Equal(PassRequest.Skip, h.View.Now!.PassWaiting);
        Assert.Equal(2, h.Rip.Passed.Count);

        h.Act(acted.SetResult);
        Assert.Null(h.View.Now!.PassWaiting);
    }

    // @spec SES-363
    [Fact]
    public void A_skipped_track_is_provided_as_skipped()
    {
        var h = OnTrackOne();
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 1 ? i with { State = ItemState.Placed, Skipped = true } : i).ToList(),
            }).ToList(),
        });
        h.Pipeline(p => p.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, 2, null), ReadPass.First, 10));

        Assert.Equal(new[] { true, false }, h.View.Now!.Items.Take(2).Select(i => i.Skipped));
    }
}
