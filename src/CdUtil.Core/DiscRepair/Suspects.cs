using System.Diagnostics;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscRepair;

/// <summary>
/// The words a drive filled in itself, found from how the sound around them looks, and the
/// columns beyond the plain calculation solved with them as the places to change.
/// </summary>
internal sealed class Suspects
{
    /// <summary>Keeps a loop on the scheduler its caller is on, which limits the threads at it.</summary>
    private static ParallelOptions Here() => new() { TaskScheduler = TaskScheduler.Current };

    private const int Stride = 11760;
    private const int WordsPerSector = 1176;
    private const int Order = 24;
    private const int Window = 1764;
    private const int Kept = 30;
    private const int Rounds = 4;
    private const int Phases = 12;
    private const int Training = 20000;

    /// <summary>How much likelier an answer must be than the next best to be taken, and to be taught from.</summary>
    public const double Taken = 3;
    public const double Sure = 9;

    /// <summary>The distances, in words, at which a CD's interleaving spreads one scratch.</summary>
    private static readonly int[] Spacings = Spread(new[] { 4, 8, 12, 24, 36, 44, 48, 52, 56, 60, 80, 92, 96, 104, 136, 140, 184, 1, 3, 7, 11, 43, 45, 47, 49, 51, 55, 195 });

    private static int[] Spread(int[] distances) => distances.Concat(distances.Select(d => -d)).ToArray();

    /// <summary>What the try works on: the covered audio's first word and rows, and the syndromes of the errors.</summary>
    public sealed record Problem(long From, int Rows, int Levels, ushort[] Errors);

    /// <summary>One column's answer: the words to change and how much likelier it is than the next best.</summary>
    public sealed record Answer(IReadOnlyList<(long Word, ushort Error)> Fixes, double Margin);

    private readonly Problem _problem;
    private readonly long _start;
    private readonly ushort[] _asRead;
    private readonly byte[] _kind;
    private readonly int _sectors;
    private readonly long[] _at;
    private readonly int[] _sectorFirst;
    private readonly RepairMath _math;

    private Suspects(Problem problem, long start, ushort[] asRead, IReadOnlyList<(long From, long To)> considered, RepairMath math)
    {
        _problem = problem;
        _start = start;
        _asRead = asRead;
        _math = math;
        _sectors = asRead.Length / WordsPerSector;
        _kind = new byte[asRead.Length];
        var lo = start + WordsPerSector + 8;
        var hi = start + asRead.Length - WordsPerSector - 8;
        var covered = (From: problem.From, To: problem.From + (long)problem.Rows * Stride);
        foreach (var (from, to) in considered)
        {
            var a = Math.Max(Math.Max(from, lo), covered.From);
            var b = Math.Min(Math.Min(to, hi), covered.To);
            for (var w = a; w < b; w++) _kind[w - start] = KindOf(asRead, (int)(w - start));
        }

        var at = new List<long>();
        for (var i = 0; i < _kind.Length; i++)
            if (_kind[i] != 0) at.Add(start + i);
        _at = at.ToArray();
        _sectorFirst = new int[_sectors + 1];
        var k = 0;
        for (var s = 0; s <= _sectors; s++)
        {
            while (k < _at.Length && _at[k] < start + (long)s * WordsPerSector) k++;
            _sectorFirst[s] = k;
        }
    }

    /// <summary>
    /// 1 where a word lies within 1 of halfway between its neighbours in its channel; 2 where it
    /// repeats the word before it and the next word is such a word or repeats it too; else 0.
    /// </summary>
    // @spec REPAIR-031
    internal static byte KindOf(ReadOnlySpan<ushort> words, int i)
    {
        if (Halfway(words, i)) return 1;
        return words[i] == words[i - 2] && (Halfway(words, i + 2) || words[i + 2] == words[i]) ? (byte)2 : (byte)0;
    }

    private static bool Halfway(ReadOnlySpan<ushort> words, int q) =>
        Math.Abs(2 * (short)words[q] - ((short)words[q - 2] + (short)words[q + 2])) <= 1;

    /// <summary>
    /// Solves the columns the plain calculation could not, over at most 4 rounds and the time
    /// allowed. <paramref name="plain"/> holds each column's plain answer: its fixes, or null
    /// where it is beyond the plain calculation.
    /// </summary>
    // @spec REPAIR-030, REPAIR-032, REPAIR-033, REPAIR-034, REPAIR-035
    /// <summary>
    /// What a search came to: each column's answer, and every suspect of the columns left open with
    /// what the sound around it calls for, as the last round predicted it.
    /// </summary>
    public sealed record Outcome(Answer?[] Answers, IReadOnlyList<(long Word, ushort Value)> Filled);

    public static Outcome Solve(
        Problem problem, IReadOnlyList<(long Word, ushort Error)>?[] plain, long start, ushort[] asRead,
        IReadOnlyList<(long From, long To)> considered, RepairMath math, TimeSpan allowed, CancellationToken cancellationToken)
        => new Suspects(problem, start, asRead, considered, math).Run(plain, allowed, cancellationToken);

    private Outcome Run(IReadOnlyList<(long Word, ushort Error)>?[] plain, TimeSpan allowed, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var answers = new Answer?[Stride];
        var open = Enumerable.Range(0, Stride).Where(c => plain[c] is null).ToList();
        if (open.Count == 0 || _at.Length == 0) return new Outcome(answers, Array.Empty<(long, ushort)>());
        float[]? lastGuess = null;

        var levels = _problem.Levels;
        var mended = (ushort[])_asRead.Clone();
        for (var round = 1; round <= Rounds && open.Count > 0 && watch.Elapsed < allowed; round++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var known = Known(plain, answers);
            var (guess, scale) = Predict(mended);
            lastGuess = guess;
            var fit = Learn(known, guess, scale, out var rate, out var p0);
            var most = Math.Min(levels + 2, levels + round - 1);
            var deep = round == Rounds || round > 1 && watch.Elapsed > allowed / 2;
            var limit = round switch { 1 => 3000L, 2 => 20000L, _ => 150000L };
            var searches = new ColumnSearch?[Stride];
            Parallel.ForEach(open, new ParallelOptions { CancellationToken = cancellationToken, TaskScheduler = TaskScheduler.Current }, c =>
            {
                if (watch.Elapsed > allowed) return;
                var candidates = Candidates(c, fit, rate, p0, guess, scale);
                if (candidates.Count == 0) return;
                var syndromes = new ushort[levels];
                for (var x = 0; x < levels; x++) syndromes[x] = _problem.Errors[x * Stride + c];
                var search = new ColumnSearch(candidates, syndromes, limit, deep ? levels + 3 : most);
                search.Run();
                searches[c] = search;
            });

            // @spec REPAIR-033
            if (deep) Guess(searches, cancellationToken);

            foreach (var c in open)
                if (searches[c] is { Answer: { } fixes } search && search.Best - search.Second >= Taken)
                    answers[c] = new Answer(fixes, search.Best - search.Second);
            open = open.Where(c => answers[c] is null || answers[c]!.Margin < Sure).ToList();

            // @spec REPAIR-035
            mended = (ushort[])_asRead.Clone();
            foreach (var fixes in plain.Concat(answers.Select(a => a?.Fixes)))
                if (fixes is not null)
                    foreach (var (word, error) in fixes)
                        if (word >= _start && word < _start + mended.Length) mended[word - _start] ^= error;
        }

        var filled = new List<(long Word, ushort Value)>();
        if (lastGuess is not null)
        {
            var left = open.Where(c => answers[c] is null).ToHashSet();
            for (var k = 0; k < _at.Length; k++)
                if (left.Contains(ColumnOf(_at[k])))
                    filled.Add((_at[k], (ushort)(short)Math.Clamp(Math.Round(lastGuess[k]), short.MinValue, short.MaxValue)));
        }

        return new Outcome(answers, filled);
    }

    /// <summary>The words known to be wrong, and the columns whose wrong words are all known.</summary>
    private (HashSet<long> Wrong, bool[] Sure) Known(IReadOnlyList<(long Word, ushort Error)>?[] plain, Answer?[] answers)
    {
        var wrong = new HashSet<long>();
        var sure = new bool[Stride];
        for (var c = 0; c < Stride; c++)
        {
            var fixes = plain[c] ?? (answers[c] is { Margin: >= Sure } a ? a.Fixes : null);
            if (fixes is null) continue;
            sure[c] = true;
            foreach (var (word, _) in fixes) wrong.Add(word);
        }

        return (wrong, sure);
    }

    private int ColumnOf(long word) => (int)((word - _problem.From) % Stride);

    /// <summary>
    /// What the sound around each suspect calls for, from the 24 words either side in its channel
    /// fitted to the 1,764 words around its sector, and how far from that the sector's words usually lie.
    /// </summary>
    // @spec REPAIR-034
    private (float[] Guess, float[] Scale) Predict(ushort[] words)
    {
        var guess = new float[_at.Length];
        var scale = new float[_sectors * 2];
        Parallel.For(1, _sectors - 1, Here(), s =>
        {
            if (_sectorFirst[s] == _sectorFirst[s + 1]) return;
            var x = new double[Window];
            var y = new double[Window];
            var r = new double[Order + 1];
            var a = new double[Order + 1];
            var c = new double[Order + 1];
            var residual = new double[588];
            for (var channel = 0; channel < 2; channel++)
            {
                var first = (s - 1) * WordsPerSector + channel;
                for (var i = 0; i < Window; i++)
                {
                    x[i] = (short)words[first + 2 * i];
                    y[i] = x[i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / Window));
                }

                for (var k = 0; k <= Order; k++)
                {
                    var t = 0.0;
                    for (var i = k; i < Window; i++) t += y[i] * y[i - k];
                    r[k] = t;
                }

                r[0] = r[0] * (1 + 1e-7) + 0.03 * Window;
                Array.Clear(a);
                a[0] = 1;
                var e = r[0];
                for (var k = 1; k <= Order; k++)
                {
                    var t = r[k];
                    for (var j = 1; j < k; j++) t += a[j] * r[k - j];
                    var q = -t / e;
                    var b = (double[])a.Clone();
                    for (var j = 1; j < k; j++) a[j] = b[j] + q * b[k - j];
                    a[k] = q;
                    e *= 1 - q * q;
                }

                Array.Clear(c);
                for (var k = 0; k <= Order; k++)
                    for (var j = 0; j + k <= Order; j++) c[k] += a[j] * a[j + k];

                var predicted = new double[588];
                for (var i = 0; i < 588; i++)
                {
                    var at = 588 + i;
                    var t = 0.0;
                    for (var k = 1; k <= Order; k++) t -= c[k] * (x[at - k] + x[at + k]);
                    predicted[i] = t / c[0];
                    residual[i] = Math.Abs(x[at] - predicted[i]);
                }

                Array.Sort(residual);
                // The middle one is hardly moved by a few wrong words.
                scale[2 * s + channel] = (float)Math.Max(0.45, residual[294] * 1.35);
                for (var k = _sectorFirst[s]; k < _sectorFirst[s + 1]; k++)
                {
                    var offset = (int)(_at[k] - _start - (long)s * WordsPerSector);
                    if ((offset & 1) == channel) guess[k] = (float)predicted[offset >> 1];
                }
            }
        });
        return (guess, scale);
    }

    private float ScaleOf(float[] scale, int k) => scale[2 * SectorOf(k) + (int)((_at[k] - _start) & 1)];

    private int SectorOf(int k) => (int)((_at[k] - _start) / WordsPerSector);

    /// <summary>Student-like log density of a word lying r from what the sound calls for, at the usual distance s.</summary>
    internal static double LogDensity(double r, double s)
    {
        var z = r / s;
        return -Math.Log(s) - 0.98 - 2.5 * Math.Log(1 + z * z / 4);
    }

    private sealed record Model(double[][] Weights, float[] Like);

    /// <summary>
    /// The odds of each suspect being wrong: how far it lies from what the sound calls for, how
    /// many suspects lie near it, and whether the words at a scratch's spacings are wrong too,
    /// weighed as the columns already solved show.
    /// </summary>
    private Model Learn((HashSet<long> Wrong, bool[] Sure) known, float[] guess, float[] scale, out double[] rate, out byte[] p0)
    {
        var like = new float[_at.Length];
        Parallel.For(0, _at.Length, Here(), k =>
        {
            var word = (short)_asRead[_at[k] - _start];
            like[k] = (float)Math.Clamp((_kind[_at[k] - _start] == 1 ? -0.4 : -3.5) - LogDensity(word - guess[k], ScaleOf(scale, k)), -6, 25);
        });

        var rates = new double[_sectors];
        Array.Fill(rates, 0.003);
        var p = new byte[_kind.Length];
        for (var iteration = 0; iteration < 6; iteration++)
        {
            var counts = new double[_sectors];
            Parallel.For(0, _sectors, Here(), s =>
            {
                var logit = Math.Log(rates[s] / (1 - rates[s]));
                var t = 0.0;
                for (var k = _sectorFirst[s]; k < _sectorFirst[s + 1]; k++)
                {
                    var chance = 1 / (1 + Math.Exp(-(logit + like[k])));
                    if (known.Sure[ColumnOf(_at[k])]) chance = known.Wrong.Contains(_at[k]) ? 1 : 0;
                    p[_at[k] - _start] = (byte)Math.Round(chance * 255);
                    t += chance;
                }

                counts[s] = t;
            });
            for (var s = 0; s < _sectors; s++)
            {
                double t = 0, n = 0;
                for (var j = Math.Max(0, s - 2); j <= Math.Min(_sectors - 1, s + 2); j++)
                {
                    t += counts[j];
                    n++;
                }

                rates[s] = Math.Clamp(t / n / WordsPerSector, 1e-6, 0.3);
            }
        }

        rate = rates;
        p0 = p;
        var weights = new double[Phases][];
        Parallel.For(0, Phases, Here(), phase =>
        {
            var samples = new List<(double[] X, bool Y)>();
            for (var k = 0; k < _at.Length; k++)
            {
                if (_at[k] % Phases != phase || !known.Sure[ColumnOf(_at[k])] || rates[SectorOf(k)] < 2e-5) continue;
                samples.Add((Features(k, like, rates, p), known.Wrong.Contains(_at[k])));
            }

            if (samples.Count > Training)
            {
                var step = samples.Count / (double)Training;
                samples = Enumerable.Range(0, Training).Select(i => samples[(int)(i * step)]).ToList();
            }

            weights[phase] = Fit(samples);
        });
        return new Model(weights, like);
    }

    private double[] Features(int k, float[] like, double[] rate, byte[] p0)
    {
        var x = new double[2 + Spacings.Length];
        x[0] = 1;
        var r = rate[SectorOf(k)];
        x[1] = Math.Log(r / (1 - r)) + like[k];
        var i = _at[k] - _start;
        for (var j = 0; j < Spacings.Length; j++)
        {
            var at = i + Spacings[j];
            x[2 + j] = at >= 0 && at < p0.Length ? p0[at] / 255.0 : 0;
        }

        return x;
    }

    /// <summary>Logistic regression by Newton's method, held near even odds for the spacings and the suspect's own odds as they are.</summary>
    private static double[] Fit(List<(double[] X, bool Y)> data)
    {
        var n = 2 + Spacings.Length;
        var w = new double[n];
        w[1] = 1;
        if (data.Count == 0) return w;
        for (var iteration = 0; iteration < 12; iteration++)
        {
            var g = new double[n];
            var h = new double[n, n + 1];
            foreach (var (x, y) in data)
            {
                var z = 0.0;
                for (var i = 0; i < n; i++) z += w[i] * x[i];
                var p = 1 / (1 + Math.Exp(-Math.Clamp(z, -30, 30)));
                var v = Math.Max(1e-6, p * (1 - p));
                var q = (y ? 1 : 0) - p;
                for (var i = 0; i < n; i++)
                {
                    if (x[i] == 0) continue;
                    g[i] += q * x[i];
                    for (var j = 0; j < n; j++) h[i, j] += v * x[i] * x[j];
                }
            }

            for (var i = 0; i < n; i++)
            {
                var hold = i < 2 ? 0.01 : 2;
                g[i] -= hold * (w[i] - (i == 1 ? 1 : 0));
                h[i, i] += hold;
                h[i, n] = g[i];
            }

            for (var c = 0; c < n; c++)
            {
                var pivot = h[c, c];
                for (var j = c; j <= n; j++) h[c, j] /= pivot;
                for (var r = 0; r < n; r++)
                {
                    if (r == c) continue;
                    var f = h[r, c];
                    if (f == 0) continue;
                    for (var j = c; j <= n; j++) h[r, j] -= f * h[c, j];
                }
            }

            for (var i = 0; i < n; i++) w[i] += h[i, n];
        }

        return w;
    }

    /// <summary>A column's 30 likeliest suspects, likeliest first.</summary>
    private List<Candidate> Candidates(int column, Model model, double[] rate, byte[] p0, float[] guess, float[] scale)
    {
        var found = new List<Candidate>();
        for (var row = 0; row < _problem.Rows; row++)
        {
            var word = _problem.From + column + (long)row * Stride;
            if (word < _start || word >= _start + _kind.Length || _kind[word - _start] == 0) continue;
            var k = Array.BinarySearch(_at, word);
            if (rate[SectorOf(k)] < 1.5e-6) continue;
            var x = Features(k, model.Like, rate, p0);
            var weights = model.Weights[(int)(word % Phases)];
            var z = 0.0;
            for (var i = 0; i < x.Length; i++) z += weights[i] * x[i];
            if (z < -7) continue;
            found.Add(new Candidate(word, Galois.Power(_problem.Rows - 1 - row), _asRead[word - _start], z, guess[k], ScaleOf(scale, k)));
        }

        found.Sort((a, b) => b.Odds.CompareTo(a.Odds));
        if (found.Count > Kept) found.RemoveRange(Kept, found.Count - Kept);
        return found;
    }

    /// <summary>Runs the guesses of three words that the columns' searches set aside, all together.</summary>
    private void Guess(ColumnSearch?[] searches, CancellationToken cancellationToken)
    {
        var owners = new List<(ColumnSearch Search, ColumnSearch.Deep Set)>();
        foreach (var search in searches)
            if (search is not null)
                foreach (var set in search.Deeper) owners.Add((search, set));
        const int Batch = 256;
        var results = new uint[Batch * GuessSets.ResultSize];
        for (var at = 0; at < owners.Count; at += Batch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var n = Math.Min(Batch, owners.Count - at);
            var sets = new uint[n * GuessSets.SetSize];
            for (var i = 0; i < n; i++) owners[at + i].Set.Layout.CopyTo(sets, i * GuessSets.SetSize);
            _math.Guess(sets, results.AsSpan(0, n * GuessSets.ResultSize));
            for (var i = 0; i < n; i++)
                owners[at + i].Search.Take(owners[at + i].Set, results.AsSpan(i * GuessSets.ResultSize, GuessSets.ResultSize));
        }
    }
}

/// <summary>One suspect of a column: its word, its root, its value as read, its odds and what the sound calls for.</summary>
internal sealed record Candidate(long Word, ushort Root, ushort Now, double Odds, double Guess, double Scale);
