using System.IO;

namespace CdUtil.App.Media;

/// <summary>The format of a working file: headerless 16-bit little-endian stereo 44.1 kHz.</summary>
internal static class PcmAudio
{
    public const int SampleRate = 44100;
    public const int BitsPerSample = 16;
    public const int Channels = 2;

    /// <summary>Bytes of one sample of both channels.</summary>
    public const int BytesPerFrame = Channels * BitsPerSample / 8;

    public const int BufferBytes = 4096 * BytesPerFrame;

    /// <summary>
    /// Fills the buffer as far as the stream allows. Returns the bytes read, a whole number of
    /// frames, and zero at the end.
    /// </summary>
    public static int ReadFrames(Stream pcm, byte[] buffer)
    {
        var count = pcm.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (count % BytesPerFrame != 0)
            throw new InvalidDataException("The audio ends part way through a sample.");
        return count;
    }
}
