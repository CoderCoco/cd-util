using System.Buffers.Binary;
using System.Text;
using CdUtil.App.Platform;
using CdUtil.Core.DriveAccess;

namespace CdUtil.App.Tests.Platform;

public class DeviceProtocolTests
{
    [Fact]
    public void Control_codes_match_the_windows_headers()
    {
        Assert.Equal(0x00024054u, DeviceProtocol.IoctlCdromReadTocEx);
        Assert.Equal(0x0002403Eu, DeviceProtocol.IoctlCdromRawRead);
        Assert.Equal(0x00024060u, DeviceProtocol.IoctlCdromSetSpeed);
        Assert.Equal(0x00024070u, DeviceProtocol.IoctlCdromGetPerformance);
        Assert.Equal(0x0004D004u, DeviceProtocol.IoctlScsiPassThrough);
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

    // @spec DRIVE-051
    [Fact]
    public void Performance_request_asks_for_the_nominal_read_performance()
        => Assert.Equal(
            new byte[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 },
            DeviceProtocol.ReadPerformanceRequest());

    // @spec DRIVE-051
    [Fact]
    public void Maximum_read_speed_is_the_fastest_of_both_ends_of_every_extent()
    {
        var response = PerformanceResponse((1764, 4234), (4234, 3000));

        Assert.Equal(4234, DeviceProtocol.MaxReadSpeedKbPerSec(response));
    }

    // @spec DRIVE-051
    [Fact]
    public void Descriptors_beyond_the_stated_length_are_ignored()
    {
        var response = PerformanceResponse((1764, 2000), (9000, 9000));
        BinaryPrimitives.WriteUInt32BigEndian(response, 4 + 16);

        Assert.Equal(2000, DeviceProtocol.MaxReadSpeedKbPerSec(response));
    }

    // @spec DRIVE-052
    [Fact]
    public void A_response_naming_no_speed_has_no_maximum()
    {
        Assert.Null(DeviceProtocol.MaxReadSpeedKbPerSec([]));
        Assert.Null(DeviceProtocol.MaxReadSpeedKbPerSec(PerformanceResponse()));
        Assert.Null(DeviceProtocol.MaxReadSpeedKbPerSec(PerformanceResponse((0, 0))));
        var exceptions = PerformanceResponse((1764, 4234));
        exceptions[4] = 0x01;
        Assert.Null(DeviceProtocol.MaxReadSpeedKbPerSec(exceptions));
    }

    private static byte[] PerformanceResponse(params (uint Start, uint End)[] extents)
    {
        var response = new byte[8 + (16 * extents.Length)];
        BinaryPrimitives.WriteUInt32BigEndian(response, (uint)response.Length - 4);
        for (var i = 0; i < extents.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(response.AsSpan(8 + (16 * i) + 4), extents[i].Start);
            BinaryPrimitives.WriteUInt32BigEndian(response.AsSpan(8 + (16 * i) + 12), extents[i].End);
        }

        return response;
    }

    // @spec DRIVE-053, DRIVE-055
    [Fact]
    public void The_pass_through_request_is_a_read_only_mode_sense_of_page_2Ah()
    {
        var request = DeviceProtocol.ModeSensePassThroughRequest();

        // SCSI_PASS_THROUGH on x64 is 56 bytes; 32 bytes of sense and 256 of data follow it.
        Assert.Equal(56 + 32 + 256, request.Length);
        Assert.Equal(56, BinaryPrimitives.ReadUInt16LittleEndian(request));
        Assert.Equal(10, request[6]); // CdbLength
        Assert.Equal(32, request[7]); // SenseInfoLength
        Assert.Equal(1, request[8]); // SCSI_IOCTL_DATA_IN
        Assert.Equal(256u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(12)));
        Assert.Equal(8u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(16))); // seconds
        Assert.Equal(88UL, BinaryPrimitives.ReadUInt64LittleEndian(request.AsSpan(24)));
        Assert.Equal(56u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(32)));
        Assert.Equal(new byte[] { 0x5A, 0, 0x2A, 0, 0, 0, 0, 0x01, 0x00, 0, 0, 0, 0, 0, 0, 0 }, request[36..52]);
    }

    // @spec DRIVE-053
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void The_best_read_speed_follows_the_header_and_any_block_descriptors(int blockDescriptorBytes)
    {
        var response = ModeSenseResponse(8467, blockDescriptorBytes);

        Assert.Equal(new BestReadSpeedAnswer(8467, null), DeviceProtocol.PassThroughAnswer(response));
    }

    // @spec DRIVE-055
    [Theory]
    [InlineData(ModePageValues.Current, 0x01)]
    [InlineData(ModePageValues.Changeable, 0x41)]
    [InlineData(ModePageValues.Default, 0x81)]
    public void The_error_recovery_question_is_a_mode_sense_of_page_01h(ModePageValues values, int pageByte)
    {
        var request = DeviceProtocol.ErrorRecoverySenseRequest(values);

        Assert.Equal(1, request[8]); // data in
        Assert.Equal(0x5A, request[36]);
        Assert.Equal(0x08, request[37]); // no block descriptors
        Assert.Equal(pageByte, request[38]);
    }

    // @spec DRIVE-055, DRIVE-059
    [Fact]
    public void The_error_recovery_page_is_selected_without_saving_it_in_the_drive()
    {
        byte[] page = [0x81, 0x0A, 0xC0, 1, 0, 0, 0, 0, 5, 0, 0, 0];

        var request = DeviceProtocol.ErrorRecoverySelectRequest(page);

        Assert.Equal(56 + 32 + 8 + 12, request.Length);
        Assert.Equal(0, request[8]); // data out
        Assert.Equal(20u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(12)));
        Assert.Equal(0x55, request[36]);
        Assert.Equal(0x10, request[37]); // page format set, save pages clear
        Assert.Equal(20, BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(43)));
        Assert.All(request[88..96], b => Assert.Equal(0, b)); // mode parameter header
        Assert.Equal(new byte[] { 0x01, 0x0A, 0xC0, 1, 0, 0, 0, 0, 5, 0, 0, 0 }, request[96..]);
    }

    // @spec DRIVE-057
    [Fact]
    public void The_error_recovery_page_is_taken_from_the_answer()
    {
        byte[] page = [0x81, 0x0A, 0xC0, 20, 0, 0, 0, 0, 5, 0, 0, 0];
        var response = new byte[56 + 32 + 256];
        BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(12), 20);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(88), 18);
        page.CopyTo(response, 96);

        Assert.Equal(page, DeviceProtocol.ErrorRecoveryAnswer(response).Page);
    }

    // @spec DRIVE-060
    [Fact]
    public void A_refused_error_recovery_question_gives_no_page_and_says_why()
    {
        var response = new byte[56 + 32 + 256];
        response[2] = 0x02;
        response[56 + 2] = 0x05;
        response[56 + 12] = 0x24;

        var answer = DeviceProtocol.ErrorRecoveryAnswer(response);

        Assert.Null(answer.Page);
        Assert.Contains("sense 5/24/00", answer.WhyUnknown);
    }

    // @spec DRIVE-054
    [Fact]
    public void A_capabilities_page_naming_a_speed_of_zero_gives_no_speed()
        => AssertNoSpeed(ModeSenseResponse(0), "zero");

    // @spec DRIVE-054
    [Fact]
    public void A_check_condition_gives_no_speed_and_names_the_status_and_sense()
    {
        var response = ModeSenseResponse(8467);
        response[2] = 0x02;
        response[56 + 2] = 0x05;
        response[56 + 12] = 0x24;

        AssertNoSpeed(response, "SCSI status 0x02, sense 5/24/00");
    }

    // @spec DRIVE-054
    [Fact]
    public void An_answer_without_the_capabilities_page_gives_no_speed()
    {
        var otherPage = ModeSenseResponse(8467);
        otherPage[88 + 8] = 0x0E;
        var shortPage = ModeSenseResponse(8467);
        shortPage[88 + 9] = 6;
        var cutOff = ModeSenseResponse(8467);
        BinaryPrimitives.WriteUInt32LittleEndian(cutOff.AsSpan(12), 16);
        var statedShort = ModeSenseResponse(8467);
        BinaryPrimitives.WriteUInt16BigEndian(statedShort.AsSpan(88), 14);
        var longDescriptors = ModeSenseResponse(8467);
        BinaryPrimitives.WriteUInt16BigEndian(longDescriptors.AsSpan(88 + 6), 5000);

        foreach (var response in new[] { otherPage, shortPage, cutOff, statedShort, longDescriptors, new byte[20], ModeSenseResponse(8467)[..90] })
        {
            AssertNoSpeed(response, "capabilities page");
        }
    }

    private static void AssertNoSpeed(byte[] response, string why)
    {
        var answer = DeviceProtocol.PassThroughAnswer(response);

        Assert.Null(answer.KbPerSec);
        Assert.Contains(why, answer.WhyUnknown);
    }

    /// <summary>A returned pass-through buffer: mode parameter header, block descriptors, page 2Ah.</summary>
    private static byte[] ModeSenseResponse(ushort maxReadKbPerSec, int blockDescriptorBytes = 0)
    {
        const int pageBytes = 2 + 0x14;
        var response = DeviceProtocol.ModeSensePassThroughRequest();
        var data = response.AsSpan(88);
        var length = 8 + blockDescriptorBytes + pageBytes;
        BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(12), (uint)length);
        BinaryPrimitives.WriteUInt16BigEndian(data, (ushort)(length - 2));
        BinaryPrimitives.WriteUInt16BigEndian(data[6..], (ushort)blockDescriptorBytes);
        var page = data[(8 + blockDescriptorBytes)..];
        page[0] = 0x80 | 0x2A; // the top bit says the page can be saved
        page[1] = 0x14;
        BinaryPrimitives.WriteUInt16BigEndian(page[8..], maxReadKbPerSec);
        return response;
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
