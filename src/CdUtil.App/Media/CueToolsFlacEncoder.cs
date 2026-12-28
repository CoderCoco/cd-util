using System.IO;
using CdUtil.Core.Contracts;
using CUETools.Codecs;
using CUETools.Codecs.FLAKE;

namespace CdUtil.App.Media;

/// <summary>
/// FLAC through the managed CUETools encoder and decoder. Neither stream passed in is closed.
/// </summary>
// @spec RIP-083, RIP-084, RIP-085
public sealed class CueToolsFlacEncoder : IFlacEncoder
{
    private const int CompressionLevel = 5;

    // The codec wants a file name, which it only reports back; all data goes through the stream.
    private const string StreamName = "track.flac";

    public Task EncodeAsync(Stream pcm, Stream flacOutput, CancellationToken cancellationToken) =>
        Task.Factory.StartNew(() => Encode(pcm, flacOutput, cancellationToken),
            cancellationToken, TaskCreationOptions.DenyChildAttach, TaskScheduler.Current);

    public Task DecodeAsync(Stream flac, Stream pcmOutput, CancellationToken cancellationToken) =>
        Task.Factory.StartNew(() => Decode(flac, pcmOutput, cancellationToken),
            cancellationToken, TaskCreationOptions.DenyChildAttach, TaskScheduler.Current);

    private static void Encode(Stream pcm, Stream output, CancellationToken cancellationToken)
    {
        var format = AudioPCMConfig.RedBook;
        var writer = new FlakeWriter(StreamName, new NonClosingStream(output), format)
        {
            CompressionLevel = CompressionLevel,
        };
        if (pcm.CanSeek)
            writer.FinalSampleCount = (pcm.Length - pcm.Position) / PcmAudio.BytesPerFrame;

        var buffer = new byte[PcmAudio.BufferBytes];
        var written = false;
        int count;
        while ((count = PcmAudio.ReadFrames(pcm, buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.Write(new AudioBuffer(format, buffer, count / PcmAudio.BytesPerFrame));
            written = true;
        }

        // With no samples the encoder writes nothing at all, which is not a FLAC file.
        if (!written)
            throw new InvalidDataException("There is no audio to encode.");

        // Completes the header with the length and checksum. A writer abandoned by an error is
        // not closed: the caller discards its output.
        writer.Close();
    }

    private static void Decode(Stream flac, Stream pcmOutput, CancellationToken cancellationToken)
    {
        using var reader = new FlakeReader(StreamName, new NonClosingStream(flac));
        var format = reader.PCM;
        if (format.BitsPerSample != PcmAudio.BitsPerSample || format.ChannelCount != PcmAudio.Channels
            || format.SampleRate != PcmAudio.SampleRate)
            throw new InvalidDataException("The FLAC is not 16-bit stereo 44.1 kHz audio.");

        var buffer = new AudioBuffer(format, PcmAudio.BufferBytes / PcmAudio.BytesPerFrame);
        long frames = 0;
        int count;
        while ((count = reader.Read(buffer, buffer.Size)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            pcmOutput.Write(buffer.Bytes, 0, count * PcmAudio.BytesPerFrame);
            frames += count;
        }

        if (frames != reader.Length)
            throw new InvalidDataException("The FLAC holds less audio than its header declares.");
    }
}
