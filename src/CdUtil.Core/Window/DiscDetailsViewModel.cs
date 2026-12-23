using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Core.DiscHandlers;

namespace CdUtil.Core.Window;

/// <summary>One labelled value of the disc details; <see cref="CanCopy"/> when it stands for something.</summary>
public sealed record DiscDetailRow(string Label, string Value, bool CanCopy = false);

/// <summary>An audio track's two-digit number and its length.</summary>
public sealed record DiscTrackLength(string Number, string Length);

/// <summary>What one place the disc was looked up in answered; <see cref="Found"/> when it knew something of it.</summary>
public sealed record DiscLookupRow(string Where, string Answer, bool Found);

/// <summary>Everything known about an audio disc that has no name.</summary>
public sealed class DiscDetailsViewModel : ViewModelBase
{
    private const int SectorsPerSecond = 75;

    /// <summary>MusicBrainz counts positions from the start of the two-second lead-in.</summary>
    private const int LeadInSectors = 150;

    private readonly ISession _session;
    private readonly IWindowShell _shell;
    private IReadOnlyList<DiscDetailRow> _ids = Array.Empty<DiscDetailRow>();
    private IReadOnlyList<DiscDetailRow> _onDisc = Array.Empty<DiscDetailRow>();
    private IReadOnlyList<DiscTrackLength> _tracks = Array.Empty<DiscTrackLength>();
    private IReadOnlyList<DiscLookupRow> _lookups = Array.Empty<DiscLookupRow>();
    private Uri? _search;
    private bool _lookingAgain;

    internal DiscDetailsViewModel(ISession session, IWindowShell shell, DiscIdentity disc)
    {
        _session = session;
        _shell = shell;
        Disc = disc;
    }

    public DiscIdentity Disc { get; }

    /// <summary>"Disc IDs".</summary>
    public IReadOnlyList<DiscDetailRow> Ids => _ids;

    /// <summary>"On the disc itself".</summary>
    public IReadOnlyList<DiscDetailRow> OnDisc => _onDisc;

    /// <summary>"Track lengths".</summary>
    public IReadOnlyList<DiscTrackLength> Tracks => _tracks;

    /// <summary>"Where it looked".</summary>
    public IReadOnlyList<DiscLookupRow> Lookups => _lookups;

    public bool IsLookingAgain => _lookingAgain;

    // @spec UI-345
    public void Copy(DiscDetailRow row) => _shell.SetClipboardText(row.Value);

    // @spec UI-345
    public void CopyAll()
    {
        var lines = new List<string> { "Unknown disc", "", "Disc IDs" };
        lines.AddRange(_ids.Select(r => $"{r.Label}: {r.Value}"));
        lines.AddRange(new[] { "", "On the disc itself" });
        lines.AddRange(_onDisc.Select(r => $"{r.Label}: {r.Value}"));
        lines.AddRange(new[] { "", "Track lengths" });
        lines.AddRange(_tracks.Select(t => $"{t.Number}  {t.Length}"));
        lines.AddRange(new[] { "", "Where it looked" });
        lines.AddRange(_lookups.Select(l => $"{l.Where}: {l.Answer}"));
        _shell.SetClipboardText(string.Join(Environment.NewLine, lines));
    }

    // @spec UI-346
    public void OpenMusicBrainzSearch()
    {
        if (_search is not null)
        {
            _shell.OpenAddress(_search);
        }
    }

    // @spec UI-347
    public async Task LookAgainAsync()
    {
        if (_lookingAgain)
        {
            return;
        }

        Set(ref _lookingAgain, true, nameof(IsLookingAgain));
        try
        {
            await _session.LookAgainAsync(Disc, CancellationToken.None);
            await RefreshAsync();
        }
        finally
        {
            Set(ref _lookingAgain, false, nameof(IsLookingAgain));
        }
    }

    internal async Task RefreshAsync()
    {
        if (await _session.GetDiscRecordAsync(Disc, CancellationToken.None) is { } record)
        {
            Update(record);
        }
    }

    // @spec UI-341, UI-342, UI-343, UI-344
    internal void Update(DiscRecordEntry record)
    {
        if (record.Description.TableOfContents.Value is not { } toc)
        {
            return;
        }

        var audio = toc.Tracks.Where(t => t.Type == TrackType.Audio).OrderBy(t => t.Number).ToList();
        if (audio.Count == 0)
        {
            return;
        }

        Replace(ref _ids, new[]
        {
            new DiscDetailRow("MusicBrainz disc ID", Disc.Value, true),
            new DiscDetailRow("FreeDB / CDDB ID", DiscIdentifiers.FreeDbId(toc), true),
            new DiscDetailRow("AccurateRip ID", DiscIdentifiers.AccurateRipId(toc), true),
            new DiscDetailRow("CUETools TOC ID", DiscIdentifiers.CueToolsTocId(toc), true),
        }, nameof(Ids));
        Replace(ref _onDisc, new[]
        {
            CdText(record.Description.OnDiscText),
            CodeRow("Barcode (UPC)", record.Codes?.Barcode),
            CodeRow(string.Create(CultureInfo.InvariantCulture, $"ISRC, track {record.Codes?.IsrcTrack ?? audio[0].Number}"), record.Codes?.Isrc),
            new DiscDetailRow("Layout", Layout(toc, audio), true),
        }, nameof(OnDisc));
        Replace(ref _tracks, audio
            .Select(t => new DiscTrackLength(t.Number.ToString("00", CultureInfo.InvariantCulture), Time(t.LengthSectors)))
            .ToArray(), nameof(Tracks));
        Replace(ref _lookups, Looked(record).ToArray(), nameof(Lookups));
        _search = SearchAddress(toc, audio);
    }

    private void Replace<T>(ref IReadOnlyList<T> field, IReadOnlyList<T> value, string name)
    {
        if (!field.SequenceEqual(value))
        {
            field = value;
            Raise(name);
        }
    }

    private static DiscDetailRow CdText(DescriptionPart<OnDiscText> part)
    {
        const string label = "CD-Text";
        if (part.Status != GatherStatus.Gathered || part.Value is not { } text)
        {
            return new DiscDetailRow(label, part.Status == GatherStatus.Absent ? "None on this disc" : "Not read");
        }

        var words = string.Join(" – ", new[] { text.Decoded.AlbumArtist, text.Decoded.AlbumTitle }
            .Where(w => !string.IsNullOrWhiteSpace(w)));
        return words.Length > 0
            ? new DiscDetailRow(label, words, true)
            : new DiscDetailRow(label, "On the disc, without an album name");
    }

    private static DiscDetailRow CodeRow(string label, DiscCode? code) => code switch
    {
        null => new DiscDetailRow(label, "Not read"),
        { Answered: false } => new DiscDetailRow(label, "The drive did not answer"),
        { Value: null } => new DiscDetailRow(label, "None on this disc"),
        _ => new DiscDetailRow(label, code.Value, true),
    };

    // The app does not read what is before track 1, so only the room for it is told of.
    private static string Layout(TableOfContents toc, IReadOnlyList<TocTrack> audio)
    {
        var data = toc.Tracks.Count(t => t.Type == TrackType.Data);
        var before = audio[0].Number == toc.Tracks.Min(t => t.Number) ? audio[0].StartSector : 0;
        return string.Join(" · ",
            Count(audio.Count, "track"),
            Time(audio.Sum(t => t.LengthSectors)),
            data == 0 ? "no data track" : Count(data, "data track"),
            before <= 2 * SectorsPerSecond ? "no hidden track" : $"{Time(before)} before track 1");
    }

    private static IEnumerable<DiscLookupRow> Looked(DiscRecordEntry record)
    {
        const string byId = "MusicBrainz, by disc ID";
        const string byLengths = "MusicBrainz, by track lengths";
        if (record.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioTracks)?.Naming is { } naming)
        {
            if (naming.Status == NamingStatus.LookingUp)
            {
                yield return new DiscLookupRow(byId, "not answered yet", false);
            }
            else if (naming.Failure is { } failure)
            {
                yield return new DiscLookupRow(byId, "no answer: " + Cause(failure), false);
            }
            else if (naming.Status == NamingStatus.AwaitingAnswer)
            {
                yield return new DiscLookupRow(byId, "no answer", false);
            }
            else if (naming.DiscIdAnswer is not { } answer)
            {
                yield return new DiscLookupRow(byId, "asked, but the answer was not kept", false);
            }
            else if (answer.Match == MbDiscMatch.Exact)
            {
                yield return new DiscLookupRow(byId, $"{Count(answer.Albums, "album")} {(answer.Albums == 1 ? "has" : "have")} this disc ID", answer.Albums > 0);
            }
            else
            {
                yield return new DiscLookupRow(byId, "no album has this disc ID", false);
                yield return new DiscLookupRow(
                    byLengths,
                    answer.FitByLength > 0 ? $"{Count(answer.FitByLength, "album")} within 2 s on every track" : "nothing within 2 s on every track",
                    answer.FitByLength > 0);
            }
        }

        const string database = "CUETools Database";
        yield return record.RipLookup switch
        {
            null => new DiscLookupRow(database, "not asked", false),
            { Outcome: RipLookupOutcome.Found } => new DiscLookupRow(
                database, record.RipLookupRips is { } rips and > 0 ? $"{Count(rips, "other rip")} of this disc" : "has rips of this disc", true),
            { Outcome: RipLookupOutcome.NotInDatabase } => new DiscLookupRow(database, "not in the database", false),
            var other => new DiscLookupRow(database, other.Failure is { } why ? "no answer: " + Cause(why) : "no answer", false),
        };
    }

    private static string Cause(LookupFailure failure) => failure.Cause switch
    {
        LookupFailureCause.NoConnection => "no connection",
        LookupFailureCause.TimedOut => "it took too long",
        _ => failure.HttpStatus is { } status
            ? string.Create(CultureInfo.InvariantCulture, $"the site gave error {status}")
            : "the site gave an error",
    };

    private Uri SearchAddress(TableOfContents toc, IReadOnlyList<TocTrack> audio)
    {
        var session = audio.Max(t => t.Session);
        var leadOut = toc.Sessions.FirstOrDefault(s => s.Number == session)?.LeadOutSector
                      ?? audio[^1].StartSector + audio[^1].LengthSectors;
        var positions = new[] { audio[0].Number, audio[^1].Number, leadOut + LeadInSectors }
            .Concat(audio.Select(t => t.StartSector + LeadInSectors))
            .Select(n => n.ToString(CultureInfo.InvariantCulture));
        return new Uri(string.Create(
            CultureInfo.InvariantCulture,
            $"https://musicbrainz.org/cdtoc/attach?id={Uri.EscapeDataString(Disc.Value)}&tracks={audio.Count}&toc={string.Join('+', positions)}"));
    }

    private static string Count(int count, string thing)
        => string.Create(CultureInfo.InvariantCulture, $"{count} {thing}{(count == 1 ? "" : "s")}");

    private static string Time(int sectors)
    {
        var seconds = sectors / SectorsPerSecond;
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");
    }
}
