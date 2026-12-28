using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using Crc32 = CdUtil.Core.RipCheck.Crc32;

namespace CdUtil.Core.DiscRepair;

/// <summary>
/// Repair from the CUETools Database: fetches an entry's Reed-Solomon syndromes and works out
/// which words of this rip are wrong. It writes no audio, and a repair counts only when the
/// corrected audio's checksums equal the database's.
/// </summary>
public sealed class CueToolsDiscRepair : IDiscRepair
{
    private const string Component = "DiscRepair";

    /// <summary>Words in a row, and so the number of columns: 10 sectors.</summary>
    private const int Stride = 11760;

    private const int LevelBytes = Stride * 2;
    private const int MaxLevels = 16;
    private const int SamplesPerSector = 588;
    private const int WordsPerSector = 1176;
    private const int SectorBytes = 2352;
    private const int EndSamples = 5880;
    private const int MaxShift = EndSamples - 1;
    private const int DataGapSectors = 11400;

    private static readonly int[] Steps = { 4, 8, 16 };
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(60);

    /// <summary>The most one try with suspect words may take.</summary>
    private static readonly TimeSpan SuspectLimit = TimeSpan.FromMinutes(4);

    private readonly Action<TimeSpan>? _rest;
    private readonly IHttpTransport _transport;
    private readonly IFileSystem _files;
    private readonly IClock _clock;
    private readonly IDiagnostics _diagnostics;
    private readonly string _userAgent;
    private readonly IRepairCards? _cards;

    /// <param name="cards">The graphics card, where there may be one.</param>
    /// <param name="rest">How the card is left alone between pieces; a plain wait where not given.</param>
    public CueToolsDiscRepair(
        IHttpTransport transport, IFileSystem fileSystem, IClock clock, ISystemInfo systemInfo, IDiagnostics diagnostics,
        IRepairCards? cards = null, Action<TimeSpan>? rest = null)
    {
        _cards = cards;
        _rest = rest;
        _transport = transport;
        _files = fileSystem;
        _clock = clock;
        _diagnostics = diagnostics;
        // @spec REPAIR-002
        _userAgent = OnlineGate.UserAgentFor(systemInfo);
    }

    // @spec REPAIR-001, REPAIR-015, REPAIR-016, REPAIR-018
    public Task<RepairResult> TryAsync(
        RipLookup lookup, IDiscAudio audio, string folder, bool enabled, bool useCard, IProgress<RepairProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!enabled || lookup.Result.Outcome != RipLookupOutcome.Found)
            return Task.FromResult(Nothing(RepairOutcome.NotAvailable));

        var candidates = lookup.Entries
            .Select((entry, index) => (Entry: entry, Index: index))
            .Where(c => c.Entry.Confidence >= 2 && c.Entry.Npar > 0 && Allowed(c.Entry.ParityAddress) is not null)
            .OrderByDescending(c => c.Entry.Confidence)
            .ToList();
        var tracks = lookup.TableOfContents.Tracks.Where(t => t.Type == TrackType.Audio).OrderBy(t => t.Number).ToList();
        if (candidates.Count == 0 || tracks.Count == 0)
            return Task.FromResult(Nothing(RepairOutcome.NotAvailable));

        // The arithmetic takes seconds on a whole disc, so it is kept off the caller's thread.
        return Task.Factory.StartNew(
            async () =>
            {
                using var math = RepairMath.For(_cards, useCard, _diagnostics, _rest);
                var result = await Try(lookup, candidates, tracks, audio, folder, math, new Meter(progress), cancellationToken);
                // @spec REPAIR-056
                return result with { OnCard = math.OnCard };
            },
            cancellationToken, TaskCreationOptions.DenyChildAttach, TaskScheduler.Current).Unwrap();
    }

    /// <summary>
    /// How far the try has got. The copies share it evenly, and each long stretch of work on one copy
    /// covers half of what is left of that copy's share, so that it moves on and never falls.
    /// </summary>
    private sealed class Meter
    {
        private readonly IProgress<RepairProgress>? _to;
        private int _copy;
        private int _copies = 1;
        private double _within;
        private int _said = -1;
        private int _rips;
        private bool _searching;

        public Meter(IProgress<RepairProgress>? to) => _to = to;

        // @spec REPAIR-054
        public void Next(int copies, int rips)
        {
            _copy++;
            _copies = copies;
            _within = 0;
            _rips = rips;
            _searching = false;
            Say(0);
        }

        /// <summary>Says that suspect words are now being looked for.</summary>
        public void Searching()
        {
            _searching = true;
            _said = -1;
            Say(_within);
        }

        /// <summary>Reports one stretch of work, taken from none of it to all of it.</summary>
        public Action<double> Part()
        {
            var from = _within;
            return share =>
            {
                _within = Math.Max(_within, from + (1 - from) * 0.5 * share);
                Say(_within);
            };
        }

        private void Say(double within)
        {
            if (_to is null || _copy == 0) return;
            var share = (_copy - 1 + within) / _copies;
            var percent = (int)(share * 100);
            if (percent == _said && within > 0) return;
            _said = percent;
            _to.Report(new RepairProgress(_copy, _copies, share) { Rips = _rips, Searching = _searching });
        }
    }

    private static RepairResult Nothing(RepairOutcome outcome) => new(outcome, Array.Empty<Correction>());

    // @spec REPAIR-002
    private static Uri? Allowed(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        var host = uri.Host;
        return new[] { "cue.tools", "cuetools.net" }.Any(domain =>
            host.Equals(domain, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;
    }

    private async Task<RepairResult> Try(
        RipLookup lookup,
        List<(RipEntry Entry, int Index)> candidates,
        List<TocTrack> tracks,
        IDiscAudio audio,
        string folder,
        RepairMath math,
        Meter meter,
        CancellationToken cancellationToken)
    {
        var disc = Layout.Of(lookup.TableOfContents, tracks);
        if (disc.Rows <= 0) return Nothing(RepairOutcome.NotAvailable);
        var levels = Math.Min(MaxLevels, candidates.Max(c => c.Entry.Npar));
        var passes = new Dictionary<int, Pass>();
        Pass PassAt(int offset)
        {
            if (!passes.TryGetValue(offset, out var pass))
                {
                var part = meter.Part();
                passes[offset] = pass = Read(disc, audio, math, offset, levels, part, cancellationToken);
                part(1);
            }

            return pass;
        }

        var tried = false;
        var kept = new Kept();
        foreach (var (entry, index) in candidates)
        {
            meter.Next(candidates.Count, entry.Confidence);
            var syndrome = Column(entry.Syndrome);
            int offset;
            if (lookup.Offsets.TryGetValue(index, out var known))
            {
                offset = known;
            }
            else
            {
                if (syndrome is null) continue;
                // @spec REPAIR-012
                var unmoved = PassAt(0);
                if (FindOffset(disc, audio, math, unmoved, syndrome, meter.Part(), cancellationToken) is not { } found)
                {
                    tried = true;
                    continue;
                }

                offset = found;
            }

            var read = PassAt(offset);
            if (Matches(entry, read, Array.Empty<Change>()))
            {
                ReportSyndrome(syndrome, read);
                return Nothing(RepairOutcome.AlreadyMatches);
            }

            var (result, checkedData) = await Repair(disc, audio, math, entry, offset, read, folder, syndrome, kept, meter, cancellationToken);
            tried |= checkedData;
            if (result is not null) return result;
        }

        // @spec REPAIR-040
        return tried
            ? Nothing(RepairOutcome.TooDamaged) with
            {
                Attempts = kept.Attempts,
                // @spec REPAIR-055
                Mended = Math.Max(0, kept.Mended),
                Columns = kept.Mended < 0 ? 0 : Stride,
            }
            : Nothing(RepairOutcome.NotAvailable);
    }

    /// <summary>
    /// Says in the log whether this app's arithmetic gives the database's own first column for
    /// audio whose checksums already match it.
    /// </summary>
    private void ReportSyndrome(ushort[]? theirs, Pass read)
    {
        if (theirs is null) return;
        var agrees = true;
        for (var x = 0; x < Math.Min(theirs.Length, read.Levels); x++)
            agrees &= read.Syndromes[x * Stride] == theirs[x];
        _diagnostics.Log(agrees ? LogLevel.Info : LogLevel.Warning, Component, null,
            agrees ? "repair data check: syndromes agree with the database" : "repair data check: syndromes differ from the database");
    }

    private static ushort[]? Column(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        var bytes = new byte[base64.Length];
        if (!Convert.TryFromBase64String(base64, bytes, out var length) || length < 2) return null;
        var column = new ushort[Math.Min(MaxLevels, length / 2)];
        for (var x = 0; x < column.Length; x++) column[x] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(x * 2));
        return column;
    }

    // ---- the disc ----

    /// <summary>
    /// Where the covered audio and each track's checksummed audio lie, in words from the start
    /// of the first audio track at no offset.
    /// </summary>
    private sealed record Layout(int FirstSector, int Rows, IReadOnlyList<(long From, long To)> Tracks)
    {
        public long From => 10L * WordsPerSector;

        public long Words => (long)Rows * Stride;

        // @spec REPAIR-010, REPAIR-011
        public static Layout Of(TableOfContents toc, List<TocTrack> tracks)
        {
            var first = tracks[0].StartSector;
            var end = tracks[^1].StartSector + tracks[^1].LengthSectors;
            var data = toc.Tracks.Where(t => t.Type == TrackType.Data && t.StartSector > tracks[^1].StartSector).ToList();
            var audioEnd = data.Count > 0 ? Math.Min(end, data.Min(t => t.StartSector) - DataGapSectors) : end;
            var sectors = audioEnd - first;
            var rows = (sectors - 20 - sectors % 10) / 10;

            // The track windows are the ones Rip check compares.
            var samples = (long)(end - first) * SamplesPerSector;
            var windows = tracks.Select((t, i) =>
            {
                var from = i == 0 ? EndSamples : (long)(t.StartSector - first) * SamplesPerSector;
                var to = i == tracks.Count - 1
                    ? samples - EndSamples - samples % EndSamples
                    : (long)(t.StartSector - first + t.LengthSectors) * SamplesPerSector;
                return (from * 2, Math.Max(from, to) * 2);
            }).ToList();
            return new Layout(first, rows, windows);
        }
    }

    /// <summary>One word of this rip to be changed.</summary>
    private readonly record struct Change(long Word, ushort Old, ushort New);

    /// <summary>The syndromes of every column, and the checksums, of the audio as read at one offset.</summary>
    private sealed record Pass(int Offset, int Levels, ushort[] Syndromes, uint Crc, uint[] TrackCrcs, Layout Disc);

    private static void Fill(Layout disc, IDiscAudio audio, int sector, Span<byte> into)
    {
        var count = into.Length / SectorBytes;
        var all = true;
        for (var i = 0; i < count && all; i++) all = audio.Has(disc.FirstSector + sector + i);
        if (all)
        {
            audio.Read(disc.FirstSector + sector, count, into);
            return;
        }

        // Audio that was never read is silence, and as wrong as any other.
        into.Clear();
        for (var i = 0; i < count; i++)
            if (audio.Has(disc.FirstSector + sector + i))
                audio.Read(disc.FirstSector + sector + i, 1, into.Slice(i * SectorBytes, SectorBytes));
    }

    private static ushort WordAt(Layout disc, IDiscAudio audio, long word)
    {
        var sector = new byte[SectorBytes];
        Fill(disc, audio, (int)(word / WordsPerSector), sector);
        return BinaryPrimitives.ReadUInt16LittleEndian(sector.AsSpan((int)(word % WordsPerSector) * 2));
    }

    /// <summary>Rows of the covered audio worked out in one piece.</summary>
    private const int UnitRows = 64;

    /// <summary>
    /// One pass over the audio at an offset: the syndromes of every column and the checksums. The
    /// audio is taken in pieces of whole rows, spread over the cores, and each piece's share of the
    /// syndromes and checksums is moved to where it belongs and added in.
    /// </summary>
    // @spec REPAIR-017
    private static Pass Read(
        Layout disc, IDiscAudio audio, RepairMath math, int offset, int levels, Action<double> done, CancellationToken cancellationToken)
    {
        var shift = 2L * offset;
        var from = disc.From + shift;
        var to = from + disc.Words;
        // The tracks' windows, then the covered audio's.
        var windows = disc.Tracks.Select(w => (From: w.From + shift, To: w.To + shift)).Append((From: from, To: to)).ToArray();
        var first = windows.Min(w => w.From);
        var last = windows.Max(w => w.To);
        const long UnitWords = (long)UnitRows * Stride;
        var firstUnit = FloorDiv(first - from, UnitWords);
        var lastUnit = FloorDiv(last - 1 - from, UnitWords);
        var units = (int)(lastUnit - firstUnit + 1);

        var syndromes = new ushort[levels * Stride];
        var registers = new uint[windows.Length];
        var gate = new object();
        var audioGate = new object();
        var finished = 0;

        void Piece(int i, (byte[] Bytes, ushort[] Piece, ushort[] Mine, uint[] Registers) own)
        {
            var (bytes, piece, mine, myRegisters) = own;
            var unit = firstUnit + i;
            var a = Math.Max(first, from + unit * UnitWords);
            var b = Math.Min(last, from + (unit + 1) * UnitWords);
            var sector = (int)(a / WordsPerSector);
            var sectors = (int)((b - 1) / WordsPerSector) - sector + 1;
            var held = bytes.AsSpan(0, sectors * SectorBytes);
            lock (audioGate) Fill(disc, audio, sector, held);
            var start = (long)sector * WordsPerSector;

            for (var w = 0; w < windows.Length; w++)
            {
                var lower = Math.Max(a, windows[w].From);
                var upper = Math.Min(b, windows[w].To);
                if (upper <= lower) continue;
                var part = Crc32.Append(0, held.Slice((int)(lower - start) * 2, (int)(upper - lower) * 2));
                myRegisters[w] ^= Crc32.Multiply(Crc32.PowerForBytes((windows[w].To - upper) * 2), part);
            }

            var row = unit * UnitRows;
            if (row < 0 || row >= disc.Rows) return;
            var rows = (int)Math.Min(UnitRows, disc.Rows - row);
            var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(
                held.Slice((int)(from + row * Stride - start) * 2, rows * Stride * 2));
            math.Syndromes(words, levels, piece);
            var after = disc.Rows - row - rows;
            for (var x = 0; x < levels; x++)
            {
                var by = Galois.Power((long)x * after);
                var into = mine.AsSpan(x * Stride, Stride);
                var add = piece.AsSpan(x * Stride, Stride);
                for (var c = 0; c < Stride; c++) into[c] ^= Galois.Times(add[c], by);
            }

            lock (gate) done(++finished / (double)units);
        }

        // The card takes one piece at a time; the cores read and take the checksums meanwhile. The loop
        // is on the caller's scheduler, which limits how many threads are at it.
        var options = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount),
            TaskScheduler = TaskScheduler.Current,
        };
        try
        {
            Parallel.For(
                0, units, options,
                () => (
                    GC.AllocateUninitializedArray<byte>((int)(UnitWords / WordsPerSector + 2) * SectorBytes),
                    new ushort[levels * Stride], new ushort[levels * Stride], new uint[windows.Length]),
                (i, _, own) =>
                {
                    Piece(i, own);
                    return own;
                },
                own =>
                {
                    var (_, _, mine, myRegisters) = own;
                    lock (gate)
                    {
                        for (var k = 0; k < syndromes.Length; k++) syndromes[k] ^= mine[k];
                        for (var w = 0; w < windows.Length; w++) registers[w] ^= myRegisters[w];
                    }
                });
        }
        catch (AggregateException error)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerExceptions[0]).Throw();
        }

        // A register started at all ones and moved past its whole window, plus every piece's.
        uint Finish(int w) =>
            (registers[w] ^ Crc32.Multiply(Crc32.PowerForBytes((windows[w].To - windows[w].From) * 2), 0xFFFFFFFFu)) ^ 0xFFFFFFFFu;
        var trackCrcs = Enumerable.Range(0, windows.Length - 1).Select(Finish).ToArray();
        return new Pass(offset, levels, syndromes, Finish(windows.Length - 1), trackCrcs, disc);
    }

    private static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    // ---- the offset ----

    /// <summary>
    /// The offset at which the first column needs the fewest corrections. The columns of a
    /// window moved by an offset are those of the unmoved window, one row earlier for a
    /// negative offset, so one pass over the audio serves every offset.
    /// </summary>
    private static int? FindOffset(
        Layout disc, IDiscAudio audio, RepairMath math, Pass unmoved, ushort[] theirs, Action<double> done, CancellationToken cancellationToken)
    {
        var levels = Math.Min(theirs.Length, unmoved.Levels);
        var earlier = Words(disc, audio, disc.From - 2L * MaxShift, 2 * MaxShift);
        var lastRow = Words(disc, audio, disc.From + disc.Words - Stride, Stride);
        var errors = new ushort[levels];
        var found = new List<(int Degree, int Offset, ushort[] Locator)>();
        for (var i = 0; i <= 2 * MaxShift; i++)
        {
            var offset = i % 2 == 0 ? i / 2 : -(i + 1) / 2;
            var column = offset >= 0 ? 2 * offset : Stride + 2 * offset;
            for (var x = 0; x < levels; x++)
            {
                var value = unmoved.Syndromes[x * Stride + column];
                if (offset < 0)
                {
                    var before = earlier[2 * MaxShift + 2 * offset];
                    value = (ushort)(Galois.Times(before, Galois.Power((long)x * (disc.Rows - 1)))
                        ^ Galois.Times((ushort)(value ^ lastRow[column]), Galois.Power(-x)));
                }

                errors[x] = (ushort)(value ^ theirs[x]);
            }

            if (Galois.Locator(errors) is { } locator) found.Add((locator.Length - 1, offset, locator));
        }

        // Searched a batch at a time in the same order, so the offset taken is the same however they are searched.
        var ordered = found.OrderBy(f => f.Degree).ToList();
        for (var at = 0; at < ordered.Count; at += Stride)
        {
            cancellationToken.ThrowIfCancellationRequested();
            done(at / (double)ordered.Count);
            var batch = ordered.Skip(at).Take(Stride).ToList();
            var roots = math.Roots(batch.Select(f => f.Locator).ToList(), disc.Rows);
            for (var i = 0; i < batch.Count; i++)
                if (roots[i] is not null) return batch[i].Offset;
        }

        return null;
    }

    private static ushort[] Words(Layout disc, IDiscAudio audio, long from, int count)
    {
        var firstSector = (int)(from / WordsPerSector);
        var endSector = (int)((from + count - 1) / WordsPerSector);
        var bytes = new byte[(endSector - firstSector + 1) * SectorBytes];
        Fill(disc, audio, firstSector, bytes);
        var skip = (int)(from - (long)firstSector * WordsPerSector);
        var words = new ushort[count];
        for (var i = 0; i < count; i++) words[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((skip + i) * 2));
        return words;
    }

    // ---- the repair ----

    // @spec REPAIR-003, REPAIR-004, REPAIR-013, REPAIR-014
    private async Task<(RepairResult? Result, bool Checked)> Repair(
        Layout disc,
        IDiscAudio audio,
        RepairMath math,
        RipEntry entry,
        int offset,
        Pass read,
        string folder,
        ushort[]? syndrome,
        Kept kept,
        Meter meter,
        CancellationToken cancellationToken)
    {
        var address = Allowed(entry.ParityAddress)!;
        var strength = Math.Min(MaxLevels, entry.Npar);
        var checkedData = false;
        var previous = 0;
        foreach (var step in Steps)
        {
            var levels = Math.Min(step, strength);
            if (levels == previous) break;
            previous = levels;

            var data = await Data(address, entry, folder, levels, cancellationToken);
            if (data is null) return (null, checkedData);
            if (syndrome is not null && !FirstColumnIs(data, syndrome, levels))
            {
                _diagnostics.Log(LogLevel.Warning, Component, null, "repair data does not belong to its entry, discarded");
                _files.DeleteFile(HeldPath(folder, entry));
                return (null, checkedData);
            }

            checkedData = true;
            var (columns, errors) = Columns(disc, math, read, data, levels, offset, cancellationToken);
            var guessed = false;
            if (columns.Any(c => c is null))
            {
                // @spec REPAIR-030
                if (levels < strength && Steps.Any(s => s > levels)) continue;
                kept.See(columns.Count(c => c is not null));
                columns = WithSuspects(disc, audio, math, entry, read, columns, errors, levels, offset, kept, meter, cancellationToken);
                if (columns is null) return (null, checkedData);
                guessed = true;
            }

            kept.See(Stride);
            var changes = Changes(disc, audio, columns!);
            if (changes.Count == 0 || !Matches(entry, read, changes))
            {
                if (guessed) kept.Offer(Stride, Attempts(disc, entry, read, changes, Array.Empty<Change>()));
                continue;
            }

            _diagnostics.Log(LogLevel.Info, Component, null,
                $"repaired {changes.Count} words with {levels} levels, matching {entry.Confidence} rips at offset {offset}");
            var corrections = changes
                .Select(c => new Correction(disc.FirstSector + (int)(c.Word / WordsPerSector), (int)(c.Word % WordsPerSector) * 2, c.New))
                .ToList();
            return (new RepairResult(RepairOutcome.Repaired, corrections, entry.Confidence), true);
        }

        return (null, checkedData);
    }

    /// <summary>
    /// Every column's corrections, with the columns beyond the plain calculation solved with suspect
    /// words where they can be; null where some column stays open.
    /// </summary>
    // @spec REPAIR-030, REPAIR-031, REPAIR-036, REPAIR-037
    private IReadOnlyList<(long Word, ushort Error)>?[]? WithSuspects(
        Layout disc, IDiscAudio audio, RepairMath math, RipEntry entry, Pass read,
        IReadOnlyList<(long Word, ushort Error)>?[] columns, ushort[] errors, int levels, int offset, Kept kept, Meter meter, CancellationToken cancellationToken)
    {
        if (columns.Count(c => c is null) > Stride / 2)
        {
            _diagnostics.Log(LogLevel.Info, Component, null,
                $"too many columns beyond {levels} levels to look for suspect words at offset {offset}");
            return null;
        }

        var shift = 2L * offset;
        var differing = new List<(long From, long To)>();
        for (var i = 0; i < disc.Tracks.Count; i++)
            if (read.TrackCrcs[i] != entry.TrackCrcs[i]) differing.Add((disc.Tracks[i].From + shift, disc.Tracks[i].To + shift));
        if (differing.Count == 0) return null;

        var firstSector = (int)Math.Max(0, FloorDiv(differing.Min(w => w.From), WordsPerSector) - 1);
        var lastSector = (int)(FloorDiv(differing.Max(w => w.To) - 1, WordsPerSector) + 2);
        var bytes = new byte[(lastSector - firstSector) * SectorBytes];
        Fill(disc, audio, firstSector, bytes);
        var words = new ushort[bytes.Length / 2];
        for (var i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2));

        meter.Searching();
        var open = columns.Count(c => c is null);
        var problem = new Suspects.Problem(disc.From + shift, disc.Rows, levels, errors);
        var outcome = Suspects.Solve(problem, columns, (long)firstSector * WordsPerSector, words, differing, math, SuspectLimit, cancellationToken);
        var solved = columns.Select((c, i) => c ?? outcome.Answers[i]?.Fixes).ToArray();
        var left = solved.Count(c => c is null);
        _diagnostics.Log(LogLevel.Info, Component, null,
            $"suspect words solved {open - left} of {open} columns beyond {levels} levels at offset {offset}");
        kept.See(Stride - left);
        if (left == 0) return solved;
        if (left == open) return null;

        var first = (long)firstSector * WordsPerSector;
        var filled = outcome.Filled
            .Select(f => new Change(f.Word, words[f.Word - first], f.Value))
            .Where(c => c.Old != c.New)
            .ToList();
        kept.Offer(Stride - left, Attempts(disc, entry, read, Changes(disc, audio, solved), filled));
        return null;
    }

    /// <summary>The attempts of the entry that has solved the most columns so far.</summary>
    private const int SectorsPerSecond = 75;

    private sealed class Kept
    {
        private int _solved = -1;

        public IReadOnlyList<RepairAttempt> Attempts { get; private set; } = Array.Empty<RepairAttempt>();

        /// <summary>The most columns solved for one entry and level; -1 before any were counted.</summary>
        public int Mended { get; private set; } = -1;

        public void See(int solved) => Mended = Math.Max(Mended, solved);

        public void Offer(int solved, IReadOnlyList<RepairAttempt> attempts)
        {
            if (solved <= _solved || attempts.Count == 0) return;
            _solved = solved;
            Attempts = attempts;
        }
    }

    /// <summary>
    /// The corrections of the solved columns, and those with the open columns' suspects filled in, each
    /// offered only where it changes something and only in tracks whose checksum differs.
    /// </summary>
    // @spec REPAIR-040, REPAIR-041, REPAIR-042
    private static IReadOnlyList<RepairAttempt> Attempts(
        Layout disc, RipEntry entry, Pass read, IReadOnlyList<Change> solved, IReadOnlyList<Change> filled)
    {
        var shift = 2L * read.Offset;
        var differing = disc.Tracks
            .Select((t, i) => (From: t.From + shift, To: t.To + shift, Differs: read.TrackCrcs[i] != entry.TrackCrcs[i]))
            .ToList();
        bool Allowed(IReadOnlyList<Change> changes) => changes.Count > 0
            && changes.All(c => differing.Any(w => w.Differs && c.Word >= w.From && c.Word < w.To));
        AttemptWord Word(Change c) =>
            new(disc.FirstSector + (int)(c.Word / WordsPerSector), (int)(c.Word % WordsPerSector) * 2, c.Old, c.New);

        // Filled in only near what was solved, where the damage is: elsewhere a suspect is only music.
        var near = solved.Select(c => c.Word / WordsPerSector).Distinct().Order().ToArray();
        filled = filled.Where(c => Near(c.Word / WordsPerSector)).ToList();
        bool Near(long sector)
        {
            var at = Array.BinarySearch(near, sector);
            if (at >= 0) return true;
            at = ~at;
            return (at < near.Length && near[at] - sector <= SectorsPerSecond)
                || (at > 0 && sector - near[at - 1] <= SectorsPerSecond);
        }

        var attempts = new List<RepairAttempt>();
        var both = solved.Concat(filled).OrderBy(c => c.Word).ToList();
        if (Allowed(solved)) attempts.Add(new RepairAttempt(1, solved.Select(Word).ToList()));
        if (filled.Count > 0 && Allowed(both)) attempts.Add(new RepairAttempt(2, both.Select(Word).ToList()));
        return attempts;
    }

    private static bool FirstColumnIs(byte[] data, ushort[] syndrome, int levels)
    {
        for (var x = 0; x < Math.Min(levels, syndrome.Length); x++)
            if (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(x * LevelBytes)) != syndrome[x])
                return false;
        return true;
    }

    /// <summary>
    /// Each column's corrections at these levels, null where the column is beyond them, and the
    /// syndromes of the errors, level by level.
    /// </summary>
    private static (IReadOnlyList<(long Word, ushort Error)>?[] Columns, ushort[] Errors) Columns(
        Layout disc, RepairMath math, Pass read, byte[] data, int levels, int offset, CancellationToken cancellationToken)
    {
        var from = disc.From + 2L * offset;
        var all = new ushort[levels * Stride];
        var found = new IReadOnlyList<(long Word, ushort Error)>?[Stride];
        var columns = new List<(int Column, ushort[] Errors, ushort[] Locator)>();
        for (var column = 0; column < Stride; column++)
        {
            var any = false;
            var errors = new ushort[levels];
            for (var x = 0; x < levels; x++)
            {
                errors[x] = (ushort)(read.Syndromes[x * Stride + column]
                    ^ BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(x * LevelBytes + column * 2)));
                all[x * Stride + column] = errors[x];
                any |= errors[x] != 0;
            }

            if ((column & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (!any) found[column] = Array.Empty<(long, ushort)>();
            else if (Galois.Locator(errors) is { } locator) columns.Add((column, errors, locator));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var roots = math.Roots(columns.Select(c => c.Locator).ToList(), disc.Rows);
        for (var i = 0; i < columns.Count; i++)
        {
            if (roots[i] is not { } powers) continue;
            var (column, errors, locator) = columns[i];
            var values = Galois.Values(errors, locator, powers);
            var fixes = new (long Word, ushort Error)[powers.Length];
            for (var k = 0; k < powers.Length; k++)
                fixes[k] = (from + (long)(disc.Rows - 1 - powers[k]) * Stride + column, values[k]);
            found[column] = fixes;
        }

        return (found, all);
    }

    /// <summary>The words to change for every column's corrections.</summary>
    private static List<Change> Changes(Layout disc, IDiscAudio audio, IReadOnlyList<(long Word, ushort Error)>?[] columns)
    {
        var wrong = columns.Where(c => c is not null).SelectMany(c => c!).ToList();
        wrong.Sort((a, b) => a.Word.CompareTo(b.Word));
        var changes = new List<Change>(wrong.Count);
        var sector = new byte[SectorBytes];
        var held = -1;
        foreach (var (word, error) in wrong)
        {
            var at = (int)(word / WordsPerSector);
            if (at != held)
            {
                Fill(disc, audio, at, sector);
                held = at;
            }

            var old = BinaryPrimitives.ReadUInt16LittleEndian(sector.AsSpan((int)(word % WordsPerSector) * 2));
            changes.Add(new Change(word, old, (ushort)(old ^ error)));
        }

        return changes;
    }

    /// <summary>
    /// Whether the audio, with <paramref name="changes"/> made, has the entry's checksums. A CRC
    /// is linear, so each change moves it by an amount that depends only on the difference and
    /// on how far it is from the end.
    /// </summary>
    private static bool Matches(RipEntry entry, Pass read, IReadOnlyList<Change> changes)
    {
        var disc = read.Disc;
        var shift = 2L * read.Offset;
        var covered = (From: disc.From + shift, To: disc.From + shift + disc.Words);
        if (Changed(read.Crc, covered, changes) != entry.Crc32) return false;
        for (var i = 0; i < disc.Tracks.Count; i++)
        {
            var window = (From: disc.Tracks[i].From + shift, To: disc.Tracks[i].To + shift);
            if (Changed(read.TrackCrcs[i], window, changes) != entry.TrackCrcs[i]) return false;
        }

        return true;
    }

    private static uint Changed(uint crc, (long From, long To) window, IReadOnlyList<Change> changes)
    {
        Span<byte> difference = stackalloc byte[2];
        foreach (var change in changes)
        {
            if (change.Word < window.From || change.Word >= window.To) continue;
            BinaryPrimitives.WriteUInt16LittleEndian(difference, (ushort)(change.Old ^ change.New));
            crc ^= Crc32.Multiply(Crc32.PowerForBytes((window.To - change.Word - 1) * 2), Crc32.Append(0, difference));
        }

        return crc;
    }

    // ---- the data ----

    private static string HeldPath(string folder, RipEntry entry)
    {
        var crc = Crc32.Append(0, Encoding.UTF8.GetBytes(entry.ParityAddress!));
        return Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"repair-{entry.Crc32:x8}-{crc:x8}.bin"));
    }

    /// <summary>
    /// The first <paramref name="levels"/> levels of an entry's data, asking only for what is not
    /// held; null when it cannot be had.
    /// </summary>
    // @spec REPAIR-003, REPAIR-005
    private async Task<byte[]?> Data(Uri address, RipEntry entry, string folder, int levels, CancellationToken cancellationToken)
    {
        var need = levels * LevelBytes;
        var path = HeldPath(folder, entry);
        var held = Array.Empty<byte>();
        if (_files.FileExists(path))
        {
            using var stream = _files.OpenRead(path);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, cancellationToken);
            held = copy.ToArray();
        }

        if (held.Length >= need) return held;

        var response = await Fetch(address, held.Length, need - 1, cancellationToken);
        if (response is null) return null;
        // A server that ignores the range answers with the whole file.
        var part = response.StatusCode switch
        {
            206 when response.Body.Length == need - held.Length => response.Body,
            200 when response.Body.Length >= need => response.Body[held.Length..need],
            _ => null,
        };
        if (part is null) return null;

        var all = new byte[need];
        held.CopyTo(all, 0);
        part.CopyTo(all, held.Length);
        _files.CreateFolder(folder);
        using (var stream = _files.OpenWrite(path, WriteMode.Create))
            stream.Write(all);
        return all;
    }

    private async Task<HttpGetResponse?> Fetch(Uri address, long from, long to, CancellationToken cancellationToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var send = Send(address, from, to, request.Token);
        var limit = _clock.DelayAsync(AnswerLimit, timer.Token);
        if (await Task.WhenAny(send, limit) != send)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request.Cancel();
            _ = send.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            _diagnostics.Log(LogLevel.Warning, Component, null, $"request {address.OriginalString} -> timed out");
            return null;
        }

        timer.Cancel();
        try
        {
            var response = await send;
            _diagnostics.Log(LogLevel.Info, Component, null,
                $"request {address.OriginalString} bytes {from}-{to} -> HTTP {response.StatusCode}");
            return response;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            _diagnostics.Log(LogLevel.Warning, Component, null,
                $"request {address.OriginalString} -> failed: {error.GetType().Name}: {error.Message}");
            return null;
        }
    }

    private async Task<HttpGetResponse> Send(Uri address, long from, long to, CancellationToken cancellationToken)
        => await _transport.GetRangeAsync(address, _userAgent, from, to, cancellationToken);
}
