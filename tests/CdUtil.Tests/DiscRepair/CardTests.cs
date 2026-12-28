using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscRepair;

public class CardTests
{
    // @spec REPAIR-051
    [Theory]
    [InlineData(20, 1, true)]
    [InlineData(95, 10, true)]
    [InlineData(20, 80, false)]
    public async Task The_card_gives_the_same_corrections_as_the_processor(int sector, int count, bool offsetKnown)
    {
        var card = new PlainCard();
        var onCard = new RepairRig(offset: offsetKnown ? 0 : 13, cards: new Cards(() => card)).Spoil(sector, count);
        var onProcessor = new RepairRig(offset: offsetKnown ? 0 : 13).Spoil(sector, count);

        var a = await onCard.Try(offsetKnown, useCard: true);
        var b = await onProcessor.Try(offsetKnown);

        Assert.Equal(RepairOutcome.Repaired, a.Outcome);
        Assert.Equal(b.Corrections, a.Corrections);
        Assert.Equal(onCard.Truth, onCard.Corrected(a));
        Assert.True(card.Syndromes > 0);
        Assert.True(card.Searches > 0);
        Assert.True(card.Disposed);
        // @spec REPAIR-056
        Assert.True(a.OnCard);
        Assert.False(b.OnCard);
    }

    // @spec REPAIR-052
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_card_that_fails_partway_hands_the_rest_to_the_processor_and_says_so_once(int failOn)
    {
        var card = new PlainCard { FailOn = failOn };
        var rig = new RepairRig(offset: 13, cards: new Cards(() => card)).Spoil(40, 20);

        var result = await rig.Try(offsetKnown: false, useCard: true);

        Assert.Equal(RepairOutcome.Repaired, result.Outcome);
        Assert.Equal(rig.Truth, rig.Corrected(result));
        Assert.Single(rig.Diagnostics.Lines, e => e.Message.Contains("graphics card") && e.Message.Contains("processor"));
        Assert.True(card.Disposed);
        // @spec REPAIR-056
        Assert.False(result.OnCard);
    }

    // @spec REPAIR-052
    [Fact]
    public async Task With_no_card_to_be_had_the_processor_repairs_and_says_so_once()
    {
        var rig = new RepairRig(cards: new Cards(() => null)).Spoil(20, 3);

        var result = await rig.Try(useCard: true);

        Assert.Equal(RepairOutcome.Repaired, result.Outcome);
        Assert.Single(rig.Diagnostics.Lines, e => e.Message.Contains("graphics card") && e.Message.Contains("processor"));
    }

    // @spec REPAIR-052
    [Fact]
    public async Task A_card_that_takes_over_2_seconds_is_used_no_more()
    {
        var card = new PlainCard { SlowOn = 1 };
        var rig = new RepairRig(cards: new Cards(() => card)).Spoil(20, 3);

        var result = await rig.Try(useCard: true);

        Assert.Equal(RepairOutcome.Repaired, result.Outcome);
        Assert.Equal(1, card.Syndromes + card.Searches);
        Assert.Single(rig.Diagnostics.Lines, e => e.Message.Contains("graphics card") && e.Message.Contains("processor"));
    }

    // @spec REPAIR-053
    [Fact]
    public async Task Where_the_card_is_not_allowed_it_is_not_opened()
    {
        var opened = 0;
        var rig = new RepairRig(cards: new Cards(() => { opened++; return new PlainCard(); })).Spoil(20, 3);

        var result = await rig.Try(useCard: false);

        Assert.Equal(RepairOutcome.Repaired, result.Outcome);
        Assert.Equal(0, opened);
    }

    // @spec REPAIR-057
    [Fact]
    public async Task After_each_piece_of_card_work_the_card_is_left_alone_for_as_long_as_the_piece_took()
    {
        var card = new PlainCard { Delay = 30 };
        var rests = new List<TimeSpan>();
        var rig = new RepairRig(offset: 13, cards: new Cards(() => card), rest: rests.Add).Spoil(40, 20);

        var result = await rig.Try(offsetKnown: false, useCard: true);

        Assert.Equal(RepairOutcome.Repaired, result.Outcome);
        Assert.Equal(card.Syndromes + card.Searches + card.Guesses, rests.Count);
        Assert.All(rests, r => Assert.True(r >= TimeSpan.FromMilliseconds(20), r.ToString()));
    }

    // @spec REPAIR-057, REPAIR-052
    [Fact]
    public async Task The_pause_is_not_counted_toward_the_2_seconds_a_piece_may_take()
    {
        var card = new PlainCard();
        var rested = false;
        var rig = new RepairRig(offset: 13, cards: new Cards(() => card), rest: _ =>
        {
            if (!rested) Thread.Sleep(2100);
            rested = true;
        }).Spoil(40, 20);

        var result = await rig.Try(offsetKnown: false, useCard: true);

        Assert.True(rested);
        Assert.True(result.OnCard);
    }

    private sealed class Cards(Func<IRepairCard?> open) : IRepairCards
    {
        public IRepairCard? Open() => open();
    }

    /// <summary>
    /// The card's arithmetic written out plainly, apart from the code under test, with failures
    /// and slowness to order.
    /// </summary>
    private sealed class PlainCard : IRepairCard
    {
        private int _calls;

        public int FailOn { get; init; }
        public int SlowOn { get; init; }
        public int Delay { get; init; }
        public int Syndromes { get; private set; }
        public int Searches { get; private set; }
        public bool Disposed { get; private set; }

        public string Name => "Plain card";

        private void Call()
        {
            _calls++;
            if (Delay > 0) Thread.Sleep(Delay);
            if (_calls == FailOn) throw new InvalidOperationException("device removed");
            if (_calls == SlowOn) Thread.Sleep(2100);
        }

        void IRepairCard.Syndromes(ReadOnlySpan<ushort> rows, int levels, Span<ushort> into)
        {
            Call();
            Syndromes++;
            into.Clear();
            var root = (ushort)1;
            for (var x = 0; x < levels; x++)
            {
                for (var r = 0; r < rows.Length / Database.Stride; r++)
                    for (var c = 0; c < Database.Stride; c++)
                        into[x * Database.Stride + c] = (ushort)(Database.Times(into[x * Database.Stride + c], root) ^ rows[r * Database.Stride + c]);
                root = Database.Times(root, 2);
            }
        }

        void IRepairCard.Guess(ReadOnlySpan<uint> sets, Span<uint> results)
        {
            Call();
            Guesses++;
            CdUtil.Core.DiscRepair.ProcessorMath.Guess(sets, results);
        }

        public int Guesses { get; private set; }

        int[]?[] IRepairCard.Roots(IReadOnlyList<ushort[]> locators, int rows)
        {
            Call();
            Searches++;
            var inverse = (ushort)0;
            for (var v = 1; v < 65536 && inverse == 0; v++)
                if (Database.Times((ushort)v, 2) == 1) inverse = (ushort)v;

            var all = new int[]?[locators.Count];
            for (var i = 0; i < locators.Count; i++)
            {
                var locator = locators[i];
                var found = new List<int>();
                var at = (ushort)1;
                for (var p = 0; p < rows && found.Count < locator.Length - 1; p++)
                {
                    var sum = (ushort)0;
                    var power = (ushort)1;
                    foreach (var coefficient in locator)
                    {
                        sum ^= Database.Times(coefficient, power);
                        power = Database.Times(power, at);
                    }

                    if (sum == 0) found.Add(p);
                    at = Database.Times(at, inverse);
                }

                all[i] = found.Count == locator.Length - 1 ? found.ToArray() : null;
            }

            return all;
        }

        public void Dispose() => Disposed = true;
    }
}
