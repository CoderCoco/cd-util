using CdUtil.Core.Contracts;
using CdUtil.Core.RipPipeline;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Putting a best guess into a part of a finished track, and taking it out again.</summary>
public class GuessTests
{
    private const int Length = 104;
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TrackStretch Part = new(10, 3);

    /// <summary>A guesser that changes the first two samples of the part's first sector in the left channel.</summary>
    private static void TwoSamples(short[] audio, int from, int to, double times)
    {
        audio[from * 2] = 1234;
        audio[(from + 1) * 2] = (short)(times == BestGuess.Marked ? 5 : 4321);
    }

    private static async Task<RipRig> Read(Action<short[], int, int, double>? guesser = null)
    {
        var rig = new RipRig { Compare = true, Guesser = guesser ?? TwoSamples }.Insert(true, Length, Length, Length);
        foreach (var t in new[] { 1, 2, 3 }) rig.RipCheck.Verdicts[t] = new TrackVerdict(TrackVerdictKind.Differs);
        await rig.ReadToEnd();
        Placed(rig, 2);
        return rig;
    }

    private static void Placed(RipRig rig, int track) =>
        rig.Fs.Seed($@"{RipRig.Save.Path}\{FakeLibrary.PathFor(track, AudioFormat.Flac)}", rig.Library.Files[(track, AudioFormat.Flac)]);

    private static async Task<int?> Guess(RipRig rig, bool marked = false)
    {
        var task = rig.Pipeline.UseGuessAsync(RipRig.Disc, 2, Part, marked, GuessKind.Best, None);
        await rig.Finish(task);
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false }, "track 2 to be placed again");
        return await task;
    }

    // @spec RIP-275, RIP-277
    [Fact]
    public async Task A_guess_changes_only_its_samples_and_going_back_restores_the_audio_exactly()
    {
        var rig = await Read();
        var asRead = rig.Audio(2);
        var verdict = rig.ItemOf(2).Verdict;

        Assert.Equal(2, await Guess(rig));

        var expected = (byte[])asRead.Clone();
        BitConverter.TryWriteBytes(expected.AsSpan(10 * RipRig.Sector), (short)1234);
        BitConverter.TryWriteBytes(expected.AsSpan(10 * RipRig.Sector + 4), (short)4321);
        Assert.Equal(expected, rig.Audio(2));
        Assert.Equal(new[] { new PartGuess(10, 3, 2) }, rig.ItemOf(2).Guesses);
        Assert.Equal(verdict, rig.ItemOf(2).Verdict);
        var clip = rig.Pipeline.GuessClip(RipRig.Disc, 2, Part);
        Assert.True(rig.Fs.FileExists(clip));

        Placed(rig, 2);
        await rig.Finish(rig.Pipeline.TakeOutGuessAsync(RipRig.Disc, 2, Part, None));
        await rig.Until(() => rig.ItemOf(2) is { State: ItemState.Placed, LibraryFilesOutdated: false, Guesses: null }, "track 2 to be placed as read");

        Assert.Equal(asRead, rig.Audio(2));
        Assert.False(rig.Fs.FileExists(clip));
    }

    // @spec RIP-274
    [Fact]
    public async Task A_marked_part_is_guessed_more_closely()
    {
        var rig = await Read();

        await Guess(rig, marked: true);

        Assert.Equal(5, BitConverter.ToInt16(rig.Audio(2), 10 * RipRig.Sector + 4));
    }

    // @spec RIP-276
    [Fact]
    public async Task A_guess_that_changes_nothing_records_nothing()
    {
        var rig = await Read((_, _, _, _) => { });
        var asRead = rig.Audio(2);

        Assert.Equal(0, await rig.Pipeline.UseGuessAsync(RipRig.Disc, 2, Part, false, GuessKind.Best, None));

        Assert.Null(rig.ItemOf(2).Guesses);
        Assert.Equal(asRead, rig.Audio(2));
    }

    // @spec RIP-278
    [Fact]
    public async Task A_guess_and_a_chosen_attempt_are_never_in_together()
    {
        var rig = await Read();
        await rig.Record.UpdateAsync(RipRig.Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != 2 ? i : i with
                {
                    Attempts = new[] { new TrackAttempt(1, new[] { new RecoveredRegion(1, 1) }, 1) },
                    ChosenAttempt = 1,
                }).ToList(),
            }).ToList(),
        }, None);

        Assert.Null(await rig.Pipeline.UseGuessAsync(RipRig.Disc, 2, Part, false, GuessKind.Best, None));
        Assert.Null(rig.ItemOf(2).Guesses);
    }

    // @spec RIP-278
    [Fact]
    public async Task No_attempt_is_chosen_while_a_guess_is_in()
    {
        var rig = await Read();
        await Guess(rig);
        await rig.Record.UpdateAsync(RipRig.Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != 2 ? i : i with
                {
                    Attempts = new[] { new TrackAttempt(1, new[] { new RecoveredRegion(1, 1) }, 1) },
                }).ToList(),
            }).ToList(),
        }, None);

        await rig.Pipeline.UseAttemptAsync(RipRig.Disc, 2, 1, None);

        Assert.Null(rig.ItemOf(2).ChosenAttempt);
    }
}
