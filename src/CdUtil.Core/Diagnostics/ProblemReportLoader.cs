using System.Globalization;
using CdUtil.Core.Contracts;
using static CdUtil.Core.Diagnostics.ReportFormat;

namespace CdUtil.Core.Diagnostics;

/// <summary>
/// Reads a problem report back into the disc description it was written from. Only the disc
/// sections are read; they end where the handlers section begins.
/// </summary>
public sealed class ProblemReportLoader : IProblemReportLoader
{
    // @spec DIAG-025, DIAG-026
    public DiscDescription Load(string reportText)
    {
        var lines = reportText.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var drive = Heading(lines, DriveHeading, 0);
        var volume = Heading(lines, VolumeHeading, drive);
        var toc = Heading(lines, TocHeading, volume);
        var text = Heading(lines, TextHeading, toc);
        var listing = Heading(lines, ListingHeading, text);
        var end = Heading(lines, HandlersHeading, listing);

        List<string> Section(int from, int to) => lines.GetRange(from + 1, to - from - 1);

        return new DiscDescription(
            Part(Section(drive, volume), "Drive key: ", Drive),
            Part(Section(volume, toc), "File system: ", Volume),
            Part(Section(toc, text), BlockStart(TocBlock), Toc),
            Part(Section(text, listing), BlockStart(TextBlock), Text),
            Part(Section(listing, end), "Omitted entries: ", Listing));
    }

    private static int Heading(List<string> lines, string heading, int from)
    {
        var index = lines.IndexOf(heading, from);
        return index >= 0 ? index : throw new FormatException($"The problem report has no '{heading}' section.");
    }

    private static string BlockStart(string name) => $"-----BEGIN RAW {name} (";

    /// <summary>A section has a value when it holds the line every value of its kind writes.</summary>
    private static DescriptionPart<T> Part<T>(List<string> section, string valueMarker, Func<List<string>, T> value)
        where T : class
    {
        var status = Optional(section, "Status: ")?.Split(' ')[0] switch
        {
            "Gathered" => GatherStatus.Gathered,
            "Absent" => GatherStatus.Absent,
            "Failed" => GatherStatus.Failed,
            _ => throw new FormatException("The problem report does not say how a part of the disc was gathered."),
        };
        var hasValue = section.Any(l => l.StartsWith(valueMarker, StringComparison.Ordinal));
        return new DescriptionPart<T>(status, hasValue ? value(section) : null, Optional(section, "Error: "));
    }

    private static DriveDetails Drive(List<string> section) => new(
        new DriveKey(Required(section, "Drive key: ")),
        Required(section, "Letter: ")[0],
        Required(section, "Vendor: "),
        Required(section, "Product: "),
        Required(section, "Firmware: "));

    private static VolumeInfo Volume(List<string> section) => new(
        Required(section, "File system: "),
        Required(section, "Label: "),
        uint.Parse(Required(section, "Serial: "), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture),
        Long(Required(section, "Size bytes: ")));

    private static TableOfContents Toc(List<string> section) => new(
        Fields(section, "Session: ")
            .Select(f => new TocSession(Int(f[0]), Int(f[1]), Int(f[2]), Int(f[3])))
            .ToList(),
        Fields(section, "Track: ")
            .Select(f => new TocTrack(Int(f[0]), Int(f[1]), Enum.Parse<TrackType>(f[2]), Int(f[3]), Int(f[4])))
            .ToList(),
        Block(section, TocBlock));

    private static OnDiscText Text(List<string> section)
    {
        var tracks = new List<DecodedCdTextTrack>();
        foreach (var line in section)
        {
            if (line.StartsWith("Track: ", StringComparison.Ordinal))
            {
                tracks.Add(new DecodedCdTextTrack(Int(line["Track: ".Length..]), null, null));
            }
            else if (line.StartsWith("  Title: ", StringComparison.Ordinal))
            {
                tracks[^1] = tracks[^1] with { Title = Unescape(line["  Title: ".Length..]) };
            }
            else if (line.StartsWith("  Artist: ", StringComparison.Ordinal))
            {
                tracks[^1] = tracks[^1] with { Artist = Unescape(line["  Artist: ".Length..]) };
            }
        }

        var decoded = new DecodedCdText(Optional(section, "Album title: "), Optional(section, "Album artist: "), tracks);
        return new OnDiscText(Block(section, TextBlock), decoded);
    }

    private static FileListing Listing(List<string> section) => new(
        Fields(section, "Entry: ")
            .Select(f => new FileListingEntry(
                Unescape(f[3]),
                Long(f[1]),
                Unescape(f[2]),
                f[0].StartsWith("folder", StringComparison.Ordinal),
                f[0].EndsWith("stub", StringComparison.Ordinal)))
            .ToList(),
        Int(Required(section, "Omitted entries: ")));

    private static byte[] Block(List<string> section, string name)
    {
        var begin = section.FindIndex(l => l.StartsWith(BlockStart(name), StringComparison.Ordinal));
        var end = section.IndexOf(EndBlock(name));
        if (begin < 0 || end < begin)
        {
            throw new FormatException($"The problem report has no complete raw block '{name}'.");
        }

        var bytes = Convert.FromHexString(string.Concat(section.GetRange(begin + 1, end - begin - 1).Select(l => l.Trim())));
        return section[begin] == BeginBlock(name, bytes.Length)
            ? bytes
            : throw new FormatException($"The raw block '{name}' does not have the length it states.");
    }

    private static IEnumerable<string[]> Fields(List<string> section, string prefix) =>
        section.Where(l => l.StartsWith(prefix, StringComparison.Ordinal)).Select(l => l[prefix.Length..].Split('\t'));

    private static string? Optional(List<string> section, string prefix)
    {
        var line = section.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        return line is null ? null : Unescape(line[prefix.Length..]);
    }

    private static string Required(List<string> section, string prefix) =>
        Optional(section, prefix) ?? throw new FormatException($"The problem report lacks '{prefix.TrimEnd()}'.");

    private static int Int(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static long Long(string text) => long.Parse(text, CultureInfo.InvariantCulture);
}
