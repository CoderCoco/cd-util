using System.Buffers.Binary;
using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

public sealed partial class AudioRipPipeline
{
    /// <summary>How far either side of a part its guess looks at the music: the stand-out check's reach and more.</summary>
    private const int GuessReachFrames = 6144;

    private const int FramesPerSector = 588;

    public string GuessClip(DiscIdentity disc, int track, TrackStretch part)
    {
        var path = GuessFiles.ClipFor(_system, disc, track, part);
        return _fs.FileExists(path) ? path : "";
    }

    /// <summary>
    /// Works out a best guess for a part of a finished track from the part as read, and where it
    /// changes anything writes it in, keeps its words and the part as read, and has the files made again.
    /// </summary>
    // @spec RIP-274, RIP-275, RIP-276, RIP-278, RIP-280
    public async Task<int?> UseGuessAsync(
        DiscIdentity disc, int trackNumber, TrackStretch part, bool marked, GuessKind kind, CancellationToken cancellationToken)
    {
        var sound = kind == GuessKind.Ai ? SoundOf(disc) : null;
        if (kind == GuessKind.Ai && sound is null
            || Guessable(disc, trackNumber) is not var (track, item, pcm)
            || part.StartSector < 0 || part.LengthSectors <= 0 || part.EndSector > track.LengthSectors
            || item.ChosenAttempt is not null
            || item.Guesses?.Any(g => g.Stretch.Overlaps(part)) == true)
        {
            return null;
        }

        if (!await RestoreAudioAsync(disc, track, item, pcm, cancellationToken))
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", disc, $"Track {trackNumber}: no guess, as its audio could not be had");
            return null;
        }

        var frames = track.LengthSectors * FramesPerSector;
        var from = Math.Max(0, part.StartSector * FramesPerSector - GuessReachFrames);
        var to = Math.Min(frames, part.EndSector * FramesPerSector + GuessReachFrames);
        var bytes = new byte[(to - from) * 4];
        await _audioGate.WaitAsync(cancellationToken);
        try
        {
            using var audio = _fs.OpenRead(pcm);
            audio.Position = (long)from * 4;
            audio.ReadExactly(bytes);
        }
        finally
        {
            _audioGate.Release();
        }

        var asRead = new short[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, asRead, 0, bytes.Length);
        var guessed = (short[])asRead.Clone();
        var (start, stop, times) = (part.StartSector * FramesPerSector - from, part.EndSector * FramesPerSector - from, marked ? BestGuess.Marked : BestGuess.Strict);
        if (sound is null) Guesser(guessed, start, stop, times);
        else AiGuesser(guessed, start, stop, times, sound);

        var words = new List<AttemptWord>();
        var first = part.StartSector * FramesPerSector * 2;
        var end = part.EndSector * FramesPerSector * 2;
        for (var i = 0; i < guessed.Length; i++)
        {
            var at = from * 2 + i;
            if (guessed[i] == asRead[i] || at < first || at >= end) continue;
            var offset = (long)at * 2;
            words.Add(new AttemptWord(
                track.StartSector + (int)(offset / SectorBytes), (int)(offset % SectorBytes), (ushort)asRead[i], (ushort)guessed[i]));
        }

        if (words.Count == 0)
        {
            _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Track {trackNumber}: nothing stood out to guess at {part.StartSector}");
            return 0;
        }

        lock (_folderGate) _fs.CreateFolder(GuessFiles.Folder(_system, disc));
        var clipFrom = Math.Max(0, part.StartSector - AsReadClips.ContextSectors) * FramesPerSector;
        var clipTo = Math.Min(track.LengthSectors, part.EndSector + AsReadClips.ContextSectors) * FramesPerSector;
        var clip = new byte[(clipTo - clipFrom) * 4];
        await _audioGate.WaitAsync(cancellationToken);
        try
        {
            using (var audio = _fs.OpenRead(pcm))
            {
                audio.Position = (long)clipFrom * 4;
                audio.ReadExactly(clip);
            }

            AsReadClips.Write(_fs, GuessFiles.ClipFor(_system, disc, trackNumber, part), clip);
            var json = JsonSerializer.SerializeToUtf8Bytes(words);
            using (var stream = _fs.OpenWrite(GuessFiles.WordsFor(_system, disc, trackNumber, part), WriteMode.Create))
                stream.Write(json, 0, json.Length);
            await WriteWordsAsync(track, pcm, words, asRead: false, cancellationToken);
        }
        finally
        {
            _audioGate.Release();
        }

        var guess = new PartGuess(part.StartSector, part.LengthSectors, words.Count, kind);
        await UpdateItemAsync(disc, trackNumber, i => i with
        {
            Guesses = (i.Guesses ?? Array.Empty<PartGuess>()).Append(guess).OrderBy(g => g.StartSector).ToList(),
            LibraryFilesOutdated = true,
        }, cancellationToken);
        _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Track {trackNumber}: {(kind == GuessKind.Ai ? "AI" : "best")} guess put in at {part.StartSector}, {words.Count} samples");
        Replace(disc, trackNumber, pcm);
        return words.Count;
    }

    /// <summary>Writes a part's guessed words back as read, forgets the guess and has the files made again.</summary>
    // @spec RIP-277
    public async Task TakeOutGuessAsync(DiscIdentity disc, int trackNumber, TrackStretch part, CancellationToken cancellationToken)
    {
        if (Guessable(disc, trackNumber) is not var (track, item, pcm)
            || item.Guesses?.FirstOrDefault(g => g.Stretch == part) is null)
        {
            return;
        }

        if (ReadGuessWords(disc, trackNumber, part) is not { } words || !await RestoreAudioAsync(disc, track, item, pcm, cancellationToken))
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", disc, $"Track {trackNumber}: the guess at {part.StartSector} could not be taken out");
            return;
        }

        await _audioGate.WaitAsync(cancellationToken);
        try
        {
            await WriteWordsAsync(track, pcm, words, asRead: true, cancellationToken);
        }
        finally
        {
            _audioGate.Release();
        }

        DeleteIfExists(GuessFiles.WordsFor(_system, disc, trackNumber, part));
        DeleteIfExists(GuessFiles.ClipFor(_system, disc, trackNumber, part));
        await UpdateItemAsync(disc, trackNumber, i => i with
        {
            Guesses = i.Guesses?.Where(g => g.Stretch != part).ToList() is { Count: > 0 } left ? left : null,
            LibraryFilesOutdated = true,
        }, cancellationToken);
        _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Track {trackNumber}: back to as read at {part.StartSector}");
        Replace(disc, trackNumber, pcm);
    }

    // @spec SES-352
    public void DropGuesses(DiscIdentity disc, int track)
    {
        var folder = GuessFiles.Folder(_system, disc);
        if (!_fs.DirectoryExists(folder)) return;
        foreach (var file in _fs.ListFiles(folder, false).Where(f => Path.GetFileName(f).StartsWith($"track{track:00}-", StringComparison.Ordinal)))
            DeleteIfExists(file);
    }

    /// <summary>The track, its item and working audio path, where a guess may be put in or taken out now.</summary>
    private (TocTrack Track, DiscItem Item, string Pcm)? Guessable(DiscIdentity disc, int trackNumber)
    {
        if (_record.Get(disc) is not { Stage: null } entry
            || AudioItems(disc).FirstOrDefault(i => i.TrackNumber == trackNumber) is not { State: ItemState.Placed } item
            || entry.Description.TableOfContents.Value?.Tracks.FirstOrDefault(t => t.Number == trackNumber) is not { } track)
        {
            return null;
        }

        lock (_gate) if (_readings.ContainsKey(disc)) return null;
        var pcm = PcmPath(disc, trackNumber);
        lock (_gate)
        {
            if (_jobs.ContainsKey(pcm))
            {
                _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Track {trackNumber}: its files are still being made, so no guess was changed");
                return null;
            }
        }

        return (track, item, pcm);
    }

    private IReadOnlyList<AttemptWord>? ReadGuessWords(DiscIdentity disc, int track, TrackStretch part)
    {
        var path = GuessFiles.WordsFor(_system, disc, track, part);
        if (!_fs.FileExists(path)) return null;
        try
        {
            using var stream = _fs.OpenRead(path);
            return JsonSerializer.Deserialize<List<AttemptWord>>(stream);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes words into a track's audio file, as read or as they were changed to.</summary>
    private async Task WriteWordsAsync(
        TocTrack track, string pcm, IEnumerable<AttemptWord> words, bool asRead, CancellationToken cancellationToken)
    {
        using var target = _fs.OpenWrite(pcm, WriteMode.OpenOrCreate);
        var word = new byte[2];
        foreach (var at in words)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(word, asRead ? at.AsRead : at.Value);
            target.Position = (long)(at.Sector - track.StartSector) * SectorBytes + at.Byte;
            target.Write(word, 0, word.Length);
        }

        await _fs.FlushToDeviceAsync(target, cancellationToken);
    }
}
