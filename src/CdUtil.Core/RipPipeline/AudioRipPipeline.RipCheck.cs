using System.Collections.Concurrent;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>Comparing tracks with other people's rips while, and after, a disc is read.</summary>
public sealed partial class AudioRipPipeline
{
    private const int SectorBytes = 2352;

    /// <summary>The sectors of a neighbour a comparison can reach into: more than the largest shift.</summary>
    private const int NeighbourSectors = 10;

    private const int RipsThatProve = 2;

    private readonly Dictionary<DiscIdentity, Comparing> _comparing = new();

    /// <summary>
    /// Has the disc looked up, unless a lookup made this run already stands, and returns at once.
    /// Null where comparing is off for the disc.
    /// </summary>
    // @spec RIP-184
    private Comparing? StartComparing(DiscIdentity disc, TableOfContents toc)
    {
        var tracks = toc.Tracks.Where(t => t.Type == TrackType.Audio).OrderBy(t => t.Number).ToList();
        if (tracks.Count == 0 || _record.Get(disc) is not { CompareOn: true }) return null;

        Comparing comparing;
        lock (_gate)
        {
            if (_comparing.TryGetValue(disc, out var standing) && standing.Stands) return standing;
            comparing = _comparing[disc] = new Comparing(disc, tracks);
        }

        comparing.Lookup = _ripCheck.LookUpAsync(toc, comparing.Cancel.Token);
        _ = FollowLookupAsync(comparing);
        return comparing;
    }

    // @spec RIP-188
    private async Task FollowLookupAsync(Comparing comparing)
    {
        try
        {
            var lookup = await comparing.Lookup;
            if (comparing.Cancel.IsCancellationRequested) return;
            await _record.UpdateAsync(
                comparing.Disc,
                e => comparing.Cancel.IsCancellationRequested ? e : e with
                {
                    RipLookup = lookup.Result,
                    // @spec REC-072
                    RipLookupRips = lookup.Result.Outcome == RipLookupOutcome.Found ? lookup.Entries.Sum(x => x.Confidence) : null,
                },
                CancellationToken.None);
            _events.RipCheckChanged(comparing.Disc);
            await CompareReadyAsync(comparing);
        }
        catch (OperationCanceledException)
        {
            // the disc was let go
        }
        catch (Exception error)
        {
            _diagnostics.Log(LogLevel.Error, "RipPipeline", comparing.Disc, "Comparing with other rips failed: " + error);
        }
    }

    /// <summary>
    /// Compares every track that has been read and has no verdict, as far as the audio allows, then
    /// lets go of the working audio that is no longer needed. Does nothing while the lookup has no
    /// outcome.
    /// </summary>
    // @spec RIP-187, RIP-188, RIP-189
    private async Task CompareReadyAsync(Comparing? comparing)
    {
        if (comparing is not { Lookup.IsCompletedSuccessfully: true }) return;
        var lookup = comparing.Lookup.Result;
        var found = lookup.Result.Outcome == RipLookupOutcome.Found;

        await comparing.Turn.WaitAsync();
        try
        {
            // The offset is not kept across a restart: a track that matched shows it again.
            if (found && lookup.Offsets.Count == 0
                && AudioItems(comparing.Disc).FirstOrDefault(i => i.Verdict?.Kind == TrackVerdictKind.Matches
                    && _fs.FileExists(PcmPath(comparing.Disc, i.TrackNumber!.Value))) is { } matched)
            {
                await CompareAsync(comparing, lookup, matched.TrackNumber!.Value, PcmPath(comparing.Disc, matched.TrackNumber!.Value));
            }

            var offsets = -1;
            // A track that matched nothing is compared again once another has shown an offset, when
            // it can be said to differ.
            for (var round = 0; round < 2 && lookup.Offsets.Count != offsets; round++)
            {
                offsets = lookup.Offsets.Count;
                foreach (var track in comparing.Tracks)
                {
                    if (comparing.Cancel.IsCancellationRequested) return;
                    var item = AudioItems(comparing.Disc).FirstOrDefault(i => i.TrackNumber == track.Number);
                    if (item is not { State: ItemState.Read or ItemState.Placed or ItemState.Failed, ReadingAgain: null }) continue;
                    var again = item.Verdict?.Kind == TrackVerdictKind.CannotCompare && lookup.Offsets.Count > 0;
                    if (item.Verdict is not null && !again) continue;

                    var shown = lookup.Offsets.Count > 0;
                    // Asked before comparing: the last of the audio may come in meanwhile.
                    var allRead = AllRead(comparing.Disc);
                    var version = comparing.Version(track.Number);
                    var verdict = found
                        ? await CompareAsync(comparing, lookup, track.Number, PcmPath(comparing.Disc, track.Number))
                        : new TrackVerdict(TrackVerdictKind.CannotCompare);
                    // With the whole disc read, nothing more is coming that the comparison could use.
                    if (verdict is null && item.Verdict is null && allRead)
                        verdict = new TrackVerdict(TrackVerdictKind.CannotCompare);
                    comparing.SetProvisional(track.Number,
                        found && !shown && lookup.Offsets.Count == 0 && verdict is { Kind: TrackVerdictKind.CannotCompare });
                    if (verdict is not null && verdict != item.Verdict)
                        await RecordVerdictAsync(comparing, track.Number, verdict, version);
                }
            }
        }
        catch (OperationCanceledException) when (comparing.Cancel.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            comparing.Turn.Release();
        }

        ReleaseAudio(comparing.Disc);
    }

    private bool AllRead(DiscIdentity disc)
        => AudioItems(disc).All(i => i.State is not (ItemState.Pending or ItemState.Reading));

    /// <summary>Null when the comparison cannot be made with the audio there is.</summary>
    private async Task<TrackVerdict?> CompareAsync(Comparing comparing, RipLookup lookup, int track, string pcm)
    {
        try
        {
            var comparison = await _ripCheck.CompareAsync(lookup, track, Audio(comparing, track, pcm), comparing.Cancel.Token);
            return comparison.Verdict;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _diagnostics.Log(LogLevel.Warning, "RipPipeline", comparing.Disc, $"Track {track}: not compared: {error.Message}");
            return null;
        }
    }

    // @spec RIP-186, RIP-244, RIP-245
    private async Task RecordVerdictAsync(Comparing comparing, int track, TrackVerdict verdict, int version)
    {
        var recorded = false;
        var proves = verdict is { Kind: TrackVerdictKind.Matches, Rips: >= RipsThatProve };
        await UpdateItemAsync(comparing.Disc, track, i =>
        {
            // Looked at as the record is changed, so that nothing can come between.
            recorded = !comparing.Cancel.IsCancellationRequested && comparing.Version(track) == version;
            if (!recorded) return i;
            return proves && comparing.FirstRead
                ? i with { Verdict = verdict, Checked = true, StillChecking = false }
                : i with { Verdict = verdict };
        }, CancellationToken.None);
        if (!recorded) return;
        if (proves && comparing.TakeTelling(track))
            _events.ActivityReported(comparing.Disc, new Activity(ActivityKind.MatchedOtherRips, track, Rips: verdict.Rips));
        _events.RipCheckChanged(comparing.Disc);
    }

    /// <summary>
    /// Has the tracks read so far compared behind the reading, after any comparisons already due.
    /// Nothing that goes wrong there stops the reading: a track without a verdict is read again.
    /// </summary>
    // @spec RIP-241, RIP-242
    private void CompareBehind(Comparing comparing)
    {
        comparing.Behind = RunAsync(comparing.Behind);

        async Task RunAsync(Task before)
        {
            await before;
            try
            {
                await Task.Run(() => CompareReadyAsync(comparing));
            }
            catch (Exception error)
            {
                if (!comparing.Cancel.IsCancellationRequested)
                    _diagnostics.Log(LogLevel.Error, "RipPipeline", comparing.Disc, "Comparing with other rips failed: " + error);
            }
        }
    }

    /// <summary>Sees to it that every track read has been compared, as far as it can be.</summary>
    // @spec RIP-243, RIP-245
    private async Task FinishComparingAsync(Comparing comparing, CancellationToken cancellationToken)
    {
        CompareBehind(comparing);
        await comparing.Behind.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Keeps the start of the track after this one in memory for comparing this one, reading it where
    /// need be. The file it is read into is taken over when that track's own reading starts.
    /// </summary>
    // @spec RIP-185, RIP-241
    private async Task KeepNextStartAsync(DiscReader reader, Comparing comparing, TocTrack track)
    {
        var index = comparing.IndexOf(track.Number);
        if (index + 1 >= comparing.Tracks.Count) return;
        var next = comparing.Tracks[index + 1];
        var count = Math.Min(NeighbourSectors, next.LengthSectors);
        var audio = Audio(comparing, track.Number, PcmPath(comparing.Disc, track.Number));
        if (!audio.Has(next.StartSector + count - 1)
            && !await reader.ReadAsideAsync(next.StartSector, count, HeadPath(comparing.Disc, next.Number)))
            return;
        var start = new byte[count * SectorBytes];
        audio.Read(next.StartSector, count, start);
        comparing.KeepStart(next.Number, start);
    }

    /// <summary>The match found for a track after its first read, where one was.</summary>
    private sealed class TrackCheck
    {
        public TrackVerdict? Matched;
    }

    /// <summary>
    /// Compares a track while it is being read, reading what its comparison needs of its neighbours.
    /// Null when the lookup has given no entries, or the comparison cannot be made.
    /// </summary>
    // @spec RIP-185, RIP-187, RIP-188
    private async Task<TrackVerdict?> CompareNowAsync(
        DiscReader reader, Comparing comparing, TocTrack track, string pcm, bool readAgain)
    {
        if (comparing.Lookup is not { IsCompletedSuccessfully: true, Result: { Result.Outcome: RipLookupOutcome.Found } lookup })
            return null;

        var index = comparing.IndexOf(track.Number);
        var audio = Audio(comparing, track.Number, pcm);
        var made = new List<string>();
        try
        {
            if (index + 1 < comparing.Tracks.Count)
            {
                var next = comparing.Tracks[index + 1];
                var count = Math.Min(NeighbourSectors, next.LengthSectors);
                var path = HeadPath(comparing.Disc, next.Number);
                if (!audio.Has(next.StartSector + count - 1) && await reader.ReadAsideAsync(next.StartSector, count, path))
                    made.Add(path);
            }
            // A first read has the track before it to hand; reading again may not.
            if (readAgain && index > 0)
            {
                var before = comparing.Tracks[index - 1];
                var count = Math.Min(NeighbourSectors, before.LengthSectors);
                var start = before.StartSector + before.LengthSectors - count;
                var path = TailPath(comparing.Disc, before.Number);
                if (!audio.Has(start) && await reader.ReadAsideAsync(start, count, path)) made.Add(path);
            }

            await comparing.Turn.WaitAsync();
            try
            {
                return await CompareAsync(comparing, lookup, track.Number, pcm);
            }
            finally
            {
                comparing.Turn.Release();
            }
        }
        finally
        {
            // A first read keeps the start of the next track: its own reading carries on from it.
            if (readAgain)
                foreach (var path in made) DeleteIfExists(path);
        }
    }

    /// <summary>Whether a track's verdict is still to be had, or may yet change.</summary>
    private static bool Awaiting(DiscItem item, IReadOnlyList<DiscItem> all, Comparing? comparing) => item.State switch
    {
        ItemState.Pending or ItemState.Reading => true,
        ItemState.Unreadable => false,
        // A verdict reached before any offset was shown is looked at again once one is.
        _ => item.Verdict is null
            || (comparing is not null && comparing.IsProvisional(item.TrackNumber!.Value)
                && (comparing.Lookup.Result.Offsets.Count > 0
                    || all.Any(o => o.State is ItemState.Pending or ItemState.Reading))),
    };

    /// <summary>Whether a comparison still to be made needs the track's working audio.</summary>
    // @spec RIP-189
    private bool AudioNeeded(DiscIdentity disc, int track)
    {
        if (_record.Get(disc) is not { CompareOn: true } entry) return false;

        Comparing? comparing;
        lock (_gate) _comparing.TryGetValue(disc, out comparing);
        var lookup = comparing is { Lookup.IsCompletedSuccessfully: true } ? comparing.Lookup.Result : null;
        var outcome = lookup?.Result ?? entry.RipLookup;
        if (outcome is { Outcome: not RipLookupOutcome.Found }) return false;

        var items = AudioItems(disc).OrderBy(i => i.TrackNumber).ToList();
        var index = items.FindIndex(i => i.TrackNumber == track);
        if (index < 0) return false;
        return Enumerable.Range(index - 1, 3)
            .Where(i => i >= 0 && i < items.Count)
            .Any(i => Awaiting(items[i], items, lookup is null ? null : comparing));
    }

    // @spec RIP-189, RIP-003
    private void ReleaseAudio(DiscIdentity disc)
    {
        // Repair works on the whole disc at once, so nothing goes before the reading has ended.
        if (_record.Get(disc) is { Stage: not null }) return;
        foreach (var item in AudioItems(disc).Where(i => i.State == ItemState.Placed && i.ReadingAgain is null).ToList())
        {
            var track = item.TrackNumber!.Value;
            var pcm = PcmPath(disc, track);
            lock (_gate)
                if (_jobs.ContainsKey(pcm)) continue;
            if (_fs.FileExists(pcm) && !AudioNeeded(disc, track)) DeleteTrackFiles(disc, pcm);
        }
    }

    /// <summary>
    /// Compares the tracks of discs whose reading is done but whose verdicts were still to come when
    /// the app closed.
    /// </summary>
    // @spec RIP-184, RIP-189
    private void CompareUnfinished(IEnumerable<DiscRecordEntry> entries)
    {
        foreach (var entry in entries.DistinctBy(e => e.Identity))
        {
            if (!entry.CompareOn || entry.Description.TableOfContents.Value is not { } toc || !AllRead(entry.Identity)) continue;
            var left = AudioItems(entry.Identity).Any(i =>
                i.Verdict is null && i.State is ItemState.Read or ItemState.Placed or ItemState.Failed
                && _fs.FileExists(PcmPath(entry.Identity, i.TrackNumber!.Value)));
            if (left) StartComparing(entry.Identity, toc);
        }
    }

    private void StopComparing(DiscIdentity disc)
    {
        lock (_gate)
            if (_comparing.Remove(disc, out var comparing))
                comparing.Cancel.Cancel();
    }

    private string HeadPath(DiscIdentity disc, int track) => TrackPath(disc, track, ".head.pcm");

    private string TailPath(DiscIdentity disc, int track) => TrackPath(disc, track, ".tail.pcm");

    private WorkingAudio Audio(Comparing comparing, int track, string pcm) => new(this, comparing, track, pcm);

    /// <summary>One disc's lookup and the comparisons made with it.</summary>
    private sealed class Comparing
    {
        public Comparing(DiscIdentity disc, IReadOnlyList<TocTrack> tracks)
        {
            Disc = disc;
            Tracks = tracks;
        }

        public DiscIdentity Disc { get; }
        public IReadOnlyList<TocTrack> Tracks { get; }
        public Task<RipLookup> Lookup { get; set; } = null!;
        public CancellationTokenSource Cancel { get; } = new();

        /// <summary>Held for each comparison, so one track's is made at a time.</summary>
        public SemaphoreSlim Turn { get; } = new(1, 1);

        /// <summary>A lookup under way or answered serves; a cancelled or unanswered one is made again.</summary>
        public bool Stands => !Cancel.IsCancellationRequested
            && (Lookup is not { IsCompleted: true }
                || (Lookup.IsCompletedSuccessfully && Lookup.Result.Result.Outcome != RipLookupOutcome.NoAnswer));

        /// <summary>The comparisons made behind the reading, each after the one before. Never fails.</summary>
        public Task Behind { get; set; } = Task.CompletedTask;

        /// <summary>The disc is having its first read, during which a track once read does not change.</summary>
        public volatile bool FirstRead;

        private readonly ConcurrentDictionary<int, byte[]> _starts = new();
        private readonly ConcurrentDictionary<int, int> _versions = new();
        private readonly ConcurrentDictionary<int, bool> _toTell = new();

        /// <summary>The first sectors of a track, held while the track before it is compared.</summary>
        public byte[]? Start(int track) => _starts.GetValueOrDefault(track);

        public void KeepStart(int track, byte[] audio) => _starts[track] = audio;

        /// <summary>The first read is over: from here on only the working files say what a track holds.</summary>
        public void EndFirstRead()
        {
            FirstRead = false;
            _starts.Clear();
            _toTell.Clear();
        }

        /// <summary>Which audio of a track a comparison was made of.</summary>
        public int Version(int track) => _versions.GetValueOrDefault(track);

        public void AudioChanged(int track) => _versions.AddOrUpdate(track, 1, (_, v) => v + 1);

        /// <summary>Marks a track whose match is to be reported, which is done once.</summary>
        public void ToTell(int track) => _toTell[track] = true;

        public bool TakeTelling(int track) => _toTell.TryRemove(track, out _);

        private readonly HashSet<int> _provisional = new();

        /// <summary>Tracks of which nothing has been read, whose working files hold only silence.</summary>
        private readonly HashSet<int> _nothingRead = new();

        public void SetNothingRead(int track, bool nothing)
        {
            lock (_nothingRead)
            {
                if (nothing) _nothingRead.Add(track);
                else _nothingRead.Remove(track);
            }
        }

        public bool NothingRead(int track)
        {
            lock (_nothingRead) return _nothingRead.Contains(track);
        }

        public void SetProvisional(int track, bool provisional)
        {
            lock (_provisional)
            {
                if (provisional) _provisional.Add(track);
                else _provisional.Remove(track);
            }
        }

        public bool IsProvisional(int track)
        {
            lock (_provisional) return _provisional.Contains(track);
        }

        public int IndexOf(int track)
        {
            for (var i = 0; i < Tracks.Count; i++)
                if (Tracks[i].Number == track) return i;
            return -1;
        }
    }

    /// <summary>
    /// The audio of a disc as its working files hold it: the track compared from the file given,
    /// each other from its working audio or what was read of its ends.
    /// </summary>
    private sealed class WorkingAudio : IDiscAudio, IDisposable
    {
        /// <summary>Files kept open between reads, where the audio is read through once it is disposed of.</summary>
        private readonly Dictionary<string, Stream>? _open;

        private readonly AudioRipPipeline _pipeline;
        private readonly Comparing _comparing;
        private readonly int _track;
        private readonly string _pcm;

        /// <summary>Repair works on the disc as stored, silence included.</summary>
        private readonly bool _whole;

        public WorkingAudio(AudioRipPipeline pipeline, Comparing comparing, int track, string pcm, bool whole = false)
        {
            _whole = whole;
            // A repair reads the whole disc in small pieces, and opening a file for each is most of its time.
            _open = whole ? new Dictionary<string, Stream>() : null;
            _pipeline = pipeline;
            _comparing = comparing;
            _track = track;
            _pcm = pcm;
        }

        /// <summary>The sectors last found, so that a run of them is looked for once and not a sector at a time.</summary>
        private (int From, int To) _held;

        // @spec RIP-226
        public bool Has(int sector)
        {
            if (sector >= _held.From && sector < _held.To) return true;
            if (Where(sector) is not { } found) return false;
            _held = (sector, sector + found.Available);
            return true;
        }

        public void Read(int startSector, int sectorCount, Span<byte> into)
        {
            var done = 0;
            while (done < sectorCount)
            {
                var (path, held, from, available) = Where(startSector + done)
                    ?? throw new IOException($"Sector {startSector + done} is not in the working files.");
                var count = Math.Min(available, sectorCount - done);
                var part = into.Slice(done * SectorBytes, count * SectorBytes);
                done += count;
                if (held is not null)
                {
                    held.AsSpan(from * SectorBytes, part.Length).CopyTo(part);
                    continue;
                }
                if (_open is null)
                {
                    using var once = _pipeline._fs.OpenRead(path);
                    once.Position = (long)from * SectorBytes;
                    once.ReadExactly(part);
                    continue;
                }

                if (!_open.TryGetValue(path, out var stream)) _open[path] = stream = _pipeline._fs.OpenRead(path);
                stream.Position = (long)from * SectorBytes;
                stream.ReadExactly(part);
            }
        }

        public void Dispose()
        {
            if (_open is null) return;
            foreach (var stream in _open.Values) stream.Dispose();
            _open.Clear();
        }

        /// <summary>The file or memory holding a sector, the sector's place in it and how many follow from there.</summary>
        private (string Path, byte[]? Held, int From, int Available)? Where(int sector)
        {
            var track = _comparing.Tracks.FirstOrDefault(t => sector >= t.StartSector && sector < t.StartSector + t.LengthSectors);
            if (track is null) return null;

            var offset = sector - track.StartSector;
            var disc = _comparing.Disc;
            // A track with no audio at all is none to compare a neighbour with.
            if (!_whole && track.Number != _track
                && (_comparing.NothingRead(track.Number)
                    || _pipeline.AudioItems(disc).FirstOrDefault(i => i.TrackNumber == track.Number)?.State == ItemState.Unreadable))
                return null;
            if (track.Number != _track && _comparing.Start(track.Number) is { } start && offset < start.Length / SectorBytes)
                return ("", start, offset, start.Length / SectorBytes - offset);
            var path = track.Number == _track ? _pcm : _pipeline.PcmPath(disc, track.Number);
            if (Sectors(path) is var held && offset < held) return (path, null, offset, held - offset);
            if (track.Number == _track) return null;

            var head = _pipeline.HeadPath(disc, track.Number);
            if (Sectors(head) is var first && offset < first) return (head, null, offset, first - offset);

            var tail = _pipeline.TailPath(disc, track.Number);
            var last = Sectors(tail);
            var into = offset - (track.LengthSectors - last);
            return last > 0 && into >= 0 ? (tail, null, into, last - into) : null;
        }

        private int Sectors(string path)
            => _pipeline._fs.FileExists(path) ? (int)(_pipeline._fs.GetFileSize(path) / SectorBytes) : 0;
    }
}
