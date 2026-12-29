using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>Encoding and placing a track's working audio on the background workers.</summary>
public sealed partial class AudioRipPipeline
{
    private const int StepAttempts = 3;

    /// <summary>Jobs queued, running or held, by the working audio file each is for.</summary>
    private readonly Dictionary<string, Job> _jobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Job> _held = new();

    /// <summary>Counts the library's "try again" events, so one raised during a placement is not missed.</summary>
    private int _saveEpoch;

    private void Queue(Job job, bool replace)
    {
        lock (_gate)
        {
            if (_jobs.TryGetValue(job.Pcm, out var old))
            {
                if (!replace) return;
                old.Obsolete = true;
                if (_held.Remove(old)) _working.SetHeld(Ref(old.Disc, old.Track), false);
            }
            _jobs[job.Pcm] = job;
        }
        Start(job);
    }

    private void Start(Job job)
    {
        lock (_gate) job.Stopped = NewStopped();
        _working.QueueBackgroundWork(job.Disc, token => RunAsync(job, token));
    }

    private static TaskCompletionSource NewStopped() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Waits until nothing is being made from a working audio file, so that it can be written again.
    /// A job waiting for the save folder is let go: what is read next is saved in its place.
    /// </summary>
    // @spec RIP-252
    private async Task SettleJobsAsync(string pcm, CancellationToken cancellationToken)
    {
        while (true)
        {
            Job? job;
            Task stopped;
            var held = false;
            lock (_gate)
            {
                if (!_jobs.TryGetValue(pcm, out job)) return;
                stopped = job.Stopped.Task;
                if (_held.Remove(job))
                {
                    held = true;
                    job.Obsolete = true;
                    _jobs.Remove(pcm);
                }
            }
            if (held)
            {
                _working.SetHeld(Ref(job.Disc, job.Track), false);
                return;
            }
            await stopped.WaitAsync(cancellationToken);
            await Task.Yield();
        }
    }

    private void Remove(Job job)
    {
        lock (_gate)
            if (_jobs.TryGetValue(job.Pcm, out var current) && current == job)
                _jobs.Remove(job.Pcm);
    }

    /// <summary>The disc's working files are being deleted: nothing of it is left to do.</summary>
    private void Forget(DiscIdentity disc)
    {
        lock (_gate)
        {
            foreach (var job in _jobs.Values.Where(j => j.Disc == disc).ToList())
            {
                job.Obsolete = true;
                _jobs.Remove(job.Pcm);
            }
            _held.RemoveAll(j => j.Disc == disc);
            _discs.Remove(disc);
            StopComparing(disc);
        }
    }

    /// <summary>Drops candidates that have not started replacing anything.</summary>
    // @spec RIP-124
    private void DropCandidates(Func<Job, bool> which)
    {
        List<Job> dropped;
        lock (_gate)
        {
            dropped = _jobs.Values.Where(j => j.Candidate && !j.Committed && which(j)).ToList();
            foreach (var job in dropped)
            {
                job.Obsolete = true;
                _jobs.Remove(job.Pcm);
                if (_held.Remove(job)) _working.SetHeld(Ref(job.Disc, job.Track), false);
            }
        }
        foreach (var job in dropped) DeleteTrackFiles(job.Disc, job.Pcm);
    }

    // @spec RIP-083, RIP-086, RIP-089, RIP-094, RIP-147, RIP-148
    private async Task RunAsync(Job job, CancellationToken cancellationToken)
    {
        TaskCompletionSource stopped;
        lock (_gate) stopped = job.Stopped;
        try
        {
            if (job.Obsolete) return;
            var item = AudioItems(job.Disc).FirstOrDefault(i => i.TrackNumber == job.Track);
            if (item is null || (!job.Candidate && item.State != ItemState.Read && !(job.Update && item.State == ItemState.Placed)))
            {
                Remove(job);
                return;
            }

            _events.ItemEncoding(Ref(job.Disc, job.Track));
            var chosen = _record.Get(job.Disc)!.OutputFormats;
            var formats = new[] { AudioFormat.Flac, AudioFormat.Mp3 }
                .Where(f => chosen.Includes(f) && !job.Placed.ContainsKey(f)
                    && (job.Candidate || job.Fresh || item.LibraryFilesOutdated || item.LibraryFiles.All(l => l.Tree != TreeOf(f))))
                .ToList();

            foreach (var format in formats.Where(f => !job.Encoded.Contains(f)))
            {
                var failure = await AttemptAsync(job, () => RunHeavyAsync($"encoding track {job.Track}", job.Disc,
                    async () => { await EncodeAsync(job.Disc, job.Pcm, format, cancellationToken); return true; }, cancellationToken), cancellationToken);
                if (failure is not null)
                {
                    await FailAsync(job, failure, cancellationToken);
                    return;
                }
                job.Encoded.Add(format);
            }

            foreach (var format in formats)
                if (!await PlaceAsync(job, format, cancellationToken))
                    return;

            await CompleteAsync(job, cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            _diagnostics.Log(LogLevel.Error, "RipPipeline", job.Disc, $"Track {job.Track}: {error}");
            await FailAsync(job, error.Message, cancellationToken);
        }
        finally
        {
            if (job.Obsolete && job.Candidate) DeleteTrackFiles(job.Disc, job.Pcm);
            stopped.TrySetResult();
        }
    }

    /// <summary>Runs a step, retrying it twice. Null when it succeeded, else the last error.</summary>
    private async Task<string?> AttemptAsync(Job job, Func<Task> step, CancellationToken cancellationToken)
    {
        var detail = "";
        for (var attempt = 1; attempt <= StepAttempts; attempt++)
        {
            try
            {
                await step();
                return null;
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                detail = error.Message;
                _diagnostics.Log(LogLevel.Warning, "RipPipeline", job.Disc,
                    $"Track {job.Track}: attempt {attempt} failed: {error.Message}");
            }
        }
        return detail;
    }

    // @spec RIP-083, RIP-084, RIP-085
    private async Task EncodeAsync(DiscIdentity disc, string pcm, AudioFormat format, CancellationToken cancellationToken)
    {
        var path = EncodedPath(pcm, format);
        // While the disc is being read its audio may still change, so a copy of it is encoded.
        var source = pcm;
        if (_record.Get(disc) is { Stage: not null })
        {
            source = path + ".pcm";
            await CopyAudioAsync(pcm, source, cancellationToken);
        }
        try
        {
            await EncodeFromAsync(source, path, format, cancellationToken);
        }
        finally
        {
            if (source != pcm) DeleteIfExists(source);
        }
    }

    private async Task CopyAudioAsync(string from, string to, CancellationToken cancellationToken)
    {
        await _audioGate.WaitAsync(cancellationToken);
        try
        {
            using var input = _fs.OpenRead(from);
            using var output = _fs.OpenWrite(to, WriteMode.Create);
            await input.CopyToAsync(output, cancellationToken);
        }
        finally
        {
            _audioGate.Release();
        }
    }

    private async Task EncodeFromAsync(string pcm, string path, AudioFormat format, CancellationToken cancellationToken)
    {
        using (var input = _fs.OpenRead(pcm))
        using (var output = _fs.OpenWrite(path, WriteMode.Create))
        {
            if (format == AudioFormat.Mp3) await _mp3.EncodeAsync(input, output, cancellationToken);
            else await _flac.EncodeAsync(input, output, cancellationToken);
        }
        if (format == AudioFormat.Mp3) return;

        using var encoded = _fs.OpenRead(path);
        using var original = _fs.OpenRead(pcm);
        using var comparison = new ComparingStream(original);
        await _flac.DecodeAsync(encoded, comparison, cancellationToken);
        if (!comparison.Matches)
            throw new InvalidDataException("The decoded FLAC differs from the audio read from the disc.");
    }

    /// <summary>Places one file. False when the job ends here: held, failed or no longer wanted.</summary>
    // @spec RIP-088, RIP-089, RIP-092
    private async Task<bool> PlaceAsync(Job job, AudioFormat format, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (job.Obsolete) return false;
            job.Committed = true;
        }

        var path = EncodedPath(job.Pcm, format);
        var request = new PlaceRippedTrackRequest(job.Disc, job.Track, format, path,
            (naming, token) => _naming.WriteTagsToEncodedFileAsync(path, job.Disc, job.Track, naming, token));

        var epoch = 0;
        PlacementResult? result = null;
        var failure = await AttemptAsync(job, async () =>
        {
            epoch = Volatile.Read(ref _saveEpoch);
            result = await _library.PlaceRippedTrackAsync(request, cancellationToken);
            if (result.Error is { Kind: not (LibraryErrorKind.SaveGone or LibraryErrorKind.SaveFull) } error)
                throw new IOException(error.Detail);
        }, cancellationToken);

        if (failure is not null)
        {
            await FailAsync(job, failure, cancellationToken);
            return false;
        }
        if (result!.Error is { } held)
        {
            Hold(job, held.Kind, epoch);
            return false;
        }

        job.Placed[format] = result.Placed!;
        // Recorded at once, so a restart places only what is still missing. A re-read records at the end.
        if (!job.Candidate)
            await UpdateItemAsync(job.Disc, job.Track,
                i => i with { LibraryFiles = Merge(i.LibraryFiles, job.Placed.Values) }, cancellationToken);
        return true;
    }

    // @spec RIP-088
    private void Hold(Job job, LibraryErrorKind reason, int epoch)
    {
        _working.SetHeld(Ref(job.Disc, job.Track), true);
        _diagnostics.Log(LogLevel.Info, "RipPipeline", job.Disc, $"Track {job.Track}: held, {reason}");
        _events.PlacementHeld(job.Disc, reason);

        lock (_gate)
        {
            if (job.Obsolete) return;
            if (job.Placed.Count == 0) job.Committed = false;
            if (epoch == _saveEpoch)
            {
                _held.Add(job);
                return;
            }
        }
        _working.SetHeld(Ref(job.Disc, job.Track), false);
        _events.PlacementResumed(job.Disc);
        Start(job);
    }

    private void ResumeHeld()
    {
        List<Job> jobs;
        lock (_gate)
        {
            _saveEpoch++;
            jobs = _held.ToList();
            _held.Clear();
        }
        foreach (var job in jobs) _working.SetHeld(Ref(job.Disc, job.Track), false);
        foreach (var disc in jobs.Select(j => j.Disc).Distinct()) _events.PlacementResumed(disc);
        foreach (var job in jobs) Start(job);
    }

    // @spec RIP-003, RIP-086, RIP-122, RIP-123, RIP-148
    private async Task CompleteAsync(Job job, CancellationToken cancellationToken)
    {
        // @spec SES-352
        if (job.Candidate) DropGuesses(job.Disc, job.Track);
        await UpdateItemAsync(job.Disc, job.Track, i => job.Candidate
            ? i with
            {
                State = ItemState.Placed,
                Checked = job.Checked,
                FlaggedRegions = job.Regions,
                // A newer read still under way keeps what it has recorded.
                // @spec RIP-195
                RegionsSoFar = i.ReadingAgain is { Result: null } ? i.RegionsSoFar : null,
                Verdict = job.Verdict,
                // What was said of the old audio does not hold for the new.
                // @spec RIP-191
                // @spec SES-299
                SoundsFine = false,
                Skipped = false,
                Heard = null,
                Splits = null,
                // @spec SES-352
                Guesses = null,
                MarkedParts = null,
                // A file of a format not made this time stays the disc's own.
                LibraryFiles = Merge(i.LibraryFiles, job.Placed.Values),
                LibraryFilesOutdated = false,
                // A request made while this was being placed is still to be read.
                ReadingAgain = i.ReadingAgain is { Result: null } newer ? newer : null,
            }
            : i with
            {
                State = ItemState.Placed,
                LibraryFiles = Merge(i.LibraryFiles, job.Placed.Values),
                LibraryFilesOutdated = false,
            }, cancellationToken);

        _events.ItemPlaced(job.Disc, Ref(job.Disc, job.Track));
        if (job.Candidate && job.Regions.Count > 0) _events.ItemFlagged(Ref(job.Disc, job.Track));

        // While the disc is being read its audio and checkpoints stay; after that, audio a
        // comparison still needs stays until that comparison is made.
        // @spec RIP-003, RIP-189
        if (!job.Candidate && (job.Redo || _record.Get(job.Disc) is { Stage: not null }))
        {
            DeleteIfExists(EncodedPath(job.Pcm, AudioFormat.Flac));
            DeleteIfExists(EncodedPath(job.Pcm, AudioFormat.Mp3));
        }
        else if (!job.Candidate && AudioNeeded(job.Disc, job.Track)) DeleteMadeFrom(job.Disc, job.Pcm);
        else DeleteTrackFiles(job.Disc, job.Pcm);
        // Audio kept from an earlier failure is superseded by what has now been placed.
        if (job.Candidate) DeleteTrackFiles(job.Disc, PcmPath(job.Disc, job.Track));
        Remove(job);
        if (job.Redo) Replace(job.Disc, job.Track, job.Pcm);
        // The last comparison may have been made while the files were being dealt with.
        ReleaseAudio(job.Disc);
        CheckComplete(job.Disc);
    }

    // @spec RIP-089, RIP-093
    private async Task FailAsync(Job job, string detail, CancellationToken cancellationToken)
    {
        if (job.Candidate && job.Placed.Count == 0)
        {
            // Nothing was replaced: the existing files and record stand.
            DeleteTrackFiles(job.Disc, job.Pcm);
            if (job.Again) await RestoreEarlierAsync(job, cancellationToken);
            else await ForgetRegionsSoFarAsync(job.Disc, job.Track, cancellationToken);
        }
        else
        {
            var pcm = job.Pcm;
            if (job.Candidate)
            {
                // One new file is already in the library, so the new audio is what must be kept.
                pcm = PcmPath(job.Disc, job.Track);
                _fs.MoveFile(job.Pcm, pcm, replace: true);
            }
            await UpdateItemAsync(job.Disc, job.Track, i => job.Candidate
                ? i with
                {
                    State = ItemState.Failed,
                    Checked = job.Checked,
                    FlaggedRegions = job.Regions,
                    RegionsSoFar = null,
                    Verdict = job.Verdict,
                    SoundsFine = false,
                    Skipped = false,
                    Heard = null,
                    Splits = null,
                    Guesses = null,
                    MarkedParts = null,
                    LibraryFiles = job.Placed.Values.ToList(),
                    ReadingAgain = null,
                }
                : i with { State = ItemState.Failed, LibraryFiles = Merge(i.LibraryFiles, job.Placed.Values) }, cancellationToken);
            DeleteIfExists(EncodedPath(job.Pcm, AudioFormat.Flac));
            DeleteIfExists(EncodedPath(job.Pcm, AudioFormat.Mp3));
        }

        _diagnostics.Log(LogLevel.Error, "RipPipeline", job.Disc, $"Track {job.Track}: failed: {detail}");
        _events.ItemFailed(Ref(job.Disc, job.Track), detail);
        Remove(job);
        CheckComplete(job.Disc);
    }

    // @spec RIP-176
    private async Task RestoreEarlierAsync(Job job, CancellationToken cancellationToken)
    {
        await RestoreAsync(job.Disc, job.Track, cancellationToken);
        // The earlier read may itself have been waiting to be placed.
        if (AudioItems(job.Disc).Any(i => i.TrackNumber == job.Track && i.State == ItemState.Read))
            Queue(new Job(job.Disc, job.Track, PcmPath(job.Disc, job.Track)), replace: false);
    }

    private static LibraryTree TreeOf(AudioFormat format) => format == AudioFormat.Mp3 ? LibraryTree.Mp3 : LibraryTree.Flac;

    private static IReadOnlyList<LibraryFile> Merge(IReadOnlyList<LibraryFile> existing, IEnumerable<LibraryFile> placed)
    {
        var added = placed.ToList();
        return existing.Where(e => added.All(a => a.Tree != e.Tree)).Concat(added).ToList();
    }

    private sealed class Job
    {
        public Job(DiscIdentity disc, int track, string pcm)
        {
            Disc = disc;
            Track = track;
            Pcm = pcm;
        }

        public DiscIdentity Disc { get; }
        public int Track { get; }
        public string Pcm { get; }

        /// <summary>The audio was just read, so both files are made whatever the library already holds.</summary>
        public bool Fresh { get; init; }

        /// <summary>A replacement read again, not yet in the record.</summary>
        public bool Candidate { get; init; }

        /// <summary>A candidate from reading one track again, which the record remembers until placed.</summary>
        public bool Again { get; init; }
        public int Generation { get; init; }
        public IReadOnlyList<FlaggedRegion> Regions { get; init; } = Array.Empty<FlaggedRegion>();
        public bool Checked { get; init; }
        public TrackVerdict? Verdict { get; init; }

        public readonly HashSet<AudioFormat> Encoded = new();
        public readonly Dictionary<AudioFormat, LibraryFile> Placed = new();
        public volatile bool Obsolete;

        /// <summary>Completes when the run last started has ended.</summary>
        public TaskCompletionSource Stopped = NewStopped();

        /// <summary>Makes again the files of a track already saved, from audio that has changed.</summary>
        public bool Update { get; init; }

        /// <summary>The audio changed after these files were begun, so another set follows.</summary>
        public volatile bool Redo;

        /// <summary>Placing has begun, so a stopped re-read no longer takes it back.</summary>
        public bool Committed;
    }

    /// <summary>A write-only stream that checks what is written against another stream, without storing it.</summary>
    private sealed class ComparingStream : Stream
    {
        private readonly Stream _expected;
        private byte[] _buffer = new byte[81920];
        private bool _differs;
        private long _written;

        public ComparingStream(Stream expected) => _expected = expected;

        public bool Matches => !_differs && _written == _expected.Length;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _written;
        public override long Position { get => _written; set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _written += count;
            if (_differs) return;
            if (_buffer.Length < count) _buffer = new byte[count];
            var read = _expected.ReadAtLeast(_buffer.AsSpan(0, count), count, throwOnEndOfStream: false);
            _differs = read != count || !_buffer.AsSpan(0, count).SequenceEqual(buffer.AsSpan(offset, count));
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
