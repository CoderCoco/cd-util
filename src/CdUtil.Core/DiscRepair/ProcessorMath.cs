using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace CdUtil.Core.DiscRepair;

/// <summary>
/// The arithmetic a graphics card may take over, done on the processor: what <see cref="Contracts.IRepairCard"/>
/// names, with the same answers.
/// </summary>
internal static class ProcessorMath
{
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

    /// <summary>The roots of each locator, as <see cref="Contracts.IRepairCard.Roots"/> defines them, spread over the cores.</summary>
    public static int[]?[] Roots(IReadOnlyList<ushort[]> locators, int rows)
    {
        var found = new int[]?[locators.Count];
        Parallel.For(0, locators.Count, i => found[i] = Galois.Roots(locators[i], rows));
        return found;
    }
}
