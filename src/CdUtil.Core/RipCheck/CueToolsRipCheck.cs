using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;

namespace CdUtil.Core.RipCheck;

/// <summary>
/// Looks a disc up in the CUETools Database and compares this rip's checksums with those of other
/// people's rips. Holds nothing between discs and writes no files.
/// </summary>
public sealed class CueToolsRipCheck : IRipCheck
{
    private const string Component = "RipCheck";
    private const string Address = "https://db.cue.tools/lookup2.php?version=3&ctdb=1&fuzzy=0&metadata=none&toc=";
    private const int Stride = 5880;
    private const int MaxShift = Stride - 1;
    private const int SamplesPerSector = 588;
    private const int SectorBytes = 2352;
    private const int ReadSectors = 64;

    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan[] RetryWaits =
        { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8) };

    private readonly IHttpTransport _transport;
    private readonly IClock _clock;
    private readonly IDiagnostics _diagnostics;
    private readonly string _userAgent;

    public CueToolsRipCheck(IHttpTransport transport, IClock clock, ISystemInfo systemInfo, IDiagnostics diagnostics)
    {
        _transport = transport;
        _clock = clock;
        _diagnostics = diagnostics;
        // @spec CHECK-002
        _userAgent = OnlineGate.UserAgentFor(systemInfo);
    }

    // ---- the lookup ----

    // @spec CHECK-001, CHECK-003, CHECK-005, CHECK-006
    public async Task<RipLookup> LookUpAsync(TableOfContents tableOfContents, CancellationToken cancellationToken)
    {
        var address = new Uri(Address + Layout(tableOfContents));
        var audioTracks = AudioTracks(tableOfContents).Count;

        RipLookup lookup;
        for (var repeats = 0; ; repeats++)
        {
            var (response, failure) = await SendAsync(address, cancellationToken);
            if (failure is null)
            {
                lookup = Read(response!, tableOfContents, audioTracks);
                break;
            }
            if (repeats == RetryWaits.Length)
            {
                lookup = NoAnswer(tableOfContents, failure);
                break;
            }
            await _clock.DelayAsync(RetryWaits[repeats], cancellationToken);
        }

        _diagnostics.Log(LogLevel.Info, Component, null, lookup.Result.Outcome switch
        {
            RipLookupOutcome.Found => $"lookup: {lookup.Entries.Count} entries, {lookup.Entries.Sum(e => (long)e.Confidence)} rips",
            RipLookupOutcome.NotInDatabase => "lookup: not in the database",
            _ => $"lookup: no answer ({lookup.Result.Failure!.Cause} {lookup.Result.Failure.HttpStatus})",
        });
        return lookup;
    }

    // @spec CHECK-001
    private static string Layout(TableOfContents toc)
    {
        var parts = toc.Tracks
            .OrderBy(t => t.Number)
            .Select(t => (t.Type == TrackType.Data ? "-" : "") + t.StartSector.ToString(CultureInfo.InvariantCulture))
            .Append(toc.Sessions.Max(s => s.LeadOutSector).ToString(CultureInfo.InvariantCulture));
        return string.Join(':', parts);
    }

    /// <summary>One send. A failure means it is worth sending again.</summary>
    private async Task<(HttpGetResponse? Response, LookupFailure? Failure)> SendAsync(Uri address, CancellationToken cancellationToken)
    {
        var sent = _clock.Now;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var send = Send(address, request.Token);
        var limit = _clock.DelayAsync(AnswerLimit, timer.Token);
        if (await Task.WhenAny(send, limit) != send)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request.Cancel();
            _ = send.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            Log(LogLevel.Warning, address, sent, "timed out");
            return (null, new LookupFailure(LookupFailureCause.TimedOut));
        }

        timer.Cancel();
        try
        {
            var response = await send;
            var failed = response.StatusCode >= 500;
            Log(failed ? LogLevel.Warning : LogLevel.Info, address, sent, $"HTTP {response.StatusCode}");
            return failed
                ? (null, new LookupFailure(LookupFailureCause.SiteError, response.StatusCode))
                : (response, null);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            Log(LogLevel.Warning, address, sent, $"failed: {error.GetType().Name}: {error.Message}");
            return (null, new LookupFailure(error is OperationCanceledException or TimeoutException
                ? LookupFailureCause.TimedOut
                : LookupFailureCause.NoConnection));
        }
    }

    private async Task<HttpGetResponse> Send(Uri address, CancellationToken cancellationToken)
        => await _transport.GetAsync(address, _userAgent, cancellationToken);

    private void Log(LogLevel level, Uri address, DateTimeOffset sent, string outcome)
        => _diagnostics.Log(level, Component, null,
            $"request {address.OriginalString} -> {outcome} ({(long)(_clock.Now - sent).TotalMilliseconds} ms)");

    private static RipLookup NoAnswer(TableOfContents toc, LookupFailure failure)
        => new(new RipLookupResult(RipLookupOutcome.NoAnswer, failure), toc, Array.Empty<RipEntry>());

    // @spec CHECK-004, CHECK-005
    private RipLookup Read(HttpGetResponse response, TableOfContents toc, int audioTracks)
    {
        var notThere = new RipLookup(new RipLookupResult(RipLookupOutcome.NotInDatabase), toc, Array.Empty<RipEntry>());
        if (response.StatusCode == 404) return notThere;
        // Any other answer that is not the reply is the site's error, and not worth asking again.
        var error = new LookupFailure(LookupFailureCause.SiteError, response.StatusCode);
        if (response.StatusCode != 200) return NoAnswer(toc, error);

        XDocument document;
        try
        {
            // @spec CHECK-003
            using var body = new MemoryStream(response.Body);
            using var reader = XmlReader.Create(body, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException broken)
        {
            _diagnostics.Log(LogLevel.Warning, Component, null, "the reply cannot be read: " + broken.Message);
            return NoAnswer(toc, error);
        }

        var entries = document.Descendants()
            .Where(e => e.Name.LocalName == "entry")
            .Select(e => Entry(e, audioTracks))
            .OfType<RipEntry>()
            .ToList();
        return entries.Count == 0 ? notThere : new RipLookup(new RipLookupResult(RipLookupOutcome.Found), toc, entries);
    }

    // @spec CHECK-004
    private static RipEntry? Entry(XElement element, int audioTracks)
    {
        if (!int.TryParse(element.Attribute("confidence")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var confidence)
            || !Hex(element.Attribute("crc32")?.Value, out var crc)
            || !int.TryParse(element.Attribute("stride")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stride)
            || stride != Stride
            || element.Attribute("trackcrcs")?.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is not { } texts
            || texts.Length != audioTracks)
        {
            return null;
        }

        var crcs = new uint[texts.Length];
        for (var i = 0; i < texts.Length; i++)
            if (!Hex(texts[i], out crcs[i]))
                return null;
        // @spec CHECK-016
        return new RipEntry(confidence, crc, stride, crcs)
        {
            Npar = int.TryParse(element.Attribute("npar")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var npar) ? npar : 0,
            Syndrome = element.Attribute("syndrome")?.Value,
            ParityAddress = element.Attribute("hasparity")?.Value,
        };
    }

    private static bool Hex(string? text, out uint value)
        => uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);

    private static List<TocTrack> AudioTracks(TableOfContents toc)
        => toc.Tracks.Where(t => t.Type == TrackType.Audio).OrderBy(t => t.Number).ToList();

    // ---- the comparison ----

    // @spec CHECK-009, CHECK-010, CHECK-011, CHECK-012, CHECK-013, CHECK-014, CHECK-015
    public Task<TrackComparison> CompareAsync(RipLookup lookup, int trackNumber, IDiscAudio audio, CancellationToken cancellationToken)
    {
        if (lookup.Result.Outcome != RipLookupOutcome.Found || lookup.Entries.Count == 0)
            return Task.FromResult(Verdict(TrackVerdictKind.CannotCompare));
        // The arithmetic of a long track takes a while, so it is kept off the caller's thread.
        return Task.Run(() => Compare(lookup, trackNumber, audio, cancellationToken), cancellationToken);
    }

    private static TrackComparison Verdict(TrackVerdictKind kind, int rips = 0)
        => new(new TrackVerdict(kind, rips), Array.Empty<SectorRange>());

    // @spec CHECK-012
    private static TrackComparison Differs(int compared)
        => new(new TrackVerdict(TrackVerdictKind.Differs) { Compared = compared }, Array.Empty<SectorRange>());

    // @spec CHECK-007, CHECK-008
    private TrackComparison Compare(RipLookup lookup, int trackNumber, IDiscAudio audio, CancellationToken cancellationToken)
    {
        var tracks = AudioTracks(lookup.TableOfContents);
        var index = tracks.FindIndex(t => t.Number == trackNumber);
        var firstSector = tracks[0].StartSector;
        var samples = (long)(tracks[^1].StartSector + tracks[^1].LengthSectors - firstSector) * SamplesPerSector;
        var trackStart = (long)(tracks[index].StartSector - firstSector) * SamplesPerSector;
        var trackEnd = trackStart + (long)tracks[index].LengthSectors * SamplesPerSector;
        // The database leaves out the ends of the disc as each rip has them, so the cut moves with the shift.
        var start = index == 0 ? Stride : trackStart;
        var end = index == tracks.Count - 1 ? samples - Stride - samples % Stride : trackEnd;

        var known = lookup.Offsets;
        // Every shift while an entry's offset is still to be found, nearest zero first.
        var shifts = known.Count == lookup.Entries.Count
            ? known.Values.Distinct().OrderBy(Math.Abs).ToArray()
            : Enumerable.Range(0, 2 * MaxShift + 1).Select(i => i % 2 == 0 ? i / 2 : -(i + 1) / 2).ToArray();
        var ranges = shifts
            .Select(o => (Shift: o, From: start + o, To: end + o))
            .Where(r => r.To > r.From)
            .ToArray();

        var registers = new Dictionary<long, uint>();
        if (ranges.Length > 0)
        {
            var from = ranges.Min(r => r.From);
            var to = ranges.Max(r => r.To);
            var lacking = Lacking(audio, firstSector + (int)(from / SamplesPerSector), firstSector + (int)((to - 1) / SamplesPerSector));
            // @spec CHECK-014
            if (lacking.Count > 0) return new TrackComparison(null, lacking);
            var positions = ranges.SelectMany(r => new[] { r.From, r.To }).Distinct().Order().ToArray();
            registers = Run(audio, firstSector, positions, cancellationToken);
        }

        var matched = new HashSet<int>();
        foreach (var (shift, from, to) in ranges)
        {
            var crc = Crc32.Between(registers[from], registers[to], (to - from) * 4);
            for (var i = 0; i < lookup.Entries.Count; i++)
            {
                if (lookup.Entries[i].TrackCrcs[index] != crc) continue;
                // An entry whose offset is known counts there and nowhere else.
                var isKnown = known.TryGetValue(i, out var offset);
                if (isKnown && offset != shift) continue;
                // An offset not yet known is taken from the first, nearest, shift that matches.
                if (!matched.Add(i) || isKnown) continue;
                lookup.SetOffset(i, shift);
            }
        }

        var comparison = matched.Count > 0
            ? Verdict(TrackVerdictKind.Matches, matched.Sum(i => lookup.Entries[i].Confidence))
            : known.Count > 0 ? Differs(lookup.Entries.Sum(e => e.Confidence))
            : Verdict(TrackVerdictKind.CannotCompare);
        _diagnostics.Log(LogLevel.Info, Component, null,
            $"track {trackNumber}: {comparison.Verdict!.Kind}"
            + (matched.Count > 0 ? $" {comparison.Verdict.Rips} rips at offset {string.Join(", ", matched.Select(i => lookup.Offsets[i]).Distinct())}" : ""));
        return comparison;
    }

    private static List<SectorRange> Lacking(IDiscAudio audio, int first, int last)
    {
        var lacking = new List<SectorRange>();
        for (var sector = first; sector <= last; sector++)
        {
            if (audio.Has(sector)) continue;
            if (lacking.Count > 0 && lacking[^1] is var run && run.StartSector + run.SectorCount == sector)
                lacking[^1] = run with { SectorCount = run.SectorCount + 1 };
            else
                lacking.Add(new SectorRange(sector, 1));
        }
        return lacking;
    }

    /// <summary>
    /// One pass over the samples from the first position to the last, giving the running CRC at
    /// each position. Positions are samples from the start of the first audio track.
    /// </summary>
    private static Dictionary<long, uint> Run(IDiscAudio audio, int firstSector, long[] positions, CancellationToken cancellationToken)
    {
        var registers = new Dictionary<long, uint>(positions.Length);
        var buffer = new byte[ReadSectors * SectorBytes];
        var register = 0u;
        var at = positions[0];
        var bufferStart = 0L; // in samples
        var bufferEnd = 0L;
        var lastSector = (int)((positions[^1] - 1) / SamplesPerSector);
        foreach (var position in positions)
        {
            while (at < position)
            {
                if (at >= bufferEnd || at < bufferStart)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var sector = (int)(at / SamplesPerSector);
                    var count = Math.Min(ReadSectors, lastSector - sector + 1);
                    audio.Read(firstSector + sector, count, buffer.AsSpan(0, count * SectorBytes));
                    bufferStart = (long)sector * SamplesPerSector;
                    bufferEnd = bufferStart + (long)count * SamplesPerSector;
                }
                var next = Math.Min(position, bufferEnd);
                register = Crc32.Append(register, buffer.AsSpan((int)(at - bufferStart) * 4, (int)(next - at) * 4));
                at = next;
            }
            registers[position] = register;
        }
        return registers;
    }
}
