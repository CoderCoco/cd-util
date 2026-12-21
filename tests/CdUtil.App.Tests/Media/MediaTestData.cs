using System.IO;
using CdUtil.App.Media;

namespace CdUtil.App.Tests.Media;

/// <summary>A temporary folder, removed with its content.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } =
        Directory.CreateTempSubdirectory("cdutil-media-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

internal static class MediaTestData
{
    /// <summary>16-bit stereo audio of the given number of frames.</summary>
    public static byte[] Pcm(string kind, int frames)
    {
        var random = new Random(frames);
        var pcm = new byte[frames * 4];
        for (var i = 0; i < frames * 2; i++)
        {
            var sample = kind switch
            {
                "silence" => (short)0,
                "sine" => (short)(Math.Sin(i / 2 * 2 * Math.PI * 440 / 44100) * 30000),
                "noise" => (short)random.Next(short.MinValue, short.MaxValue + 1),
                "fullscale" => random.Next(2) == 0 ? short.MinValue : short.MaxValue,
                _ => throw new ArgumentException(kind),
            };
            pcm[2 * i] = (byte)sample;
            pcm[2 * i + 1] = (byte)(sample >> 8);
        }

        return pcm;
    }

    public static async Task<string> Mp3(TempFolder folder, string name = "track.mp3")
    {
        var path = folder.File(name);
        using var output = File.Create(path);
        await new LameMp3Encoder().EncodeAsync(new MemoryStream(Pcm("sine", 44100)), output, default);
        return path;
    }

    public static async Task<string> Flac(TempFolder folder, string name = "track.flac")
    {
        var path = folder.File(name);
        using var output = File.Create(path);
        await new CueToolsFlacEncoder().EncodeAsync(new MemoryStream(Pcm("noise", 44100)), output, default);
        return path;
    }
}
