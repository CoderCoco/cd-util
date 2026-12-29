using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Assistant;

/// <summary>
/// Answers one question line with one answer line, from a view already made and the log. It is
/// given nothing through which anything could be changed, and what it sends is picked field by
/// field, so no audio or picture goes with it.
/// </summary>
// @spec ASK-001, ASK-002, ASK-003, ASK-010, ASK-011, ASK-012, ASK-015
public sealed class AssistantResponder
{
    private const int ListLimit = 500;
    private const int DefaultLogLines = 100;
    private const int MostLogLines = 1000;

    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Func<ViewSnapshot?> _latest;
    private readonly Func<LogQuery, IReadOnlyList<string>> _log;
    private readonly string _appVersion;

    public AssistantResponder(Func<ViewSnapshot?> latest, Func<LogQuery, IReadOnlyList<string>> log, string appVersion)
    {
        _latest = latest;
        _log = log;
        _appVersion = appVersion;
    }

    /// <summary>Throws where it cannot answer; the pipe logs that and tells the asker.</summary>
    public string Answer(string question)
    {
        var answer = Reply(question);
        return new JsonObject { ["text"] = answer.Text, ["isError"] = answer.IsError }.ToJsonString(Readable);
    }

    private AssistantAnswer Reply(string question)
    {
        var request = JsonNode.Parse(question) as JsonObject ?? throw new JsonException("Not a question.");
        var ask = Text(request, "ask");
        var args = request["args"] as JsonObject ?? new JsonObject();
        if (ask == "log")
        {
            return Log(args);
        }

        if (ask is not ("status" or "discs" or "disc" or "settings"))
        {
            return new AssistantAnswer($"CD Util {_appVersion} knows no question called '{ask}'.", IsError: true);
        }

        if (_latest() is not { } snapshot)
        {
            return new AssistantAnswer(AssistantNames.Starting);
        }

        var view = snapshot.View;
        return ask switch
        {
            "status" => Answered(snapshot, Status(view)),
            "discs" => Answered(snapshot, Discs(view, Text(args, "list"), Text(args, "name"))),
            "settings" => Answered(snapshot, Settings(view)),
            _ => Disc(view, Text(args, "identity")) is { } disc
                ? Answered(snapshot, disc)
                : new AssistantAnswer("No disc by that identity is in the drive or on a list.", IsError: true),
        };
    }

    // @spec ASK-011
    private static AssistantAnswer Answered(ViewSnapshot snapshot, JsonObject body)
    {
        var whole = new JsonObject { ["asOf"] = When(snapshot.At) };
        foreach (var (name, value) in body.ToList())
        {
            body.Remove(name);
            whole[name] = value;
        }

        return new AssistantAnswer(whole.ToJsonString(Readable));
    }

    // @spec ASK-028
    private AssistantAnswer Log(JsonObject args)
    {
        var count = Math.Clamp(Number(args, "lines") ?? DefaultLogLines, 1, MostLogLines);
        var lines = _log(new LogQuery(count, Text(args, "containing"), Text(args, "identity")));
        return new AssistantAnswer(
            new JsonObject { ["lines"] = Array(lines, line => JsonValue.Create(line)) }.ToJsonString(Readable));
    }

    // @spec ASK-020
    private JsonObject Status(SessionView view)
    {
        var body = new JsonObject
        {
            ["appVersion"] = _appVersion,
            ["status"] = view.Status.Text,
            ["waitingFor"] = view.Status.WaitingReason?.ToString(),
            ["saveDriveMessage"] = view.SaveDriveMessage?.Text,
            ["setupOpen"] = view.Setup is not null,
            ["drive"] = Drive(view.SelectedDrive),
            ["saveFolder"] = view.SaveFolder?.Path,
            ["saveFolderSpace"] = view.SaveFolderSpace is { } space
                ? new JsonObject
                {
                    ["reachable"] = space.Reachable,
                    ["freeBytes"] = space.FreeBytes,
                    ["estimatedDiscsRemaining"] = space.EstimatedDiscsRemaining,
                }
                : null,
            ["discBeingRead"] = view.DiscBeingRead,
            ["lists"] = new JsonObject
            {
                ["finishing"] = view.Finishing.Count,
                ["needsName"] = view.NeedsName.Count,
                ["unfinished"] = view.Unfinished.Count,
                ["problems"] = view.Problems.Count,
                ["finished"] = view.Finished.Count,
            },
            ["thisRun"] = view.Run is { } run
                ? new JsonObject { ["discsRead"] = run.DiscsRead, ["elapsed"] = Span(run.Elapsed) }
                : null,
            ["discInDrive"] = view.Now is { } now ? InDrive(now) : null,
            ["awaitingCleaning"] = view.ToClean is { } clean
                ? new JsonObject
                {
                    ["name"] = clean.Name,
                    ["saved"] = clean.Saved,
                    ["total"] = clean.Total,
                    ["unreadableTracks"] = Array(clean.Unreadable, t => JsonValue.Create(t)),
                    ["differingTracks"] = Array(clean.Differing, t => JsonValue.Create(t)),
                }
                : null,
            ["lastDisc"] = view.LastDisc is { } last
                ? new JsonObject { ["identity"] = last.Entry.Disc.Value, ["name"] = last.Entry.Name }
                : null,
        };
        return body;
    }

    private static JsonObject InDrive(NowView now) => new()
    {
        ["identity"] = now.Disc?.Value,
        ["name"] = now.Name,
        ["messages"] = Array(now.Messages, m => JsonValue.Create(m)),
        ["percent"] = now.Ring?.Percent,
        ["tracks"] = Array(now.Items, Brief),
        ["currentStep"] = now.Step is { } step
            ? new JsonObject
            {
                ["doing"] = step.Kind.ToString(),
                ["track"] = step.TrackNumber,
                ["positionSector"] = step.PositionSectors,
                ["position"] = step.PositionSectors is { } at ? Sectors(at) : null,
                ["attempt"] = step.Attempt,
                ["attemptLimit"] = step.AttemptLimit,
                ["since"] = When(step.Since),
            }
            : null,
        ["readSpeed"] = now.Speed is { } speed
            ? new JsonObject
            {
                ["current"] = speed.Current,
                ["maximum"] = speed.Maximum,
                ["driveBest"] = speed.DriveBest,
                ["slowBecause"] = speed.Reason?.ToString(),
            }
            : null,
        ["figures"] = now.Figures is { } figures ? Figures(figures) : null,
        ["stage"] = now.Stage is { } stage
            ? new JsonObject
            {
                ["stage"] = stage.Stage.ToString(),
                ["round"] = stage.Round,
                ["tracksRead"] = stage.TracksRead,
                ["repairing"] = stage.Repairing,
            }
            : null,
        ["cleaningOffered"] = now.CleaningOffered,
        ["canStopHere"] = now.CanStopHere,
        ["canJumpOrSkip"] = now.CanPass,
    };

    private static JsonObject Figures(DiscFigures figures) => new()
    {
        ["timeSpent"] = Span(figures.TimeSpent),
        ["timeLeft"] = figures.TimeLeft is { } left ? Span(left) : null,
        ["timeLeftIsAtMost"] = figures.TimeLeftIsAtMost,
        ["recoveredSpots"] = figures.Recovered,
        ["flaggedSpots"] = figures.Flagged,
        ["hardToReadSpots"] = figures.HardToRead,
        ["extraReads"] = figures.ExtraReads,
        ["timeReReading"] = Span(figures.ReReading),
        ["tracksSaved"] = figures.TracksPlaced,
        ["tracksConverting"] = figures.TracksEncoding,
        ["tracksWaiting"] = figures.TracksWaiting,
        ["audioBytesRead"] = figures.AudioBytesRead,
        ["audioBytesTotal"] = figures.AudioBytesTotal,
    };

    // @spec ASK-021, ASK-022, ASK-017
    private static JsonObject Discs(SessionView view, string? list, string? name)
    {
        var body = new JsonObject();
        var leftOut = new JsonObject();

        bool Named(string? of) => string.IsNullOrEmpty(name) || (of?.Contains(name, StringComparison.OrdinalIgnoreCase) ?? false);

        void Add<T>(string key, IReadOnlyList<T> entries, Func<T, string?> nameOf, Func<T, JsonObject> shown)
        {
            if (!string.IsNullOrEmpty(list) && !string.Equals(list, key, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var wanted = entries.Where(e => Named(nameOf(e))).ToList();
            body[key] = Array(wanted.Take(ListLimit).ToList(), shown);
            if (wanted.Count > ListLimit)
            {
                leftOut[key] = wanted.Count - ListLimit;
            }
        }

        Add("finishing", view.Finishing, e => e.Name, Finishing);
        Add("needsName", view.NeedsName, e => e.PartialOnDiscText.Album, NeedingName);
        Add("unfinished", view.Unfinished, e => e.Name, Unfinished);
        Add("problems", view.Problems, e => e.Name, Problem);
        Add("finished", view.Finished, e => e.Name, e => new JsonObject
        {
            ["identity"] = e.Disc.Value,
            ["name"] = e.Name,
            ["inserted"] = When(e.Inserted),
            ["tracks"] = e.Items.Count,
            ["tracksInTrouble"] = e.Items.Count(InTrouble),
        });

        if (leftOut.Count > 0)
        {
            body["leftOut"] = leftOut;
        }

        return body;
    }

    private static bool InTrouble(ItemView item) =>
        item.State is ItemDisplayState.Flagged or ItemDisplayState.Unreadable or ItemDisplayState.Failed && !item.SoundsFine
        && !(item.State == ItemDisplayState.Flagged
            && SectionRatings.NothingMajor(SectionRatings.Spots(item), item.Heard, item.Splits, item.MarkedParts));

    private static JsonObject Finishing(FinishingEntry e) => new()
    {
        ["identity"] = e.Disc.Value,
        ["name"] = e.Name,
        ["tracksRemaining"] = e.ItemsRemaining,
        ["tracks"] = e.ItemsTotal,
    };

    private static JsonObject NeedingName(NeedsNameEntry e) => new()
    {
        ["identity"] = e.Disc.Value,
        ["part"] = e.Part.ToString(),
        ["tracks"] = e.ItemCount,
        ["inserted"] = When(e.Inserted),
        ["textOnDisc"] = new JsonObject { ["album"] = e.PartialOnDiscText.Album, ["artist"] = e.PartialOnDiscText.Artist },
    };

    private static JsonObject Unfinished(UnfinishedEntry e) => new()
    {
        ["identity"] = e.Disc.Value,
        ["name"] = e.Name,
        ["inserted"] = When(e.Inserted),
    };

    private static JsonObject Problem(ProblemView e) => new()
    {
        ["identity"] = e.Disc?.Value,
        ["name"] = e.Name,
        ["time"] = When(e.Time),
        ["reason"] = e.Reason,
        ["reportPath"] = e.ReportPath,
        ["canTryAgain"] = e.CanTryAgain,
    };

    // @spec ASK-023, ASK-024, ASK-025, ASK-026
    private static JsonObject? Disc(SessionView view, string? identity)
    {
        if (string.IsNullOrEmpty(identity))
        {
            return null;
        }

        var body = new JsonObject { ["identity"] = identity };
        var now = view.Now is { } n && n.Disc?.Value == identity ? n : null;
        var last = view.LastDisc is { } l && l.Entry.Disc.Value == identity ? l : null;
        var finished = view.Finished.FirstOrDefault(e => e.Disc.Value == identity) ?? last?.Entry;

        if (now is not null)
        {
            body["where"] = "in the drive";
            body["name"] = now.Name;
            body["tracks"] = Array(now.Items, Full);
            body["discMap"] = Map(now.Map);
            body["figures"] = now.Figures is { } figures ? Figures(figures) : null;
            body["otherRipsLookup"] = now.RipLookup?.Outcome.ToString();
            body["readSpeeds"] = now.Speeds is { } speeds
                ? Array(speeds.Samples, s => new JsonObject { ["time"] = When(s.Time), ["speed"] = s.Speed, ["reReading"] = s.Rereading })
                : null;
        }
        else if (finished is not null)
        {
            body["name"] = finished.Name;
            body["inserted"] = When(finished.Inserted);
            body["tracks"] = Array(finished.Items, Full);
            body["discMap"] = Map(finished.Map);
            body["formats"] = finished.Formats.ToString();
            body["mp3Bytes"] = finished.Mp3Bytes;
            body["flacBytes"] = finished.FlacBytes;
            body["otherRipsLookup"] = finished.RipLookup?.Outcome.ToString();
            body["rip"] = finished.Figures is { } took
                ? new JsonObject
                {
                    ["timeSpent"] = Span(took.TimeSpent),
                    ["timeReReading"] = Span(took.ReReading),
                    ["extraReads"] = took.ExtraReads,
                    ["driveDropOuts"] = took.DropOuts,
                    ["averageSpeed"] = took.AverageSpeed,
                }
                : null;
        }

        var listed = false;
        void Add<T>(string key, IEnumerable<T> entries, Func<T, JsonObject> shown)
        {
            var mine = entries.ToList();
            if (mine.Count > 0)
            {
                body[key] = Array(mine, shown);
                listed = true;
            }
        }

        Add("finishing", view.Finishing.Where(e => e.Disc.Value == identity), Finishing);
        Add("needsName", view.NeedsName.Where(e => e.Disc.Value == identity), NeedingName);
        Add("unfinished", view.Unfinished.Where(e => e.Disc.Value == identity), Unfinished);
        Add("problems", view.Problems.Where(e => e.Disc?.Value == identity), Problem);

        return now is null && finished is null && !listed ? null : body;
    }

    private static JsonObject Brief(ItemView item) => new()
    {
        ["track"] = item.TrackNumber,
        ["title"] = item.Title,
        ["state"] = item.State.ToString(),
        ["percent"] = item.Percent is { } percent ? Math.Round(percent, 1) : null,
        ["flaggedSpots"] = item.FlaggedRegions.Count,
    };

    private static JsonObject Full(ItemView item)
    {
        var track = Brief(item);
        track["part"] = item.Part.ToString();
        track["lengthSectors"] = item.Audio?.LengthSectors;
        track["length"] = item.Audio is { } audio ? Sectors(audio.LengthSectors) : null;
        track["files"] = item.Audio is { } saved ? Array(saved.Files, f => JsonValue.Create(f.RelativePath)) : null;
        track["stillChecking"] = item.StillChecking;
        track["soundsFine"] = item.SoundsFine;
        track["flaggedRegions"] = Array(item.FlaggedRegions, f =>
        {
            var region = Stretch(f.StartSector, f.LengthSectors);
            region["kind"] = f.Kind.ToString();
            region["skippedForDrops"] = f.SkippedForDrops;
            region["votedReads"] = f.VotedReads;
            return region;
        });
        track["spots"] = Array(item.Spots, s =>
        {
            var spot = Stretch(s.StartSector, s.LengthSectors);
            spot["kind"] = s.Kind.ToString();
            spot["rating"] = s.Rating;
            return spot;
        });
        track["matchAgainstOtherRips"] = item.Verdict is { } verdict
            ? new JsonObject { ["result"] = verdict.Kind.ToString(), ["rips"] = verdict.Rips }
            : null;
        track["repair"] = item.Rebuilt is { } rebuilt
            ? new JsonObject
            {
                ["rips"] = rebuilt.Rips,
                ["samplesChanged"] = rebuilt.SamplesChanged,
                ["shareKeptAsRead"] = rebuilt.ShareAsRead,
                ["places"] = Array(rebuilt.Places, p => Stretch(p.StartSector, p.LengthSectors)),
            }
            : null;
        track["ratedStretches"] = item.Heard is { } heard
            ? Array(heard, h =>
            {
                var stretch = Stretch(h.StartSector, h.LengthSectors);
                stretch["fine"] = h.Fine;
                stretch["rating"] = h.Rating;
                return stretch;
            })
            : null;
        track["labelledDamagedSectors"] = item.Mark?.Sectors;
        return track;
    }

    private static JsonObject? Map(DiscMap? map) => map is null
        ? null
        : new JsonObject
        {
            ["tracks"] = Array(map.Tracks, t => new JsonObject { ["track"] = t.Number, ["startSector"] = t.StartSector }),
            ["runs"] = Array(map.Runs.Take(ListLimit).ToList(), r => new JsonObject { ["startSector"] = r.StartSector, ["status"] = r.Status.ToString() }),
            ["runsLeftOut"] = Math.Max(0, map.Runs.Count - ListLimit),
            ["endSector"] = map.EndSector,
        };

    // @spec ASK-027
    private static JsonObject Settings(SessionView view) => new()
    {
        ["drive"] = Drive(view.SelectedDrive),
        ["saveFolder"] = view.SaveFolder?.Path,
        ["verify"] = view.Verify,
        ["ejectWhenRead"] = view.EjectWhenRead,
        ["outputFormats"] = view.OutputFormats.ToString(),
        ["compareWithOtherRips"] = view.CompareWithOtherRips,
        ["repair"] = view.Repair,
        ["labelDamagedTracks"] = view.LabelDamagedTracks,
        ["driveReadRetries"] = view.DriveReadRetries,
    };

    private static JsonObject? Drive(OpticalDriveInfo? drive) => drive is null
        ? null
        : new JsonObject
        {
            ["letter"] = drive.Details.Letter.ToString(),
            ["vendor"] = drive.Details.Vendor,
            ["product"] = drive.Details.Product,
            ["discPresent"] = drive.MediaPresent,
        };

    // @spec ASK-016
    private static JsonObject Stretch(int start, int length) => new()
    {
        ["startSector"] = start,
        ["start"] = Sectors(start),
        ["lengthSectors"] = length,
        ["length"] = Sectors(length),
    };

    private static string Sectors(int sectors) => Span(TimeSpan.FromSeconds(sectors / 75));

    private static string Span(TimeSpan span) => span.TotalHours >= 1
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}")
        : string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes}:{span.Seconds:00}");

    private static string When(DateTimeOffset time) => time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    private static JsonArray Array<T>(IReadOnlyList<T> items, Func<T, JsonNode?> shown) =>
        new(items.Select(shown).ToArray());

    private static string? Text(JsonObject from, string name) =>
        from[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int? Number(JsonObject from, string name) =>
        from[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;
}
