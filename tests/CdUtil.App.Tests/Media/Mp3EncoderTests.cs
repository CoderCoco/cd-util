using System.IO;
using CdUtil.App.Media;
using NAudio.Wave;

namespace CdUtil.App.Tests.Media;

// @spec RIP-083
public class Mp3EncoderTests
{
    private static async Task<byte[]> Encode(byte[] pcm)
    {
        var mp3 = new MemoryStream();
        await new LameMp3Encoder().EncodeAsync(new MemoryStream(pcm), mp3, default);
        Assert.True(mp3.CanWrite, "the output stream belongs to the caller");
        return mp3.ToArray();
    }

    [Theory]
    [InlineData("silence")]
    [InlineData("noise")]
    public async Task Every_frame_is_320_kbps_44100_Hz_stereo(string kind)
    {
        var mp3 = await Encode(MediaTestData.Pcm(kind, 441_000));

        using var stream = new MemoryStream(mp3);
        var frames = 0;
        while (Mp3Frame.LoadFromStream(stream) is { } frame)
        {
            Assert.Equal(320_000, frame.BitRate);
            Assert.Equal(44100, frame.SampleRate);
            Assert.NotEqual(ChannelMode.Mono, frame.ChannelMode);
            frames++;
        }

        // Ten seconds of 1152-sample frames, plus the encoder's padding.
        Assert.InRange(frames, 383, 386);
        // No tags: the file starts with a frame.
        Assert.Equal(0xFF, mp3[0]);
    }

    [Fact]
    public async Task Half_a_sample_is_refused() =>
        await Assert.ThrowsAsync<InvalidDataException>(() => Encode(new byte[6]));
}
