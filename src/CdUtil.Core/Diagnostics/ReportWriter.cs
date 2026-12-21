using System.Globalization;
using System.Text;
using CdUtil.Core.Contracts;
using static CdUtil.Core.Diagnostics.ReportFormat;

namespace CdUtil.Core.Diagnostics;

/// <summary>
/// Composes the text of one problem report. Only what is written out here reaches a report; byte
/// arrays are written for the table of contents and the on-disc text alone, never a cover image.
/// </summary>
internal sealed class ReportWriter
{
    private const int BytesPerLine = 32;

    private readonly StringBuilder _text = new();

    public override string ToString() => _text.ToString();

    public void Summary(string reason, ISystemInfo system, DateTimeOffset time, DiscIdentity? identity)
    {
        Line("CD ripper problem report");
        Heading(SummaryHeading);
        Field("Reason", reason);
        Field("App version", system.AppName + " " + system.AppVersion);
        Field("Windows version", system.WindowsVersion);
        Field("Time", time.ToString("O", CultureInfo.InvariantCulture));
        Field("Disc identity", identity?.Value ?? "unknown");
    }

    // @spec DIAG-022
    public void Disc(DiscDescription? description)
    {
        Part(DriveHeading, description?.Drive, "no drive details", Drive);
        Part(VolumeHeading, description?.Volume, "no volume", Volume);
        Part(TocHeading, description?.TableOfContents, "none", Toc);
        Part(TextHeading, description?.OnDiscText, "none", Text);
        Part(ListingHeading, description?.FileListing, "no files", Listing);
    }

    public void Handlers(IReadOnlyList<HandlerVerdict> verdicts)
    {
        Heading(HandlersHeading);
        if (verdicts.Count == 0)
        {
            Line("none");
        }

        foreach (var verdict in verdicts)
        {
            Line($"{Escape(verdict.HandlerName)}: {(verdict.Claimed ? "claimed" : "did not claim")}: {Escape(verdict.Reason)}");
        }
    }

    /// <summary>The record entry; its description is what the disc sections above show.</summary>
    // @spec DIAG-028, DIAG-030
    public void Record(DiscRecordEntry entry)
    {
        Heading(RecordHeading);
        Field("Identity", entry.Identity.Value);
        Field("First inserted", entry.FirstInserted.ToString("O", CultureInfo.InvariantCulture));
        Field("State", entry.State.ToString());
        Field("Verify", entry.VerifyOn ? "on" : "off");
        Field("Set aside", YesNo(entry.SetAside));
        Field("Save folder", entry.SaveFolder.Path);
        Field("Save volume serial", entry.SaveFolder.VolumeSerialNumber.ToString("X8", CultureInfo.InvariantCulture));
        foreach (var folder in entry.OwnedLeafFolders)
        {
            Field("Owned folder", folder);
        }

        if (entry.Problem is { } problem)
        {
            Field("Problem", problem.Reason);
            Field("Problem time", problem.Time.ToString("O", CultureInfo.InvariantCulture));
            Field("Problem report", problem.ReportPath ?? "none");
        }

        foreach (var part in entry.Parts)
        {
            RecordPart(part);
        }
    }

    public void Error(string detail)
    {
        Heading(ErrorHeading);
        Line(detail.ReplaceLineEndings(NewLine));
    }

    public void RecentLog(IReadOnlyList<string> lines)
    {
        Heading(LogHeading);
        foreach (var line in lines)
        {
            Line(line);
        }
    }

    private void RecordPart(DiscPart part)
    {
        Line("");
        Field("Part", part.Kind.ToString());
        foreach (var item in part.Items)
        {
            var name = item.TrackNumber is { } number
                ? string.Create(CultureInfo.InvariantCulture, $"track {number}")
                : item.DiscPath ?? "";
            Line($"Item: {Escape(name)}: {item.State}, checked {YesNo(item.Checked)}, tags not writable {YesNo(item.TagsNotWritable)}");
            foreach (var region in item.FlaggedRegions)
            {
                Line(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  Flagged: {region.Kind}, start sector {region.StartSector}, {region.LengthSectors} sectors, skipped for drops {YesNo(region.SkippedForDrops)}"));
            }

            foreach (var file in item.LibraryFiles)
            {
                Line($"  Library file ({file.Tree}): {Escape(file.RelativePath)}");
            }
        }

        Field("Naming status", part.Naming.Status.ToString());
        Field("Lookup retry due", YesNo(part.Naming.RetryDue));
        if (part.Naming.AppliedResult is { } applied)
        {
            Line("Applied name:");
            Result(applied);
        }

        foreach (var candidate in part.Naming.Candidates)
        {
            Line(string.Create(
                CultureInfo.InvariantCulture,
                $"Candidate: {Escape(candidate.AlbumArtist)} / {Escape(candidate.AlbumTitle)} (year {candidate.Year}, {candidate.TrackCount} tracks, release {Escape(candidate.ReleaseId)})"));
        }

        if (part.PendingOperation is { } pending)
        {
            Field("Pending operation", pending.Kind.ToString());
            Result(pending.Result);
            foreach (var path in pending.RemainingLibraryPaths)
            {
                Field("  Remaining path", path);
            }
        }
    }

    private void Result(NamingResult result)
    {
        Field("  Album artist", result.AlbumArtist);
        Field("  Album", result.AlbumTitle);
        Line(string.Create(CultureInfo.InvariantCulture, $"  Year: {result.Year}; disc {result.DiscNumber} of {result.DiscCount}"));
        Field("  Source", result.Source.ToString());
        Field("  Release", result.ReleaseId ?? "none");
        Field("  Front cover", result.FrontCover is null ? "none" : "held (image not included)");
        foreach (var track in result.Tracks)
        {
            var artist = track.Artist is null ? "" : " / " + Escape(track.Artist);
            Line(string.Create(CultureInfo.InvariantCulture, $"  Track {track.Number}: {Escape(track.Title)}{artist}"));
        }
    }

    private void Part<T>(string heading, DescriptionPart<T>? part, string absent, Action<T> value)
        where T : class
    {
        Heading(heading);
        if (part is null)
        {
            Line("Could not be gathered: no description of this disc is available.");
            return;
        }

        Line(part.Status switch
        {
            GatherStatus.Absent => $"Status: Absent ({absent})",
            GatherStatus.Failed => "Status: Failed (could not be gathered)",
            _ => "Status: Gathered",
        });
        if (part.Error is not null)
        {
            Field("Error", part.Error);
        }

        if (part.Value is not null)
        {
            value(part.Value);
        }
    }

    private void Drive(DriveDetails drive)
    {
        Field("Drive key", drive.DriveKey.Value);
        Field("Letter", drive.Letter.ToString());
        Field("Vendor", drive.Vendor);
        Field("Product", drive.Product);
        Field("Firmware", drive.FirmwareRevision);
    }

    private void Volume(VolumeInfo volume)
    {
        Field("File system", volume.FileSystem);
        Field("Label", volume.Label);
        Field("Serial", volume.SerialNumber.ToString("X8", CultureInfo.InvariantCulture));
        Field("Size bytes", volume.TotalSizeBytes.ToString(CultureInfo.InvariantCulture));
    }

    private void Toc(TableOfContents toc)
    {
        foreach (var session in toc.Sessions)
        {
            Line(string.Create(
                CultureInfo.InvariantCulture,
                $"Session: {session.Number}\t{session.FirstTrack}\t{session.LastTrack}\t{session.LeadOutSector}\t(number, first track, last track, lead-out)"));
        }

        foreach (var track in toc.Tracks)
        {
            Line(string.Create(
                CultureInfo.InvariantCulture,
                $"Track: {track.Number}\t{track.Session}\t{track.Type}\t{track.StartSector}\t{track.LengthSectors}\t(number, session, type, start, length)"));
        }

        Block(TocBlock, toc.RawBytes);
    }

    private void Text(OnDiscText text)
    {
        var decoded = text.Decoded;
        if (decoded.AlbumTitle is not null)
        {
            Field("Album title", decoded.AlbumTitle);
        }

        if (decoded.AlbumArtist is not null)
        {
            Field("Album artist", decoded.AlbumArtist);
        }

        foreach (var track in decoded.Tracks)
        {
            Field("Track", track.Number.ToString(CultureInfo.InvariantCulture));
            if (track.Title is not null)
            {
                Field("  Title", track.Title);
            }

            if (track.Artist is not null)
            {
                Field("  Artist", track.Artist);
            }
        }

        Block(TextBlock, text.RawPacks);
    }

    private void Listing(FileListing listing)
    {
        Line("Entries are: kind, size in bytes, type, path.");
        foreach (var entry in listing.Entries)
        {
            var kind = (entry.IsFolder, entry.IsStub) switch
            {
                (true, true) => "folder stub",
                (true, false) => "folder",
                (false, true) => "stub",
                _ => "file",
            };
            Line(string.Create(
                CultureInfo.InvariantCulture,
                $"Entry: {kind}\t{entry.SizeBytes}\t{Escape(entry.Extension)}\t{Escape(entry.RelativePath)}"));
        }

        Field("Omitted entries", listing.OmittedCount.ToString(CultureInfo.InvariantCulture));
    }

    // @spec DIAG-025
    private void Block(string name, byte[] bytes)
    {
        Line(BeginBlock(name, bytes.Length));
        for (var i = 0; i < bytes.Length; i += BytesPerLine)
        {
            Line(Convert.ToHexString(bytes, i, Math.Min(BytesPerLine, bytes.Length - i)));
        }

        Line(EndBlock(name));
    }

    private static string YesNo(bool value) => value ? "yes" : "no";

    private void Heading(string heading)
    {
        Line("");
        Line(heading);
    }

    private void Field(string name, string value) => Line(name + ": " + Escape(value));

    private void Line(string line) => _text.Append(line).Append(NewLine);
}
