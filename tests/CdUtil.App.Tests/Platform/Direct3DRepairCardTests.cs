using CdUtil.App.Platform;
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
