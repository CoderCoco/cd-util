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

/// <summary>
/// What a repair too damaged to prove worked out, kept so the person can hear it: for each track
/// and attempt, each place it changes with five seconds either side, as read (attempt 0) and as
/// the attempt makes it, and the attempt's words. Serves RIP-254.
/// </summary>
/// <summary>What a best guess keeps for each part: its words and the part as read with five seconds either side. Serves RIP-275.</summary>
public static class GuessFiles
{
    public static string Folder(ISystemInfo system, DiscIdentity disc) => $@"{system.LocalDataFolder}\guesses\{disc.Value}";

    public static string ClipFor(ISystemInfo system, DiscIdentity disc, int track, TrackStretch part)
        => $@"{Folder(system, disc)}\track{track:00}-{part.StartSector}-{part.LengthSectors}.wav";

    public static string WordsFor(ISystemInfo system, DiscIdentity disc, int track, TrackStretch part)
        => $@"{Folder(system, disc)}\track{track:00}-{part.StartSector}-{part.LengthSectors}.json";

    /// <summary>Where the disc's learnt sound is kept. Serves RIP-281.</summary>
    public static string SoundFor(ISystemInfo system, DiscIdentity disc) => $@"{Folder(system, disc)}\sound.model";
}

public static class AttemptFiles
{
    public static string Folder(ISystemInfo system, DiscIdentity disc) => $@"{system.LocalDataFolder}\attempts\{disc.Value}";

    /// <summary>A place's clip; attempt 0 is the place as read.</summary>
    public static string ClipFor(ISystemInfo system, DiscIdentity disc, int track, int attempt, RecoveredRegion place)
        => $@"{Folder(system, disc)}\track{track:00}-{attempt}-{place.StartSector}.wav";

    public static string WordsFor(ISystemInfo system, DiscIdentity disc, int track, int attempt)
        => $@"{Folder(system, disc)}\track{track:00}-{attempt}.json";
}
