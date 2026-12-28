using System.IO;
using CdUtil.Core.Contracts;
using NAudio.Lame;
using NAudio.Wave;

namespace CdUtil.App.Media;

/// <summary>MP3 at 320 kbps constant bitrate through LAME. Writes audio frames only, no tags.</summary>
// @spec RIP-083
public sealed class LameMp3Encoder : IMp3Encoder
{
    public Task EncodeAsync(Stream pcm, Stream mp3Output, CancellationToken cancellationToken) =>
        Task.Factory.StartNew(() => Encode(pcm, mp3Output, cancellationToken),
            cancellationToken, TaskCreationOptions.DenyChildAttach, TaskScheduler.Current);

    private static void Encode(Stream pcm, Stream output, CancellationToken cancellationToken)
    {
        // With no variable bitrate mode set LAME encodes at a constant rate. Its information
        // frame is left out: it could only be completed by seeking back.
        var config = new LameConfig { BitRate = 320, WriteVBRTag = false };
        var format = new WaveFormat(PcmAudio.SampleRate, PcmAudio.BitsPerSample, PcmAudio.Channels);

        // Disposing the writer flushes the last frames and leaves the output stream open.
        using var writer = new LameMP3FileWriter(output, format, config);
        var buffer = new byte[PcmAudio.BufferBytes];
        int count;
        while ((count = PcmAudio.ReadFrames(pcm, buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.Write(buffer, 0, count);
        }
    }
}
