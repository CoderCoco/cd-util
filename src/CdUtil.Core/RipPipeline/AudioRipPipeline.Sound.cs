using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

// Learning a disc's sound for the AI guess.
public sealed partial class AudioRipPipeline
{
    private const int LearnFromTracks = 4;
    private const int LearnSeconds = 60;
    private const int FramesPerSecond = 44_100;

    private readonly Dictionary<DiscIdentity, SoundModel> _sounds = new();

    // @spec RIP-283
    public int SongsToLearnFrom(DiscIdentity disc) => LearnableFlacs(disc, checkFiles: false).Count;

    // @spec RIP-283
    public bool HasLearnt(DiscIdentity disc) => SoundOf(disc) is not null;

    /// <summary>
    /// Trains a network on up to a minute from the middle of each of up to four tracks that match other
    /// rips, and keeps it with the disc's guesses.
    /// </summary>
    // @spec RIP-281, RIP-282
    public async Task<bool> LearnSoundAsync(DiscIdentity disc, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var flacs = LearnableFlacs(disc, checkFiles: true);
        if (flacs.Count == 0)
        {
            _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, "No track matches other rips, so there is nothing to learn the disc's sound from");
            return false;
        }

        var channels = new List<short[]>();
        foreach (var flac in flacs.Take(LearnFromTracks))
        {
            using var pcm = new MemoryStream();
            using (var input = _fs.OpenRead(flac))
                await _flac.DecodeAsync(input, pcm, cancellationToken);
            var frames = (int)(pcm.Length / 4);
            var take = Math.Min(frames, LearnSeconds * FramesPerSecond);
            var first = (frames - take) / 2;
            var bytes = pcm.GetBuffer();
            var (left, right) = (new short[take], new short[take]);
            for (var i = 0; i < take; i++)
            {
                var at = (first + i) * 4;
                left[i] = (short)(bytes[at] | bytes[at + 1] << 8);
                right[i] = (short)(bytes[at + 2] | bytes[at + 3] << 8);
            }

            channels.Add(left);
            channels.Add(right);
        }

        _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Learning the disc's sound from {channels.Count / 2} tracks");
        SoundModel sound;
        try
        {
            sound = await RunHeavyAsync("learning the disc's sound", disc,
                () => Task.Factory.StartNew(
                    () => SoundModel.Learn(channels, LearnSteps, progress, cancellationToken),
                    cancellationToken, TaskCreationOptions.DenyChildAttach, TaskScheduler.Current),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, "Learning the disc's sound was stopped");
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }

        lock (_folderGate) _fs.CreateFolder(GuessFiles.Folder(_system, disc));
        using (var stream = _fs.OpenWrite(GuessFiles.SoundFor(_system, disc), WriteMode.Create))
            sound.Save(stream);
        lock (_gate) _sounds[disc] = sound;
        _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, "Learnt the disc's sound");
        return true;
    }

    /// <summary>The disc's learnt sound, loaded once; null where there is none.</summary>
    private SoundModel? SoundOf(DiscIdentity disc)
    {
        lock (_gate) if (_sounds.TryGetValue(disc, out var known)) return known;
        var path = GuessFiles.SoundFor(_system, disc);
        if (!_fs.FileExists(path)) return null;
        using var stream = _fs.OpenRead(path);
        if (SoundModel.Load(stream) is not { } sound) return null;
        lock (_gate) _sounds[disc] = sound;
        return sound;
    }

    private void ForgetSound(DiscIdentity disc)
    {
        lock (_gate) _sounds.Remove(disc);
    }

    /// <summary>The FLAC files of the disc's placed tracks that match other rips.</summary>
    private List<string> LearnableFlacs(DiscIdentity disc, bool checkFiles)
    {
        var folder = _record.Get(disc)?.SaveFolder.Path;
        if (folder is null) return new List<string>();
        return AudioItems(disc)
            .Where(i => i is { State: ItemState.Placed, Verdict.Kind: TrackVerdictKind.Matches })
            .Select(i => i.LibraryFiles.FirstOrDefault(f => f.Tree == LibraryTree.Flac)?.RelativePath)
            .OfType<string>()
            .Select(relative => folder.TrimEnd('\\') + "\\" + relative)
            .Where(path => !checkFiles || _fs.FileExists(path))
            .ToList();
    }
}
