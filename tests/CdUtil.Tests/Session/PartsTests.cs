using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>Parts the person marks to be heard, and best guesses put into parts.</summary>
public class PartsTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static FlaggedRegion Voted(int start, int length) => new(FlaggedRegionKind.Disagreement, start, length, false);

    /// <summary>Track 1 differs and is flagged at 1000 unless <paramref name="change"/> says otherwise.</summary>
    private static SessionHarness Finished(Func<DiscItem, DiscItem>? change = null)
    {
        var h = new SessionHarness();
        var entry = Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident());
        h.Records.Put(entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != 1 ? i : (change ?? (x => x))(i with
                {
                    Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
                    FlaggedRegions = new[] { Voted(1000, 100) },
                })).ToList(),
            }).ToList(),
        });
        h.Start();
        return h;
    }

    private static DiscItem First(SessionHarness h) => h.Records.Get(Disc.Id)!.Parts[0].Items[0];

    private static Task Mark(SessionHarness h, int start, int length) =>
        h.Act(() => h.Session.MarkPartAsync(Disc.Id, 1, start, length, None));

    // @spec SES-346, SES-351
    [Fact]
    public void A_part_is_marked_where_it_overlaps_no_section_of_a_track_not_proven()
    {
        var h = Finished();

        Mark(h, 3000, 50);

        Assert.Equal(new[] { new MarkedPart(3000, 50) }, First(h).MarkedParts);
        Assert.Equal(new[] { new TrackStretch(3000, 50) }, h.View.Finished.Single().Items[0].MarkedParts);

        foreach (var (start, length) in new[] { (1050, 100), (3040, 20), (-5, 10), (0, 0) })
            h.ActExpectingRefusal(() => h.Session.MarkPartAsync(Disc.Id, 1, start, length, None));
        var proven = Finished(i => i with { Verdict = new TrackVerdict(TrackVerdictKind.Matches, 8), FlaggedRegions = Array.Empty<FlaggedRegion>() });
        proven.ActExpectingRefusal(() => proven.Session.MarkPartAsync(Disc.Id, 1, 3000, 50, None));

        Assert.Single(First(h).MarkedParts!);
        Assert.Null(First(proven).MarkedParts);
    }

    // @spec SES-347
    [Fact]
    public void A_marked_part_is_rated_like_a_section_without_settling_the_track()
    {
        var h = Finished(i => i with { FlaggedRegions = Array.Empty<FlaggedRegion>() });
        Mark(h, 3000, 50);

        h.Act(() => h.Session.RateSectionAsync(Disc.Id, 1, 3000, 50, 1, None));
        Assert.Equal(new[] { HeardSection.Rated(3000, 50, 1) }, First(h).Heard);
        Assert.False(First(h).SoundsFine);

        h.Act(() => h.Session.RateSectionAsync(Disc.Id, 1, 3000, 50, 4, None));
        Assert.Equal(Damage.Damaged, Damage.Of(First(h)).Label);
    }

    // @spec SES-347
    [Fact]
    public void Rating_the_whole_track_leaves_what_was_said_of_a_marked_part()
    {
        var h = Finished(i => i with { FlaggedRegions = Array.Empty<FlaggedRegion>(), MarkedParts = new[] { new MarkedPart(3000, 50) } });
        var length = Disc.Record().Description.TableOfContents.Value!.Tracks[0].LengthSectors;

        h.Act(() => h.Session.RateSectionAsync(Disc.Id, 1, 3000, 50, 3, None));
        h.Act(() => h.Session.RateSectionAsync(Disc.Id, 1, 0, length, 1, None));

        Assert.Equal(new[] { HeardSection.Rated(3000, 50, 3), HeardSection.Rated(0, length, 1) }, First(h).Heard);
        Assert.False(First(h).SoundsFine);
    }

    // @spec SES-348
    [Fact]
    public void Removing_a_marked_part_takes_its_guess_out_and_drops_what_was_said_of_it()
    {
        var h = Finished(i => i with
        {
            MarkedParts = new[] { new MarkedPart(3000, 50) },
            Guesses = new[] { new PartGuess(3000, 50, 4) },
            Heard = new[] { HeardSection.Rated(3000, 50, 3) },
        });

        h.Act(() => h.Session.RemovePartAsync(Disc.Id, 1, 3000, 50, None));

        Assert.Equal(new[] { (Disc.Id, 1, new TrackStretch(3000, 50)) }, h.Rip.TakenOut);
        Assert.Null(First(h).MarkedParts);
        Assert.Null(First(h).Heard);
    }

    // @spec SES-349, SES-351, SES-353
    [Fact]
    public void A_guess_is_asked_of_the_pipeline_for_a_section_and_its_answer_is_passed_back()
    {
        var h = Finished(i => i with { MarkedParts = new[] { new MarkedPart(3000, 50) } });

        var flagged = (Task<int?>)h.Act((Func<Task>)(() => h.Session.GuessAsync(Disc.Id, 1, 900, 300, GuessKind.Best, None)));
        Assert.Equal(new[] { new TrackStretch(900, 300) }, h.View.Finished.Single().Items[0].Guessing);
        h.Act(() => h.Rip.GuessAnswer.SetResult(0));

        Assert.Equal(0, flagged.Result);
        Assert.Empty(h.View.Finished.Single().Items[0].Guessing);
        h.Rip.GuessAnswer = new TaskCompletionSource<int?>(); h.Rip.GuessAnswer.SetResult(7);
        Assert.Equal(7, h.Act(() => h.Session.GuessAsync(Disc.Id, 1, 3000, 50, GuessKind.Best, None)));
        Assert.Equal(
            new[] { (Disc.Id, 1, new TrackStretch(900, 300), false), (Disc.Id, 1, new TrackStretch(3000, 50), true) },
            h.Rip.Guessed);
    }

    // @spec SES-349
    [Fact]
    public void No_guess_is_asked_for_audio_proven_or_chosen_by_ear_or_outside_every_section()
    {
        var rebuilt = Finished(i => i with
        {
            Rebuilt = new RebuiltInfo(3, 4, new[] { new RecoveredRegion(1000, 10) }, 0.99),
        });
        rebuilt.ActExpectingRefusal(() => rebuilt.Session.GuessAsync(Disc.Id, 1, 900, 300, GuessKind.Best, None));
        var chosen = Finished(i => i with { Attempts = new[] { new TrackAttempt(1, new[] { new RecoveredRegion(1, 1) }, 1) }, ChosenAttempt = 1 });
        chosen.ActExpectingRefusal(() => chosen.Session.GuessAsync(Disc.Id, 1, 900, 300, GuessKind.Best, None));
        var plain = Finished();
        plain.ActExpectingRefusal(() => plain.Session.GuessAsync(Disc.Id, 1, 5000, 30, GuessKind.Best, None));

        Assert.Empty(rebuilt.Rip.Guessed.Concat(chosen.Rip.Guessed).Concat(plain.Rip.Guessed));
    }

    // @spec SES-350, SES-351
    [Fact]
    public void A_guess_is_taken_out_through_the_pipeline_and_shown_with_its_clip_as_read()
    {
        var h = Finished(i => i with { Guesses = new[] { new PartGuess(900, 300, 4) } });

        Assert.Equal(
            new[] { new GuessView(new TrackStretch(900, 300), "guess-1-900.wav") },
            h.View.Finished.Single().Items[0].Guesses);
        h.Act(() => h.Session.TakeOutGuessAsync(Disc.Id, 1, 900, 300, None));

        Assert.Equal(new[] { (Disc.Id, 1, new TrackStretch(900, 300)) }, h.Rip.TakenOut);
    }

    private static Task<int?> AskAi(SessionHarness h) =>
        (Task<int?>)h.Act((Func<Task>)(() => h.Session.GuessAsync(Disc.Id, 1, 900, 300, GuessKind.Ai, None)));

    // @spec SES-354, SES-355, SES-357
    [Fact]
    public void An_ai_guess_learns_the_disc_first_showing_how_far_it_has_got()
    {
        var h = Finished();
        h.Rip.GuessAnswer.SetResult(5);
        Assert.Equal(1, h.View.Finished.Single().Items[0].SongsToLearnFrom);

        var asked = AskAi(h);
        var (disc, progress, _) = Assert.Single(h.Rip.Learnings);
        Assert.Equal(Disc.Id, disc);
        Assert.Equal(0.0, h.View.Finished.Single().Items[0].Learning);
        h.Act(() => progress.Report(0.4));
        Assert.Equal(0.4, h.View.Finished.Single().Items[0].Learning);
        Assert.Null(h.View.Finished.Single().Items[1].Learning);
        Assert.Empty(h.Rip.Guessed);

        h.Act(() => h.Rip.LearnAnswer.SetResult(true));

        Assert.Equal(5, asked.Result);
        Assert.Equal(new[] { GuessKind.Ai }, h.Rip.GuessKinds);
        Assert.Null(h.View.Finished.Single().Items[0].Learning);

        // Once learnt, an AI guess goes straight in.
        h.Act(() => h.Session.TakeOutGuessAsync(Disc.Id, 1, 900, 300, None));
        Assert.Equal(5, h.Act(() => h.Session.GuessAsync(Disc.Id, 1, 3000 - 2000, 50, GuessKind.Ai, None)));
        Assert.Single(h.Rip.Learnings);
    }

    // @spec SES-355
    [Fact]
    public void Stopping_learning_puts_no_guess_in()
    {
        var h = Finished();
        var asked = AskAi(h);

        h.Act(() => h.Session.StopLearningAsync(Disc.Id, None));

        Assert.True(Assert.Single(h.Rip.Learnings).Stop.IsCancellationRequested);
        Assert.Null(asked.Result);
        Assert.Empty(h.Rip.Guessed);
        Assert.Null(h.View.Finished.Single().Items[0].Learning);
    }

    // @spec SES-356
    [Fact]
    public void A_disc_starting_to_be_read_stops_learning()
    {
        var h = Finished();
        var asked = AskAi(h);

        h.Insert(TestDisc.AudioCd("disc-B"));

        Assert.True(Assert.Single(h.Rip.Learnings).Stop.IsCancellationRequested);
        Assert.Null(asked.Result);
        Assert.Empty(h.Rip.Guessed);
        h.ActExpectingRefusal(() => h.Session.GuessAsync(Disc.Id, 1, 900, 300, GuessKind.Ai, None));
    }

    // @spec SES-354, SES-357
    [Fact]
    public void No_ai_guess_is_asked_for_a_disc_with_nothing_to_learn_from()
    {
        var h = Finished();
        h.Rip.Learnable = 0;

        h.ActExpectingRefusal(() => h.Session.GuessAsync(Disc.Id, 1, 900, 300, GuessKind.Ai, None));

        Assert.Empty(h.Rip.Learnings);
        Assert.Equal(0, h.View.Finished.Single().Items[0].SongsToLearnFrom);
    }

    // @spec SES-357, SES-358
    [Fact]
    public void Asking_for_the_other_kind_of_guess_takes_the_one_in_out_first()
    {
        var h = Finished(i => i with { Guesses = new[] { new PartGuess(900, 300, 4, GuessKind.Best) } });
        h.Rip.Learnt = true;
        h.Rip.GuessAnswer.SetResult(3);
        h.Rip.OnTakeOut = (_, _, _) => h.Records.Mutate(Disc.Id, e => e with
        {
            Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i with { Guesses = null }).ToList() }).ToList(),
        });
        Assert.Equal(GuessKind.Best, h.View.Finished.Single().Items[0].Guesses.Single().Kind);

        Assert.Equal(3, h.Act(() => h.Session.GuessAsync(Disc.Id, 1, 900, 300, GuessKind.Ai, None)));

        Assert.Equal(new[] { (Disc.Id, 1, new TrackStretch(900, 300)) }, h.Rip.TakenOut);
        Assert.Equal(new[] { GuessKind.Ai }, h.Rip.GuessKinds);
    }
}
