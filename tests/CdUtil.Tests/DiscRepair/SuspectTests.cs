using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRepair;

namespace CdUtil.Tests.DiscRepair;

public class SuspectTests
{
    /// <summary>Columns spoilt in rows 0 to 9 across two sectors, as a scratch would, more than 16 levels can fix, with words 4 apart so their neighbours are sound.</summary>
    private static IEnumerable<int> Beyond(RepairRig rig, int first = 1200, int count = 500, int rows = 10) =>
        from k in Enumerable.Range(0, count) from r in Enumerable.Range(0, rows) select rig.WordAt(r, first + 4 * k);

    /// <summary>Columns spoilt in rows 0 to 5, which 16 levels can fix and the try learns from.</summary>
    private static IEnumerable<int> Within(RepairRig rig) => Beyond(rig, 6000, 300, 6);

    // @spec REPAIR-031
    [Fact]
    public void A_suspect_is_halfway_between_its_neighbours_in_its_channel_or_held_from_the_one_before()
    {
        // Left channel at even places, right at odd.
        ushort W(int v) => (ushort)(short)v;
        var left = new[] { 100, 200, 300, 400, 400, 450, 500, 500, 900, 1500 };
        var right = new[] { 9, -7, 5, 77, 1, 0, 3, 4, 6, 8 };
        var words = left.Zip(right).SelectMany(p => new[] { W(p.First), W(p.Second) }).ToArray();
        Assert.Equal(1, Suspects.KindOf(words, 2)); // 200 is halfway between 100 and 300
        Assert.Equal(1, Suspects.KindOf(words, 4)); // 300 between 200 and 400
        Assert.Equal(2, Suspects.KindOf(words, 8)); // 400 is held from 400, and the 450 after it is halfway
        Assert.Equal(0, Suspects.KindOf(words, 14)); // 500 is held, but the 900 after it is neither halfway nor the same
        Assert.Equal(0, Suspects.KindOf(words, 5)); // the right channel: 5 is far from halfway between -7 and 77
    }

    // @spec REPAIR-030, REPAIR-032, REPAIR-034, REPAIR-035, REPAIR-036
    [Fact]
    public async Task Columns_beyond_the_levels_are_solved_with_the_words_the_drive_filled_in()
    {
        var rig = new RepairRig(tuneful: true);
        rig.Smooth(Beyond(rig)).Smooth(Within(rig));

        var result = await rig.Try();

        Assert.Equal(RepairOutcome.Repaired, result.Outcome);
        Assert.Equal(rig.Truth, rig.Corrected(result));
        Assert.Contains(rig.Diagnostics.Lines, l => l.Message.Contains("suspect words solved 500 of 500 columns beyond 16 levels"));
    }

    // @spec REPAIR-032, REPAIR-036
    [Fact]
    public async Task Words_spoilt_in_ways_no_drive_fills_in_are_not_guessed_at()
    {
        var rig = new RepairRig(tuneful: true);
        foreach (var w in Beyond(rig)) rig.Audio[w * 2 + 1] ^= 0x35;

        var result = await rig.Try();

        Assert.Equal(RepairOutcome.TooDamaged, result.Outcome);
        Assert.Empty(result.Corrections);
        Assert.Contains(rig.Diagnostics.Lines, l => l.Message.Contains("suspect words solved 0 of 500 columns"));
        // @spec REPAIR-040, REPAIR-041
        Assert.Empty(result.Attempts);
    }

    // @spec REPAIR-036
    [Fact]
    public async Task Nothing_is_changed_unless_every_column_is_solved()
    {
        var rig = new RepairRig(tuneful: true);
        rig.Smooth(Beyond(rig));
        // One more column beyond the levels, spoilt as no drive would.
        foreach (var r in Enumerable.Range(0, 10)) rig.Audio[rig.WordAt(r, 9001) * 2 + 1] ^= 0x35;

        var result = await rig.Try();

        Assert.Equal(RepairOutcome.TooDamaged, result.Outcome);
        Assert.Empty(result.Corrections);
    }

    // @spec REPAIR-040, REPAIR-042
    [Fact]
    public async Task A_try_that_solves_some_columns_offers_what_it_solved_and_that_with_the_rest_filled_in()
    {
        var rig = new RepairRig(tuneful: true);
        rig.Smooth(Beyond(rig)).Smooth(Within(rig));
        var bad = Enumerable.Range(0, 10).Select(r => rig.WordAt(r, 9001)).ToHashSet();
        foreach (var w in bad) rig.Audio[w * 2 + 1] ^= 0x35;
        // Drive-filled words in the column that stays open, which the second attempt fills from the sound.
        rig.Smooth(new[] { rig.WordAt(12, 9001), rig.WordAt(14, 9001) });

        var reports = new List<RepairProgress>();
        var result = await rig.Try(progress: new Collect(reports));

        Assert.Equal(RepairOutcome.TooDamaged, result.Outcome);
        Assert.Equal(new[] { 1, 2 }, result.Attempts.Select(a => a.Number));
        // @spec REPAIR-054, REPAIR-055
        Assert.Equal(11760, result.Columns);
        Assert.InRange(result.Mended, 11000, 11759);
        Assert.Contains(reports, r => !r.Searching && r.Rips == rig.Lookup(true).Entries[0].Confidence);
        Assert.Contains(reports, r => r.Searching);
        foreach (var attempt in result.Attempts)
        {
            foreach (var word in attempt.Words)
                Assert.Equal(BitConverter.ToUInt16(rig.Audio, word.Sector * 2352 + word.Byte), word.AsRead);
        }

        // What the first attempt changes, it changes to the music as it was, and that is most of the scratch.
        var first = result.Attempts[0].Words;
        Assert.All(first, w => Assert.Equal(BitConverter.ToUInt16(rig.Truth, w.Sector * 2352 + w.Byte), w.Value));
        Assert.True(first.Count > 4500, $"{first.Count} words");
        Assert.DoesNotContain(first, w => bad.Contains(w.Sector * 1176 + w.Byte / 2));

        var second = result.Attempts[1].Words;
        Assert.Superset(result.Attempts[0].Words.ToHashSet(), second.ToHashSet());
        Assert.Contains(second, w => w.Sector * 1176 + w.Byte / 2 == rig.WordAt(12, 9001));
        var solvedSectors = first.Select(w => w.Sector).ToHashSet();
        Assert.All(second, w => Assert.Contains(solvedSectors, s => Math.Abs(s - w.Sector) <= 75));
    }


    // @spec REPAIR-037
    [Fact]
    public async Task An_entry_with_most_columns_beyond_its_levels_is_not_guessed_at()
    {
        var rig = new RepairRig(tuneful: true);
        rig.Smooth(Beyond(rig, 0, 2940)).Smooth(Beyond(rig, 2, 2940)).Smooth(Beyond(rig, 1, 100));

        var result = await rig.Try();

        Assert.Equal(RepairOutcome.TooDamaged, result.Outcome);
        Assert.DoesNotContain(rig.Diagnostics.Lines, l => l.Message.Contains("suspect words solved"));
        Assert.Contains(rig.Diagnostics.Lines, l => l.Message.Contains("too many columns beyond 16 levels to look for suspect words"));
        // @spec REPAIR-055
        Assert.Equal(11760, result.Columns);
        Assert.InRange(result.Mended, 0, 5879);
    }

    private sealed class Collect(List<RepairProgress> into) : IProgress<RepairProgress>
    {
        public void Report(RepairProgress value) { lock (into) into.Add(value); }
    }

    // @spec REPAIR-033
    [Fact]
    public void A_column_with_three_more_wrong_words_than_its_levels_is_solved_by_guessing_three_together()
    {
        const int Levels = 4;
        var random = new Random(3);
        var places = new[] { 3, 11, 17, 25, 30, 41, 52 };
        var truth = places.Select(_ => random.Next(-20000, 20000)).ToArray();
        var asRead = places.Select(_ => (ushort)random.Next(65536)).ToArray();
        var syndromes = new ushort[Levels];
        for (var i = 0; i < places.Length; i++)
        {
            var error = (ushort)(asRead[i] ^ (ushort)(short)truth[i]);
            for (var x = 0; x < Levels; x++) syndromes[x] ^= Galois.Times(error, Galois.Power((long)places[i] * x));
        }

        var candidates = places
            .Select((p, i) => new Candidate(1000 + i, Galois.Power(p), asRead[i], 3, truth[i] + random.Next(-3, 4), 5))
            .Append(new Candidate(2000, Galois.Power(60), 77, -1, 70, 5))
            .ToList();
        var search = new ColumnSearch(candidates, syndromes, 150000, Levels + 3);
        search.Run();
        Assert.Null(search.Answer);
        Assert.NotEmpty(search.Deeper);

        foreach (var set in search.Deeper)
        {
            var results = new uint[GuessSets.ResultSize];
            ProcessorMath.Guess(set.Layout, results);
            search.Take(set, results);
        }

        var expected = places.Select((_, i) => (Word: 1000L + i, Error: (ushort)(asRead[i] ^ (ushort)(short)truth[i]))).OrderBy(a => a.Word);
        Assert.Equal(expected, search.Answer!.OrderBy(a => a.Word));
    }

    // @spec REPAIR-033
    [Fact]
    public void Guessing_three_words_counts_the_fits_and_keeps_the_nearest()
    {
        // One word worked out, which is its as-read value changed by the first guess's error.
        var set = new uint[GuessSets.SetSize];
        set[0] = 1;
        set[1] = 0;      // A: no change with nothing guessed
        set[2] = 1;      // B0: the first guess's error, once
        set[5] = 0;      // as read
        set[6] = 10;     // the sound calls for 10
        set[7] = 3;      // and allows 3 either side
        set[113] = 0; set[114] = 10;  // the first guessed word, read as 0, the sound calls for 10
        set[115] = 0; set[116] = 20;  // the second
        set[117] = 0; set[118] = 30;  // the third
        var results = new uint[GuessSets.ResultSize];

        ProcessorMath.Guess(set, results);

        // With the second and third at what the sound calls for, the first word's error is its own
        // new value, and the worked-out word is that too: it fits from 7 to 13.
        var cell = GuessSets.Reach * GuessSets.Span + GuessSets.Reach;
        Assert.Equal(7u, results[3 * cell]);
        Assert.Equal(0u, results[3 * cell + 1]);
        Assert.Equal((uint)(GuessSets.Reach * GuessSets.Cells + cell), results[3 * cell + 2]);
        // A cell whose second word would not change finds nothing.
        var none = (GuessSets.Reach - 20) * GuessSets.Span + GuessSets.Reach;
        Assert.Equal(0u, results[3 * none]);
        Assert.Equal(uint.MaxValue, results[3 * none + 1]);
    }
}
