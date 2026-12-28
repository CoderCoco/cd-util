using CdUtil.Core.RipPipeline;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Refilling the samples of a part that stand out from the music around them.</summary>
public class BestGuessTests
{
    private const int Frames = 20000;

    /// <summary>Two channels of tones with a little noise, interleaved.</summary>
    private static short[] Music(int seed = 1)
    {
        var random = new Random(seed);
        var samples = new short[Frames * 2];
        for (var i = 0; i < Frames; i++)
        {
            for (var c = 0; c < 2; c++)
            {
                var t = i / 44100.0;
                var v = 6000 * Math.Sin(2 * Math.PI * (220 + 110 * c) * t) + 3000 * Math.Sin(2 * Math.PI * 523 * t + c)
                    + 1500 * Math.Sin(2 * Math.PI * 1320 * t) + random.Next(-60, 60);
                samples[i * 2 + c] = (short)v;
            }
        }

        return samples;
    }

    // @spec RIP-274
    [Fact]
    public void Clicks_in_the_part_are_refilled_close_to_the_music_and_nothing_else_changes()
    {
        var clean = Music();
        var damaged = (short[])clean.Clone();
        int[] clicks = { 9000, 9001, 9500, 10300 };
        foreach (var at in clicks)
        {
            damaged[at * 2] = (short)(damaged[at * 2] + 9000);
        }

        damaged[11500 * 2 + 1] = -20000;
        var guessed = (short[])damaged.Clone();

        BestGuess.Fill(guessed, 8000, 12000, BestGuess.Strict);

        foreach (var at in clicks)
        {
            Assert.InRange(Math.Abs(guessed[at * 2] - clean[at * 2]), 0, 400);
        }

        Assert.InRange(Math.Abs(guessed[11500 * 2 + 1] - clean[11500 * 2 + 1]), 0, 400);
        var changed = Enumerable.Range(0, guessed.Length).Where(i => guessed[i] != damaged[i]).ToArray();
        Assert.All(changed, i => Assert.InRange(i / 2, 8000, 11999));
        Assert.InRange(changed.Length, 5, 30);
    }

    // @spec RIP-274
    [Fact]
    public void Music_that_stands_out_nowhere_is_left_alone()
    {
        var clean = Music(2);
        var guessed = (short[])clean.Clone();

        BestGuess.Fill(guessed, 8000, 12000, BestGuess.Strict);

        Assert.Equal(clean, guessed);
    }

    // @spec RIP-274
    [Fact]
    public void A_marked_part_is_looked_at_more_closely()
    {
        var clean = Music(3);
        var damaged = (short[])clean.Clone();
        damaged[10000 * 2] = (short)(damaged[10000 * 2] + 240);
        var strict = (short[])damaged.Clone();
        var close = (short[])damaged.Clone();

        BestGuess.Fill(strict, 8000, 12000, BestGuess.Strict);
        BestGuess.Fill(close, 8000, 12000, BestGuess.Marked);

        Assert.Equal(damaged[10000 * 2], strict[10000 * 2]);
        Assert.InRange(Math.Abs(close[10000 * 2] - clean[10000 * 2]), 0, 300);
    }
}
