using System.IO;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Shell;

/// <summary>The three sounds, generated so that they differ whatever the Windows sound scheme.</summary>
internal static class Tones
{
    private const int SampleRate = 22050;

    /// <summary>A WAV file of the sound. A frequency of 0 is a pause.</summary>
    public static byte[] Wav(SoundKind sound) => sound switch
    {
        // Two rising notes.
        SoundKind.Done => Render((660, 140), (990, 260)),

        // Three short beeps on one pitch.
        SoundKind.NeedsName => Render((880, 120), (0, 90), (880, 120), (0, 90), (880, 120)),

        // Two long falling low notes.
        _ => Render((330, 350), (0, 60), (220, 500)),
    };

    private static byte[] Render(params (double Frequency, int Milliseconds)[] notes)
    {
        var samples = new List<short>();
        foreach (var (frequency, milliseconds) in notes)
        {
            var count = SampleRate * milliseconds / 1000;
            var fade = SampleRate / 100;
            for (var i = 0; i < count; i++)
            {
                // Faded in and out so that notes do not click.
                var envelope = Math.Min(1.0, Math.Min(i, count - i) / (double)fade);
                samples.Add((short)(Math.Sin(2 * Math.PI * frequency * i / SampleRate) * envelope * 12000));
            }
        }

        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            var dataLength = samples.Count * sizeof(short);
            writer.Write("RIFF"u8);
            writer.Write(36 + dataLength);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1); // PCM
            writer.Write((short)1); // mono
            writer.Write(SampleRate);
            writer.Write(SampleRate * sizeof(short));
            writer.Write((short)sizeof(short));
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(dataLength);
            foreach (var sample in samples)
            {
                writer.Write(sample);
            }
        }

        return stream.ToArray();
    }
}
