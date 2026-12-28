using System.Text;

namespace CdUtil.Core.RipPipeline;

/// <summary>
/// A small network that has learnt one disc's sound: from the 32 samples either side of a run of up
/// to 8 wrong samples of one channel, it gives the run. It learns how the music departs from a
/// straight line across the gap, scaled by the loudness around it. Plain C#, on the processor.
/// </summary>
internal sealed class SoundModel
{
    public const int Context = 32;
    public const int LongestRun = 8;
    public const int Steps = 20_000;
    public const int Batch = 64;

    private const int Hidden = 256;
    private const int Inputs = 2 * Context + LongestRun;
    private const int Version = 1;
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("CDSM");

    private readonly float[][] _weights;

    private SoundModel(float[][] weights) => _weights = weights;

    private float[] W1 => _weights[0];
    private float[] B1 => _weights[1];
    private float[] W2 => _weights[2];
    private float[] B2 => _weights[3];
    private float[] W3 => _weights[4];
    private float[] B3 => _weights[5];

    private static int[] Sizes => new[] { Hidden * Inputs, Hidden, Hidden * Hidden, Hidden, LongestRun * Hidden, LongestRun };

    /// <summary>
    /// Learns from channels of known-good audio, each at least long enough for a run with its context,
    /// reporting the share of steps done.
    /// </summary>
    // @spec RIP-281
    public static SoundModel Learn(
        IReadOnlyList<short[]> channels, int steps, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var usable = channels.Where(c => c.Length > 2 * Context + LongestRun + 2).ToArray();
        if (usable.Length == 0) throw new ArgumentException("No audio long enough to learn from.", nameof(channels));

        var seed = new Random(7);
        var fans = new[] { Inputs, 0, Hidden, 0, Hidden, 0 };
        var weights = Sizes.Select((n, p) => fans[p] == 0 ? new float[n] : Init(n, fans[p], seed)).ToArray();
        var model = new SoundModel(weights);
        var threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        var m = Sizes.Select(n => new float[n]).ToArray();
        var v = Sizes.Select(n => new float[n]).ToArray();
        var grads = Enumerable.Range(0, threads).Select(_ => Sizes.Select(n => new float[n]).ToArray()).ToArray();
        var randoms = Enumerable.Range(0, threads).Select(t => new Random(100 + t)).ToArray();
        var each = Math.Max(1, Batch / threads);
        var reported = -1;
        for (var step = 1; step <= steps; step++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads, TaskScheduler = TaskScheduler.Current }, t =>
                model.Gradient(usable, randoms[t], each, threads * each, grads[t]));
            model.Adam(grads, m, v, step, steps);
            var share = (int)((long)step * 100 / steps);
            if (share != reported)
            {
                reported = share;
                progress?.Report(share / 100.0);
            }
        }

        return model;
    }

    /// <summary>Fills a run of 1 to 8 samples of one channel at <paramref name="at"/> from the samples either side.</summary>
    // @spec RIP-280
    public void Fill(double[] channel, int at, int length)
    {
        var x = new float[Inputs];
        var (h1, h2, y) = (new float[Hidden], new float[Hidden], new float[LongestRun]);
        var (scale, left, right) = Input(channel, at, length, x);
        Forward(x, h1, h2, y);
        for (var i = 0; i < length; i++) channel[at + i] = left + (right - left) * (i + 1) / (length + 1) + y[i] * scale;
    }

    /// <summary>Whether a run at <paramref name="at"/> has room for its context in a channel this long.</summary>
    public static bool Fits(int channelLength, int at, int length) =>
        length is >= 1 and <= LongestRun && at - Context >= 0 && at + length + Context <= channelLength;

    public void Save(Stream stream)
    {
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write(Hidden);
        foreach (var array in _weights) foreach (var w in array) writer.Write(w);
    }

    /// <summary>The model kept in a stream; null where it is not one this build can use.</summary>
    public static SoundModel? Load(Stream stream)
    {
        try
        {
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
            if (!reader.ReadBytes(4).AsSpan().SequenceEqual(Magic) || reader.ReadInt32() != Version || reader.ReadInt32() != Hidden) return null;
            var weights = Sizes.Select(n => new float[n]).ToArray();
            foreach (var array in weights) for (var i = 0; i < array.Length; i++) array[i] = reader.ReadSingle();
            return new SoundModel(weights);
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    private static float[] Init(int n, int fan, Random random)
    {
        var a = new float[n];
        var s = MathF.Sqrt(2f / fan) * 1.7f;
        for (var i = 0; i < n; i++) a[i] = (float)(random.NextDouble() * 2 - 1) * s;
        return a;
    }

    private static (float Scale, double Left, double Right) Input(IReadOnlyList<double> channel, int at, int length, float[] x)
    {
        double sum = 0;
        for (var i = 0; i < Context; i++)
        {
            var a = channel[at - Context + i];
            var b = channel[at + length + i];
            sum += a * a + b * b;
        }

        var scale = (float)Math.Sqrt(sum / (2 * Context)) + 8;
        for (var i = 0; i < Context; i++)
        {
            x[i] = (float)(channel[at - Context + i] / scale);
            x[Context + i] = (float)(channel[at + length + i] / scale);
        }

        for (var i = 0; i < LongestRun; i++) x[2 * Context + i] = i < length ? 1 : 0;
        return (scale, channel[at - 1], channel[at + length]);
    }

    private void Forward(float[] x, float[] h1, float[] h2, float[] y)
    {
        Layer(W1, B1, x, h1, Inputs, relu: true);
        Layer(W2, B2, h1, h2, Hidden, relu: true);
        Layer(W3, B3, h2, y, Hidden, relu: false);
    }

    private static void Layer(float[] w, float[] b, float[] input, float[] output, int width, bool relu)
    {
        for (var j = 0; j < output.Length; j++)
        {
            var a = b[j] + Dot(w.AsSpan(j * width, width), input);
            output[j] = relu && a < 0 ? 0 : a;
        }
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var size = System.Numerics.Vector<float>.Count;
        var sum = System.Numerics.Vector<float>.Zero;
        var i = 0;
        for (; i <= a.Length - size; i += size) sum += new System.Numerics.Vector<float>(a[i..]) * new System.Numerics.Vector<float>(b[i..]);
        var total = System.Numerics.Vector.Dot(sum, System.Numerics.Vector<float>.One);
        for (; i < a.Length; i++) total += a[i] * b[i];
        return total;
    }

    /// <summary>Adds <paramref name="d"/> times <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static void Axpy(float d, ReadOnlySpan<float> from, Span<float> to)
    {
        var size = System.Numerics.Vector<float>.Count;
        var times = new System.Numerics.Vector<float>(d);
        var i = 0;
        for (; i <= to.Length - size; i += size) (new System.Numerics.Vector<float>(to[i..]) + times * new System.Numerics.Vector<float>(from[i..])).CopyTo(to[i..]);
        for (; i < to.Length; i++) to[i] += d * from[i];
    }

    /// <summary>Adds to <paramref name="g"/> the gradient of the squared miss over some examples.</summary>
    private void Gradient(short[][] channels, Random random, int examples, int batch, float[][] g)
    {
        foreach (var a in g) Array.Clear(a);
        var x = new float[Inputs];
        var (h1, h2, y) = (new float[Hidden], new float[Hidden], new float[LongestRun]);
        var (d3, d2, d1) = (new float[LongestRun], new float[Hidden], new float[Hidden]);
        var window = new double[2 * Context + LongestRun];
        for (var e = 0; e < examples; e++)
        {
            var channel = channels[random.Next(channels.Length)];
            var length = 1 << random.Next(4);
            var at = random.Next(Context, channel.Length - Context - length);
            for (var i = 0; i < 2 * Context + length; i++) window[i] = channel[at - Context + i];
            var (scale, left, right) = Input(window, Context, length, x);
            Forward(x, h1, h2, y);
            for (var i = 0; i < LongestRun; i++)
            {
                if (i >= length)
                {
                    d3[i] = 0;
                    continue;
                }

                var line = left + (right - left) * (i + 1) / (length + 1);
                var target = (float)((channel[at + i] - line) / scale);
                d3[i] = 2 * (y[i] - target) / batch;
            }

            Array.Clear(d2);
            for (var j = 0; j < LongestRun; j++)
            {
                if (d3[j] == 0) continue;
                g[5][j] += d3[j];
                var o = j * Hidden;
                for (var i = 0; i < Hidden; i++)
                {
                    g[4][o + i] += d3[j] * h2[i];
                    d2[i] += d3[j] * W3[o + i];
                }
            }

            Array.Clear(d1);
            for (var j = 0; j < Hidden; j++)
            {
                if (h2[j] <= 0) continue;
                var d = d2[j];
                g[3][j] += d;
                var o = j * Hidden;
                Axpy(d, h1, g[2].AsSpan(o, Hidden));
                Axpy(d, W2.AsSpan(o, Hidden), d1);
            }

            for (var j = 0; j < Hidden; j++)
            {
                if (h1[j] <= 0) continue;
                var d = d1[j];
                g[1][j] += d;
                Axpy(d, x, g[0].AsSpan(j * Inputs, Inputs));
            }
        }
    }

    private void Adam(float[][][] grads, float[][] m, float[][] v, int step, int steps)
    {
        float rate = step < steps * 0.7 ? 1e-3f : 2e-4f, b1 = 0.9f, b2 = 0.999f;
        float c1 = 1 - MathF.Pow(b1, step), c2 = 1 - MathF.Pow(b2, step);
        for (var p = 0; p < _weights.Length; p++)
        {
            var (w, mm, vv) = (_weights[p], m[p], v[p]);
            for (var i = 0; i < w.Length; i++)
            {
                float gi = 0;
                foreach (var g in grads) gi += g[p][i];
                mm[i] = b1 * mm[i] + (1 - b1) * gi;
                vv[i] = b2 * vv[i] + (1 - b2) * gi * gi;
                w[i] -= rate * (mm[i] / c1) / (MathF.Sqrt(vv[i] / c2) + 1e-8f);
            }
        }
    }
}
