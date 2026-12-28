using System.Buffers.Binary;
using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

public sealed partial class AudioRipPipeline
{
    /// <summary>
    /// Puts away what earlier tries kept, then keeps the attempts of this one: for each track an
    /// attempt changes, each changed place as read and as the attempt makes it, and its words.
    /// </summary>
    // @spec RIP-254, RIP-255
    private async Task KeepAttemptsAsync(
        DiscIdentity disc, IReadOnlyList<(TocTrack Track, string Pcm)> tracks, RepairResult result, CancellationToken cancellationToken)
    {
        DeleteFolder(disc, AttemptFiles.Folder(_system, disc));
        foreach (var item in AudioItems(disc).Where(i => i.Attempts is not null).ToList())
            await UpdateItemAsync(disc, item.TrackNumber!.Value, i => i with { Attempts = null }, cancellationToken);
        if (result.Attempts.Count == 0) return;

        lock (_folderGate) _fs.CreateFolder(AttemptFiles.Folder(_system, disc));
        foreach (var (track, pcm) in tracks)
        {
            var kept = new List<TrackAttempt>();
            foreach (var attempt in result.Attempts)
            {
                var words = Within(track, attempt.Words);
                if (words.Count == 0) continue;
                var places = PlacesOf(track, words);
                await SaveAttemptAsync(disc, track, pcm, attempt.Number, words, places, cancellationToken);
                kept.Add(new TrackAttempt(attempt.Number, places, words.Count));
            }

            if (kept.Count > 0)
                await UpdateItemAsync(disc, track.Number, i => i with { Attempts = kept }, cancellationToken);
        }
    }

    private async Task SaveAttemptAsync(
        DiscIdentity disc, TocTrack track, string pcm, int number, IReadOnlyList<AttemptWord> words,
        IReadOnlyList<RecoveredRegion> places, CancellationToken cancellationToken)
    {
        await _audioGate.WaitAsync(cancellationToken);
        try
        {
            using var audio = _fs.OpenRead(pcm);
            foreach (var place in places)
            {
                var from = Math.Max(0, place.StartSector - AsReadClips.ContextSectors);
                var to = Math.Min(track.LengthSectors, place.StartSector + place.LengthSectors + AsReadClips.ContextSectors);
                var clip = new byte[(to - from) * SectorBytes];
                audio.Position = (long)from * SectorBytes;
                audio.ReadExactly(clip);
                var asRead = AttemptFiles.ClipFor(_system, disc, track.Number, 0, place);
                if (!_fs.FileExists(asRead)) AsReadClips.Write(_fs, asRead, clip);
                foreach (var word in words)
                {
                    var at = (long)(word.Sector - track.StartSector - from) * SectorBytes + word.Byte;
                    if (at >= 0 && at + 2 <= clip.Length) BinaryPrimitives.WriteUInt16LittleEndian(clip.AsSpan((int)at), word.Value);
                }
                AsReadClips.Write(_fs, AttemptFiles.ClipFor(_system, disc, track.Number, number, place), clip);
            }
        }
        finally
        {
            _audioGate.Release();
        }

        var json = JsonSerializer.SerializeToUtf8Bytes(words);
        using var stream = _fs.OpenWrite(AttemptFiles.WordsFor(_system, disc, track.Number, number), WriteMode.Create);
        stream.Write(json, 0, json.Length);
    }

    /// <summary>
    /// Writes an attempt's words into a track of a disc whose reading has ended, or with no attempt
    /// the chosen one's words back as read, and has its files made again.
    /// </summary>
    // @spec RIP-256, RIP-257
    public async Task UseAttemptAsync(DiscIdentity disc, int trackNumber, int? attempt, CancellationToken cancellationToken)
    {
        if (_record.Get(disc) is not { Stage: null } entry
            || AudioItems(disc).FirstOrDefault(i => i.TrackNumber == trackNumber) is not { State: ItemState.Placed } item
            || entry.Description.TableOfContents.Value?.Tracks.FirstOrDefault(t => t.Number == trackNumber) is not { } track
            || attempt == item.ChosenAttempt
            // @spec RIP-278
            || (attempt is not null && item.Guesses is { Count: > 0 })
            || (attempt is { } wanted && item.Attempts?.Any(a => a.Number == wanted) != true))
        {
            return;
        }

        lock (_gate) if (_readings.ContainsKey(disc)) return;
        var pcm = PcmPath(disc, trackNumber);
        lock (_gate)
        {
            if (_jobs.ContainsKey(pcm))
            {
                _diagnostics.Log(LogLevel.Info, "RipPipeline", disc, $"Track {trackNumber}: its files are still being made, so no attempt was put in");
                return;
            }
        }

        var undo = item.ChosenAttempt is { } chosen ? ReadWords(disc, trackNumber, chosen) : Array.Empty<AttemptWord>();
        var put = attempt is { } number ? ReadWords(disc, trackNumber, number) : Array.Empty<AttemptWord>();
        if (undo is null || put is null || !await RestoreAudioAsync(disc, track, item, pcm, cancellationToken))
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", disc, $"Track {trackNumber}: the attempt could not be put in");
            return;
        }

        await _audioGate.WaitAsync(cancellationToken);
        try
        {
            using var target = _fs.OpenWrite(pcm, WriteMode.OpenOrCreate);
            var word = new byte[2];
            foreach (var (at, value) in undo.Select(w => (w, w.AsRead)).Concat(put.Select(w => (w, w.Value))))
            {
                BinaryPrimitives.WriteUInt16LittleEndian(word, value);
                target.Position = (long)(at.Sector - track.StartSector) * SectorBytes + at.Byte;
                target.Write(word, 0, word.Length);
            }
            await _fs.FlushToDeviceAsync(target, cancellationToken);
        }
        finally
        {
            _audioGate.Release();
        }

        await UpdateItemAsync(disc, trackNumber, i => i with { ChosenAttempt = attempt, LibraryFilesOutdated = true }, cancellationToken);
        _diagnostics.Log(LogLevel.Info, "RipPipeline", disc,
            attempt is { } n ? $"Track {trackNumber}: attempt {n} chosen by ear" : $"Track {trackNumber}: back to as read");
        Replace(disc, trackNumber, pcm);
    }

    private IReadOnlyList<AttemptWord>? ReadWords(DiscIdentity disc, int track, int attempt)
    {
        var path = AttemptFiles.WordsFor(_system, disc, track, attempt);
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

    private static List<AttemptWord> Within(TocTrack track, IReadOnlyList<AttemptWord> words) => words
        .Where(w => w.Sector >= track.StartSector && w.Sector < track.StartSector + track.LengthSectors)
        .OrderBy(w => w.Sector).ThenBy(w => w.Byte)
        .ToList();

    /// <summary>
    /// The places, from the track's start, that hold the words: changed sectors less than ten seconds
    /// apart are one place, so that no two places' clips overlap.
    /// </summary>
    private static List<RecoveredRegion> PlacesOf(TocTrack track, IReadOnlyList<AttemptWord> words)
    {
        var places = new List<RecoveredRegion>();
        foreach (var sector in words.Select(w => w.Sector - track.StartSector).Distinct())
        {
            if (places.Count > 0 && sector - (places[^1].StartSector + places[^1].LengthSectors) < 2 * AsReadClips.ContextSectors)
                places[^1] = places[^1] with { LengthSectors = sector + 1 - places[^1].StartSector };
            else places.Add(new RecoveredRegion(sector, 1));
        }
        return places;
    }
    /// <summary>
    /// Has the track's audio in its working file, read back from its saved FLAC where the file is not
    /// already whole; false where neither can be had.
    /// </summary>
    private async Task<bool> RestoreAudioAsync(
        DiscIdentity disc, TocTrack track, DiscItem item, string pcm, CancellationToken cancellationToken)
    {
        var length = (long)track.LengthSectors * SectorBytes;
        if (_fs.FileExists(pcm) && _fs.GetFileSize(pcm) == length) return true;
        var relative = item.LibraryFiles.FirstOrDefault(f => f.Tree == LibraryTree.Flac)?.RelativePath;
        var folder = _record.Get(disc)?.SaveFolder.Path;
        var flac = relative is null || folder is null ? null : folder.TrimEnd('\\') + "\\" + relative;
        if (flac is null || !_fs.FileExists(flac)) return false;

        try
        {
            lock (_folderGate) _fs.CreateFolder(_working.GetDiscFolder(disc));
            using (var input = _fs.OpenRead(flac))
            using (var output = _fs.OpenWrite(pcm, WriteMode.Create))
                await _flac.DecodeAsync(input, output, cancellationToken);
            if (_fs.GetFileSize(pcm) == length) return true;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", disc, $"Track {track.Number}: its FLAC could not be read back: {error.Message}");
        }

        DeleteIfExists(pcm);
        return false;
    }
}
