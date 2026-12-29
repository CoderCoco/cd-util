using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    // @spec SES-008, SES-100, SES-101, SES-102, SES-103, SES-104, SES-105, SES-155, SES-160
    public SessionView View => new(
        SetupView(),
        Status(),
        SaveMessage(),
        SelectedDriveInfo(),
        _settings.SaveFolder,
        _space,
        Now(),
        Finishing(),
        NeedsName(),
        Unfinished(),
        Problems(),
        Finished(),
        _question?.Question,
        _settings.Verify,
        _settings.EjectWhenRead,
        DiscBeingRead,
        _settings.OutputFormats,
        _activities.ToArray(),
        RunTotalsNow(),
        _settings.CompareWithOtherRips)
    {
        Repair = _settings.Repair,
        LabelDamagedTracks = _settings.LabelDamagedTracks,
        DriveReadRetries = _settings.DriveReadRetries,
        RepairOnCard = _settings.RepairOnCard,
        ToClean = _toClean?.Request,
        LastDisc = LastDisc(),
        Genres = _naming.Genres,
    };

    private SetupView? SetupView() => _setup is { } setup
        ? new SetupView(_driveList, setup.Drive, setup.Path, setup.DriveReason, setup.FolderReason, setup.Space, setup.CanStart, setup.CanCancel)
        : null;

    /// <summary>The one reason reading is not progressing: the first that applies.</summary>
    // @spec SES-013, SES-110, SES-111, SES-115
    private WaitingReason? Waiting()
    {
        var reasons = new List<WaitingReason>();
        if (_held is not null)
        {
            reasons.Add(WaitingReason.NotEnoughSpaceOnSaveDrive);
        }

        if (!_driveAttached)
        {
            reasons.Add(WaitingReason.DriveDisconnected);
        }

        if (_reading is { } run)
        {
            if (run.Pause is { } pause)
            {
                reasons.Add(pause);
            }

            if (!_mediaPresent)
            {
                reasons.Add(WaitingReason.DiscRemoved);
            }
        }
        else
        {
            reasons.Add(WaitingReason.WaitingForDisc);
        }

        return reasons.Count == 0 ? null : reasons.Min();
    }

    private StatusLine Status()
    {
        var reason = Waiting();
        return reason switch
        {
            null => new StatusLine(
                _records.Get(_reading!.Identity) is { } entry ? $"Reading {NameOf(entry)}" : "Reading", StatusTone.Working, null),
            WaitingReason.NotEnoughSpaceOnSaveDrive =>
                new StatusLine(NoRoomText(_held!.Folder, _held.Room), StatusTone.WaitingOnPerson, reason),
            WaitingReason.DriveDisconnected =>
                new StatusLine("CD drive disconnected — waiting for it to come back", StatusTone.Problem, reason),
            WaitingReason.DriveNotResponding => new StatusLine("CD drive not responding — waiting", StatusTone.Problem, reason),
            WaitingReason.DiscRemoved => new StatusLine("Disc removed — put it back to continue", StatusTone.WaitingOnPerson, reason),
            WaitingReason.LocalDiskNearlyFull => new StatusLine("This computer's disk is nearly full", StatusTone.Problem, reason),
            WaitingReason.WaitingForEncoding => new StatusLine("Waiting for encoding to catch up", StatusTone.Working, reason),
            _ => new StatusLine("Waiting for a disc", StatusTone.WaitingOnPerson, reason),
        };
    }

    // @spec SES-041
    private string NoRoomText(SaveFolder folder, RoomCheck room)
    {
        var path = CurrentPath(folder);
        var drive = path.Length >= 2 ? path[..2] : path;
        return $"Not enough space on {drive} — {Megabytes(room.NeededBytes)} needed, {Megabytes(room.FreeBytes)} free";
    }

    private static string Megabytes(long bytes) => (bytes / 1_000_000).ToString("N0", CultureInfo.CurrentCulture) + " MB";

    // @spec SES-112, SES-113
    private SaveDriveMessage? SaveMessage()
    {
        if (_saveWaits.Count == 0)
        {
            return null;
        }

        return _saveWaits.Keys.Any(k => k.Condition == SaveDriveCondition.Disconnected)
            ? new SaveDriveMessage(SaveDriveCondition.Disconnected, "Save drive disconnected — files will be written when it returns")
            : new SaveDriveMessage(SaveDriveCondition.Full, "Save drive is full — files will be written when there is room");
    }

    // @spec SES-033, SES-034, SES-043, SES-050, SES-149
    private IReadOnlyList<DiscAction> Actions()
    {
        if (!_startingOver && _mediaPresent && _current is { Identity: { } unfinished }
            && (_reading is null || _reading.Identity == unfinished)
            && _records.Get(unfinished) is { State: DiscState.Reading })
        {
            return new[] { DiscAction.StartOver };
        }

        if (_reading is not null || !_mediaPresent
            || _current is not { Showing: Showing.AlreadyRipped, Identity: { } identity }
            || _records.Get(identity) is not { State: DiscState.Finished } entry)
        {
            return Array.Empty<DiscAction>();
        }

        var actions = new List<DiscAction> { DiscAction.RipAgain };
        if (ToCheck(entry) > 0)
        {
            actions.Add(DiscAction.TryThoseAgain);
        }

        if (entry.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Failed)))
        {
            actions.Add(DiscAction.TryAgain);
        }

        return actions;
    }

    // @spec SES-032, SES-033, SES-034, SES-035, SES-043, SES-073, SES-075, SES-100, SES-128
    private NowView? Now()
    {
        var identity = _reading?.Identity ?? _current?.Identity;
        var current = _current?.Identity == identity ? _current : null;
        if (_reading is null && current is null)
        {
            return null;
        }

        var entry = identity is { } id ? _records.Get(id) : null;
        var messages = new List<string>();
        var choices = identity is { } shown ? NameChoices(shown) : Array.Empty<NamingCandidate>();
        if (choices.Count == 0 && _reading is { } first && !ReadingAgain(first.Mode) && entry is not null && entry.Parts.Any(p => p.Naming.Status == NamingStatus.NeedsName))
        {
            messages.Add("This disc will need a name when it finishes");
        }

        if (_reading is null && current is not null)
        {
            switch (current.Showing)
            {
                case Showing.LookingUp:
                    messages.Add("Looking this disc up");
                    break;
                case Showing.AlreadyRead:
                    messages.Add("Already read, finishing files");
                    break;
                case Showing.AlreadyRipped when entry is not null:
                    messages.Add(AlreadyRipped(entry));
                    break;
            }

            if (current.Removable)
            {
                messages.Add("Read — can be removed");
            }
        }

        if (entry is not null)
        {
            messages.AddRange(Notes(entry));
        }

        messages.AddRange(current?.Messages ?? Enumerable.Empty<string>());
        var ring = entry is null ? null : Ring(entry);
        return new NowView(
            identity,
            entry is null ? "Disc" : NameOf(entry),
            entry is null ? Array.Empty<ItemView>() : Items(entry, AttachedPath(entry.SaveFolder, _files.ListVolumes()), offers: true),
            messages,
            Actions(),
            Speed(entry),
            ring,
            entry is null ? null : Figures(entry, ring),
            entry is null ? null : Speeds(entry.Identity),
            Step(entry),
            entry is null ? null : MapOf(entry),
            entry?.RipLookup)
        {
            Stage = _reading?.Stage,
            Cover = CoverOf(identity),
            NameChoices = choices,
            CanStopHere = _reading is { } run && CanStopHere(run),
            CanPass = _reading is { } passing && CanPass(passing),
            PassWaiting = _reading?.Passing?.What,
            CleaningOffered = _reading is { } offering && offering.Identity == identity && CleaningOnOffer(offering),
        };
    }

    // @spec SES-140, SES-141, SES-174, SES-222
    private ReadSpeed? Speed(DiscRecordEntry? entry)
    {
        // While a repair is worked out from the audio already read, the drive is idle.
        if (_reading is not { } run || !AudioBeingRead(entry) || run.Stage is { Repairing: true })
        {
            return null;
        }

        if (!Stalled(run))
        {
            return run.Speed;
        }

        var tally = TallyOf(run.Identity);
        return new ReadSpeed(0, tally.Maximum, StallReason(run), tally.DriveBest);
    }

    private static string AlreadyRipped(DiscRecordEntry entry)
    {
        var message = $"Already ripped on {entry.FirstInserted.DateTime.ToString("d", CultureInfo.CurrentCulture)}";
        if (ToCheck(entry) is > 0 and var count)
        {
            message += $" — {count} need checking";
        }

        var failed = entry.Parts.SelectMany(p => p.Items).Count(i => i.State == ItemState.Failed);
        if (failed > 0)
        {
            message += $". {failed} could not be saved";
        }

        return message;
    }

    /// <summary>
    /// Flagged tracks, other than repaired ones and ones said to sound fine, and unreadable items.
    /// One whose save failed waits for its save, which needs no disc.
    /// </summary>
    // @spec SES-212, SES-267
    private static int ToCheck(DiscRecordEntry entry) =>
        entry.Parts.SelectMany(p => p.Items)
            .Count(i => i.State != ItemState.Failed
                && ((i.FlaggedRegions.Count > 0 && !i.SoundsFine && !Repaired(i) && !NothingMajor(i)) || i.State == ItemState.Unreadable));

    // @spec SES-292
    private static bool NothingMajor(DiscItem item) =>
        SectionRatings.NothingMajor(SectionRatings.Spots(item), item.Heard, item.Splits, SectionRatings.Marked(item));

    /// <summary>A flagged track that other people's rips show to be right.</summary>
    private static bool Repaired(DiscItem item) =>
        item is { FlaggedRegions.Count: > 0, Verdict.Kind: TrackVerdictKind.Matches };

    /// <summary>What a disc's notification and entry say besides its name.</summary>
    // @spec SES-076, SES-083, SES-134
    private IEnumerable<string> Notes(DiscRecordEntry entry)
    {
        if ((_suffixed.GetValueOrDefault(entry.Identity) ?? entry.SuffixedAlbumFolder) is { } folder)
        {
            yield return $"saved in the folder {folder}";
        }

        if (entry.Description.FileListing.Value is { OmittedCount: > 0 and var omitted })
        {
            yield return $"{omitted} items on the disc were not examined";
        }
    }

    // @spec SES-079
    private static string NameOf(DiscRecordEntry entry)
    {
        var result = entry.Parts.OrderBy(p => p.Kind).Select(p => p.Naming.AppliedResult).FirstOrDefault(r => r is not null);
        if (result is not null)
        {
            var disc = result.DiscLabel() is { } ofSet ? $" – {ofSet}" : "";
            return $"{result.AlbumArtist} – {result.AlbumTitle}{disc}";
        }

        var label = entry.Description.Volume.Value?.Label;
        return string.IsNullOrWhiteSpace(label)
            ? $"Disc inserted {entry.FirstInserted.DateTime.ToString("g", CultureInfo.CurrentCulture)}"
            : label;
    }

    private string ListName(DiscRecordEntry entry)
    {
        var notes = Notes(entry).ToList();
        return notes.Count == 0 ? NameOf(entry) : $"{NameOf(entry)} ({string.Join("; ", notes)})";
    }

    private static TimeSpan LengthOf(DiscRecordEntry entry, DiscPart part)
    {
        var numbers = part.Items.Select(i => i.TrackNumber).ToHashSet();
        var sectors = entry.Description.TableOfContents.Value?.Tracks.Where(t => numbers.Contains(t.Number)).Sum(t => (long)t.LengthSectors) ?? 0;
        return TimeSpan.FromSeconds(sectors / 75.0);
    }

    /// <param name="offers">Whether these are the Now view's items, which actions may be offered on.</param>
    /// <param name="folder">Where the disc's save folder is now; null while its volume is not attached.</param>
    private IReadOnlyList<ItemView> Items(DiscRecordEntry entry, string? folder, bool offers = false) =>
        entry.Parts.SelectMany(part => part.Items.Select(item => ItemViewOf(entry, part, item)
            with
            {
                CanReadAgain = offers && part.Kind == PartKind.AudioTracks && CanReadAgain(entry.Identity, item),
                Audio = AudioOf(entry, part, item, folder),
            })).ToList();

    private static string? AttachedPath(SaveFolder folder, IReadOnlyList<AttachedVolume> volumes) =>
        volumes.Any(v => v.SerialNumber == folder.VolumeSerialNumber) ? CurrentPath(folder, volumes) : null;

    /// <summary>
    /// What can be played of a track. Files left from an earlier read, while the track is read
    /// again or its disc was started over, do not hold the audio its spots are about.
    /// </summary>
    // @spec UI-179, UI-181
    private static TrackAudio? AudioOf(DiscRecordEntry entry, DiscPart part, DiscItem item, string? folder)
    {
        var length = part.Kind == PartKind.AudioTracks
            ? entry.Description.TableOfContents.Value?.Tracks.FirstOrDefault(t => t.Number == item.TrackNumber)?.LengthSectors ?? 0
            : 0;
        if (length <= 0)
        {
            return null;
        }

        // A save that failed leaves the earlier file whole, and it can still be heard.
        var current = (!item.LibraryFilesOutdated || item.State == ItemState.Failed) && item.ReadingAgain is null;
        return new TrackAudio(length, current ? item.LibraryFiles : Array.Empty<LibraryFile>(), folder);
    }

    private ItemView ItemViewOf(DiscRecordEntry entry, DiscPart part, DiscItem item)
    {
        var disc = entry.Identity;
        var title = item.TrackNumber is { } number
            ? part.Naming.AppliedResult?.Tracks.FirstOrDefault(t => t.Number == number)?.Title ?? $"Track {number}"
            : item.DiscPath![(item.DiscPath!.LastIndexOf('\\') + 1)..];
        var reference = new ItemRef(disc, part.Kind, item.TrackNumber, item.DiscPath);
        var state = item.State switch
        {
            ItemState.Unreadable => ItemDisplayState.Unreadable,
            ItemState.Failed => ItemDisplayState.Failed,
            _ when item.FlaggedRegions.Count > 0 => ItemDisplayState.Flagged,
            ItemState.Placed => item.Checked || item.Rebuilt is not null ? ItemDisplayState.PlacedChecked : ItemDisplayState.PlacedNotChecked,
            ItemState.Read => _encoding.Contains(reference) ? ItemDisplayState.Encoding : ItemDisplayState.Read,
            ItemState.Reading => ItemDisplayState.Reading,
            _ => ItemDisplayState.NotStarted,
        };

        double? percent = null;
        if (LiveProgress(reference, item) is { } progress)
        {
            state = progress.Pass == ReadPass.First ? ItemDisplayState.Reading : ItemDisplayState.Checking;
            percent = progress.Percent;
        }

        return new ItemView(part.Kind, item.TrackNumber, title, state, percent, item.FlaggedRegions, Spots: SpotsOf(entry, item), Verdict: item.Verdict, SoundsFine: item.SoundsFine, Heard: item.Heard, CanReadDeeply: item.CanReadDeeply())
        {
            // @spec SES-221
            StillChecking = item.StillChecking,
            // @spec SES-363
            Skipped = item.Skipped,
            Rebuilt = item.Rebuilt,
            // @spec SES-298
            Splits = item.Splits,
            Mark = item.Mark,
            AsReadFiles = item is { Rebuilt: { } rebuilt, TrackNumber: { } track } ? _rip.AsReadFiles(disc, track, rebuilt) : Array.Empty<string>(),
            // @spec SES-336
            Attempts = item is { Attempts: { } kept, TrackNumber: { } attemptTrack }
                ? kept.Select(a => new AttemptView(a.Number, a.WordsChanged, a.Places
                    .Select(p => new AttemptPlace(p, _rip.AttemptClip(disc, attemptTrack, 0, p), _rip.AttemptClip(disc, attemptTrack, a.Number, p)))
                    .ToList())).ToList()
                : Array.Empty<AttemptView>(),
            ChosenAttempt = item.ChosenAttempt,
            // @spec SES-343
            ToConfirm = entry.State == DiscState.Finished && item is { State: ItemState.Placed, SoundsFine: false } ? SectionRatings.ToConfirm(item) : Array.Empty<TrackStretch>(),
            // @spec SES-351
            MarkedParts = SectionRatings.Marked(item),
            Guesses = item is { Guesses: { } guesses, TrackNumber: { } guessed }
                ? guesses.Select(g => new GuessView(g.Stretch, _rip.GuessClip(disc, guessed, g.Stretch), g.Kind)).ToList()
                : Array.Empty<GuessView>(),
            Guessing = GuessingOn(disc, item.TrackNumber),
            // @spec SES-355, SES-357
            Learning = LearningOn(disc, item.TrackNumber),
            SongsToLearnFrom = entry.State == DiscState.Finished && item.TrackNumber is not null ? _rip.SongsToLearnFrom(disc) : 0,
        };
    }

    /// <summary>How far the reading of this item has got, when it is the one being read.</summary>
    private (ReadPass Pass, double Percent)? LiveProgress(ItemRef reference, DiscItem item) =>
        _reading is { Progress: { } progress } run && progress.Item == reference
        && (ReadingAgain(run.Mode) || item.ReadingAgain is not null || item.State is ItemState.Pending or ItemState.Reading)
            ? (progress.Pass, progress.Percent)
            : null;

    /// <param name="live">Whether how far a reading under way has got is to show in it.</param>
    // @spec SES-161, SES-164, SES-165
    private DiscRing? Ring(DiscRecordEntry entry, bool live = true)
    {
        var segments = Segments(entry, live);
        if (segments.Count == 0)
        {
            return null;
        }

        var mean = Progress(segments);
        var items = entry.Parts.SelectMany(p => p.Items).ToList();
        // The small addition keeps a whole percentage from rounding down to the one below.
        return new DiscRing(segments, (int)Math.Floor(mean * 100 + 1e-9), items.Count(i => i.State == ItemState.Placed), items.Count);
    }

    private IReadOnlyList<RingSegment> Segments(DiscRecordEntry entry, bool live = true) => entry.Parts
        .SelectMany(part => part.Items.Select(item => Segment(entry, part.Kind, item, live)))
        .ToList();

    /// <summary>The disc's overall progress: the weighted mean of the filled shares.</summary>
    // @spec SES-164
    private static double Progress(IReadOnlyList<RingSegment> segments)
    {
        var weight = segments.Sum(s => (double)s.Weight);
        return weight > 0 ? segments.Sum(s => s.Weight * s.Filled) / weight : 0;
    }

    // @spec SES-161, SES-162, SES-163, SES-179, SES-188
    private RingSegment Segment(DiscRecordEntry entry, PartKind part, DiscItem item, bool live)
    {
        var sectors = entry.Description.TableOfContents.Value?.Tracks.FirstOrDefault(t => t.Number == item.TrackNumber)?.LengthSectors ?? 0;
        var weight = part == PartKind.AudioTracks
            ? sectors * 2352L
            : entry.Description.FileListing.Value?.Entries.FirstOrDefault(e => e.RelativePath == item.DiscPath)?.SizeBytes ?? 0;

        // A part rated 1 is shown as verified, so it has no mark. @spec SES-268, SES-327, SES-328
        var marks = sectors <= 0
            ? Array.Empty<RingMark>()
            : ShownSpots(entry, item, sectors, live)
                .Where(s => s.Rating != 1)
                .Select(s => Mark(s.StartSector, s.LengthSectors,
                    s.Rating is { } rating ? RingMarkKind.Rated2 + (rating - 2) : s.Kind))
                .OrderBy(m => m.Kind).ToArray();

        var reference = new ItemRef(entry.Identity, part, item.TrackNumber, item.DiscPath);
        var again = live && part == PartKind.AudioTracks ? Again(entry, item) : null;
        return new RingSegment(weight, again is null ? Filled(entry, part, reference, item, live) : 1, marks, item.State == ItemState.Unreadable)
        {
            Again = again,
        };

        RingMark Mark(int start, int length, RingMarkKind kind) => new((double)start / sectors, (double)length / sectors, kind);
    }

    /// <summary>
    /// The spots of an item that needed extra checking, in the order of where they are. A recovered
    /// region overlapping a hard-to-read one is told by the hard-to-read one, and a hard-to-read one
    /// overlapping a flagged one by the flagged one. A hard-to-read one is confirmed by three reads
    /// only once the check has passed over all of it.
    /// </summary>
    /// <param name="live">Whether how far a reading under way has got is to show in it.</param>
    // @spec SES-188, SES-191, SES-215, UI-233
    private IReadOnlyList<TrackSpot> SpotsOf(DiscRecordEntry entry, DiscItem item, bool live = true)
    {
        var passed = CheckPassed(entry, item, live);
        var regions = RegionsShown(item);
        var matched = item.RecoveredRegions
            .Where(r => !item.HardToReadRegions.Any(h => Overlap(r.StartSector, r.LengthSectors, h.StartSector, h.LengthSectors)))
            .Select(r => new TrackSpot(RingMarkKind.MatchedOnReread, r.StartSector, r.LengthSectors));
        var threeReads = item.HardToReadRegions
            .Where(h => !regions.Any(f => Overlap(f.StartSector, f.LengthSectors, h.StartSector, h.LengthSectors)))
            .Select(h => new TrackSpot(
                h.StartSector + h.LengthSectors <= passed ? RingMarkKind.ThreeReads : RingMarkKind.HardToReadPending,
                h.StartSector,
                h.LengthSectors));
        var flagged = regions.Select(f => new TrackSpot(
            f.Kind switch
            {
                FlaggedRegionKind.Disagreement => RingMarkKind.Voted,
                FlaggedRegionKind.Unchecked => RingMarkKind.NotChecked,
                _ => RingMarkKind.Silence,
            },
            f.StartSector,
            f.LengthSectors));
        var rebuilt = (item.Rebuilt?.Places ?? Array.Empty<RecoveredRegion>())
            .Select(r => new TrackSpot(RingMarkKind.Rebuilt, r.StartSector, r.LengthSectors));
        // What was said belongs to the recorded regions, not to those of a read still under way.
        // @spec SES-329, SES-331
        var said = item.RegionsSoFar is null;
        return matched.Concat(threeReads).Concat(flagged).Concat(rebuilt).OrderBy(s => s.StartSector).ThenBy(s => s.Kind)
            .Select(s => said && SectionRatings.IsJudged(s.Kind)
                ? s with { Rating = SectionRatings.RatingOf(new TrackStretch(s.StartSector, s.LengthSectors), item.Heard, item.SoundsFine) }
                : s)
            .ToArray();

        static bool Overlap(int start, int length, int otherStart, int otherLength) =>
            start < otherStart + otherLength && otherStart < start + length;
    }

    /// <summary>
    /// The spots as the ring and the disc map draw them: a judged spot cut where its rating changes,
    /// and, on a track with no judged spot, the stretches the person rated.
    /// </summary>
    // @spec SES-327, SES-328
    private IReadOnlyList<TrackSpot> ShownSpots(DiscRecordEntry entry, DiscItem item, int length, bool live)
    {
        var spots = SpotsOf(entry, item, live);
        if (item.RegionsSoFar is not null)
        {
            return spots;
        }

        var shown = spots.SelectMany(s => !SectionRatings.IsJudged(s.Kind)
            ? new[] { s }
            : SectionRatings.Cut(new TrackStretch(s.StartSector, s.LengthSectors), item.Heard, item.SoundsFine)
                .Select(p => new TrackSpot(s.Kind, p.Stretch.StartSector, p.Stretch.LengthSectors) { Rating = p.Rating }));
        // A whole track that differs with no spot to point at is judged as it stands.
        var whole = item.ReadingAgain is not null || spots.Any(s => SectionRatings.IsJudged(s.Kind))
            ? Enumerable.Empty<TrackSpot>()
            : (item.Heard ?? Array.Empty<HeardSection>())
                .Where(h => h.Rating is not null && h.StartSector < length)
                .Select(h => new TrackSpot(RingMarkKind.Voted, h.StartSector, Math.Min(h.LengthSectors, length - h.StartSector))
                {
                    Rating = h.Rating,
                });
        return shown.Concat(whole).ToArray();
    }

    /// <summary>What a read not yet taken into the flagged regions has recorded, else the flagged regions.</summary>
    private static IReadOnlyList<FlaggedRegion> RegionsShown(DiscItem item) => item.RegionsSoFar ?? item.FlaggedRegions;

    /// <summary>
    /// How many sectors, from the start of the track, the check of its present read has passed over:
    /// where the read is under way and in its second pass, as far as that pass has got; else all of
    /// them for a track recorded as checked, and none for one that is not.
    /// </summary>
    // @spec SES-191
    private int CheckPassed(DiscRecordEntry entry, DiscItem item, bool live)
    {
        var reference = new ItemRef(entry.Identity, PartKind.AudioTracks, item.TrackNumber, item.DiscPath);
        if (live && LiveProgress(reference, item) is { } progress)
        {
            var length = entry.Description.TableOfContents.Value?.Tracks
                .FirstOrDefault(t => t.Number == item.TrackNumber)?.LengthSectors ?? 0;
            // The small addition keeps a whole sector from rounding down to the one before.
            return progress.Pass == ReadPass.First ? 0 : (int)(length * Math.Clamp(progress.Percent / 100, 0, 1) + 1e-6);
        }

        // A new read of a track keeps the record of the old one's check until it is placed.
        var recorded = item.ReadingAgain switch
        {
            { Result: { } result } => item with { Checked = result.Checked, FlaggedRegions = result.FlaggedRegions },
            { Started: true } => null,
            _ => item,
        };
        return recorded is not null && Checked(entry, recorded) ? int.MaxValue : 0;
    }

    /// <summary>
    /// How far a track that has had its first read, and is still being checked, has got with being
    /// read again; null for any other track.
    /// </summary>
    // @spec SES-234, SES-235
    private double? Again(DiscRecordEntry entry, DiscItem item)
    {
        if (_reading is not { Stage: { Stage: not ReadStage.FirstRead } stage } run || run.Identity != entry.Identity
            || ReadingAgain(run.Mode) || item.ReadingAgain is not null || !item.StillChecking || item.TrackNumber is not { } track)
        {
            return null;
        }

        return stage.Stage switch
        {
            ReadStage.SecondRead => run.Again.GetValueOrDefault(track),
            ReadStage.Rounds => run.RoundShare,
            _ => 1,
        };
    }

    // @spec SES-162
    private double Filled(DiscRecordEntry entry, PartKind part, ItemRef reference, DiscItem item, bool live)
    {
        // An item being read again is still placed in the record, but shows how far the new read is.
        if (live && LiveProgress(reference, item) is { } progress)
        {
            var share = Math.Clamp(progress.Percent / 100, 0, 1);
            // Trying flagged tracks again checks them whether or not the disc was verified.
            var verify = entry.VerifyOn || _reading!.Mode == ReadMode.TryThoseAgain;
            if (part != PartKind.AudioTracks)
            {
                return 0.9 * share;
            }

            // A first read fills the track; only a track read again on request shows its two passes as halves.
            if (!ReadingAgain(_reading.Mode) && item.ReadingAgain is null)
            {
                return progress.Pass == ReadPass.First ? share : 1;
            }

            return verify ? (progress.Pass == ReadPass.First ? 0 : 0.45) + 0.45 * share : 0.9 * share;
        }

        return item.State switch
        {
            ItemState.Placed or ItemState.Unreadable => 1,
            ItemState.Read when part == PartKind.AudioTracks => 1,
            ItemState.Read or ItemState.Failed => 0.9,
            _ => 0,
        };
    }

    /// <summary>
    /// The saved file a list entry's cover is taken from: a lossless one where there is one; null
    /// while nothing is saved or the save folder's volume is not attached.
    /// </summary>
    // @spec SES-280
    private string? ArtFileOf(DiscRecordEntry entry, IReadOnlyList<AttachedVolume> volumes)
    {
        var files = entry.Parts.SelectMany(p => p.Items).SelectMany(i => i.LibraryFiles).ToList();
        var file = files.FirstOrDefault(f => f.Tree == LibraryTree.Flac) ?? files.FirstOrDefault();
        return file is not null && AttachedPath(entry.SaveFolder, volumes) is { } folder
            ? folder.TrimEnd('\\') + "\\" + file.RelativePath
            : null;
    }

    // @spec SES-281
    private IReadOnlyList<FinishingEntry> Finishing()
    {
        var reading = _records.GetWithItemsRead().Where(e => e.State == DiscState.Read).ToList();
        var volumes = reading.Count > 0 ? _files.ListVolumes() : Array.Empty<AttachedVolume>();
        return reading
            .OrderBy(e => e.FirstInserted)
            .Select(e => new FinishingEntry(
                e.Identity,
                ListName(e),
                e.Parts.SelectMany(p => p.Items).Count(i => i.State == ItemState.Read),
                e.Parts.Sum(p => p.Items.Count),
                ArtFileOf(e, volumes)))
            .ToList();
    }

    private IReadOnlyList<NeedsNameEntry> NeedsName() =>
        _records.GetNeedingNameOrAwaitingAnswer()
            .Concat(_unanswered.Select(u => _records.Get(u.Disc)).OfType<DiscRecordEntry>())
            .DistinctBy(e => e.Identity)
            .Where(e => _reading is not { } run || ReadingAgain(run.Mode) || run.Identity != e.Identity)
            .OrderBy(e => e.FirstInserted)
            .SelectMany(e => e.Parts.Where(p => Unnamed(e.Identity, p)).OrderBy(p => p.Kind).Select(p => new NeedsNameEntry(
                e.Identity, p.Kind, p.Items.Count, LengthOf(e, p), e.FirstInserted, _naming.GetSuggestedText(e.Identity, p.Kind))))
            .ToList();

    private IReadOnlyList<UnfinishedEntry> Unfinished()
    {
        var unfinished = _records.GetReading()
            .Where(e => !e.SetAside && e.Identity != _reading?.Identity && !(_mediaPresent && e.Identity == _current?.Identity))
            .OrderBy(e => e.FirstInserted)
            .ToList();
        var volumes = unfinished.Count > 0 ? _files.ListVolumes() : Array.Empty<AttachedVolume>();
        return unfinished.Select(e => new UnfinishedEntry(e.Identity, ListName(e), e.FirstInserted, ArtFileOf(e, volumes))).ToList();
    }

    private IReadOnlyList<ProblemView> Problems()
    {
        var discs = _records.GetWithProblem().ToList();
        var volumes = discs.Count > 0 ? _files.ListVolumes() : Array.Empty<AttachedVolume>();
        return discs
            .Select(e => new ProblemView(
                e.Identity,
                e.Problem!.Time,
                e.Problem.Reason,
                e.Problem.ReportPath,
                e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Failed)),
                ArtFileOf(e, volumes),
                ListName(e))
            {
                Cover = ListCoverOf(e, volumes),
            })
            .Concat(_records.GetProblemEntries().Select(p => new ProblemView(p.Identity, p.Time, p.Reason, p.ReportPath, false)))
            .OrderByDescending(p => p.Time)
            .ToList();
    }

    // @spec SES-105, SES-189
    private IReadOnlyList<FinishedEntry> Finished()
    {
        var finished = _records.GetFinished()
            .Where(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Placed)))
            .ToList();
        // Asked once: where each save folder now is goes for every disc on it.
        var volumes = finished.Count > 0 ? _files.ListVolumes() : Array.Empty<AttachedVolume>();
        return finished.Select(e => FinishedEntryOf(e, volumes)).ToList();
    }

    private FinishedEntry FinishedEntryOf(DiscRecordEntry entry, IReadOnlyList<AttachedVolume> volumes)
    {
        var folder = CurrentPath(entry.SaveFolder, volumes);
        var files = entry.Parts.SelectMany(p => p.Items).SelectMany(i => i.LibraryFiles).ToList();
        return new FinishedEntry(
            entry.Identity,
            ListName(entry),
            entry.FirstInserted,
            Items(entry, AttachedPath(entry.SaveFolder, volumes)),
            Ring(entry, live: false),
            FiguresOf(entry.RipFigures),
            entry.OutputFormats,
            SizeOf(folder, files, LibraryTree.Mp3),
            SizeOf(folder, files, LibraryTree.Flac),
            MapOf(entry, live: false),
            entry.RipLookup)
        {
            Cover = ListCoverOf(entry, volumes),
            RepairAgain = RepairAgainOf(entry),
            // @spec SES-381
            CanEditSongs = entry.Parts.Any(p => p.Kind == PartKind.AudioTracks && p.Naming.AppliedResult is not null),
        };
    }

    // @spec SES-332
    private ListCover? ListCoverOf(DiscRecordEntry entry, IReadOnlyList<AttachedVolume> volumes) =>
        CoverOf(entry.Identity) is not { } cover
            ? null
            : new ListCover(
                cover,
                AttachedPath(entry.SaveFolder, volumes) is null,
                cover.State == CoverState.Found
                    && entry.Parts.Any(p => p.Kind == PartKind.AudioTracks && p.PendingOperation is not null));

    private static FinishedFigures? FiguresOf(RipFigures? figures) => figures is null
        ? null
        : new FinishedFigures(
            figures.TimeSpent,
            figures.ReReading,
            figures.ExtraReads,
            figures.DropOuts,
            figures.SpeedSeconds > 0 ? figures.SpeedSum / figures.SpeedSeconds : null);
}
