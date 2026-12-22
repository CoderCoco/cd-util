using System.Buffers.Binary;

namespace CdUtil.Core.RipPipeline;

/// <summary>Builds one piece of audio out of several reads of it that never agreed.</summary>
public static class SampleVote
{
    private const int SampleBytes = 2;

    /// <summary>
    /// For each 16-bit sample, the value in more of the reads than any other, and the most recent
    /// read's where no single value is. Left and right samples are interleaved, so each channel is
    /// voted on its own. The reads are of equal, even length, oldest first.
    /// </summary>
    // @spec RIP-163
    public static byte[] Combine(IReadOnlyList<byte[]> reads)
    {
        var latest = reads[^1];
        var result = (byte[])latest.Clone();
        var values = new ushort[reads.Count];

        for (var at = 0; at + SampleBytes <= result.Length; at += SampleBytes)
        {
            for (var r = 0; r < values.Length; r++)
                values[r] = BinaryPrimitives.ReadUInt16LittleEndian(reads[r].AsSpan(at));

            // Sorted, equal values stand together: find the longest run and whether it is alone.
            Array.Sort(values);
            var most = 0;
            var alone = false;
            ushort leader = 0;
            for (var i = 0; i < values.Length;)
            {
                var end = i + 1;
                while (end < values.Length && values[end] == values[i]) end++;
                if (end - i > most)
                {
                    most = end - i;
                    leader = values[i];
                    alone = true;
                }
                else if (end - i == most) alone = false;
                i = end;
            }

            if (alone) BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(at), leader);
        }

        return result;
    }
}
