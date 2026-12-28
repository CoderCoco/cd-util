namespace CdUtil.Core.DiscRepair;

/// <summary>
/// GF(2^16) with polynomial 0x1100B and generator 2, and the Reed-Solomon decoding of one
/// column whose code has its roots from 2^0.
/// </summary>
internal static class Galois
{
    private const int Order = 65535;
    private const int Polynomial = 0x1100B;

    private static readonly ushort[] Exp = new ushort[2 * Order];
    private static readonly int[] Log = new int[Order + 1];

    /// <summary>The remainder of h·x^16, for bringing a shifted word back into the field.</summary>
    public static readonly ushort[] Reduce = new ushort[1 << 15];

    static Galois()
    {
        var value = 1;
        for (var i = 0; i < Order; i++)
        {
            Exp[i] = Exp[i + Order] = (ushort)value;
            Log[value] = i;
            value <<= 1;
            if ((value & 0x10000) != 0) value ^= Polynomial;
        }

        for (var h = 1; h < Reduce.Length; h++)
        {
            var product = 0;
            for (var bit = 0; bit < 15; bit++)
                if ((h & (1 << bit)) != 0) product ^= Exp[16 + bit];
            Reduce[h] = (ushort)product;
        }
    }

    public static ushort Times(ushort a, ushort b) => a == 0 || b == 0 ? (ushort)0 : Exp[Log[a] + Log[b]];

    public static ushort Power(long exponent) => Exp[(int)(((exponent % Order) + Order) % Order)];

    /// <summary>The logarithm to base 2 of a word that is not zero.</summary>
    public static int LogOf(ushort value) => Log[value];

    private static ushort Over(ushort a, ushort b) => a == 0 ? (ushort)0 : Exp[Log[a] - Log[b] + Order];

    /// <summary>
    /// Berlekamp-Massey: the error locator of <paramref name="syndromes"/>, lowest degree first,
    /// or null when it would take more errors than half their number.
    /// </summary>
    public static ushort[]? Locator(ReadOnlySpan<ushort> syndromes)
    {
        var n = syndromes.Length;
        var current = new ushort[n + 1];
        var previous = new ushort[n + 1];
        current[0] = previous[0] = 1;
        var degree = 0;
        var gap = 1;
        ushort divisor = 1;
        for (var k = 0; k < n; k++)
        {
            var discrepancy = syndromes[k];
            for (var i = 1; i <= degree; i++) discrepancy ^= Times(current[i], syndromes[k - i]);
            if (discrepancy == 0)
            {
                gap++;
                continue;
            }

            var scale = Over(discrepancy, divisor);
            var kept = 2 * degree <= k ? (ushort[])current.Clone() : null;
            for (var i = 0; i + gap <= n; i++) current[i + gap] ^= Times(scale, previous[i]);
            if (kept is null)
            {
                gap++;
                continue;
            }

            degree = k + 1 - degree;
            previous = kept;
            divisor = discrepancy;
            gap = 1;
        }

        if (2 * degree > n || current[degree] == 0 && degree > 0) return null;
        return current[..(degree + 1)];
    }

    /// <summary>
    /// The powers p, below <paramref name="rows"/>, at which the locator has its roots 2^-p, or
    /// null when it does not have as many of them as its degree.
    /// </summary>
    public static int[]? Roots(ushort[] locator, int rows)
    {
        var degree = locator.Length - 1;
        var found = new int[degree];
        if (degree == 0) return found;
        if (degree == 1)
        {
            var p = Log[locator[1]];
            if (p >= rows) return null;
            found[0] = p;
            return found;
        }

        // Each term is kept as its logarithm and stepped by its degree from one power to the next.
        Span<int> logs = stackalloc int[degree];
        Span<int> steps = stackalloc int[degree];
        var terms = 0;
        for (var j = 1; j <= degree; j++)
        {
            if (locator[j] == 0) continue;
            logs[terms] = Log[locator[j]];
            steps[terms++] = j;
        }

        var count = 0;
        for (var p = 0; p < rows; p++)
        {
            var sum = 1;
            for (var t = 0; t < terms; t++)
            {
                sum ^= Exp[logs[t]];
                logs[t] -= steps[t];
                if (logs[t] < 0) logs[t] += Order;
            }

            if (sum != 0) continue;
            found[count++] = p;
            if (count == degree) return found;
        }

        return null;
    }

    /// <summary>Forney: the value of the error at each root.</summary>
    public static ushort[] Values(ReadOnlySpan<ushort> syndromes, ushort[] locator, int[] powers)
    {
        var degree = locator.Length - 1;
        var evaluator = new ushort[degree];
        for (var i = 0; i < degree; i++)
            for (var j = 0; j <= i; j++)
                evaluator[i] ^= Times(syndromes[i - j], locator[j]);

        var values = new ushort[powers.Length];
        for (var k = 0; k < powers.Length; k++)
        {
            var inverse = Power(-powers[k]);
            ushort top = 0;
            for (var i = degree - 1; i >= 0; i--) top = (ushort)(Times(top, inverse) ^ evaluator[i]);
            // In a field of characteristic 2 the derivative keeps the odd terms only.
            ushort bottom = 0;
            var square = Times(inverse, inverse);
            for (var i = (degree - 1) | 1; i >= 1; i -= 2)
                bottom = (ushort)(Times(bottom, square) ^ (i <= degree ? locator[i] : 0));
            values[k] = Times(Power(powers[k]), Over(top, bottom));
        }

        return values;
    }
}
