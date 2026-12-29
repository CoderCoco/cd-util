using System.Buffers.Binary;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>Trying a repair again on a finished disc, from its saved files.</summary>
public sealed partial class AudioRipPipeline
{
    private const string RetryPcm = ".retry.pcm";

    /// <summary>The tries under way, by disc: how to stop each, and when it has ended.</summary>
    private readonly Dictionary<DiscIdentity, (CancellationTokenSource Cancel, Task Ended)> _retries = new();

    // @spec RIP-259, RIP-260, RIP-264, RIP-272, RIP-273
    public async Task<RetryResult> RepairAgainAsync(DiscIdentity disc, IProgress<RetryProgress>? progress, CancellationToken cancellationToken)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_readings.ContainsKey(disc) || _retries.ContainsKey(disc)) return new RetryResult(RetryOutcome.Failed);
            _retries[disc] = (cancel, ended.Task);
        }

        try
        {
            var result = await Task.Run(() => RetryAsync(disc, progress, cancel.Token), cancel.Token);
            _diagnostics.Log(LogLevel.Info, "RipPipeline", disc,
                $"Repair tried again: {result.Outcome}" + (result.Track is { } track ? $", track {track}" : ""));
            return result;
        }
        catch (Exception error) when (!cancel.IsCancellationRequested)
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", disc, "Repair could not be tried again: " + error);
            return new RetryResult(RetryOutcome.Failed);
        }
        finally
        {
            lock (_gate) _retries.Remove(disc);
            ended.TrySetResult();
        }
    }

    private async Task StopRetryAsync(DiscIdentity disc)
    {
        Task ended;
        lock (_gate)
        {
            if (!_retries.TryGetValue(disc, out var retry)) return;
            retry.Cancel.Cancel();
            ended = retry.Ended;
        }
        await ended;
    }

    private async Task<RetryResult> RetryAsync(DiscIdentity disc, IProgress<RetryProgress>? progress, CancellationToken cancellationToken)
    {
        if (_record.Get(disc) is not { State: DiscState.Finished } entry
            || entry.Description.TableOfContents.Value is not { } toc)
        {
            return new RetryResult(RetryOutcome.Failed);
        }

        var tracks = toc.Tracks.Where(t => t.Type == TrackType.Audio).OrderBy(t => t.Number).ToList();
        if (WhyNot(disc, entry, tracks) is { } refusal) return refusal;

        var lookup = await _ripCheck.LookUpAsync(toc, cancellationToken);
        if (lookup.Result.Outcome == RipLookupOutcome.NoAnswer) return new RetryResult(RetryOutcome.NoAnswer);
        await _record.UpdateAsync(disc, e => e with { RipLookup = lookup.Result }, cancellationToken);
        if (lookup.Result.Outcome != RipLookupOutcome.Found) return new RetryResult(RetryOutcome.NoRepairData);

        var items = AudioItems(disc).ToDictionary(i => i.TrackNumber!.Value);
        var copies = tracks.Select(t => (Track: t, Pcm: TrackPath(disc, t.Number, RetryPcm))).ToList();
        try
        {
            for (var i = 0; i < copies.Count; i++)
            {
                var (track, pcm) = copies[i];
                progress?.Report(new RetryProgress(RetryStep.ReadingBack, (double)i / copies.Count));
                var item = items[track.Number];
                DeleteIfExists(pcm);
                if (!await RestoreAudioAsync(disc, track, item, pcm, cancellationToken))
                    return new RetryResult(RetryOutcome.FlacUnread, Track: track.Number);
                // A chosen attempt is a guess, so repair works from the audio as it was read.
                if (item.ChosenAttempt is { } chosen && !await TakeOutAsync(disc, track, pcm, chosen, cancellationToken))
                    return new RetryResult(RetryOutcome.Failed, Track: track.Number);
                // @spec RIP-279
                foreach (var guess in item.Guesses ?? Array.Empty<PartGuess>())
                {
                    if (ReadGuessWords(disc, track.Number, guess.Stretch) is not { } words)
                        return new RetryResult(RetryOutcome.Failed, Track: track.Number);
                    await WriteWordsAsync(track, pcm, words, asRead: true, cancellationToken);
                }
            }

            var matched = new Dictionary<int, TrackVerdict>();
            RepairResult result;
            using (var audio = new TrackFiles(_fs, copies))
            {
                // A track that matches shows the disc's offset, which repair then need not search for.
                foreach (var (track, _) in copies)
                {
                    var comparison = await _ripCheck.CompareAsync(lookup, track.Number, audio, cancellationToken);
                    if (comparison.Verdict is { Kind: TrackVerdictKind.Matches, Rips: >= RipsThatProve } verdict)
                        matched[track.Number] = verdict;
                }

                // @spec RIP-258
                var onCard = RepairOnCard is { } allowed && await allowed(cancellationToken);
                result = await RunHeavyAsync("repairing the disc", disc, () => _discRepair.TryAsync(
                    lookup, audio, _working.GetDiscFolder(disc), entry.RepairOn, onCard,
                    progress is null ? null : new Share(progress), cancellationToken), cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var told = Told(result);
            switch (result.Outcome)
            {
                case RepairOutcome.AlreadyMatches:
                    // @spec RIP-263
                    foreach (var (number, verdict) in matched)
                        if (!Proves(items[number]))
                            await UpdateItemAsync(disc, number, i => i with { Verdict = verdict }, cancellationToken);
                    _events.RipCheckChanged(disc);
                    return told(RetryOutcome.AlreadyMatches);

                case RepairOutcome.TooDamaged:
                    // @spec RIP-262
                    if (result.Attempts.Count > 0 && items.Values.All(i => i.ChosenAttempt is null))
                    {
                        var unproven = copies.Where(c => !Proves(items[c.Track.Number]) && !matched.ContainsKey(c.Track.Number)).ToList();
                        await KeepAttemptsAsync(disc, unproven, result, cancellationToken);
                    }
                    return told(RetryOutcome.TooDamaged) with
                    {
                        Mended = result.Mended,
                        Columns = result.Columns,
                        AttemptTracks = AudioItems(disc).Where(i => i.Attempts is { Count: > 0 })
                            .Select(i => i.TrackNumber!.Value).Order().ToList(),
                    };

                case RepairOutcome.Repaired:
                    await TakeRepairAsync(disc, copies, items, result);
                    return told(RetryOutcome.Repaired) with { Rips = result.Rips };

                default:
                    return new RetryResult(RetryOutcome.NoRepairData);
            }
        }
        finally
        {
            foreach (var (_, pcm) in copies) DeleteIfExists(pcm);
            DeleteFolderIfEmpty(_working.GetDiscFolder(disc));
        }
    }

    /// <summary>Why the disc's audio cannot be had whole and current; null when it can.</summary>
    // @spec RIP-260
    private RetryResult? WhyNot(DiscIdentity disc, DiscRecordEntry entry, IReadOnlyList<TocTrack> tracks)
    {
        if (!entry.OutputFormats.Includes(AudioFormat.Flac)) return new RetryResult(RetryOutcome.NoFlac);
        var items = AudioItems(disc).ToDictionary(i => i.TrackNumber!.Value);
        foreach (var track in tracks)
        {
            if (!items.TryGetValue(track.Number, out var item) || item.State == ItemState.Unreadable)
                return new RetryResult(RetryOutcome.NoAudio, Track: track.Number);
        }

        var saving = entry.Parts.Any(p => p.Kind == PartKind.AudioTracks && p.PendingOperation is not null)
            || tracks.Select(t => items[t.Number]).Any(i =>
                i.State != ItemState.Placed || i.LibraryFilesOutdated || i.ReadingAgain is not null || AwaitsSave(disc, i));
        if (saving) return new RetryResult(RetryOutcome.FilesStillSaving);

        return tracks.FirstOrDefault(t => items[t.Number].LibraryFiles.All(f => f.Tree != LibraryTree.Flac)) is { } without
            ? new RetryResult(RetryOutcome.FlacUnread, Track: without.Number)
            : null;
    }

    private static bool Proves(DiscItem item) => item.Verdict is { Kind: TrackVerdictKind.Matches, Rips: >= RipsThatProve };

    /// <summary>Writes a chosen attempt's words back as read; false where they are no longer kept.</summary>
    private async Task<bool> TakeOutAsync(DiscIdentity disc, TocTrack track, string pcm, int attempt, CancellationToken cancellationToken)
    {
        if (ReadWords(disc, track.Number, attempt) is not { } words) return false;
        using var target = _fs.OpenWrite(pcm, WriteMode.OpenOrCreate);
        var word = new byte[2];
        foreach (var at in words)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(word, at.AsRead);
            target.Position = (long)(at.Sector - track.StartSector) * SectorBytes + at.Byte;
            target.Write(word, 0, word.Length);
        }
        await _fs.FlushToDeviceAsync(target, cancellationToken);
        return true;
    }

    /// <summary>
    /// Makes each corrected copy its track's audio and has its files made again. Nothing stops this
    /// part way: every track of the disc is proven by the same repair.
    /// </summary>
    // @spec RIP-261, RIP-264
    private async Task TakeRepairAsync(
        DiscIdentity disc, IReadOnlyList<(TocTrack Track, string Pcm)> copies, IReadOnlyDictionary<int, DiscItem> items,
        RepairResult result)
    {
        DeleteFolder(disc, AttemptFiles.Folder(_system, disc));
        // @spec RIP-279
        DeleteFolder(disc, GuessFiles.Folder(_system, disc));
        ForgetSound(disc);
        foreach (var (track, copy) in copies)
        {
            var before = items[track.Number];
            var rebuilt = await ApplyCorrectionsAsync(disc, track, copy, result, CancellationToken.None);
            var changed = rebuilt is not null || before.ChosenAttempt is not null || before.Guesses is { Count: > 0 };
            var pcm = PcmPath(disc, track.Number);
            if (changed) _fs.MoveFile(copy, pcm, replace: true);

            var verdict = !changed && Proves(before) ? before.Verdict! : new TrackVerdict(TrackVerdictKind.Matches, result.Rips);
            await UpdateItemAsync(disc, track.Number, i => i with
            {
                Verdict = verdict,
                Rebuilt = rebuilt ?? i.Rebuilt,
                Checked = true,
                FlaggedRegions = Array.Empty<FlaggedRegion>(),
                SoundsFine = false,
                Skipped = false,
                Heard = null,
                Splits = null,
                Attempts = null,
                ChosenAttempt = null,
                Guesses = null,
                MarkedParts = null,
                // Looked at again once the new files are there, which may not be in this run.
                Mark = i.Mark is null ? null : i.Mark with { Pending = true },
                LibraryFilesOutdated = changed || i.LibraryFilesOutdated,
            }, CancellationToken.None);
            if (changed) Replace(disc, track.Number, pcm);
        }
        _events.RipCheckChanged(disc);
    }

    /// <summary>Makes again the files that audio changed after the disc was read never reached.</summary>
    // @spec RIP-265
    private void QueueOutdated(IEnumerable<DiscRecordEntry> entries)
    {
        foreach (var entry in entries.DistinctBy(e => e.Identity).Where(e => e.Stage is null))
        {
            foreach (var item in AudioItems(entry.Identity)
                .Where(i => i is { State: ItemState.Placed, LibraryFilesOutdated: true, ReadingAgain: null }))
            {
                var pcm = PcmPath(entry.Identity, item.TrackNumber!.Value);
                if (_fs.FileExists(pcm)) Replace(entry.Identity, item.TrackNumber!.Value, pcm);
            }
        }
    }

    private static Func<RetryOutcome, RetryResult> Told(RepairResult result) =>
        outcome => new RetryResult(outcome) { OnCard = result.OnCard };

    private sealed class Share(IProgress<RetryProgress> to) : IProgress<RepairProgress>
    {
        void IProgress<RepairProgress>.Report(RepairProgress value) =>
            to.Report(new RetryProgress(value.Searching ? RetryStep.Searching : RetryStep.Checking, value.Share, value.Rips));
    }

    /// <summary>The audio of a disc held whole in one file for each track.</summary>
    private sealed class TrackFiles(IFileSystem fileSystem, IReadOnlyList<(TocTrack Track, string Pcm)> files) : IDiscAudio, IDisposable
    {
        private readonly Dictionary<string, Stream> _open = new();

        public bool Has(int sector) => Of(sector) is not null;

        public void Read(int startSector, int sectorCount, Span<byte> into)
        {
            var done = 0;
            while (done < sectorCount)
            {
                var (track, path) = Of(startSector + done)
                    ?? throw new IOException($"Sector {startSector + done} is not in the working files.");
                var from = startSector + done - track.StartSector;
                var count = Math.Min(track.LengthSectors - from, sectorCount - done);
                if (!_open.TryGetValue(path, out var stream)) _open[path] = stream = fileSystem.OpenRead(path);
                stream.Position = (long)from * SectorBytes;
                stream.ReadExactly(into.Slice(done * SectorBytes, count * SectorBytes));
                done += count;
            }
        }

        private (TocTrack Track, string Pcm)? Of(int sector)
        {
            foreach (var file in files)
                if (sector >= file.Track.StartSector && sector < file.Track.StartSector + file.Track.LengthSectors)
                    return file;
            return null;
        }

        public void Dispose()
        {
            foreach (var stream in _open.Values) stream.Dispose();
            _open.Clear();
        }
    }
}
