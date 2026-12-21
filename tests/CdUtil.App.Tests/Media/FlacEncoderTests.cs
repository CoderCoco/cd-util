using System.IO;
using System.Security.Cryptography;
using CdUtil.App.Media;
using NAudio.Wave;

namespace CdUtil.App.Tests.Media;

// @spec RIP-083, RIP-084, RIP-085
public class FlacEncoderTests
{
    private readonly CueToolsFlacEncoder _encoder = new();

    private async Task<byte[]> Encode(byte[] pcm)
    {
        var flac = new MemoryStream();
        await _encoder.EncodeAsync(new MemoryStream(pcm), flac, default);
        Assert.True(flac.CanRead, "the output stream belongs to the caller");
        return flac.ToArray();
    }

    private async Task<byte[]> Decode(byte[] flac)
    {
        var input = new MemoryStream(flac);
        var pcm = new MemoryStream();
        await _encoder.DecodeAsync(input, pcm, default);
        Assert.True(input.CanRead, "the input stream belongs to the caller");
        return pcm.ToArray();
    }

    private async Task AssertBitIdentical(byte[] pcm)
    {
        var flac = await Encode(pcm);
        Assert.Equal("fLaC"u8.ToArray(), flac[..4]);
        // STREAMINFO ends with the MD5 of the audio: an independent statement of what was encoded.
        Assert.Equal(MD5.HashData(pcm), flac[26..42]);
        var decoded = await Decode(flac);
        Assert.Equal(pcm.Length, decoded.Length);
        Assert.True(pcm.AsSpan().SequenceEqual(decoded), "decoded audio differs");
    }

    [Theory]
    [InlineData("silence")]
    [InlineData("sine")]
    [InlineData("noise")]
    [InlineData("fullscale")]
    public async Task Round_trip_is_bit_identical_at_awkward_lengths(string kind)
    {
        foreach (var frames in new[]
                 {
                     1, 2, 3, 4, 5, 15, 16, 17, 31, 33, 587, 588, 4095, 4096, 4097, 4098, 4100, 4111, 8193,
                     12289, 65537, 99999,
                 })
        {
            await AssertBitIdentical(MediaTestData.Pcm(kind, frames));
        }
    }

    [Theory]
    [InlineData("silence")]
    [InlineData("sine")]
    [InlineData("noise")]
    public async Task Round_trip_of_several_megabytes_is_bit_identical(string kind) =>
        await AssertBitIdentical(MediaTestData.Pcm(kind, 2_000_003));

    [Fact]
    public async Task Parallel_encodes_do_not_disturb_each_other()
    {
        var kinds = new[] { "silence", "sine", "noise", "fullscale" };
        await Task.WhenAll(Enumerable.Range(0, 16)
            .Select(i => AssertBitIdentical(MediaTestData.Pcm(kinds[i % 4], 100_000 + i * 37))));
    }

    [Theory]
    [InlineData("sine")]
    [InlineData("noise")]
    public async Task Windows_own_FLAC_decoder_reads_the_same_audio(string kind)
    {
        using var folder = new TempFolder();
        var pcm = MediaTestData.Pcm(kind, 300_001);
        var path = folder.File("track.flac");
        File.WriteAllBytes(path, await Encode(pcm));

        using var reader = new MediaFoundationReader(path);
        Assert.Equal(16, reader.WaveFormat.BitsPerSample);
        var decoded = new MemoryStream();
        reader.CopyTo(decoded);

        Assert.True(pcm.AsSpan().SequenceEqual(decoded.ToArray()), "decoded audio differs");
    }

    [Fact]
    public async Task Damaged_or_cut_off_FLAC_does_not_decode_to_the_same_audio()
    {
        var pcm = MediaTestData.Pcm("noise", 100_000);
        var flac = await Encode(pcm);
        var flipped = (byte[])flac.Clone();
        flipped[flac.Length / 2] ^= 1;

        foreach (var damaged in new[] { flipped, flac[..(flac.Length / 2)] })
            await Assert.ThrowsAnyAsync<Exception>(() => Decode(damaged));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task No_audio_or_half_a_sample_is_refused(int bytes) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => Encode(new byte[bytes]));

    [Fact]
    public async Task Cancelled_encode_throws() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _encoder.EncodeAsync(new MemoryStream(new byte[400]), new MemoryStream(), new CancellationToken(true)));
}
