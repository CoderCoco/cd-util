using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The five lists of the main view, each shown as a count that opens in place.</summary>
public enum MainList
{
    Finishing,
    NeedsName,
    Problems,
    Unfinished,
    Finished,
}

/// <summary>One flagged region as shown: its kind and its time position within the track.</summary>
// @spec UI-024, UI-129
public sealed class FlaggedRegionViewModel
{
    private const double SectorsPerSecond = 75;

    private readonly FlaggedRegion _region;

    public FlaggedRegionViewModel(FlaggedRegion region, int? rating = null)
    {
        _region = region;
        Rating = rating;
    }

    /// <summary>What the person rated it; null where they have not.</summary>
    public int? Rating { get; }

    public FlaggedRegionKind Kind => _region.Kind;

    /// <summary>Where the region starts, as a time from the start of the track.</summary>
    public TimeSpan Position => TimeSpan.FromSeconds(_region.StartSector / SectorsPerSecond);

    /// <summary>The kind and time in words, for example "gap at 2:31".</summary>
    // @spec UI-130, UI-535
    public string Text => Rating == 1
        ? $"sounds fine to you at {TimeText.Position(_region.StartSector)}"
        : $"{KindText} at {TimeText.Position(_region.StartSector)}"
            + (Rating is { } rating ? $" · {RatingLevel.NameOf(rating)}" : "");

    private string KindText => _region switch
    {
        { SkippedForDrops: true } => "skipped",
        { Kind: FlaggedRegionKind.Disagreement, VotedReads: > 0 } => $"pieced together from {_region.VotedReads} reads",
        { Kind: FlaggedRegionKind.Disagreement } => "reads disagreed",
        { Kind: FlaggedRegionKind.Unchecked } => "not checked",
        _ => "gap",
    };
}

/// <summary>One track or file of the disc being read.</summary>
// @spec UI-022, UI-023, UI-024, UI-025, UI-031
public sealed class ItemViewModel : ViewModelBase
{
    private ItemView _item;
    private IReadOnlyList<FlaggedRegionViewModel> _regions;
    private bool _selected;
    private IReadOnlyList<ClipViewModel> _clips = Array.Empty<ClipViewModel>();

    private RowContext _context;

    public ItemViewModel(ItemView item)
        : this(item, RowContext.None)
    {
    }

    internal ItemViewModel(ItemView item, RowContext context)
    {
        _item = item;
        _context = context;
        _regions = Wrap(item);
    }

    private RowStanding Standing => RowStatus.Of(_item, _context);

    /// <summary>Whether the track is still waited on, when its row says nothing but that.</summary>
    // @spec UI-230
    private bool Waiting => RowStatus.IsWaiting(Standing);

    public int? TrackNumber => _item.TrackNumber;
    public string Title => _item.Title;
    /// <summary>The state shown: a flagged track that matches other rips is not shown as flagged.</summary>
    // @spec UI-186, UI-221
    public ItemDisplayState State =>
        RipWords.IsRepaired(_item) ? ItemDisplayState.Repaired
        : RipWords.IsVerified(_item) || RipWords.IsTakenAsFine(_item) ? ItemDisplayState.PlacedChecked
        : _item.State;

    /// <summary>The state in words.</summary>
    // @spec UI-230, UI-231
    public string StateText =>
        RowStatus.Words(_item, Standing) is { } words ? words
        : _item.Rebuilt is { } rebuilt && RipWords.IsPlaced(State)
            ? string.Create(CultureInfo.InvariantCulture, $"repaired: {rebuilt.Places.Count} {(rebuilt.Places.Count == 1 ? "spot" : "spots")}")
        : RipWords.IsVerified(_item) ? "verified"
        // @spec UI-542
        : RipWords.IsTakenAsFine(_item) ? "verified"
        // @spec UI-544
        : RipWords.IsSlight(_item) ? "barely there"
        : State switch
    {
        ItemDisplayState.NotStarted => "not started",
        ItemDisplayState.Reading => "reading",
        ItemDisplayState.Checking => "checking",
        ItemDisplayState.Read => "read",
        ItemDisplayState.Encoding => "encoding",
        ItemDisplayState.PlacedChecked => "placed and checked",
        ItemDisplayState.PlacedNotChecked => "placed, not checked",
        ItemDisplayState.Flagged => "flagged",
        ItemDisplayState.Repaired => "repaired",
        ItemDisplayState.Unreadable => "unreadable",
        _ => "failed",
    };

    public RowTone Tone => RowStatus.Tone(Standing);

    /// <summary>What hovering the status or its mark says; null where there is nothing to add.</summary>
    // @spec UI-575
    public string? Hover => RowStatus.Hover(_item, _context, Standing, _notChanged);

    public string MarkHover => Hover ?? StateText;

    /// <summary>Whether the row is to say that a repair mended it.</summary>
    public bool ShowsRepaired => !_item.StillChecking && _item.Rebuilt is not null && RipWords.IsPlaced(State);

    /// <summary>The mark shown beside the item for its state.</summary>
    public string Mark => MarkFor(State);

    /// <summary>The mark for a state, also for the items of a Finished entry.</summary>
    public static string MarkFor(ItemDisplayState state) => state switch
    {
        ItemDisplayState.NotStarted => "",
        ItemDisplayState.Reading or ItemDisplayState.Checking => "◐",
        ItemDisplayState.Read => "●",
        ItemDisplayState.Encoding => "◒",
        ItemDisplayState.PlacedChecked => "✔",
        ItemDisplayState.PlacedNotChecked => "○",
        ItemDisplayState.Flagged => "⚠",
        ItemDisplayState.Repaired => "✚",
        ItemDisplayState.Unreadable => "⊘",
        _ => "✖",
    };

    /// <summary>Percentage progress while being read or checked; otherwise null.</summary>
    // @spec UI-571
    public double? Percent =>
        State is ItemDisplayState.Reading or ItemDisplayState.Checking ? _item.Percent
        : Standing == RowStanding.ReadingAgain ? SecondReadPercent
        : null;

    private double? SecondReadPercent =>
        _context.Stage is { Stage: ReadStage.SecondRead } stage && _item.TrackNumber is { } number
        && stage.SecondReads?.GetValueOrDefault(number) is { } read && _item.Audio is { LengthSectors: > 0 } audio
            ? 100.0 * read.Sectors / audio.LengthSectors
            : null;

    public IReadOnlyList<FlaggedRegionViewModel> FlaggedRegions => _regions;

    /// <summary>What the row says instead of listing several regions; null for one or none.</summary>
    // @spec UI-128, UI-535
    public string? SpotsText
    {
        get
        {
            if (!ManySpots || Waiting)
            {
                return null;
            }

            var left = _regions.Count(r => r.Rating != 1);
            return RipWords.Matching(_item) || _item.SoundsFine || left == 0
                ? string.Create(CultureInfo.InvariantCulture, $"{_regions.Count} spots")
                : string.Create(CultureInfo.InvariantCulture, $"{left} {(left == 1 ? "spot" : "spots")} to check");
        }
    }

    /// <summary>The regions written on the row itself.</summary>
    // @spec UI-128
    public IReadOnlyList<FlaggedRegionViewModel> RowRegions => ManySpots || Waiting ? Array.Empty<FlaggedRegionViewModel>() : _regions;

    /// <summary>The regions listed under the row, while it is selected.</summary>
    // @spec UI-128
    public IReadOnlyList<FlaggedRegionViewModel> RegionsUnder =>
        (ManySpots || Waiting) && _selected ? _regions : Array.Empty<FlaggedRegionViewModel>();

    private bool ManySpots => _regions.Count > 1;

    /// <summary>The play buttons under the row, shown where its spots are: on the row, or listed under it.</summary>
    // @spec UI-177, UI-178
    public IReadOnlyList<ClipViewModel> ClipsUnder => _selected || (!ManySpots && !Waiting && _item.Rebuilt is null) ? _clips : Array.Empty<ClipViewModel>();

    /// <summary>Gives the row the clips of the spots it lists.</summary>
    internal void Hear(DiscIdentity disc, ClipPlayback playback)
    {
        var clips = playback.ClipsFor(
            disc, _item, _item.FlaggedRegions.Select(r => new ClipSpot(r.StartSector, r.LengthSectors)));
        if (!_clips.SequenceEqual(clips))
        {
            _clips = clips;
            Raise(nameof(ClipsUnder));
        }
    }

    /// <summary>
    /// Whether the row offers to try its track again: while selected, and either its save failed or
    /// Session offers reading it again.
    /// </summary>
    // @spec UI-146, UI-147, UI-270
    public bool ShowReadAgain => _selected && (NeedsSaving || _item.CanReadAgain);

    /// <summary>A track whose save failed is saved again from the audio kept, without the disc.</summary>
    internal bool NeedsSaving => _item is { State: ItemDisplayState.Failed, Part: PartKind.AudioTracks };

    /// <summary>What the button that tries the track again says.</summary>
    // @spec UI-270
    public string ReadAgainText =>
        NeedsSaving
        || State is ItemDisplayState.Flagged or ItemDisplayState.Unreadable
        || _item is { SoundsFine: false, Verdict.Kind: TrackVerdictKind.Differs }
            ? "Try again"
            : "Read this track again";

    /// <summary>Whether the row offers Sounds fine: while selected and still to be listened to.</summary>
    // @spec UI-220
    // @spec UI-537
    public bool ShowSoundsFine => _selected && RipWords.OffersSoundsFine(_item)
        && !(_discFinished && SectionBook.HasSomethingToRate(_item));

    private bool _discFinished;

    internal void NoteDiscFinished(bool finished)
    {
        if (_discFinished != finished)
        {
            _discFinished = finished;
            Raise(nameof(ShowSoundsFine));
        }
    }

    // @spec UI-275
    public bool ShowUndoSoundsFine => _selected && _item.SoundsFine;

    /// <summary>How the track compares with other people's rips; null where there is nothing to say.</summary>
    // @spec UI-185
    public string? RipText => _context.Stage is not null || _item.StillChecking ? null : RipWords.Row(_item);

    private bool _notChanged;

    /// <summary>Whether a repair has just been tried on the disc and could not mend it.</summary>
    // @spec UI-296
    internal void NoteRepairFailed(bool failed)
    {
        if (_notChanged == failed) return;
        _notChanged = failed;
        Raise(nameof(Hover));
        Raise(nameof(MarkHover));
    }

    /// <summary>What repair changed, said while the row is selected; null otherwise.</summary>
    // @spec UI-231
    public string? RebuiltText => _selected ? RipWords.RebuiltText(_item) : null;

    /// <summary>Whether <see cref="RipText"/> is to be shown in the warning colour.</summary>
    // @spec UI-543
    public bool RipDiffers => RipWords.WarnsOfDifference(_item);

    // @spec UI-544
    public bool IsSlight => RipWords.IsSlight(_item);

    /// <summary>Said of a flagged track that matches other rips, before what the row says of its spots.</summary>
    // @spec UI-186
    public string? VerifiedText => RipWords.IsVerified(_item) ? RipWords.Verified : null;

    internal void Select(bool selected)
    {
        if (_selected != selected)
        {
            _selected = selected;
            Raise(nameof(RegionsUnder));
            Raise(nameof(RebuiltText));
            Raise(nameof(ShowReadAgain));
            Raise(nameof(ShowSoundsFine));
            Raise(nameof(ShowUndoSoundsFine));
            Raise(nameof(ClipsUnder));
        }
    }

    /// <summary>True when both describe the same track or file, so one row can show either.</summary>
    internal bool IsFor(ItemView item) =>
        _item.Part == item.Part && _item.TrackNumber == item.TrackNumber && _item.Title == item.Title;

    internal void Update(ItemView item) => Update(item, _context);

    internal void Update(ItemView item, RowContext context)
    {
        var old = _item;
        var oldPercent = Percent;
        var was = Said();
        _item = item;
        _context = context;

        if (old.CanReadAgain != item.CanReadAgain || old.State != item.State)
        {
            Raise(nameof(ShowReadAgain));
        }

        if (old.State != item.State || old.Verdict != item.Verdict || old.SoundsFine != item.SoundsFine)
        {
            Raise(nameof(ReadAgainText));
            Raise(nameof(SpotsText));
            Raise(nameof(ShowUndoSoundsFine));
        }

        if (old.State != item.State || old.Verdict != item.Verdict || old.SoundsFine != item.SoundsFine)
        {
            Raise(nameof(ShowSoundsFine));
            Raise(nameof(VerifiedText));
            Raise(nameof(State));
            Raise(nameof(StateText));
            Raise(nameof(Mark));
        }

        if (old.Verdict != item.Verdict || old.State != item.State)
        {
            Raise(nameof(RipText));
            Raise(nameof(RipDiffers));
            Raise(nameof(VerifiedText));
            Raise(nameof(SpotsText));
        }

        // @spec UI-544
        if (RipWords.IsSlight(old) != RipWords.IsSlight(item))
        {
            Raise(nameof(IsSlight));
            Raise(nameof(StateText));
            Raise(nameof(RipText));
            Raise(nameof(RipDiffers));
        }

        if (old.StillChecking != item.StillChecking || old.Rebuilt != item.Rebuilt)
        {
            Raise(nameof(ShowsRepaired));
            Raise(nameof(StateText));
            Raise(nameof(RipText));
            Raise(nameof(RebuiltText));
        }

        if (oldPercent != Percent)
        {
            Raise(nameof(Percent));
        }

        if (!old.FlaggedRegions.SequenceEqual(item.FlaggedRegions))
        {
            _regions = Wrap(item);
            Raise(nameof(FlaggedRegions));
            Raise(nameof(SpotsText));
            Raise(nameof(RowRegions));
            Raise(nameof(RegionsUnder));
            Raise(nameof(ClipsUnder));
        }

        RaiseSaid(was);
    }

    private (string, RowTone, string?, string?, string?, bool) Said() => (StateText, Tone, Hover, RipText, SpotsText, Waiting);

    /// <summary>Raises what the reading's progress alone can change of the row.</summary>
    private void RaiseSaid((string Text, RowTone Tone, string? Hover, string? Rip, string? Spots, bool Waiting) was)
    {
        if (was.Text != StateText) Raise(nameof(StateText));
        if (was.Tone != Tone) Raise(nameof(Tone));
        if (was.Hover != Hover) Raise(nameof(Hover));
        if (was.Hover != Hover || was.Text != StateText) Raise(nameof(MarkHover));
        if (was.Rip != RipText) Raise(nameof(RipText));
        if (was.Spots != SpotsText) Raise(nameof(SpotsText));
        if (was.Waiting != Waiting)
        {
            Raise(nameof(RowRegions));
            Raise(nameof(RegionsUnder));
            Raise(nameof(ClipsUnder));
        }
    }

    private static IReadOnlyList<FlaggedRegionViewModel> Wrap(ItemView item) =>
        item.FlaggedRegions.Select(r => new FlaggedRegionViewModel(r, SectionRatings.RatingOf(
            new TrackStretch(r.StartSector, r.LengthSectors), item.Heard, item.SoundsFine))).ToArray();
}

/// <summary>The main view: status line, banner, the disc being read, the lists, settings.</summary>
// @spec UI-001, UI-002
public sealed partial class MainViewModel : ViewModelBase
{
    private const string BeingReadReason = "A disc is being read. The drive and save folder can be changed once it has been read.";
    private const string StartOverText = "Start this disc over? Everything read so far will be read again.";
    private const string NextDiscNote = "A change takes effect from the next disc.";
    private const string RepairNextDiscNote = "Takes effect from the next disc";
    private const string StopHereText = "Stop reading this disc? Spots not yet settled will be saved as they are and flagged.";

    private string? _stageLine;
    private string? _repairLine;
    private string? _timeLeftLine;
    private bool _canStopHere;
    private bool _stoppedHere;
    private string? _stopHereQuestion;
    private bool _repair = true;
    private bool _repairOnCard = true;

    private readonly ISession _session;
    private readonly IDiagnostics _diagnostics;
    private readonly IWindowShell _shell;
    private readonly ClipPlayback _playback;
    private readonly IPictureChooser? _pictures;

    private readonly ObservableCollection<ItemViewModel> _items = new();
    private readonly ObservableCollection<string> _messages = new();
    private readonly ObservableCollection<string> _activityLines = new();
    private readonly ObservableCollection<DiscAction> _actions = new();
    private readonly ObservableCollection<FinishingEntry> _finishing = new();
    private readonly ObservableCollection<NeedsNameEntry> _needsName = new();
    private readonly ObservableCollection<ProblemView> _problems = new();
    private readonly ObservableCollection<object> _problemCards = new();
    private readonly ObservableCollection<UnfinishedEntry> _unfinished = new();
    private readonly ObservableCollection<FinishedEntry> _finished = new();
    private readonly ObservableCollection<FinishedDiscViewModel> _finishedDiscs = new();
    private readonly Dictionary<DiscIdentity, bool> _openCards = new();
    private IReadOnlyList<LegendEntry> _ringLegend = Array.Empty<LegendEntry>();
    private IReadOnlyList<FinishedEntry> _allFinished = Array.Empty<FinishedEntry>();

    private string _statusText = "";
    private StatusTone _statusTone;
    private string? _saveDriveBanner;
    private char? _selectedDriveLetter;
    private string? _saveFolderPath;
    private long? _freeBytes;
    private int? _estimatedDiscsRemaining;
    private DiscIdentity? _disc;
    private string? _discName;
    private string? _readSpeedLine;
    private string? _currentStepLine;
    private bool _currentStepNeedsAttention;
    private bool _discBeingProcessed;
    private ItemViewModel? _selectedItem;
    private IReadOnlyList<RingArc> _ringArcs = Array.Empty<RingArc>();
    private DiscIdentity? _discMapDisc;
    private DiscMapStroke[]? _discMapOverview;
    private DiscSpiral? _discMapSpiral;
    private DiscMark? _discMark;
    private string? _ringPercentText;
    private string? _ringCountText;
    private int _finishingCount;
    private int _needsNameCount;
    private int _problemsCount;
    private int _unfinishedCount;
    private int _finishedCount;
    private ListenCard? _listen;
    private CleaningCard? _cleaning;
    private NameCard? _naming;
    private IReadOnlyList<DamagedDisc> _damaged = Array.Empty<DamagedDisc>();
    private DiscIdentity? _lastShown;
    private MainList? _openedList;
    private string _finishedFilterText = "";
    private bool _verify;
    private bool _ejectWhenRead;
    private bool _compare;
    private string? _ripLine;
    private OutputFormats _outputFormats = OutputFormats.Both;
    private bool _discBeingRead;
    private string? _startOverQuestion;

    internal MainViewModel(ISession session, IDiagnostics diagnostics, IWindowShell shell, ClipPlayback playback, ICoverReader? covers,
        IPictureChooser? pictures = null)
    {
        Covers = new CoverStore(covers);
        _pictures = pictures;
        DiscCover = new CoverViewModel(session as ICoverRequests, pictures, CoverUsed);
        _playback = playback;
        _playback.Sections.Settled += (text, undo) => SetCleared((text, undo));
        _session = session;
        _diagnostics = diagnostics;
        _shell = shell;
    }

    /// <summary>The covers of the lists' cards.</summary>
    public CoverStore Covers { get; }

    /// <summary>The cover of the disc in the drive, and the search for one.</summary>
    public CoverViewModel DiscCover { get; }

    // @spec UI-020
    public string StatusText => _statusText;
    public StatusTone StatusTone => _statusTone;

    /// <summary>The save-drive message, shown apart from the status line; null when there is none.</summary>
    // @spec UI-030
    public string? SaveDriveBanner => _saveDriveBanner;

    // @spec UI-021
    public char? SelectedDriveLetter => _selectedDriveLetter;
    public string? SaveFolderPath => _saveFolderPath;
    public long? FreeBytes => _freeBytes;
    public int? EstimatedDiscsRemaining => _estimatedDiscsRemaining;

    /// <summary>The name of the disc being read; null when there is none.</summary>
    // @spec UI-022
    public string? DiscName => _discName;

    /// <summary>The read speed of the disc being read and why it is below the maximum; null when there is none.</summary>
    // @spec UI-089, UI-090, UI-091, UI-092, UI-093
    public string? ReadSpeedLine => _readSpeedLine;

    /// <summary>What the app is doing this moment; null when Session says nothing.</summary>
    // @spec UI-131, UI-132, UI-133, UI-135
    public string? CurrentStepLine => _currentStepLine;

    // @spec UI-134, UI-135
    public bool CurrentStepNeedsAttention => _currentStepNeedsAttention;

    /// <summary>True while what is shown moves on with time alone, so it is to be asked for again.</summary>
    // @spec UI-136
    public bool DiscBeingProcessed => _discBeingProcessed;

    /// <summary>What the app has just been doing, newest first, each with its time of day.</summary>
    // @spec UI-099
    public IReadOnlyList<string> ActivityLines => _activityLines;

    public IReadOnlyList<ItemViewModel> Items => _items;

    public DashboardViewModel Dashboard { get; } = new();

    /// <summary>Gives the figures' area the app's latest use of the computer. Window thread only.</summary>
    public void ShowActivity(ActivityHistory history) => Dashboard.ShowActivity(history);

    /// <summary>The selected row of the track list, or null.</summary>
    // @spec UI-128
    public ItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            var old = _selectedItem;
            if (Set(ref _selectedItem, value))
            {
                old?.Select(false);
                value?.Select(true);
            }
        }
    }

    /// <summary>The disc ring, in drawing order; empty when there is none.</summary>
    // @spec UI-111, UI-112, UI-113, UI-114, UI-117
    public IReadOnlyList<RingArc> RingArcs => _ringArcs;

    /// <summary>The disc's overall progress, shown inside the ring; null when there is no ring.</summary>
    // @spec UI-115, UI-117
    public string? RingPercentText => _ringPercentText;

    /// <summary>How far a repair being tried has got, from 0 to 1; null while none is.</summary>
    // @spec UI-293
    public double? RepairShare => _repairShare;

    /// <summary>Whether the middle of the ring holds words, which are written smaller than a figure.</summary>
    public bool RingInWords => _ringPercentText?.Contains('\n') == true;

    private double? _repairShare;

    /// <summary>How many of the disc's tracks or files are placed; null when there is no ring.</summary>
    // @spec UI-116, UI-117
    public string? RingCountText => _ringCountText;

    /// <summary>The disc whose map the ring of the disc in the drive opens; null where it has none.</summary>
    // @spec UI-165
    public DiscIdentity? DiscMapDisc => _discMapDisc;

    public bool HasDiscMap => _discMapDisc is not null;

    /// <summary>
    /// What the small disc map draws; null where there is no map. The same list for as long as
    /// the picture would not change.
    /// </summary>
    // @spec UI-201, UI-202, UI-206
    public IReadOnlyList<DiscMapStroke>? DiscMapOverview => _discMapOverview;

    /// <summary>Where the audio lies on the disc the small disc map shows.</summary>
    // @spec UI-302
    public DiscSpiral? DiscMapSpiral => _discMapSpiral;

    /// <summary>Where the small disc map marks the drive.</summary>
    // @spec UI-237
    public DiscMark? DiscMark => _discMark;

    /// <summary>Raised when the person clicks a disc ring.</summary>
    internal event Action<DiscIdentity>? DiscMapAsked;

    /// <summary>The person clicked the ring of this disc.</summary>
    // @spec UI-165
    public void OpenDiscMap(DiscIdentity disc) => DiscMapAsked?.Invoke(disc);

    /// <summary>What Session has to say about the disc in the drive.</summary>
    public IReadOnlyList<string> Messages => _messages;

    // @spec UI-026
    public int FinishingCount => _finishingCount;
    public int NeedsNameCount => _needsNameCount;
    public int ProblemsCount => _problemsCount;
    public int UnfinishedCount => _unfinishedCount;
    public int FinishedCount => _finishedCount;

    // @spec UI-027
    public bool NeedsNameEmphasised => _needsNameCount > 0;
    public bool ProblemsEmphasised => _problemsCount > 0;

    /// <summary>The list open in place, or null.</summary>
    public MainList? OpenedList => _openedList;

    public IReadOnlyList<FinishingEntry> Finishing => _finishing;
    public IReadOnlyList<NeedsNameEntry> NeedsName => _needsName;
    public IReadOnlyList<ProblemView> Problems => _problems;

    /// <summary>The cards of the Problems list: each problem, then each damaged disc.</summary>
    // @spec UI-300
    public IReadOnlyList<object> ProblemCards => _problemCards;
    public IReadOnlyList<UnfinishedEntry> Unfinished => _unfinished;

    /// <summary>The finished discs that match <see cref="FinishedFilterText"/>.</summary>
    public IReadOnlyList<FinishedEntry> Finished => _finished;

    /// <summary>The same discs, each with what the list shows of it.</summary>
    // @spec UI-154
    public IReadOnlyList<FinishedDiscViewModel> FinishedDiscs => _finishedDiscs;

    /// <summary>The colours of the disc ring named; empty when it has no spot.</summary>
    // @spec UI-153
    public IReadOnlyList<LegendEntry> RingLegend => _ringLegend;

    /// <summary>The person clicked a list's count.</summary>
    // @spec UI-026
    public void OpenList(MainList list) => ShowList(list);

    public void CloseList() => ShowList(null);

    private void ShowList(MainList? list) => Set(ref _openedList, list, nameof(OpenedList));

    /// <summary>The person picked an entry of the Needs a name list.</summary>
    public void AskForName(NeedsNameEntry entry) => _session.OpenNamingQuestion(entry.Disc, entry.Part);

    /// <summary>The actions Session offers for the disc in the drive; empty when there are none.</summary>
    // @spec UI-076
    public IReadOnlyList<DiscAction> Actions => _actions;

    public bool CanRipAgain => _actions.Contains(DiscAction.RipAgain);
    public bool CanTryThoseAgain => _actions.Contains(DiscAction.TryThoseAgain);
    public bool CanTryAgain => _actions.Contains(DiscAction.TryAgain);

    // @spec UI-271
    public bool CanTryAllAgain => CanTryThoseAgain || CanTryAgain;

    /// <summary>Saves what failed to save, then reads again what has spots to check.</summary>
    // @spec UI-271
    public async Task TryAllAgainAsync()
    {
        // Both are asked before the first changes what Session offers.
        var (save, read) = (CanTryAgain, CanTryThoseAgain);
        if (save && _disc is { } disc)
        {
            await _session.TryAgainAsync(disc, CancellationToken.None);
        }

        if (read)
        {
            await _session.TryThoseAgainAsync(CancellationToken.None);
        }
    }

    public Task RipAgainAsync() =>
        CanRipAgain ? _session.RipAgainAsync(CancellationToken.None) : Task.CompletedTask;

    // @spec UI-097
    public bool CanStartOver => _actions.Contains(DiscAction.StartOver);

    /// <summary>What is asked before a disc is started over; null while nothing is being asked.</summary>
    public string? StartOverQuestion => _startOverQuestion;

    /// <summary>Start over was clicked.</summary>
    // @spec UI-098
    public void AskStartOver()
    {
        if (CanStartOver)
        {
            Set(ref _startOverQuestion, StartOverText, nameof(StartOverQuestion));
        }
    }

    /// <summary>Cancel was chosen.</summary>
    public void CancelStartOver() => Set(ref _startOverQuestion, null, nameof(StartOverQuestion));

    /// <summary>Start over was chosen in answer to the question.</summary>
    public Task ConfirmStartOverAsync()
    {
        if (_startOverQuestion is null)
        {
            return Task.CompletedTask;
        }

        CancelStartOver();
        return CanStartOver ? _session.StartOverAsync(CancellationToken.None) : Task.CompletedTask;
    }

    public Task TryThoseAgainAsync() =>
        CanTryThoseAgain ? _session.TryThoseAgainAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Try again for the disc in the drive.</summary>
    // @spec UI-146
    public Task ReadTrackAgainAsync(ItemViewModel row) =>
        row is not { ShowReadAgain: true, TrackNumber: { } track } ? Task.CompletedTask
        : !row.NeedsSaving ? _session.ReadTrackAgainAsync(track, CancellationToken.None)
        : _disc is { } disc ? _session.SaveTrackAgainAsync(disc, track, CancellationToken.None)
        : Task.CompletedTask;

    // @spec UI-220
    public Task SoundsFineAsync(ItemViewModel row) =>
        row is { ShowSoundsFine: true, TrackNumber: { } track } && _disc is { } disc
            ? _session.SoundsFineAsync(disc, track, CancellationToken.None)
            : Task.CompletedTask;

    /// <summary>Sounds fine, on a track of a disc in the Finished list.</summary>
    public Task SoundsFineAsync(FinishedDiscViewModel disc, FinishedTrackViewModel row) =>
        row is { CanSayFine: true, TrackNumber: { } track }
            ? _session.SoundsFineAsync(disc.Disc, track, CancellationToken.None)
            : Task.CompletedTask;

    public Task TryAgainAsync() =>
        CanTryAgain && _disc is { } disc ? _session.TryAgainAsync(disc, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Try again, on an entry of the Problems list that offers it.</summary>
    // @spec SES-081, SES-082
    public Task TryAgainProblemAsync(ProblemView entry) =>
        entry is { CanTryAgain: true, Disc: { } disc }
            ? _session.TryAgainAsync(disc, CancellationToken.None)
            : Task.CompletedTask;

    /// <summary>Forget this disc, on an entry of the Unfinished list.</summary>
    // @spec UI-077
    public Task ForgetDiscAsync(UnfinishedEntry entry) => _session.ForgetDiscAsync(entry.Disc, CancellationToken.None);

    /// <summary>What the person typed to filter the Finished list.</summary>
    // @spec UI-079
    public string FinishedFilterText
    {
        get => _finishedFilterText;
        set
        {
            if (Set(ref _finishedFilterText, value ?? ""))
            {
                ApplyFinishedFilter();
            }
        }
    }

    /// <summary>Wrong album?, on an entry of the Finished list.</summary>
    // @spec UI-078
    public void WrongAlbum(FinishedEntry entry)
    {
        // A disc with both parts is asked about its audio tracks, whose name is the disc's.
        var part = entry.Items.Count > 0 && entry.Items.All(i => i.Part == PartKind.AudioFiles)
            ? PartKind.AudioFiles
            : PartKind.AudioTracks;
        _session.OpenNamingQuestion(entry.Disc, part);
    }

    /// <summary>Make report, on an entry of the Finished list; shows the folder the report is in.</summary>
    // @spec UI-078
    // @spec UI-581
    public Task RepairAgainAsync(FinishedDiscViewModel disc) =>
        disc.CanRepairAgain ? _session.RepairAgainAsync(disc.Disc, CancellationToken.None) : Task.CompletedTask;

    public async Task MakeReportAsync(FinishedEntry entry)
    {
        var path = await _session.MakeReportAsync(entry.Disc, CancellationToken.None);
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
        {
            _shell.OpenFolder(folder);
        }
    }

    // @spec UI-028
    public bool Verify => _verify;
    public bool EjectWhenRead => _ejectWhenRead;
    // @spec UI-184
    public bool CompareWithOtherRips => _compare;

    /// <summary>The stage of the disc being read and what is left of it; null when there is none.</summary>
    // @spec UI-235
    public string? StageLine => _stageLine;

    private CheckingPanel? _checking;

    /// <summary>Takes the place of the stage lines once every track has been read.</summary>
    public CheckingPanel? Checking => _checking;

    /// <summary>How the last repair try came out, shown beside the stage.</summary>
    // @spec UI-235
    public string? RepairLine => _repairLine;

    /// <summary>How much longer the stage has, beside its line.</summary>
    // @spec UI-236
    public string? TimeLeftLine => _timeLeftLine;

    // @spec UI-229
    public bool CanStopHere => _canStopHere;

    public string? StopHereQuestion => _stopHereQuestion;

    public void AskStopHere()
    {
        if (_canStopHere)
        {
            Set(ref _stopHereQuestion, StopHereText, nameof(StopHereQuestion));
        }
    }

    public void CancelStopHere() => Set(ref _stopHereQuestion, null, nameof(StopHereQuestion));

    public Task ConfirmStopHereAsync()
    {
        if (_stopHereQuestion is null)
        {
            return Task.CompletedTask;
        }

        CancelStopHere();
        _stoppedHere = true;
        return _session.StopHereAsync(CancellationToken.None);
    }

    // @spec UI-234
    public bool Repair => _repair;

    public string? RepairNote => _discBeingRead ? RepairNextDiscNote : null;

    public Task SetRepairAsync(bool repair) => _session.SetRepairAsync(repair, CancellationToken.None);

    // @spec UI-581
    public bool RepairOnCard => _repairOnCard;

    public bool CanSetRepairOnCard => _repair;

    public Task SetRepairOnCardAsync(bool onCard) => _session.SetRepairOnCardAsync(onCard, CancellationToken.None);

    private void UpdateStage(NowView? now)
    {
        // The panel says all of this itself.
        var stage = _checking is null ? now?.Stage : null;
        Set(ref _stageLine, stage is null ? null : StageText(stage), nameof(StageLine));
        Set(ref _repairLine, stage is null || stage.Repair == RepairStatus.NotNeeded ? null : stage.Repair == RepairStatus.NotYetPossible ? CheckingPanel.TriedRepair(stage.Stage) : $"Repair: {RepairWords(stage.Repair)}", nameof(RepairLine));
        Set(
            ref _timeLeftLine,
            stage is not null && now!.Figures is { TimeLeft: { } left } figures
                ? DashboardViewModel.Left(left, figures.TimeLeftIsAtMost)
                : null,
            nameof(TimeLeftLine));
        Set(ref _canStopHere, now?.CanStopHere ?? false, nameof(CanStopHere));
        if (!_canStopHere)
        {
            CancelStopHere();
        }
    }

    private static string StageText(StageProgress stage) => stage switch
    {
        { Repairing: true } => "Trying a repair from other copies",
        { Stage: ReadStage.FirstRead } => string.Create(
            CultureInfo.InvariantCulture, $"Reading every track — {stage.TracksRead} of {stage.TracksTotal}"),
        { Stage: ReadStage.SecondRead } => string.Create(
            CultureInfo.InvariantCulture, $"Second read — {stage.TracksLeft} of {stage.TracksTotal} tracks left"),
        { Stage: ReadStage.Rounds } => string.Create(
            CultureInfo.InvariantCulture,
            $"Re-reading {stage.UnsettledSpots} {(stage.UnsettledSpots == 1 ? "spot" : "spots")} — round {stage.Round} of up to 8"),
        _ => "Saving",
    };

    private static string RepairWords(RepairStatus status) => status switch
    {
        RepairStatus.Rebuilt => "repaired",
        RepairStatus.NotAvailable => "not available for this disc",
        _ => "not needed",
    };

    /// <summary>The line about the disc's lookup; null while there is no outcome.</summary>
    // @spec UI-187
    public string? RipLine => _ripLine;

    /// <summary>The request to clean the disc; null when there is none.</summary>
    public CleaningCard? Cleaning => _cleaning;

    public NameCard? Naming => _naming;

    // @spec UI-263
    public async Task PickNameAsync(NameChoice choice)
    {
        if (_naming is not { Picking: false } card)
        {
            return;
        }

        Set(ref _naming, card with { Picking = true, Problem = null }, nameof(Naming));
        var picked = await _session.ChooseNameAsync(card.Disc, choice.Candidate, CancellationToken.None);
        // A card for another disc by now is left alone.
        if (_naming is { } now && now.Disc == card.Disc)
        {
            Set(ref _naming, now with { Picking = false, Problem = picked ? null : NameCard.PickFailed }, nameof(Naming));
        }
    }

    // @spec UI-264
    public void NoneOfThese()
    {
        if (_naming is { } card)
        {
            _session.OpenNamingQuestion(card.Disc, PartKind.AudioTracks);
        }
    }

    // Kept while the choices stay the same, so that focus and a pick under way are not lost.
    private void UpdateNaming(SessionView view)
    {
        var card = NameCard.For(view);
        if (card is null || _naming is null || !_naming.SameChoices(card))
        {
            Set(ref _naming, card, nameof(Naming));
        }
    }

    public Task EjectToCleanAsync() => _session.EjectToCleanAsync(CancellationToken.None);

    public Task CarryOnWithoutCleaningAsync() => _session.CarryOnWithoutCleaningAsync(CancellationToken.None);

    public Task SetCompareWithOtherRipsAsync(bool compare) =>
        _session.SetCompareWithOtherRipsAsync(compare, CancellationToken.None);

    /// <summary>Shown beside the Verify setting while a disc is being read; otherwise null.</summary>
    // @spec UI-032
    public string? VerifyNote => _discBeingRead ? NextDiscNote : null;

    // @spec UI-028, UI-094
    public bool Mp3Chosen => _outputFormats.Includes(AudioFormat.Mp3);
    public bool FlacChosen => _outputFormats.Includes(AudioFormat.Flac);

    /// <summary>False for the only chosen format, which cannot be cleared.</summary>
    // @spec UI-095
    public bool CanChangeMp3 => _outputFormats != OutputFormats.Mp3;
    public bool CanChangeFlac => _outputFormats != OutputFormats.Flac;

    /// <summary>Shown beside the output format checkboxes while a disc is being read; otherwise null.</summary>
    // @spec UI-096
    public string? OutputFormatsNote => _discBeingRead ? NextDiscNote : null;

    public Task SetMp3Async(bool chosen) => SetFormatAsync(OutputFormats.Mp3, chosen);

    public Task SetFlacAsync(bool chosen) => SetFormatAsync(OutputFormats.Flac, chosen);

    // @spec UI-095
    private Task SetFormatAsync(OutputFormats format, bool chosen)
    {
        var formats = chosen ? _outputFormats | format : _outputFormats & ~format;
        return formats == 0 ? Task.CompletedTask : _session.SetOutputFormatsAsync(formats, CancellationToken.None);
    }

    // @spec UI-029
    public bool CanChangeDriveAndSaveFolder => !_discBeingRead;

    /// <summary>Why changing the drive and save folder is disabled; null when it is enabled.</summary>
    public string? ChangeDriveAndSaveFolderDisabledReason => _discBeingRead ? BeingReadReason : null;

    public Task SetVerifyAsync(bool verify) => _session.SetVerifyAsync(verify, CancellationToken.None);

    public Task SetEjectWhenReadAsync(bool ejectWhenRead) =>
        _session.SetEjectWhenReadAsync(ejectWhenRead, CancellationToken.None);

    public void ChangeDriveAndSaveFolder()
    {
        if (CanChangeDriveAndSaveFolder)
        {
            _session.RequestSetup();
        }
    }

    public void OpenReportsFolder() => _shell.OpenFolder(_diagnostics.ReportsFolder);
    public void OpenLogFolder() => _shell.OpenFolder(_diagnostics.LogFolder);

    /// <summary>Shows what Session gives.</summary>
    internal void Update(SessionView view)
    {
        DiscCover.Update(view.Now);
        UpdateAlbumCovers(view);
        Set(ref _statusText, view.Status.Text, nameof(StatusText));
        Set(ref _statusTone, view.Status.Tone, nameof(StatusTone));
        Set(ref _saveDriveBanner, view.SaveDriveMessage?.Text, nameof(SaveDriveBanner));

        var space = view.SaveFolderSpace is { Reachable: true } reachable ? reachable : null;
        Set(ref _selectedDriveLetter, view.SelectedDrive?.Details.Letter, nameof(SelectedDriveLetter));
        Set(ref _saveFolderPath, view.SaveFolder?.Path, nameof(SaveFolderPath));
        Set(ref _freeBytes, space?.FreeBytes, nameof(FreeBytes));
        Set(ref _estimatedDiscsRemaining, space?.EstimatedDiscsRemaining, nameof(EstimatedDiscsRemaining));

        _nowFinished = view.Now?.Disc is { } shown && view.Finished.Any(e => e.Disc == shown);
        UpdateNow(view.Now);
        UpdateStage(view.Now);
        UpdateCurrentStep(view.Now?.Step);
        Set(ref _discBeingProcessed, view.DiscBeingRead || view.Now?.Step is not null, nameof(DiscBeingProcessed));
        Dashboard.Update(view.Now, view.Run);
        _playback.Sections.BeingRead = view.DiscBeingRead ? view.Now?.Disc : null;
        _inDrive = (view.Now, view.DiscBeingRead);
        UpdateLists(view);
        var guided = ShowsRatingGuide;
        UpdateDamaged(view);
        Sync(_problemCards, ProblemCardsOf());
        if (guided != ShowsRatingGuide)
        {
            Raise(nameof(ShowsRatingGuide));
        }
        UpdateListen(view);
        UpdateLastDisc(view);
        Set(ref _cleaning, CleaningCard.For(view), nameof(Cleaning));
        UpdateNaming(view);
        UpdateActivityStrip(view.Activities ?? Array.Empty<TimedActivity>());

        Set(ref _verify, view.Verify, nameof(Verify));
        Set(ref _ejectWhenRead, view.EjectWhenRead, nameof(EjectWhenRead));
        Set(ref _compare, view.CompareWithOtherRips, nameof(CompareWithOtherRips));
        if (Set(ref _repair, view.Repair, nameof(Repair))) Raise(nameof(CanSetRepairOnCard));
        Set(ref _repairOnCard, view.RepairOnCard, nameof(RepairOnCard));
        if (Set(ref _outputFormats, view.OutputFormats, nameof(Mp3Chosen)))
        {
            Raise(nameof(FlacChosen));
            Raise(nameof(CanChangeMp3));
            Raise(nameof(CanChangeFlac));
        }

        if (Set(ref _discBeingRead, view.DiscBeingRead, nameof(VerifyNote)))
        {
            Raise(nameof(RepairNote));
            Raise(nameof(OutputFormatsNote));
            Raise(nameof(CanChangeDriveAndSaveFolder));
            Raise(nameof(ChangeDriveAndSaveFolderDisabledReason));
        }
    }

    /// <summary>Whether the disc in the drive is a finished one, whose tracks can be rated.</summary>
    private bool _nowFinished;

    private void UpdateNow(NowView? now)
    {
        var sameDisc = now?.Disc == _disc;
        _stoppedHere &= sameDisc && now?.Stage is not null;
        var context = RowContext.For(now, _stoppedHere);
        _disc = now?.Disc;
        Set(ref _discName, now?.Name, nameof(DiscName));
        Set(ref _readSpeedLine, ReadSpeedText(now?.Speed, now?.Figures), nameof(ReadSpeedLine));

        var items = now?.Items ?? Array.Empty<ItemView>();
        Set(ref _ripLine, RipWords.Disc(now?.RipLookup, items, context), nameof(RipLine));
        if (Set(ref _discMapDisc, now?.Map is null ? null : now.Disc, nameof(DiscMapDisc)))
        {
            Raise(nameof(HasDiscMap));
        }

        // Given before what it places.
        Set(ref _discMapSpiral, now?.Map is { } placed ? DiscSpiral.Of(placed) : (DiscSpiral?)null, nameof(DiscMapSpiral));
        var overview = now?.Map is { } map ? DiscMapGeometry.Overview(map).ToArray() : null;
        if (overview is null
            ? _discMapOverview is not null
            : _discMapOverview is null || !_discMapOverview.SequenceEqual(overview))
        {
            _discMapOverview = overview;
            Raise(nameof(DiscMapOverview));
        }

        var mark = now?.Map is { } drawn && DiscMapViewModel.SectorMarked(now, drawn) is { } at
            ? new DiscMark(at, drawn.Runs[0].StartSector, drawn.EndSector)
            : (DiscMark?)null;
        Set(ref _discMark, mark, nameof(DiscMark));

        Set(ref _checking, CheckingPanel.From(now), nameof(Checking));
        Set(ref _repairShare, ShareOfRepair(now), nameof(RepairShare));
        UpdateRing(now?.Ring, items, now?.Map);
        for (var i = 0; i < items.Count; i++)
        {
            if (i >= _items.Count)
            {
                _items.Add(new ItemViewModel(items[i], context));
            }
            else if (sameDisc && _items[i].IsFor(items[i]))
            {
                _items[i].Update(items[i], context);
            }
            else
            {
                _items[i] = new ItemViewModel(items[i], context);
            }
        }

        var failed = now?.Stage is { Repairing: false, Repair: RepairStatus.NotYetPossible };
        foreach (var row in _items)
        {
            row.NoteRepairFailed(failed);
            row.NoteDiscFinished(_nowFinished);
        }

        while (_items.Count > items.Count)
        {
            _items.RemoveAt(_items.Count - 1);
        }

        if (now?.Disc is { } disc)
        {
            foreach (var row in _items)
            {
                row.Hear(disc, _playback);
            }
        }

        // A row that no longer shows the track it did takes its selection with it.
        if (_selectedItem is not null && !_items.Contains(_selectedItem))
        {
            SelectedItem = null;
        }

        Sync(_messages, now?.Messages ?? Array.Empty<string>());

        var actions = now?.Actions ?? Array.Empty<DiscAction>();
        if (!_actions.SequenceEqual(actions))
        {
            Sync(_actions, actions);
            Raise(nameof(CanRipAgain));
            Raise(nameof(CanTryThoseAgain));
            Raise(nameof(CanTryAllAgain));
            Raise(nameof(CanTryAgain));
            Raise(nameof(CanStartOver));
        }

        // A question about a disc that can no longer be started over is withdrawn.
        if (!sameDisc || !CanStartOver)
        {
            CancelStartOver();
        }
    }

    internal static double? ShareOfRepair(NowView? now) =>
        now?.Stage is { Repairing: true } stage ? stage.Trying?.Share ?? 0 : null;

    private void UpdateRing(DiscRing? ring, IReadOnlyList<ItemView> items, DiscMap? map)
    {
        var arcs = RingGeometry.Arcs(ring);
        if (!_ringArcs.SequenceEqual(arcs))
        {
            _ringArcs = arcs;
            Raise(nameof(RingArcs));
        }

        var legend = RingGeometry.Legend(_ringArcs, RingGeometry.Unverified(map));
        if (!_ringLegend.SequenceEqual(legend))
        {
            _ringLegend = legend;
            Raise(nameof(RingLegend));
        }

        var noun = items.Any(i => i.Part == PartKind.AudioTracks) ? "tracks" : "files";
        // A repair that worked is what the ring says, until another disc is shown.
        // @spec UI-302
        var repaired = _repairShare is null ? items.Count(i => i.Rebuilt is not null) : 0;
        Set(ref _ringPercentText, ring is null ? null
            : repaired > 0 ? string.Create(CultureInfo.InvariantCulture, $"Repaired\n{repaired} {(repaired == 1 ? "track" : "tracks")}")
            : _checking?.Ring ?? string.Create(CultureInfo.InvariantCulture, $"{ring.Percent}%"), nameof(RingPercentText));
        Raise(nameof(RingInWords));
        // The checking panel says what is saved, and the ring what is checked.
        Set(ref _ringCountText, ring is null || _checking is not null || repaired > 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{ring.Placed} of {ring.Total} {noun}"), nameof(RingCountText));
    }

    /// <summary>The read speed line, when there is one, heads the strip.</summary>
    // @spec UI-099, UI-110
    private void UpdateActivityStrip(IReadOnlyList<TimedActivity> activities)
    {
        // A re-read starting is told by the current step alone.
        // @spec UI-138
        var entries = activities.Where(a => a.Activity.Kind != ActivityKind.ReReadStarting).Select(ActivityLine);
        Sync(_activityLines, (_readSpeedLine is { } speed ? entries.Prepend(speed) : entries).ToArray());
    }

    // @spec UI-089, UI-090, UI-091, UI-092, UI-093, UI-109, UI-218, UI-219
    private static string? ReadSpeedText(ReadSpeed? speed, DiscFigures? figures)
    {
        if (speed is null)
        {
            return null;
        }

        var line = new StringBuilder("Reading at ").Append(SpeedText(speed.Current))
            .Append(" (").Append(ByteText.Speed(speed.Current)).Append(')');
        if (figures?.AudioBytesReadAgain is { } again)
        {
            line.Append(" · ").Append(ByteText.AmountRead(again)).Append(" read again");
        }
        else if (figures is { AudioBytesTotal: > 0 })
        {
            line.Append(" · ").Append(ByteText.Progress(figures.AudioBytesRead, figures.AudioBytesTotal)).Append(" read");
        }

        if (speed.Maximum is { } maximum)
        {
            line.Append(" · this disc up to ").Append(Multiple(maximum));
        }

        if (speed.DriveBest is { } best)
        {
            line.Append(" · drive up to ").Append(Multiple(best));
        }

        var reason = speed.Reason switch
        {
            SlowReadReason.RereadingDamagedSpot => "re-reading a damaged spot",
            SlowReadReason.SlowedAfterReadProblem => "slowed down after a read problem on this disc",
            SlowReadReason.DriveLimitedForDisc => "the drive has limited its speed for this disc",
            SlowReadReason.DriveChoosing => "the drive is choosing this speed",
            // @spec UI-139
            SlowReadReason.StrugglingToReadSpot => "the drive is struggling to read a spot",
            _ => null,
        };
        if (reason is not null)
        {
            line.Append(" — ").Append(reason);
        }

        return line.ToString();
    }

    // @spec UI-099
    private static string ActivityLine(TimedActivity entry) => string.Create(
        CultureInfo.InvariantCulture, $"{entry.Time.ToLocalTime():HH':'mm':'ss}  {Wording(entry.Activity)}");

    // @spec UI-100, UI-101, UI-102, UI-103, UI-104, UI-106, UI-107, UI-151
    private static string Wording(Activity activity)
    {
        var track = string.Create(CultureInfo.InvariantCulture, $"Track {activity.TrackNumber}: ");
        var spot = TimeText.Position(activity.PositionSectors ?? 0);
        return activity.Kind switch
        {
            ActivityKind.PassStarted => track
                + (activity.Pass == ReadPass.Second ? "checking it against the first read" : "reading"),
            ActivityKind.PassesDiffer => $"{track}the two reads didn't match at {spot} — reading that spot again",
            ActivityKind.SpotSettled => string.Create(
                CultureInfo.InvariantCulture,
                $"{track}the spot at {spot} now matches (took {activity.ExtraReads} extra {(activity.ExtraReads == 1 ? "read" : "reads")})"),
            ActivityKind.DisagreementRecorded => string.Create(
                CultureInfo.InvariantCulture,
                $"{track}no two reads matched at {spot} — pieced together from {activity.VotedReads} reads, marked for you to check"),
            ActivityKind.UnreadableRetrying => $"{track}couldn't read the spot at {spot} — trying again",
            ActivityKind.RegionSkipped => $"{track}couldn't read the spot at {spot} — skipped, marked for you to check",
            // @spec UI-137
            ActivityKind.SpotRead => string.Create(CultureInfo.InvariantCulture, $"{track}got the spot at {spot} on try {activity.Attempt}"),
            ActivityKind.SpeedChanged => SpeedChange(activity),
            ActivityKind.TrackRead => $"{track}read, converting to {FormatNames(activity.Formats ?? OutputFormats.Both)}",
            ActivityKind.TrackSaved => $"{track}saved",
            ActivityKind.DriveStoppedResponding => "The CD drive stopped responding — waiting for it",
            ActivityKind.DriveBack => "The CD drive is back — carrying on",
            // @spec UI-188
            ActivityKind.MatchedOtherRips => string.Create(
                CultureInfo.InvariantCulture,
                $"{track}matches {activity.Rips} other {(activity.Rips == 1 ? "rip" : "rips")} — second read not needed"),
            _ => throw new ArgumentOutOfRangeException(nameof(activity), activity.Kind, "No wording for this activity"),
        };
    }

    // @spec UI-151
    private static string SpeedChange(Activity activity)
    {
        var speed = activity.SpeedLevel == ReadSpeedLevel.Four ? "4x" : "8x";
        if (!activity.SteppedUp)
        {
            return $"Slowed the drive down to {speed} after a read problem";
        }

        return activity.SpeedLevel == ReadSpeedLevel.DriveOwn
            ? "Back to full speed after clean reading"
            : $"Back up to {speed} after clean reading";
    }

    private const int ElapsedSaidFrom = 3;

    /// <summary>Seconds with nothing from a re-read before the drive is said to be hanging.</summary>
    private const int HangingFrom = 15;
    private const int AttentionFrom = 10;

    // @spec UI-134
    private void UpdateCurrentStep(CurrentStep? step)
    {
        Set(ref _currentStepLine, step is null ? null : CurrentStepText(step), nameof(CurrentStepLine));
        Set(
            ref _currentStepNeedsAttention,
            step is { Kind: StepKind.Retrying } && Elapsed(step) >= AttentionFrom,
            nameof(CurrentStepNeedsAttention));
    }

    /// <summary>Whole seconds the step has been going.</summary>
    private static long Elapsed(CurrentStep step) => (long)(step.AsOf - step.Since).TotalSeconds;

    // @spec UI-131, UI-132, UI-133, UI-143
    private static string CurrentStepText(CurrentStep step)
    {
        // @spec UI-148
        if (step.Kind == StepKind.StartingOver)
        {
            return "Right now: starting over — waiting for the drive to finish what it is doing";
        }

        var track = string.Create(CultureInfo.InvariantCulture, $"track {step.TrackNumber}");
        var spot = TimeText.Position(step.PositionSectors ?? 0);
        // @spec UI-266
        var hanging = step is { LeftIfStuck: true, Kind: StepKind.ReReading or StepKind.Retrying } && Elapsed(step) >= HangingFrom;
        var line = new StringBuilder("Right now: ").Append(step.Kind switch
        {
            _ when hanging => $"the drive is hanging on the spot at {spot} on {track} (if it cannot get through, the app moves on and comes back to it later)",
            StepKind.Repairing => "working out a repair from other copies (the drive is not needed for this)",
            StepKind.FirstRead => $"reading {track} for the first time",
            StepKind.Checking => $"checking {track} against the first read",
            StepKind.Retrying => $"waiting for the drive to read the spot at {spot} on {track}",
            StepKind.ReReading => $"re-reading the spot at {spot} on {track}",
            StepKind.WaitingForDrive => "waiting for the drive to come back",
            StepKind.WaitingForSaveDrive => "waiting for the save drive",
            StepKind.WaitingForLocalDisk => "waiting for room on this computer's disk",
            StepKind.WaitingForConversion => "waiting for conversion to catch up",
            StepKind.ReadingBySector => $"reading the spot at {spot} on {track} one small piece at a time",
            StepKind.TryingSilenceAgain => $"trying again for audio the first read could not get at {spot} on {track}",
            _ => throw new ArgumentOutOfRangeException(nameof(step), step.Kind, "No wording for this step"),
        });

        var seconds = Elapsed(step);
        if (seconds >= 60)
        {
            line.Append(CultureInfo.InvariantCulture, $" — {seconds / 60} min {seconds % 60} s so far");
        }
        else if (seconds >= ElapsedSaidFrom)
        {
            line.Append(CultureInfo.InvariantCulture, $" — {seconds} s so far");
        }

        if (step is { Kind: StepKind.Retrying or StepKind.ReReading, Attempt: { } attempt, AttemptLimit: { } limit })
        {
            line.Append(CultureInfo.InvariantCulture, $", try {attempt} of {limit}");
        }

        return line.ToString();
    }

    private static string FormatNames(OutputFormats formats) => formats switch
    {
        OutputFormats.Mp3 => "MP3",
        OutputFormats.Flac => "FLAC",
        _ => "MP3 and FLAC",
    };

    /// <summary>A measured speed in words.</summary>
    // @spec UI-092
    internal static string SpeedText(double speed) => speed < 0.5 ? "under 1x" : Multiple(speed);

    private static string Multiple(double speed) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(speed, MidpointRounding.AwayFromZero):0}x");

    private void UpdateLists(SessionView view)
    {
        Sync(_finishing, view.Finishing);
        Sync(_needsName, view.NeedsName);
        _ = RefreshDiscDetailsAsync();
        Sync(_problems, view.Problems);
        Sync(_unfinished, view.Unfinished);
        _allFinished = view.Finished;
        OpenNewest();
        ApplyFinishedFilter();

        Set(ref _finishingCount, view.Finishing.Count, nameof(FinishingCount));
        if (Set(ref _needsNameCount, view.NeedsName.Count, nameof(NeedsNameCount)))
        {
            Raise(nameof(NeedsNameEmphasised));
        }

        Set(ref _unfinishedCount, view.Unfinished.Count, nameof(UnfinishedCount));
        Set(ref _finishedCount, view.Finished.Count, nameof(FinishedCount));
    }

    /// <summary>
    /// The unsettled spots of the disc last shown, offered once no disc is shown; null when there
    /// is nothing to offer.
    /// </summary>
    public ListenCard? Listen => _listen;

    /// <summary>The finished discs the Problems list shows beside its problems.</summary>
    public IReadOnlyList<DamagedDisc> DamagedDiscs => _damaged;

    private (string Text, Func<Task> Undo)? _cleared;

    /// <summary>The track a rating of 1 last settled; null when there is nothing to take back.</summary>
    // @spec UI-274
    public string? ClearedText => _cleared?.Text;

    /// <summary>Undo, beside what a rating of 1 last settled.</summary>
    // @spec UI-274
    public async Task UndoClearedAsync()
    {
        if (_cleared is not { } cleared)
        {
            return;
        }

        SetCleared(null);
        await cleared.Undo();
    }

    private void SetCleared((string, Func<Task>)? cleared)
    {
        _cleared = cleared;
        Raise(nameof(ClearedText));
    }

    /// <summary>Undo sounds fine, on a track's row in the Now view.</summary>
    // @spec UI-275
    public Task UndoSoundsFineAsync(ItemViewModel row) =>
        row is { ShowUndoSoundsFine: true, TrackNumber: { } track } && _disc is { } disc
            ? _session.UndoSoundsFineAsync(disc, track, CancellationToken.None)
            : Task.CompletedTask;

    /// <summary>Undo sounds fine, on a track of a disc in the Finished list.</summary>
    // @spec UI-275
    public Task UndoSoundsFineAsync(FinishedDiscViewModel disc, FinishedTrackViewModel row) =>
        row is { CanUndoFine: true, TrackNumber: { } track }
            ? _session.UndoSoundsFineAsync(disc.Disc, track, CancellationToken.None)
            : Task.CompletedTask;

    // @spec UI-255
    private void UpdateDamaged(SessionView view)
    {
        var damaged = view.Finished
            .Select(e => DamagedDisc.For(e, _playback))
            .OfType<DamagedDisc>()
            .ToArray();
        if (damaged.Length != _damaged.Count || !damaged.Zip(_damaged).All(p => DamagedDisc.Same(p.First, p.Second)))
        {
            _damaged = damaged;
            Raise(nameof(DamagedDiscs));
        }

        if (Set(ref _problemsCount, view.Problems.Count + _damaged.Count, nameof(ProblemsCount)))
        {
            Raise(nameof(ProblemsEmphasised));
        }
    }

    // @spec UI-252
    private void UpdateListen(SessionView view)
    {
        if (view.Now?.Disc is { } shown)
        {
            _lastShown = shown;
        }

        var card = view.Now is not null ? null
            : _lastShown is { } last
                ? ListenCard.For(view.Finished.FirstOrDefault(e => e.Disc == last), _playback)
                // Nothing shown since the app started: the newest disc there is something to hear on.
                : view.Finished.Select(e => ListenCard.For(e, _playback)).FirstOrDefault(c => c is not null);
        if (!ListenCard.Same(_listen, card))
        {
            _listen = card;
            Raise(nameof(Listen));
        }
    }

    /// <summary>A disc that has become the newest finished one is opened; no card is closed for it.</summary>
    // @spec UI-285
    private void OpenNewest()
    {
        if (_allFinished.MaxBy(e => e.Inserted) is { } newest)
        {
            _openCards.TryAdd(newest.Disc, true);
        }
    }

    private void ApplyFinishedFilter()
    {
        var text = _finishedFilterText.Trim();
        var shown = text.Length == 0
            ? _allFinished
            : _allFinished.Where(e => e.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToArray();
        Sync(_finished, shown, SameFinished);
        SyncDiscs(shown);
    }

    /// <summary>Keeps each disc's row from one view to the next, so that what is open in it stays open.</summary>
    private void SyncDiscs(IReadOnlyList<FinishedEntry> shown)
    {
        var known = _finishedDiscs.ToDictionary(d => d.Disc);
        for (var i = 0; i < shown.Count; i++)
        {
            if (!known.TryGetValue(shown[i].Disc, out var disc))
            {
                _finishedDiscs.Insert(i, new FinishedDiscViewModel(shown[i], _playback, _openCards));
                continue;
            }

            disc.Update(shown[i]);
            var at = _finishedDiscs.IndexOf(disc);
            if (at != i)
            {
                _finishedDiscs.Move(at, i);
            }
        }

        while (_finishedDiscs.Count > shown.Count)
        {
            _finishedDiscs.RemoveAt(_finishedDiscs.Count - 1);
        }

        OfferReadingAgain();
    }

    private static bool SameFinished(FinishedEntry a, FinishedEntry b) =>
        a.Disc == b.Disc && a.Name == b.Name && a.Inserted == b.Inserted
        && a.Items.Count == b.Items.Count && a.RipLookup == b.RipLookup && a.Cover == b.Cover
        && a.Items.Zip(b.Items).All(p =>
            p.First.State == p.Second.State && p.First.Title == p.Second.Title && p.First.Verdict == p.Second.Verdict && p.First.SoundsFine == p.Second.SoundsFine
            && p.First.FlaggedRegions.SequenceEqual(p.Second.FlaggedRegions)
            && p.First.Mark == p.Second.Mark
            && (p.First.Splits ?? Array.Empty<SectionSplit>()).SequenceEqual(p.Second.Splits ?? Array.Empty<SectionSplit>())
            && (p.First.Heard ?? Array.Empty<HeardSection>()).SequenceEqual(p.Second.Heard ?? Array.Empty<HeardSection>()));
}
