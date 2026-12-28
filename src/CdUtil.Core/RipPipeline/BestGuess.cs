namespace CdUtil.Core.RipPipeline;

/// <summary>
/// Refills the samples of a part that stand out from the music around them, by least-squares
/// interpolation from a model of that music. A guess, never proof.
/// </summary>
internal static class BestGuess
{
    /// <summary>How far a sample must stand out in a part the app found.</summary>
    public const double Strict = 8;

    /// <summary>How far a sample must stand out in a part the person marked, having heard something there.</summary>
    public const double Marked = 5;

    private const int Order = 32;
    private const int Block = 2048;
    private const int Context = 1024;
    private const int LongestRun = 64;

    /// <summary>
    /// Refills, in two interleaved channels, the samples of frames [from, to) that stand out by more
    /// than <paramref name="times"/> their stretch's typical miss, with a neighbour either side.
    /// The audio either side of the part is read, never changed.
    /// </summary>
    // @spec RIP-274, RIP-280
    public static void Fill(short[] interleaved, int from, int to, double times) => Fill(interleaved, from, to, times, null);

    /// <summary>
    /// As the best guess, but with a disc's learnt sound filling each unbroken run of at most 8 of the
    /// samples that stand out; the rest are interpolated.
    /// </summary>
    public static void Fill(short[] interleaved, int from, int to, double times, SoundModel? model)
    {
        var frames = interleaved.Length / 2;
        for (var c = 0; c < 2; c++)
        {
            var channel = new double[frames];
            for (var i = 0; i < frames; i++) channel[i] = interleaved[i * 2 + c];

            var bad = new SortedSet<int>();
            for (var start = from; start < to; start += Block) Spot(channel, start, Math.Min(Block, to - start), times, bad);

            var list = bad.Where(i => i >= from && i < to && i >= Order && i < frames - Order).ToList();
            var all = list;
            if (model is not null)
            {
                // Each unbroken run short enough for the network is its to fill; the rest are interpolated.
                var rest = new List<int>();
                for (var i = 0; i < list.Count;)
                {
                    var j = i;
                    while (j + 1 < list.Count && list[j + 1] == list[j] + 1) j++;
                    var (at, length) = (list[i], j - i + 1);
                    if (SoundModel.Fits(frames, at, length)) model.Fill(channel, at, length);
                    else rest.AddRange(list.GetRange(i, length));
                    i = j + 1;
                }

                list = rest;
            }

            for (var i = 0; i < list.Count;)
            {
                var j = i;
                while (j + 1 < list.Count && list[j + 1] - list[i] < LongestRun) j++;
                Interpolate(channel, list.GetRange(i, j - i + 1).ToArray());
                i = j + 1;
            }

            foreach (var at in all) interleaved[at * 2 + c] = (short)Math.Clamp(Math.Round(channel[at]), short.MinValue, short.MaxValue);
        }
    }

    /// <summary>Adds to <paramref name="bad"/> the samples of a stretch that both predictions miss by far.</summary>
    private static void Spot(double[] channel, int start, int length, double times, SortedSet<int> bad)
    {
        var lo = Math.Max(0, start - Block);
        var hi = Math.Min(channel.Length, start + 2 * Block);
        var model = Burg(channel.AsSpan(lo, hi - lo), Order);
        var forward = new double[length];
        var backward = new double[length];
        for (var t = 0; t < length; t++)
        {
            var s = start + t;
            double f = 0, b = 0;
            for (var q = 0; q <= Order; q++)
            {
                if (s - q >= 0) f += model[q] * channel[s - q];
                if (s + q < channel.Length) b += model[q] * channel[s + q];
            }

            forward[t] = f;
            backward[t] = b;
        }

        var f0 = Typical(forward);
        var b0 = Typical(backward);
        for (var t = 0; t < length; t++)
        {
            if (Math.Abs(forward[t]) > times * f0 && Math.Abs(backward[t]) > times * b0)
            {
                for (var q = -1; q <= 1; q++) bad.Add(start + t + q);
            }
        }
    }

    /// <summary>The root mean square of the quieter nine tenths, plus one so silence has a floor.</summary>
    private static double Typical(double[] misses)
    {
        var squares = misses.Select(x => x * x).OrderBy(x => x).Take(Math.Max(1, misses.Length * 9 / 10)).ToArray();
        return Math.Sqrt(squares.Average()) + 1;
    }

    private static double[] Burg(ReadOnlySpan<double> x, int order)
    {
        var n = x.Length;
        var f = x.ToArray();
        var b = x.ToArray();
        var a = new double[order + 1];
        a[0] = 1;
        for (var m = 1; m <= order; m++)
        {
            double num = 0, den = 0;
            for (var t = m; t < n; t++)
            {
                num += f[t] * b[t - 1];
                den += f[t] * f[t] + b[t - 1] * b[t - 1];
            }

            var k = den == 0 ? 0 : -2 * num / den;
            var next = (double[])a.Clone();
            for (var i = 1; i <= m; i++) next[i] = a[i] + k * a[m - i];
            a = next;
            for (var t = n - 1; t >= m; t--)
            {
                var ft = f[t];
                f[t] = ft + k * b[t - 1];
                b[t] = b[t - 1] + k * ft;
            }
        }

        return a;
    }

    /// <summary>Fills the unknown samples, sorted and within a run, from the model fitted around them.</summary>
    private static void Interpolate(double[] channel, int[] unknown)
    {
        var lo = Math.Max(0, unknown[0] - Context);
        var hi = Math.Min(channel.Length, unknown[^1] + 1 + Context);
        var index = new Dictionary<int, int>();
        for (var i = 0; i < unknown.Length; i++) index[unknown[i]] = i;

        var model = Burg(channel.AsSpan(lo, hi - lo), Order);
        var u = unknown.Length;
        var m = new double[u, u];
        var v = new double[u];
        var row = new double[u];
        var held = new List<int>();
        for (var t = lo + Order; t < hi; t++)
        {
            double known = 0;
            held.Clear();
            for (var k = 0; k <= Order; k++)
            {
                var s = t - k;
                if (index.TryGetValue(s, out var j))
                {
                    if (row[j] == 0) held.Add(j);
                    row[j] += model[k];
                }
                else
                {
                    known += model[k] * channel[s];
                }
            }

            if (held.Count == 0) continue;
            foreach (var i in held)
            {
                v[i] += row[i] * known;
                foreach (var j in held) m[i, j] += row[i] * row[j];
            }

            foreach (var i in held) row[i] = 0;
        }

        for (var i = 0; i < u; i++) m[i, i] += 1e-6;
        var x = Solve(m, v);
        for (var i = 0; i < u; i++) channel[unknown[i]] = -x[i];
    }

    private static double[] Solve(double[,] matrix, double[] b)
    {
        var n = b.Length;
        var a = (double[,])matrix.Clone();
        var x = (double[])b.Clone();
        for (var c = 0; c < n; c++)
        {
            var pivot = c;
            for (var r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[pivot, c])) pivot = r;
            if (pivot != c)
            {
                for (var k = 0; k < n; k++) (a[c, k], a[pivot, k]) = (a[pivot, k], a[c, k]);
                (x[c], x[pivot]) = (x[pivot], x[c]);
            }

            for (var r = c + 1; r < n; r++)
            {
                var f = a[r, c] / a[c, c];
                if (f == 0) continue;
                for (var k = c; k < n; k++) a[r, k] -= f * a[c, k];
                x[r] -= f * x[c];
            }
        }

        for (var c = n - 1; c >= 0; c--)
        {
            var s = x[c];
            for (var k = c + 1; k < n; k++) s -= a[c, k] * x[k];
            x[c] = s / a[c, c];
        }

        return x;
    }
}
