using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscRepair;

/// <summary>
/// The arithmetic a graphics card may take over, done on the processor: what <see cref="Contracts.IRepairCard"/>
/// names, with the same answers.
/// </summary>
internal static class ProcessorMath
{
    /// <summary>Keeps a loop on the scheduler its caller is on, which limits the threads at it.</summary>
    private static ParallelOptions Here() => new() { TaskScheduler = TaskScheduler.Current };

    private const int Stride = 11760;

    /// <summary>The syndromes of whole rows, from none, as <see cref="Contracts.IRepairCard.Syndromes"/> defines them.</summary>
    public static void Syndromes(ReadOnlySpan<ushort> rows, int levels, Span<ushort> into)
    {
        var count = rows.Length / Stride;
        into[..(levels * Stride)].Clear();
        for (var x = 0; x < levels; x++)
        {
            var level = into.Slice(x * Stride, Stride);
            var c = 0;
            if (Vector256.IsHardwareAccelerated)
            {
                var polynomial = Vector256.Create((ushort)0x100B);
                ref var start = ref MemoryMarshal.GetReference(rows);
                for (; c + 16 <= Stride; c += 16)
                {
                    var v = Vector256<ushort>.Zero;
                    for (var r = 0; r < count; r++)
                    {
                        for (var k = 0; k < x; k++)
                            v = (v + v) ^ (Vector256.ShiftRightArithmetic(v.AsInt16(), 15).AsUInt16() & polynomial);
                        v ^= Vector256.LoadUnsafe(ref start, (nuint)(r * Stride + c));
                    }

                    v.StoreUnsafe(ref MemoryMarshal.GetReference(level), (nuint)c);
                }
            }

            var reduce = Galois.Reduce;
            for (; c < Stride; c++)
            {
                var v = 0;
                for (var r = 0; r < count; r++)
                {
                    var shifted = v << x;
                    v = (ushort)(shifted ^ reduce[shifted >> 16] ^ rows[r * Stride + c]);
                }

                level[c] = (ushort)v;
            }
        }
    }

    /// <summary>Every guess of each set's three words, as <see cref="Contracts.IRepairCard.Guess"/> defines it.</summary>
    public static void Guess(ReadOnlySpan<uint> sets, Span<uint> results)
    {
        var all = sets.ToArray();
        var count = all.Length / GuessSets.SetSize;
        var into = new uint[count * GuessSets.ResultSize];
        Parallel.For(0, count * GuessSets.Span, Here(), job =>
        {
            var set = job / GuessSets.Span;
            var second = job % GuessSets.Span;
            for (var third = 0; third < GuessSets.Span; third++)
            {
                var cell = second * GuessSets.Span + third;
                var (fits, best, at) = Cell(all.AsSpan(set * GuessSets.SetSize, GuessSets.SetSize), cell);
                var o = set * GuessSets.ResultSize + 3 * cell;
                into[o] = fits;
                into[o + 1] = best;
                into[o + 2] = at;
            }
        });
        into.CopyTo(results);
    }

    private static (uint Fits, uint Best, uint At) Cell(ReadOnlySpan<uint> s, int cell)
    {
        const int Reach = GuessSets.Reach;
        var db = cell / GuessSets.Span - Reach;
        var dc = cell % GuessSets.Span - Reach;
        var eb = (ushort)(s[115] ^ (uint)((int)s[116] + db));
        var ec = (ushort)(s[117] ^ (uint)((int)s[118] + dc));
        if (eb == 0 || ec == 0) return (0, uint.MaxValue, 0);
        var n = (int)s[0];
        Span<ushort> d = stackalloc ushort[16];
        for (var i = 0; i < n; i++)
            d[i] = (ushort)(s[1 + 7 * i] ^ Galois.Times((ushort)s[3 + 7 * i], eb) ^ Galois.Times((ushort)s[4 + 7 * i], ec));
        uint fits = 0, best = uint.MaxValue, at = 0;
        for (var da = -Reach; da <= Reach; da++)
        {
            var ea = (ushort)(s[113] ^ (uint)((int)s[114] + da));
            if (ea == 0) continue;
            var sum = (uint)(Math.Abs(da) + Math.Abs(db) + Math.Abs(dc));
            var ok = true;
            for (var i = 0; i < n && ok; i++)
            {
                var x = (ushort)(d[i] ^ Galois.Times((ushort)s[2 + 7 * i], ea));
                var off = Math.Abs((short)(ushort)(s[5 + 7 * i] ^ x) - (int)s[6 + 7 * i]);
                if (x == 0 || off > (int)s[7 + 7 * i]) ok = false;
                else sum += (uint)off;
            }

            if (!ok) continue;
            fits++;
            if (sum < best)
            {
                best = sum;
                at = (uint)((da + Reach) * GuessSets.Cells + cell);
            }
        }

        return (fits, best, at);
    }

    /// <summary>The roots of each locator, as <see cref="Contracts.IRepairCard.Roots"/> defines them, spread over the cores.</summary>
    public static int[]?[] Roots(IReadOnlyList<ushort[]> locators, int rows)
    {
        var found = new int[]?[locators.Count];
        Parallel.For(0, locators.Count, Here(), i => found[i] = Galois.Roots(locators[i], rows));
        return found;
    }
}
