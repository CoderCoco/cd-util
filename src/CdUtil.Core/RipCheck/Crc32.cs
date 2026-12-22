namespace CdUtil.Core.RipCheck;

/// <summary>
/// CRC-32 (reflected polynomial 0xEDB88320) as a bare register, started at zero and not inverted,
/// with the arithmetic that moves a register past bytes without reading them.
/// </summary>
internal static class Crc32
{
    private const uint Polynomial = 0xEDB88320;

    /// <summary>Eight tables of 256, for eight bytes at a step.</summary>
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[8 * 256];
        for (var n = 0; n < 256; n++)
        {
            var c = (uint)n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? Polynomial ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        for (var i = 256; i < table.Length; i++) table[i] = (table[i - 256] >> 8) ^ table[table[i - 256] & 0xFF];
        return table;
    }

    public static uint Append(uint register, ReadOnlySpan<byte> data)
    {
        var t = Table;
        var i = 0;
        for (; i + 8 <= data.Length; i += 8)
        {
            var low = register ^ System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i, 4));
            var high = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i + 4, 4));
            register = t[7 * 256 + (int)(low & 0xFF)] ^ t[6 * 256 + (int)((low >> 8) & 0xFF)]
                ^ t[5 * 256 + (int)((low >> 16) & 0xFF)] ^ t[4 * 256 + (int)(low >> 24)]
                ^ t[3 * 256 + (int)(high & 0xFF)] ^ t[2 * 256 + (int)((high >> 8) & 0xFF)]
                ^ t[256 + (int)((high >> 16) & 0xFF)] ^ t[(int)(high >> 24)];
        }
        for (; i < data.Length; i++) register = (register >> 8) ^ t[(register ^ data[i]) & 0xFF];
        return register;
    }

    /// <summary>x to the power 8n modulo the polynomial: what moving past n bytes multiplies by.</summary>
    public static uint PowerForBytes(long n)
    {
        var result = 1u << 31; // one
        var square = 1u << 23; // x to the 8
        for (; n > 0; n >>= 1)
        {
            if ((n & 1) != 0) result = Multiply(square, result);
            square = Multiply(square, square);
        }
        return result;
    }

    /// <summary>The product of two polynomials modulo the CRC's, bits reflected.</summary>
    public static uint Multiply(uint a, uint b)
    {
        var product = 0u;
        for (var bit = 1u << 31; bit != 0; bit >>= 1)
        {
            if ((a & bit) != 0) product ^= b;
            b = (b & 1) != 0 ? (b >> 1) ^ Polynomial : b >> 1;
        }
        return product;
    }

    /// <summary>
    /// The CRC-32 (initial value and final inversion 0xFFFFFFFF) of a stretch of
    /// <paramref name="bytes"/> bytes, from the registers of a running CRC before and after it.
    /// </summary>
    public static uint Between(uint before, uint after, long bytes)
        => after ^ Multiply(PowerForBytes(bytes), before ^ 0xFFFFFFFF) ^ 0xFFFFFFFF;
}
