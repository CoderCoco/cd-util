using CdUtil.Core.Contracts;
using CdUtil.Core.RipPipeline;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Learning a disc's sound, and the AI guess that uses it.</summary>
public class SoundTests
{
    private const int Length = 104;
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TrackStretch Part = new(10, 3);

    private sealed class Shares : IProgress<double>
    {
        public List<double> Seen { get; } = new();
        public void Report(double value) { lock (Seen) Seen.Add(value); }
    }

    /// <summary>Track 1 matches other rips and is in the library; track 2 differs and is placed.</summary>
    private static async Task<(RipRig Rig, List<SoundModel?> Models)> Read(bool oneMatches = true, IHeavyWork? heavy = null)
    {
        var models = new List<SoundModel?>();
        var rig = new RipRig
        {
            Compare = true,
            Heavy = heavy,
            AiGuesser = (audio, from, _, _, model) => { models.Add(model); audio[from * 2] = 777; },
        }.Insert(true, Length, Length, Length);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(t == 1 && oneMatches ? TrackVerdictKind.Matches : TrackVerdictKind.Differs);
        await rig.ReadToEnd();
        foreach (var t in new[] { 1, 2 })
            rig.Fs.Seed($@"{RipRig.Save.Path}\{FakeLibrary.PathFor(t, AudioFormat.Flac)}", rig.Library.Files[(t, AudioFormat.Flac)]);
        return (rig, models);
    }

    private static Task<bool> Learn(RipRig rig, IProgress<double>? progress = null, CancellationToken? stop = null) =>
        rig.Pipeline.LearnSoundAsync(RipRig.Disc, progress ?? new Shares(), stop ?? None);

    // @spec RIP-281, RIP-283
    [Fact]
    public async Task A_disc_learns_its_sound_from_its_tracks_that_match_and_keeps_it()
    {
        var (rig, _) = await Read();
        var shares = new Shares();

        Assert.Equal(1, rig.Pipeline.SongsToLearnFrom(RipRig.Disc));
        Assert.False(rig.Pipeline.HasLearnt(RipRig.Disc));

        Assert.True(await Learn(rig, shares));

        Assert.True(rig.Pipeline.HasLearnt(RipRig.Disc));
        Assert.True(rig.Fs.FileExists(GuessFiles.SoundFor(rig.System, RipRig.Disc)));
        Assert.Equal(1.0, shares.Seen.Max());
        Assert.Equal(shares.Seen.OrderBy(s => s), shares.Seen);
    }

    // @spec HEAVY-001, HEAVY-002
    [Fact]
    public async Task Learning_a_discs_sound_is_run_as_heavy_work()
    {
        var heavy = new HeavyWork.Fakes.FakeHeavyWork();
        var (rig, _) = await Read(heavy: heavy);

        Assert.True(await Learn(rig));

        Assert.Contains("learning the disc's sound", heavy.Jobs);
    }

    // @spec RIP-282
    [Fact]
    public async Task Nothing_is_kept_where_no_track_matches_or_learning_is_stopped()
    {
        var (none, _) = await Read(oneMatches: false);
        Assert.Equal(0, none.Pipeline.SongsToLearnFrom(RipRig.Disc));
        Assert.False(await Learn(none));
        Assert.False(none.Pipeline.HasLearnt(RipRig.Disc));

        var (stopped, _) = await Read();
        Assert.False(await Learn(stopped, stop: new CancellationToken(true)));
        Assert.False(stopped.Pipeline.HasLearnt(RipRig.Disc));
        Assert.False(stopped.Fs.FileExists(GuessFiles.SoundFor(stopped.System, RipRig.Disc)));
    }

    // @spec RIP-280
    [Fact]
    public async Task An_ai_guess_uses_the_learnt_sound_and_goes_back_to_as_read_exactly()
    {
        var (rig, models) = await Read();
        var asRead = rig.Audio(2);

        Assert.Null(await rig.Pipeline.UseGuessAsync(RipRig.Disc, 2, Part, false, GuessKind.Ai, None));
        Assert.True(await Learn(rig));

        var task = rig.Pipeline.UseGuessAsync(RipRig.Disc, 2, Part, false, GuessKind.Ai, None);
        await rig.Finish(task);
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false }, "track 2 to be placed again");

        Assert.Equal(1, await task);
        Assert.NotNull(Assert.Single(models));
        Assert.Equal(new[] { new PartGuess(10, 3, 1, GuessKind.Ai) }, rig.ItemOf(2).Guesses);
        Assert.Equal(777, BitConverter.ToInt16(rig.Audio(2), 10 * RipRig.Sector));

        rig.Fs.Seed($@"{RipRig.Save.Path}\{FakeLibrary.PathFor(2, AudioFormat.Flac)}", rig.Library.Files[(2, AudioFormat.Flac)]);
        await rig.Finish(rig.Pipeline.TakeOutGuessAsync(RipRig.Disc, 2, Part, None));
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false, Guesses: null }, "track 2 to be placed as read");
        Assert.Equal(asRead, rig.Audio(2));
    }

    /// <summary>Two tones and a little noise.</summary>
    private static short[] Tones(int frames, int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, frames)
            .Select(i => (short)(6000 * Math.Sin(i * 0.031) + 2500 * Math.Sin(i * 0.173 + 1) + random.Next(-20, 20)))
            .ToArray();
    }

    // @spec RIP-280, RIP-281
    [Fact]
    public void The_network_fills_a_short_run_closer_than_a_straight_line_and_is_kept_exactly()
    {
        var model = SoundModel.Learn(new[] { Tones(40_000, 1), Tones(40_000, 2) }, 2000, null, None);
        var truth = Tones(4000, 3).Select(s => (double)s).ToArray();
        double net = 0, line = 0;
        for (var at = 100; at < 3800; at += 97)
        {
            var filled = (double[])truth.Clone();
            model.Fill(filled, at, 4);
            for (var i = 0; i < 4; i++)
            {
                var straight = truth[at - 1] + (truth[at + 4] - truth[at - 1]) * (i + 1) / 5;
                net += Math.Abs(filled[at + i] - truth[at + i]);
                line += Math.Abs(straight - truth[at + i]);
            }
        }

        Assert.True(net < line / 2, $"the network missed by {net:0} in all, a straight line by {line:0}");

        using var kept = new MemoryStream();
        model.Save(kept);
        kept.Position = 0;
        var again = SoundModel.Load(kept)!;
        var (a, b) = ((double[])truth.Clone(), (double[])truth.Clone());
        model.Fill(a, 500, 8);
        again.Fill(b, 500, 8);
        Assert.Equal(a, b);
        Assert.Null(SoundModel.Load(new MemoryStream(new byte[] { 1, 2, 3 })));
    }

    // @spec RIP-280
    [Fact]
    public void An_ai_guess_fills_short_runs_from_the_network_and_long_runs_as_the_best_guess()
    {
        var model = SoundModel.Learn(new[] { Tones(40_000, 1) }, 50, null, None);
        var audio = new short[20_000 * 2];
        var tones = Tones(20_000, 4);
        for (var i = 0; i < tones.Length; i++) audio[i * 2] = audio[i * 2 + 1] = tones[i];
        var best = (short[])audio.Clone();
        audio[10_000 * 2] += 9000;
        best[10_000 * 2] += 9000;
        var ai = (short[])audio.Clone();

        BestGuess.Fill(best, 8000, 12_000, BestGuess.Strict);
        BestGuess.Fill(ai, 8000, 12_000, BestGuess.Strict, model);

        Assert.NotEqual(audio[10_000 * 2], ai[10_000 * 2]);
        Assert.NotEqual(best[10_000 * 2], ai[10_000 * 2]);
        // Outside the samples that stand out, nothing changes.
        Assert.Equal(audio.Take(9990 * 2), ai.Take(9990 * 2));
    }
}
