using CdUtil.App.Platform;
using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRepair;

namespace CdUtil.App.Tests.Platform;

public class Direct3DRepairCardTests
{
    private const int Stride = 11760;

    // @spec REPAIR-050
    [Fact]
    public void The_card_with_the_most_memory_of_its_own_is_chosen_and_never_the_software_renderer()
    {
        var adapters = new[]
        {
            new Direct3DRepairCards.Adapter(0, "AMD Radeon(TM) Graphics", 0x1002, 512L << 20),
            new Direct3DRepairCards.Adapter(1, "Microsoft Basic Render Driver", 0x1414, 0),
            new Direct3DRepairCards.Adapter(2, "NVIDIA GeForce RTX 5080", 0x10DE, 16L << 30),
        };

        Assert.Equal(2, Direct3DRepairCards.Choose(adapters)?.Index);
        Assert.Equal(0, Direct3DRepairCards.Choose(adapters.Take(2).ToArray())?.Index);
        Assert.Null(Direct3DRepairCards.Choose(adapters.Skip(1).Take(1).ToArray()));
    }

    // @spec REPAIR-051
    [Fact]
    public void Syndromes_and_roots_on_this_machine_s_card_are_the_processor_s()
    {
        using var card = new Direct3DRepairCards().Open();
        if (card is null) return; // No card here: nothing to compare.

        var random = new Random(5);
        foreach (var (rows, levels) in new[] { (1, 16), (7, 16), (64, 8), (300, 4) })
        {
            var words = new ushort[rows * Stride];
            for (var i = 0; i < words.Length; i++) words[i] = (ushort)random.Next(65536);
            var expected = new ushort[levels * Stride];
            var got = new ushort[levels * Stride];
            ProcessorMath.Syndromes(words, levels, expected);
            card.Syndromes(words, levels, got);
            Assert.Equal(expected, got);
        }

        var locators = new List<ushort[]>();
        for (var i = 0; i < 3000; i++)
        {
            var degree = 1 + i % 8;
            var places = Enumerable.Range(0, 36000).OrderBy(_ => random.Next()).Take(degree).ToArray();
            // Half have all their roots below the rows searched, the rest only some or none.
            locators.Add(i % 2 == 0 ? Locator(places) : Locator(places.Select(p => p + (i % 4 == 1 ? 30000 : 0)).ToArray()));
        }

        Assert.Equal(ProcessorMath.Roots(locators, 36000), card.Roots(locators, 36000));
    }

    // @spec REPAIR-051
    [Fact]
    public void Guesses_on_this_machine_s_card_are_the_processor_s()
    {
        using var card = new Direct3DRepairCards().Open();
        if (card is null) return; // No card here: nothing to compare.

        var random = new Random(9);
        const int Count = 40;
        var sets = new uint[Count * GuessSets.SetSize];
        for (var s = 0; s < Count; s++)
        {
            var set = sets.AsSpan(s * GuessSets.SetSize, GuessSets.SetSize);
            var n = 1 + s % 16;
            set[0] = (uint)n;
            // Values near the sound for most, so that some guesses fit and some do not.
            for (var i = 0; i < n; i++)
            {
                var now = (ushort)random.Next(65536);
                var guess = random.Next(-30000, 30000);
                set[1 + 7 * i] = (uint)(now ^ (ushort)(short)(guess + random.Next(-40, 40)));
                set[2 + 7 * i] = (uint)(s % 3 == 0 ? 0 : random.Next(65536));
                set[3 + 7 * i] = (uint)(s % 5 == 0 ? 0 : random.Next(65536));
                set[4 + 7 * i] = (uint)(s % 7 == 0 ? 0 : random.Next(65536));
                set[5 + 7 * i] = now;
                set[6 + 7 * i] = (uint)guess;
                set[7 + 7 * i] = (uint)(s % 2 == 0 ? 65535 : random.Next(20, 400));
            }

            for (var f = 0; f < 3; f++)
            {
                var guess = random.Next(-30000, 30000);
                set[114 + 2 * f] = (uint)guess;
                // Now and then the value as read is a guess, so that its change is none.
                set[113 + 2 * f] = (uint)(ushort)(short)(guess + (s % 4 == 3 ? 5 : random.Next(-900, 900)));
            }
        }

        var expected = new uint[Count * GuessSets.ResultSize];
        var got = new uint[Count * GuessSets.ResultSize];
        ProcessorMath.Guess(sets, expected);
        card.Guess(sets, got);
        Assert.Equal(expected, got);
        Assert.Contains(expected.Where((_, i) => i % 3 == 0), fits => fits > 0);
    }

    /// <summary>The locator with its roots at 2^-p for each place p: the product of (1 + 2^p·z).</summary>
    private static ushort[] Locator(int[] places)
    {
        var locator = new ushort[] { 1 };
        foreach (var p in places)
        {
            var next = new ushort[locator.Length + 1];
            var factor = Galois.Power(p);
            for (var i = 0; i < locator.Length; i++)
            {
                next[i] ^= locator[i];
                next[i + 1] ^= Galois.Times(locator[i], factor);
            }

            locator = next;
        }

        return locator;
    }
}
