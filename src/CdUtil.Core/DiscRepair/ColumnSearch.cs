using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscRepair;

/// <summary>
/// One column's search: sets of suspects from the likeliest down. For a set no larger than the
/// levels, its errors follow from the column's syndromes; for one up to 2 larger, the extra words
/// are guessed nearest first from what the sound calls for; sets 3 larger are set aside to be
/// guessed together with every other column's.
/// </summary>
internal sealed class ColumnSearch
{
    /// <summary>What each changed word adds to an answer's score, besides how well it fits the sound.</summary>
    private const double PerWord = 11.1;

    private const int DeepSets = 24;

    private readonly List<Candidate> _candidates;
    private readonly ushort[] _syndromes;
    private readonly int _most;
    private readonly long _limit;
    private readonly int[] _pick = new int[20];
    private long _work;
    private double _cap;
    private double _from;
    private double _lack = 99;

    public ColumnSearch(List<Candidate> candidates, ushort[] syndromes, long limit, int most)
    {
        _candidates = candidates;
        _syndromes = syndromes;
        _limit = limit;
        _most = most;
    }

    public double Best { get; private set; } = -1e9;
    public double Second { get; private set; } = -1e9;
    public List<(long Word, ushort Error)>? Answer { get; private set; }

    /// <summary>The sets of three more words than the levels, set aside to be guessed together.</summary>
    public List<Deep> Deeper { get; } = new();

    /// <summary>A set to be guessed: who is in it, in the order of the layout, its layout and its score so far.</summary>
    public sealed record Deep(int[] Who, uint[] Layout, double Prior, double Lack, ushort[] A, ushort[] B0, ushort[] B1, ushort[] B2);

    private int Levels => _syndromes.Length;

    private double Fits(int i, ushort error)
    {
        var c = _candidates[i];
        return Suspects.LogDensity((short)(ushort)(c.Now ^ error) - c.Guess, c.Scale);
    }

    /// <summary>The most a changed word may lie from what the sound calls for.</summary>
    private int Limit(int i) => (int)(60 * _candidates[i].Scale + 20);

    public void Run()
    {
        var last = -1.0;
        foreach (var cap in new[] { 3.0, 6, 9, 12, 16, 20 })
        {
            _cap = cap;
            _from = last;
            Go(0, 0, 0);
            last = cap;
            if (_work > _limit) return;
            if (Answer is not null && Best - Second > Suspects.Sure && cap >= _lack + 6) return;
        }
    }

    private void Go(int i, int t, double lack)
    {
        if (lack > _cap || _work > _limit) return;
        if (i == _candidates.Count)
        {
            if (lack > _from && t > 0) Try(t, lack);
            return;
        }

        // Each suspect is in or out; a likely one costs being left out, an unlikely one being put in.
        var z = _candidates[i].Odds;
        if (t < _most)
        {
            _pick[t] = i;
            Go(i + 1, t + 1, lack + Math.Max(0, -z));
        }

        if (z <= 0 && (lack - z > _cap || t == _most))
        {
            // From here on suspects only get less likely, so none more can be afforded.
            if (lack > _from && t > 0) Try(t, lack);
            return;
        }

        Go(i + 1, t, lack + Math.Max(0, z));
    }

    /// <summary>The errors at places X that give syndromes s0, by elimination one place at a time.</summary>
    internal static void Solve(ReadOnlySpan<ushort> x, ReadOnlySpan<ushort> s0, Span<ushort> e)
    {
        var n = x.Length;
        Span<ushort> s = stackalloc ushort[n];
        for (var i = 0; i < n; i++)
        {
            s0[..n].CopyTo(s);
            var length = n;
            var divisor = 0L;
            for (var j = 0; j < n; j++)
            {
                if (j == i) continue;
                for (var q = 0; q < length - 1; q++) s[q] = (ushort)(s[q + 1] ^ Galois.Times(x[j], s[q]));
                length--;
                divisor += Galois.LogOf((ushort)(x[i] ^ x[j]));
            }

            e[i] = s[0] == 0 ? (ushort)0 : Galois.Power(Galois.LogOf(s[0]) - divisor);
        }
    }

    private void Offer(double score, double lack, ReadOnlySpan<int> who, ReadOnlySpan<ushort> errors)
    {
        if (score > Best)
        {
            var same = Answer is not null && Answer.Count == who.Length;
            for (var i = 0; same && i < who.Length; i++)
                same = Answer!.Contains((_candidates[who[i]].Word, errors[i]));
            if (!same) Second = Best;
            Best = score;
            _lack = lack;
            var answer = new List<(long Word, ushort Error)>(who.Length);
            for (var i = 0; i < who.Length; i++) answer.Add((_candidates[who[i]].Word, errors[i]));
            Answer = answer;
        }
        else if (score > Second)
        {
            Second = score;
        }
    }

    private void Try(int t, double lack)
    {
        _work++;
        var levels = Levels;
        Span<int> who = stackalloc int[t];
        for (var i = 0; i < t; i++) who[i] = _pick[i];
        // The extra words are the ones whose value the sound pins down best.
        if (t > levels)
        {
            for (var i = 0; i < t; i++)
                for (var j = i + 1; j < t; j++)
                    if (_candidates[who[j]].Scale > _candidates[who[i]].Scale) (who[i], who[j]) = (who[j], who[i]);
        }

        Span<ushort> x = stackalloc ushort[t];
        for (var i = 0; i < t; i++) x[i] = _candidates[who[i]].Root;
        var prior = -lack;
        Span<ushort> e = stackalloc ushort[t];
        if (t <= levels)
        {
            Span<ushort> s = stackalloc ushort[levels];
            _syndromes.CopyTo(s);
            var length = levels;
            for (var j = 0; j < t; j++)
            {
                for (var q = 0; q < length - 1; q++) s[q] = (ushort)(s[q + 1] ^ Galois.Times(x[j], s[q]));
                length--;
            }

            for (var q = 0; q < length; q++)
                if (s[q] != 0) return;
            Solve(x, _syndromes, e);
            var score = prior;
            for (var i = 0; i < t; i++)
            {
                var c = _candidates[who[i]];
                if (e[i] == 0 || Math.Abs((short)(ushort)(c.Now ^ e[i]) - c.Guess) > Limit(who[i])) return;
                score += Fits(who[i], e[i]) + PerWord;
            }

            Offer(score, lack, who, e);
            return;
        }

        var free = t - levels;
        Span<ushort> a = stackalloc ushort[levels];
        Span<ushort> b = stackalloc ushort[levels];
        Span<ushort> c2 = stackalloc ushort[levels];
        Span<ushort> c3 = stackalloc ushort[levels];
        Span<ushort> p = stackalloc ushort[levels];
        Solve(x[..levels], _syndromes, a);
        Effect(x, levels, 0, p, b);
        if (free >= 2) Effect(x, levels, 1, p, c2);
        if (free == 3)
        {
            Effect(x, levels, 2, p, c3);
            SetAside(who, a, b, c2, c3, prior, lack);
            return;
        }

        var f1 = who[levels];
        var w1 = (int)Math.Min(900, 7 * _candidates[f1].Scale + 2);
        var f2 = free == 2 ? who[levels + 1] : -1;
        var w2 = free == 2 ? (int)Math.Min(500, 5 * _candidates[f2].Scale + 2) : 0;
        _work += (long)(2 * w1 + 1) * (2 * w2 + 1) / 60;
        Span<ushort> d = stackalloc ushort[levels];
        for (var db = -w2; db <= w2; db++)
        {
            ushort eb = 0;
            var sb = prior;
            if (free == 2)
            {
                var v = (int)Math.Round(_candidates[f2].Guess) + db;
                if (v < short.MinValue || v > short.MaxValue) continue;
                eb = (ushort)(_candidates[f2].Now ^ (ushort)(short)v);
                if (eb == 0) continue;
                sb += Fits(f2, eb) + PerWord;
                e[levels + 1] = eb;
            }

            for (var q = 0; q < levels; q++) d[q] = (ushort)(a[q] ^ Galois.Times(c2[q], eb));
            for (var da = -w1; da <= w1; da++)
            {
                var v = (int)Math.Round(_candidates[f1].Guess) + da;
                if (v < short.MinValue || v > short.MaxValue) continue;
                var ea = (ushort)(_candidates[f1].Now ^ (ushort)(short)v);
                if (ea == 0) continue;
                var score = sb;
                var i = levels - 1;
                for (; i >= 0; i--)
                {
                    var word = (ushort)(d[i] ^ Galois.Times(b[i], ea));
                    var off = Math.Abs((short)(ushort)(_candidates[who[i]].Now ^ word) - _candidates[who[i]].Guess);
                    if (off > Limit(who[i]) || word == 0) break;
                    e[i] = word;
                    score += Fits(who[i], word) + PerWord;
                    if (score + PerWord * i < Second) break;
                }

                if (i >= 0) continue;
                e[levels] = ea;
                score += Fits(f1, ea) + PerWord;
                Offer(score, lack, who, e);
            }
        }
    }

    /// <summary>What a unit change of the extra word f adds to the errors of the first words.</summary>
    private static void Effect(ReadOnlySpan<ushort> x, int levels, int f, Span<ushort> p, Span<ushort> into)
    {
        for (var q = 0; q < levels; q++) p[q] = Galois.Power((long)Galois.LogOf(x[levels + f]) * q);
        Solve(x[..levels], p, into);
    }

    private void SetAside(ReadOnlySpan<int> who, ReadOnlySpan<ushort> a, ReadOnlySpan<ushort> b0, ReadOnlySpan<ushort> b1, ReadOnlySpan<ushort> b2, double prior, double lack)
    {
        if (Deeper.Count >= DeepSets || Levels > 16) return;
        var levels = Levels;
        var layout = new uint[GuessSets.SetSize];
        layout[0] = (uint)levels;
        for (var i = 0; i < levels; i++)
        {
            var c = _candidates[who[i]];
            layout[1 + 7 * i] = a[i];
            layout[2 + 7 * i] = b0[i];
            layout[3 + 7 * i] = b1[i];
            layout[4 + 7 * i] = b2[i];
            layout[5 + 7 * i] = c.Now;
            layout[6 + 7 * i] = (uint)(int)Math.Round(c.Guess);
            layout[7 + 7 * i] = (uint)Limit(who[i]);
        }

        for (var f = 0; f < 3; f++)
        {
            var c = _candidates[who[levels + f]];
            layout[113 + 2 * f] = c.Now;
            layout[114 + 2 * f] = (uint)(int)Math.Round(c.Guess);
        }

        Deeper.Add(new Deep(who.ToArray(), layout, prior, lack, a.ToArray(), b0.ToArray(), b1.ToArray(), b2.ToArray()));
    }

    /// <summary>Takes the two best guesses of a set aside, scored as the rest are.</summary>
    public void Take(Deep set, ReadOnlySpan<uint> results)
    {
        var levels = Levels;
        int best = -1, next = -1;
        for (var cell = 0; cell < GuessSets.Cells; cell++)
        {
            if (results[3 * cell] == 0) continue;
            if (best < 0 || results[3 * cell + 1] < results[3 * best + 1]) (next, best) = (best, cell);
            else if (next < 0 || results[3 * cell + 1] < results[3 * next + 1]) next = cell;
        }

        Span<ushort> e = stackalloc ushort[levels + 3];
        foreach (var cell in new[] { best, next })
        {
            if (cell < 0) continue;
            var at = (int)results[3 * cell + 2];
            var da = at / GuessSets.Cells - GuessSets.Reach;
            var rest = at % GuessSets.Cells;
            int[] deltas = { da, rest / GuessSets.Span - GuessSets.Reach, rest % GuessSets.Span - GuessSets.Reach };
            var score = set.Prior;
            for (var f = 0; f < 3; f++)
            {
                var c = _candidates[set.Who[levels + f]];
                e[levels + f] = (ushort)(c.Now ^ (uint)((int)Math.Round(c.Guess) + deltas[f]));
                score += Fits(set.Who[levels + f], e[levels + f]) + PerWord;
            }

            for (var i = 0; i < levels; i++)
            {
                e[i] = (ushort)(set.A[i] ^ Galois.Times(set.B0[i], e[levels]) ^ Galois.Times(set.B1[i], e[levels + 1]) ^ Galois.Times(set.B2[i], e[levels + 2]));
                score += Fits(set.Who[i], e[i]) + PerWord;
            }

            Offer(score, set.Lack, set.Who, e);
        }
    }
}
