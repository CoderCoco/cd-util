using System.Buffers.Binary;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>
/// The audio of a rebuilt place as it was read, kept so both can be heard. They live outside the
/// disc's working folder, which goes when the reading ends.
/// </summary>
public static class AsReadClips
{
    /// <summary>What is kept either side of a rebuilt place: five seconds.</summary>
    public const int ContextSectors = 5 * 75;

    public static string Folder(ISystemInfo system, DiscIdentity disc) => $@"{system.LocalDataFolder}\asread\{disc.Value}";

    public static string PathFor(ISystemInfo system, DiscIdentity disc, int track, RecoveredRegion place)
        => $@"{Folder(system, disc)}\track{track:00}-{place.StartSector}.wav";

    /// <summary>Writes 16-bit stereo 44.1 kHz samples as a WAV file.</summary>
    internal static void Write(IFileSystem fileSystem, string path, byte[] audio)
    {
        var header = new byte[44];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 36 + audio.Length);
        "WAVEfmt "u8.CopyTo(header.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(22), 2);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(24), 44100);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(28), 44100 * 4);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(32), 4);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(34), 16);
        "data"u8.CopyTo(header.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(40), audio.Length);

        using var stream = fileSystem.OpenWrite(path, WriteMode.Create);
        stream.Write(header, 0, header.Length);
        stream.Write(audio, 0, audio.Length);
    }
}
