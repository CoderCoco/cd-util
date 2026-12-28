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

    private static SessionHarness WithAttempts(int? chosen = null)
    {
        var h = new SessionHarness();
        var record = Verdict(
            Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()).Flagged(PartKind.AudioTracks, 0), TrackVerdictKind.Differs);
        h.Records.Put(record with
        {
            Parts = record.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != 1 ? i : i with
                {
                    Attempts = new[]
                    {
                        new TrackAttempt(1, new[] { new RecoveredRegion(5, 2) }, 30),
                        new TrackAttempt(2, new[] { new RecoveredRegion(5, 2), new RecoveredRegion(9, 1) }, 41),
                    },
                    ChosenAttempt = chosen,
                }).ToList(),
            }).ToList(),
        });
        return h.Start();
    }

    // @spec SES-336
    [Fact]
    public void A_track_shows_the_attempts_kept_for_it_with_their_clips()
    {
        var h = WithAttempts(chosen: 2);

        var item = h.View.Finished.Single().Items[0];

        Assert.Equal(2, item.ChosenAttempt);
        Assert.Equal(new[] { 1, 2 }, item.Attempts.Select(a => a.Number));
        Assert.Equal(41, item.Attempts[1].WordsChanged);
        Assert.Equal(
            new AttemptPlace(new RecoveredRegion(9, 1), "attempt0-1-9.wav", "attempt2-1-9.wav"),
            item.Attempts[1].Places[1]);
        Assert.Empty(h.View.Finished.Single().Items[1].Attempts);
    }

    // @spec SES-337
    [Fact]
    public void Choosing_an_attempt_or_going_back_has_the_pipeline_put_it_in()
    {
        var h = WithAttempts();

        h.Act(() => h.Session.UseAttemptAsync(Disc.Id, 1, 2, None));
        h.ActExpectingRefusal(() => h.Session.UseAttemptAsync(Disc.Id, 1, 3, None));
        h.ActExpectingRefusal(() => h.Session.UseAttemptAsync(Disc.Id, 1, null, None));
        h.ActExpectingRefusal(() => h.Session.UseAttemptAsync(Disc.Id, 2, 1, None));

        Assert.Equal(new[] { (Disc.Id, 1, (int?)2) }, h.Rip.UsedAttempts);

        var back = WithAttempts(chosen: 1);
        back.Act(() => back.Session.UseAttemptAsync(Disc.Id, 1, null, None));
        Assert.Equal(new[] { (Disc.Id, 1, (int?)null) }, back.Rip.UsedAttempts);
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

    // @spec SES-232, DATA-043
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_discs_with_a_marking_pending_are_marked_at_start(bool pending)
    {
        var h = new SessionHarness();
        var entry = Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident());
        h.Records.Put(entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i with { Mark = new DamageMark(0, pending, "") }).ToList(),
            }).ToList(),
        });

        h.Start();

        Assert.Equal(pending, h.Naming.MarkCalls.Contains((Disc.Id, true)));
    }

    // @spec DATA-041
    [Fact]
    public void Turning_labels_off_makes_marked_tracks_pending_once()
    {
        var h = new SessionHarness();
        h.Settings.Current = h.Settings.Current! with { LabelDamagedTracks = false, LabelledAtLastStart = true };
        var entry = Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident());
        h.Records.Put(entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i with
                {
                    Mark = new DamageMark(900, false, Damage.Unrated),
                    LibraryFiles = new[] { new LibraryFile(LibraryTree.Mp3, "a.mp3") },
                }).ToList(),
            }).ToList(),
        });

        h.Start();

        Assert.All(h.Records.Get(Disc.Id)!.Parts.SelectMany(p => p.Items), i => Assert.True(i.Mark!.Pending));
        Assert.False(h.Settings.Current!.LabelledAtLastStart);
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

    private static SessionHarness WithTwoStretches()
    {
        var h = WithFlagged(TrackVerdictKind.Differs);
        var entry = h.Records.Get(Disc.Id)!;
        h.Records.Put(entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != 1 ? i : i with
                {
                    FlaggedRegions = new[]
                    {
                        new FlaggedRegion(FlaggedRegionKind.Disagreement, 100, 800, false),
                        new FlaggedRegion(FlaggedRegionKind.Disagreement, 5000, 800, false),
                    },
                }).ToList(),
            }).ToList(),
        });
        h.Naming.MarkCalls.Clear();
        return h;
    }

    private static DiscItem First(SessionHarness h) => h.Records.Get(Disc.Id)!.Parts[0].Items[0];

    // @spec SES-283, SES-284
    [Fact]
    public void A_track_sounds_fine_once_every_stretch_of_it_does()
    {
        var h = WithTwoStretches();

        h.Act(() => h.Session.HearSectionAsync(Disc.Id, 1, 100, 800, true, None));

        Assert.False(First(h).SoundsFine);
        Assert.Equal(new[] { new HeardSection(100, 800, true) }, First(h).Heard);
        Assert.Equal((Disc.Id, true), Assert.Single(h.Naming.MarkCalls));

        h.Act(() => h.Session.HearSectionAsync(Disc.Id, 1, 5000, 800, true, None));

        Assert.True(First(h).SoundsFine);
    }

    // @spec SES-283, SES-284
    [Fact]
    public void Taking_a_stretch_back_leaves_the_others_said()
    {
        var h = WithTwoStretches();
        h.Act(() => h.Session.HearSectionAsync(Disc.Id, 1, 100, 800, true, None));
        h.Act(() => h.Session.HearSectionAsync(Disc.Id, 1, 5000, 800, true, None));

        h.Act(() => h.Session.HearSectionAsync(Disc.Id, 1, 5000, 800, null, None));

        Assert.False(First(h).SoundsFine);
        Assert.Equal(new[] { new HeardSection(100, 800, true) }, First(h).Heard);
    }

    // @spec SES-269
    [Fact]
    public void Taking_back_a_track_settled_by_its_stretches_takes_them_back()
    {
        var h = WithTwoStretches();
        h.Act(() => h.Session.HearSectionAsync(Disc.Id, 1, 100, 800, true, None));
        h.Act(() => h.Session.HearSectionAsync(Disc.Id, 1, 5000, 800, true, None));

        h.Act(() => h.Session.UndoSoundsFineAsync(Disc.Id, 1, None));

        Assert.False(First(h).SoundsFine);
        Assert.Null(First(h).Heard);
    }
}
