using System.Buffers.Binary;
using System.Text;
using CdUtil.App.Platform;

namespace CdUtil.App.Tests.Platform;

public class DeviceProtocolTests
{
    [Fact]
    public void Control_codes_match_the_windows_headers()
    {
        Assert.Equal(0x00024054u, DeviceProtocol.IoctlCdromReadTocEx);
        Assert.Equal(0x0002403Eu, DeviceProtocol.IoctlCdromRawRead);
        Assert.Equal(0x00024060u, DeviceProtocol.IoctlCdromSetSpeed);
        Assert.Equal(0x002D0800u, DeviceProtocol.IoctlStorageCheckVerify2);
        Assert.Equal(0x002D4808u, DeviceProtocol.IoctlStorageEjectMedia);
        Assert.Equal(0x002D1400u, DeviceProtocol.IoctlStorageQueryProperty);
        Assert.Equal(0x002D1080u, DeviceProtocol.IoctlStorageGetDeviceNumber);
    }

    // @spec DRIVE-020
    [Fact]
    public void Full_toc_request_asks_for_msf_addresses_from_session_one()
        => Assert.Equal(new byte[] { 0x82, 1, 0, 0 }, DeviceProtocol.FullTocRequest());

    // @spec DRIVE-021
    [Fact]
    public void Cd_text_request_uses_format_five()
        => Assert.Equal(new byte[] { 0x05, 0, 0, 0 }, DeviceProtocol.CdTextRequest());

    // @spec DRIVE-022
    [Fact]
    public void Raw_read_request_addresses_sectors_in_units_of_2048_bytes()
    {
        var request = DeviceProtocol.RawReadRequest(1000, 26);

        Assert.Equal(16, request.Length);
        Assert.Equal(1000L * 2048, BinaryPrimitives.ReadInt64LittleEndian(request));
        Assert.Equal(26, BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(8)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(12)));
    }

    // @spec DRIVE-024
    [Fact]
    public void Set_speed_request_leaves_the_write_speed_at_maximum()
    {
        Assert.Equal(
            new byte[] { 0, 0, 0, 0, 0x10, 0x0B, 0xFF, 0xFF, 0, 0, 0, 0 },
            DeviceProtocol.SetSpeedRequest(2832));
        Assert.Equal(0xFF, DeviceProtocol.SetSpeedRequest(1_000_000)[4]);
        Assert.Equal(0xFF, DeviceProtocol.SetSpeedRequest(1_000_000)[5]);
    }

    // @spec DRIVE-020
    [Fact]
    public void Full_toc_response_is_trimmed_to_its_length_field()
    {
        var buffer = new byte[40];
        buffer[1] = 13; // 2 header bytes after the length, one 11-byte descriptor
        buffer[2] = 1;

        Assert.Equal(15, DeviceProtocol.TrimFullToc(buffer).Length);
    }

    // @spec DRIVE-021
    [Fact]
    public void Cd_text_response_loses_its_header_and_keeps_whole_packs()
    {
        var buffer = new byte[4 + 36 + 5];
        BinaryPrimitives.WriteUInt16BigEndian(buffer, 2 + 36);
        buffer[4] = 0x80;
        buffer[22] = 0x81;

        var packs = DeviceProtocol.CdTextPacks(buffer);

        Assert.Equal(36, packs.Length);
        Assert.Equal(0x80, packs[0]);
        Assert.Equal(0x81, packs[18]);
    }

    // @spec DRIVE-021
    [Fact]
    public void Cd_text_response_with_only_a_header_holds_no_packs()
    {
        Assert.Empty(DeviceProtocol.CdTextPacks(new byte[] { 0, 2, 0, 0 }));
        Assert.Empty(DeviceProtocol.CdTextPacks([]));
    }

    // @spec DRIVE-001, DRIVE-002
    [Fact]
    public void Device_descriptor_strings_are_trimmed_and_a_blank_serial_is_none()
    {
        var buffer = new byte[128];
        Put(12, 40, "ACME    ");
        Put(16, 50, "  Disc Reader ");
        Put(20, 66, "1.02");
        Put(24, 72, "    ");

        var descriptor = DeviceProtocol.ParseDescriptor(buffer);

        Assert.Equal(("ACME", "Disc Reader", "1.02", (string?)null), descriptor);

        void Put(int offsetField, int at, string text)
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offsetField), at);
            Encoding.ASCII.GetBytes(text + "\0").CopyTo(buffer, at);
        }
    }

    [Fact]
    public void Absent_descriptor_strings_are_empty()
        => Assert.Equal(("", "", "", (string?)null), DeviceProtocol.ParseDescriptor(new byte[40]));

    // @spec DRIVE-012, DRIVE-013
    [Theory]
    [InlineData(0x00000000u, false, true)]   // ready
    [InlineData(0xC0000013u, true, false)]   // no media in device
    [InlineData(0x80000016u, false, true)]   // verify required: a disc was just put in
    [InlineData(0xC0000014u, false, true)]   // unrecognised media
    [InlineData(0xC00000A3u, true, true)]    // busy: keeps what was last known
    [InlineData(0xC00000A3u, false, false)]
    [InlineData(0xC0000185u, true, true)]    // I/O error says nothing about the tray
    public void Media_is_reported_absent_only_when_the_drive_says_so(uint status, bool before, bool expected)
        => Assert.Equal(expected, DeviceProtocol.MediaPresent(status, before));

    [Theory]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(87, true)]
    [InlineData(21, false)]
    [InlineData(1117, false)]
    public void Only_a_refused_request_counts_as_unsupported(int error, bool refused)
        => Assert.Equal(refused, DeviceProtocol.IsRefusal(error));
}
