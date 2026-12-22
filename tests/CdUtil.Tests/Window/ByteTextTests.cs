using CdUtil.Core.Window;

namespace CdUtil.Tests.Window;

/// <summary>Read speeds and amounts of audio, in bytes.</summary>
public class ByteTextTests
{
    // @spec UI-210
    [Theory]
    [InlineData(0, "0 KB/s")]
    [InlineData(1, "172 KB/s")]
    [InlineData(5, "861 KB/s")]
    [InlineData(6, "1.0 MB/s")]
    [InlineData(38, "6.4 MB/s")]
    public void A_speed_is_written_in_bytes_a_second(double multiple, string expected) =>
        Assert.Equal(expected, ByteText.Speed(multiple));

    // @spec UI-211
    [Theory]
    [InlineData(0, "0 KB")]
    [InlineData(655_360, "640 KB")]
    [InlineData(1_048_575, "1023 KB")]
    [InlineData(1_048_576, "1 MB")]
    [InlineData(432_537_599, "412 MB")]
    public void An_amount_read_is_rounded_down(long bytes, string expected) =>
        Assert.Equal(expected, ByteText.AmountRead(bytes));

    // @spec UI-211
    [Theory]
    [InlineData(655_871, "640 KB")]
    [InlineData(736_000_000, "702 MB")]
    [InlineData(736_600_000, "702 MB")]
    [InlineData(736_700_000, "703 MB")]
    public void A_total_is_rounded_to_the_nearest(long bytes, string expected) =>
        Assert.Equal(expected, ByteText.AmountTotal(bytes));

    // @spec UI-217
    [Theory]
    [InlineData(432_013_312, 736_100_000, "412 of 702 MB")]
    [InlineData(655_360, 736_100_000, "640 KB of 702 MB")]
    [InlineData(736_700_000, 736_700_000, "703 of 703 MB")]
    public void Audio_read_is_written_out_of_the_total(long read, long total, string expected) =>
        Assert.Equal(expected, ByteText.Progress(read, total));
}
