using System.Text;
using CdUtil.App.Platform;

namespace CdUtil.App.Tests.Platform;

public class DiscCodeProtocolTests
{
    // Header of 4, format code, three bytes, the valid bit, then the code.
    private static byte[] Reply(bool valid, string code)
    {
        var reply = new byte[DeviceProtocol.QChannelBufferBytes];
        reply[8] = valid ? (byte)0x80 : (byte)0;
        Encoding.ASCII.GetBytes(code).CopyTo(reply, 9);
        return reply;
    }

    // @spec DRIVE-070
    [Fact]
    public void The_requests_name_the_format_and_the_track()
    {
        Assert.Equal(0x0002402Cu, DeviceProtocol.IoctlCdromReadQChannel);
        Assert.Equal(new byte[] { 2, 0 }, DeviceProtocol.MediaCatalogRequest());
        Assert.Equal(new byte[] { 3, 5 }, DeviceProtocol.IsrcRequest(5));
    }

    // @spec DRIVE-073
    [Theory]
    [InlineData(true, "0743215587240", "0743215587240")]
    [InlineData(false, "0743215587240", null)]
    [InlineData(true, "0000000000000", null)]
    [InlineData(true, "07432", null)]
    public void A_catalog_number_counts_only_when_valid_and_well_formed(bool valid, string code, string? expected)
        => Assert.Equal(expected, DeviceProtocol.MediaCatalogNumber(Reply(valid, code)));

    // @spec DRIVE-073
    [Theory]
    [InlineData(true, "USRC19800412", "USRC19800412")]
    [InlineData(false, "USRC19800412", null)]
    [InlineData(true, "000000000000", null)]
    [InlineData(true, "USRC1980", null)]
    public void An_ISRC_counts_only_when_valid_and_well_formed(bool valid, string code, string? expected)
        => Assert.Equal(expected, DeviceProtocol.Isrc(Reply(valid, code)));

    // @spec DRIVE-073
    [Fact]
    public void A_short_reply_gives_nothing()
        => Assert.Null(DeviceProtocol.MediaCatalogNumber(new byte[4]));
}
