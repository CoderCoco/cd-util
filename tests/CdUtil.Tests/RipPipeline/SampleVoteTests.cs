using System.Buffers.Binary;
using CdUtil.Core.RipPipeline;

namespace CdUtil.Tests.RipPipeline;

/// <summary>The per-sample vote over reads that never agreed.</summary>
public class SampleVoteTests
{
    /// <summary>A read holding these 16-bit little-endian samples, left and right in turn.</summary>
    private static byte[] Read(params ushort[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), samples[i]);
        return bytes;
    }

    // @spec RIP-163
    [Fact]
    public void Takes_the_value_most_reads_have_for_each_sample_of_each_channel()
    {
        var voted = SampleVote.Combine(new[] { Read(10, 20), Read(10, 21), Read(11, 21) });

        Assert.Equal(Read(10, 21), voted);
    }

    // @spec RIP-163
    [Fact]
    public void Can_build_audio_that_no_single_read_returned()
    {
        var reads = new[] { Read(9, 2, 3, 4), Read(1, 9, 3, 4), Read(1, 2, 9, 4), Read(1, 2, 3, 9) };

        Assert.Equal(Read(1, 2, 3, 4), SampleVote.Combine(reads));
    }

    // A value need only lead every other value, not be in more than half of the reads.
    // @spec RIP-163
    [Fact]
    public void Takes_a_value_that_leads_without_being_a_majority()
    {
        var reads = new[] { Read(7), Read(7), Read(1), Read(2), Read(3) };

        Assert.Equal(Read(7), SampleVote.Combine(reads));
    }

    // @spec RIP-163
    [Theory]
    [InlineData(new[] { 1, 1, 2, 2 }, 2)]
    [InlineData(new[] { 1, 1, 2, 2, 3 }, 3)] // the most recent read's value, though it is not one of the leaders
    [InlineData(new[] { 1, 2, 3 }, 3)]
    public void Takes_the_most_recent_reads_value_where_no_value_leads(int[] values, int expected)
    {
        var reads = values.Select(v => Read((ushort)v)).ToArray();

        Assert.Equal(Read((ushort)expected), SampleVote.Combine(reads));
    }

    // @spec RIP-163
    [Fact]
    public void Of_two_reads_keeps_what_they_share_and_the_later_one_elsewhere()
    {
        var voted = SampleVote.Combine(new[] { Read(1, 2, 3), Read(1, 8, 9) });

        Assert.Equal(Read(1, 8, 9), voted);
    }

    // @spec RIP-163
    [Fact]
    public void Votes_on_whole_samples_not_on_bytes()
    {
        // Byte by byte the low byte 0x02 would win; no whole sample occurs twice.
        var reads = new[] { Read(0x0102), Read(0x0302), Read(0x0405) };

        Assert.Equal(Read(0x0405), SampleVote.Combine(reads));
    }

    // @spec RIP-163
    [Fact]
    public void Votes_over_10_reads()
    {
        var reads = Enumerable.Range(0, 10)
            .Select(n => Read((ushort)(n < 4 ? 500 : 600 + n), (ushort)(n % 2), (ushort)(1000 + n)))
            .ToArray();

        // 500 leads with four of ten; the second sample ties five each; the third never repeats.
        Assert.Equal(Read(500, 1, 1009), SampleVote.Combine(reads));
    }
}
