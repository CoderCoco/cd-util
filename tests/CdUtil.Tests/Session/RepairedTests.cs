using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>Flagged tracks that match other rips.</summary>
public class RepairedTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static DiscRecordEntry Verdict(DiscRecordEntry e, TrackVerdictKind kind) => e with
    {
        Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i with { Verdict = new TrackVerdict(kind, 7) }).ToList() }).ToList(),
    };

    private static SessionHarness WithFlagged(TrackVerdictKind kind)
    {
        var h = new SessionHarness();
        h.Records.Put(Verdict(
            Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()).Flagged(PartKind.AudioTracks, 0), kind));
        return h.Start();
    }

    // @spec SES-212
    [Theory]
    [InlineData(TrackVerdictKind.Matches, false)]
    [InlineData(TrackVerdictKind.Differs, true)]
    [InlineData(TrackVerdictKind.CannotCompare, true)]
    public void A_flagged_track_needs_checking_unless_it_matches_other_rips(TrackVerdictKind kind, bool needsChecking)
    {
        var h = WithFlagged(kind);

        h.Insert(Disc);

        Assert.Equal(needsChecking, h.Shown.Any(l => l.Contains("need checking")));
        Assert.Equal(needsChecking, h.OfferedActions.Contains(DiscAction.TryThoseAgain));
        Assert.Contains(DiscAction.RipAgain, h.OfferedActions);
    }

    // @spec SES-213, SES-214
    [Fact]
    public void Taking_a_repaired_track_as_sounding_fine_is_recorded_with_the_disc_out()
    {
        var h = WithFlagged(TrackVerdictKind.Matches);
        Assert.False(h.View.Finished.Single().Items[0].SoundsFine);

        h.Act(() => h.Session.SoundsFineAsync(Disc.Id, 1, None));

        Assert.True(h.Records.Get(Disc.Id)!.Parts[0].Items[0].SoundsFine);
        Assert.True(h.View.Finished.Single().Items[0].SoundsFine);
    }

    // @spec SES-213
    [Theory]
    [InlineData(TrackVerdictKind.CannotCompare, 2)]
    [InlineData(TrackVerdictKind.Matches, 2)]
    public void Only_a_repaired_track_can_be_taken_as_sounding_fine(TrackVerdictKind kind, int track)
    {
        var h = WithFlagged(kind);

        h.ActExpectingRefusal(() => h.Session.SoundsFineAsync(Disc.Id, track, None));

        Assert.All(h.Records.Get(Disc.Id)!.Parts[0].Items, i => Assert.False(i.SoundsFine));
    }

    // @spec SES-233, SES-232
    [Fact]
    public void A_damaged_track_can_be_taken_as_sounding_fine_and_is_marked_again()
    {
        var h = WithFlagged(TrackVerdictKind.Differs);
        h.Naming.MarkCalls.Clear();

        h.Act(() => h.Session.SoundsFineAsync(Disc.Id, 1, None));

        Assert.True(h.Records.Get(Disc.Id)!.Parts[0].Items[0].SoundsFine);
        Assert.Equal((Disc.Id, true), Assert.Single(h.Naming.MarkCalls));
    }

    // @spec SES-232
    [Fact]
    public void Finished_discs_are_marked_at_start()
    {
        var h = WithFlagged(TrackVerdictKind.Differs);

        Assert.Contains((Disc.Id, true), h.Naming.MarkCalls);
    }

    // @spec SES-267
    [Fact]
    public void A_track_said_to_sound_fine_no_longer_needs_checking()
    {
        var h = WithFlagged(TrackVerdictKind.Differs);
        h.Act(() => h.Session.SoundsFineAsync(Disc.Id, 1, None));

        h.Insert(Disc);

        Assert.DoesNotContain(h.Shown, l => l.Contains("need checking"));
        Assert.DoesNotContain(DiscAction.TryThoseAgain, h.OfferedActions);
    }

    // @spec SES-266
    [Fact]
    public void Only_a_failed_track_is_saved_again()
    {
        var h = WithFlagged(TrackVerdictKind.Differs);

        h.ActExpectingRefusal(() => h.Session.SaveTrackAgainAsync(Disc.Id, 1, None));

        Assert.Empty(h.Rip.TriedTracks);
    }

    // @spec SES-269
    [Fact]
    public void Taking_it_back_marks_the_track_again()
    {
        var h = WithFlagged(TrackVerdictKind.Differs);
        h.Act(() => h.Session.SoundsFineAsync(Disc.Id, 1, None));
        h.Naming.MarkCalls.Clear();

        h.Act(() => h.Session.UndoSoundsFineAsync(Disc.Id, 1, None));

        Assert.False(h.Records.Get(Disc.Id)!.Parts[0].Items[0].SoundsFine);
        Assert.Equal((Disc.Id, true), Assert.Single(h.Naming.MarkCalls));
    }
}
