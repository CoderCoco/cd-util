using System.Globalization;
using CdUtil.Core.Contracts;
using CdUtil.Core.RipPipeline;

namespace CdUtil.Core.Window;

/// <summary>A spot of a track, by its start and length in sectors within the track.</summary>
public readonly record struct ClipSpot(int StartSector, int LengthSectors)
{
    internal int End => StartSector + LengthSectors;
}

/// <summary>
/// A mark on a clip's progress: where a spot, or a part of one, starts and how long it is, as shares
/// of the clip, and what the person rated it.
/// </summary>
public sealed record ClipMark(double Start, double Length, int? Rating = null);

/// <summary>A stretch of a track holding one or more spots, from one sector of it to another.</summary>
internal sealed record Clip(int FromSector, int ToSector, IReadOnlyList<ClipSpot> Spots)
{
    private const int SectorsPerSecond = 75;

    /// <summary>A spot starting less than this after the earlier ones end is heard with them.</summary>
    private const int Near = 4 * SectorsPerSecond;

    /// <summary>
    /// What is heard either side of the spots: half of <see cref="Near"/>, so that no clip runs into the next.
    /// </summary>
    private const int Context = 2 * SectorsPerSecond;

    /// <summary>The clips of a track's spots, in the order they are in the track.</summary>
    // @spec UI-177
    public static IReadOnlyList<Clip> Group(IEnumerable<ClipSpot> spots, int trackSectors, int context = Context)
    {
        var clips = new List<Clip>();
        var held = new List<ClipSpot>();
        var end = 0;
        foreach (var spot in spots.OrderBy(s => s.StartSector).ThenBy(s => s.LengthSectors))
        {
            if (held.Count > 0 && spot.StartSector - end >= Near)
            {
                Close();
            }

            end = held.Count == 0 ? spot.End : Math.Max(end, spot.End);
            held.Add(spot);
        }

        if (held.Count > 0)
        {
            Close();
        }

        return clips;

        void Close()
        {
            var from = Math.Clamp(held[0].StartSector - context, 0, trackSectors);
            var to = Math.Clamp(end + context, from, trackSectors);
            clips.Add(new Clip(from, to, held.ToArray()));
            held.Clear();
        }
    }

    public static TimeSpan Time(int sector) => TimeSpan.FromSeconds(sector / (double)SectorsPerSecond);
}

/// <summary>
/// One clip as the window offers it: its button, why it cannot be pressed, and while it plays how
/// far it has got. Wherever the same clip is listed, it is this one object.
/// </summary>
public sealed class ClipViewModel : ViewModelBase
{
    private readonly ClipPlayback _playback;
    private readonly Clip _clip;
    private TrackAudio _audio;
    private bool _playing;
    private double _progress;
    private string? _error;

    /// <summary>Where in the track the file played starts: not at 0 for audio kept as it was read.</summary>
    private readonly int _offset;

    private IReadOnlyList<ClipMark> _marks = Array.Empty<ClipMark>();

    /// <summary>The file played in place of the track's saved one.</summary>
    private readonly string? _ownFile;

    internal ClipViewModel(
        ClipPlayback playback, Clip clip, ItemView item, string? label = null, string? ownFile = null, int offset = 0)
    {
        _offset = offset;
        Label = label;
        _ownFile = ownFile;
        _playback = playback;
        _clip = clip;
        _audio = item.Audio!;
        _marks = MarksOf(item);
    }

    // @spec UI-533
    private IReadOnlyList<ClipMark> MarksOf(ItemView item)
    {
        double length = Math.Max(1, _clip.ToSector - _clip.FromSector);
        return _clip.Spots
            .SelectMany(s => SectionRatings.Cut(
                new TrackStretch(s.StartSector + _offset, s.LengthSectors), item.Heard, item.SoundsFine))
            .Select(p => new ClipMark(
                (p.Stretch.StartSector - _offset - _clip.FromSector) / length, p.Stretch.LengthSectors / length, p.Rating))
            .ToArray();
    }

    public IReadOnlyList<ClipSpot> Spots => _clip.Spots;

    /// <summary>What is played, in sectors within the file.</summary>
    internal TrackStretch Heard => new(_clip.FromSector, _clip.ToSector - _clip.FromSector);

    /// <summary>"As read" or "Rebuilt" on a rebuilt place; null on any other clip.</summary>
    // @spec UI-232
    public string? Label { get; }

    /// <summary>Where in the track the clip starts and ends.</summary>
    public TimeSpan From => Clip.Time(_clip.FromSector);
    public TimeSpan To => Clip.Time(_clip.ToSector);

    /// <summary>Where the clip is and how many spots it holds, as a play chip says it beside its mark.</summary>
    // @spec UI-287
    public string TimesText
    {
        get
        {
            var text = $"{TimeText.Length(From)} – {TimeText.Length(To)}";
            return _clip.Spots.Count > 1
                ? string.Create(CultureInfo.InvariantCulture, $"{text} · {_clip.Spots.Count} spots")
                : text;
        }
    }

    /// <summary>The play button's words, or the stop button's while the clip plays.</summary>
    // @spec UI-178, UI-180
    public string ButtonText
    {
        get
        {
            return $"{(_playing ? "■" : "▶")} {TimesText}";
        }
    }

    /// <summary>Why there is nothing to play; null when there is.</summary>
    // @spec UI-181
    public string? DisabledReason =>
        _ownFile is not null ? null
        : File is null ? "not saved yet"
        : _audio.SaveFolderPath is null ? "the save drive is not connected"
        : null;

    /// <summary>A playing clip can always be stopped.</summary>
    public bool IsEnabled => _playing || DisabledReason is null;

    public bool IsPlaying => _playing;

    /// <summary>How far through the clip playback is, from 0 to 1.</summary>
    // @spec UI-180
    public double Progress => _progress;

    public IReadOnlyList<ClipMark> Marks => _marks;

    /// <summary>Why the last attempt to play it failed; null when it did not.</summary>
    // @spec UI-183
    public string? ErrorText => _error is null ? null : $"Couldn't play this: {_error}";

    /// <summary>The button was pressed.</summary>
    public void Toggle()
    {
        if (_playing)
        {
            _playback.Stop();
        }
        else
        {
            _playback.Play(this);
        }
    }

    /// <summary>The full path of the file to play, the lossless one where there is one; null while the save folder is away.</summary>
    // @spec UI-179
    internal string? Path => _ownFile ?? (_audio.SaveFolderPath is { } folder && File is { } file
        ? folder.TrimEnd('\\') + "\\" + file.RelativePath
        : null);

    private LibraryFile? File =>
        _audio.Files.FirstOrDefault(f => f.Tree == LibraryTree.Flac)
        ?? _audio.Files.FirstOrDefault(f => f.Tree == LibraryTree.Mp3);

    /// <summary>Takes what is now said of the track: its saved audio and its ratings.</summary>
    internal void Offer(ItemView item)
    {
        var marks = MarksOf(item);
        if (!_marks.SequenceEqual(marks))
        {
            _marks = marks;
            Raise(nameof(Marks));
        }

        var reason = DisabledReason;
        _audio = item.Audio!;
        if (reason != DisabledReason)
        {
            Raise(nameof(DisabledReason));
            Raise(nameof(IsEnabled));
        }
    }

    /// <summary>Plays it from this share of it, whether or not it is playing.</summary>
    // @spec UI-452, UI-453
    internal void PlayFrom(double share) => _playback.Play(this, share);

    internal void Started(double share)
    {
        SetError(null);
        SetProgress(share);
        SetPlaying(true);
    }

    internal void Stopped(string? error = null)
    {
        SetPlaying(false);
        SetProgress(0);
        SetError(error);
    }

    internal void At(TimeSpan position) =>
        SetProgress(Math.Clamp((position - From) / (To - From > TimeSpan.Zero ? To - From : TimeSpan.FromSeconds(1)), 0, 1));

    private void SetPlaying(bool playing)
    {
        if (Set(ref _playing, playing, nameof(IsPlaying)))
        {
            Raise(nameof(ButtonText));
            Raise(nameof(IsEnabled));
        }
    }

    private void SetProgress(double progress) => Set(ref _progress, progress, nameof(Progress));

    private void SetError(string? error) => Set(ref _error, error, nameof(ErrorText));
}

/// <summary>
/// The one player and the clips offered for it. One clip plays at a time, and each clip of a
/// track is the same object every time it is asked for, so what is playing stays shown.
/// </summary>
internal sealed class ClipPlayback
{
    private readonly IAudioPlayer _player;
    private readonly Dictionary<(DiscIdentity, int, int, int, string, string), ClipViewModel> _clips = new();
    private ClipViewModel? _current;

    public ClipPlayback(IAudioPlayer player)
    {
        _player = player;
        Sections = new SectionBook(this);
        _player.Moved += (_, _) => _current?.At(_player.Position);
        _player.Ended += (_, _) => Finish(null);
        _player.Failed += (_, reason) => Finish(reason);
    }

    /// <summary>The sections the clips are rated in.</summary>
    public SectionBook Sections { get; }

    /// <summary>The clip of a piece of a split section: that piece and nothing either side.</summary>
    // @spec UI-324
    public ClipViewModel Piece(DiscIdentity disc, ItemView item, TrackStretch piece, IReadOnlyList<ClipSpot> spots)
    {
        var key = (disc, item.TrackNumber!.Value, piece.StartSector, piece.EndSector, string.Join(';', spots), "piece");
        if (_clips.TryGetValue(key, out var known))
        {
            known.Offer(item);
            return known;
        }

        return _clips[key] = new ClipViewModel(this, new Clip(piece.StartSector, piece.EndSector, spots), item);
    }

    /// <summary>The clips of these spots of a track; none where its saved audio is not told.</summary>
    // @spec UI-177
    public IReadOnlyList<ClipViewModel> ClipsFor(DiscIdentity disc, ItemView item, IEnumerable<ClipSpot> spots)
    {
        if (item is not { Audio: { } audio, TrackNumber: { } track })
        {
            return Array.Empty<ClipViewModel>();
        }

        var places = (item.Rebuilt?.Places ?? Array.Empty<RecoveredRegion>())
            .Select(p => new ClipSpot(p.StartSector, p.LengthSectors))
            .ToArray();
        var clips = Clip.Group(spots.Where(s => !places.Contains(s)), audio.LengthSectors)
            .Select(clip => Kept(clip, null, null))
            .ToList();

        // Each rebuilt place is heard on its own, as it was read and as it is now.
        // @spec UI-232
        for (var i = 0; i < places.Length; i++)
        {
            // The audio kept of it as read reaches this far either side.
            var rebuilt = Clip.Group(new[] { places[i] }, audio.LengthSectors, AsReadClips.ContextSectors)[0];
            if (i < item.AsReadFiles.Count && item.AsReadFiles[i] is { Length: > 0 } file)
            {
                // The kept audio starts where the rebuilt clip does.
                var asRead = new Clip(
                    0,
                    rebuilt.ToSector - rebuilt.FromSector,
                    new[] { places[i] with { StartSector = places[i].StartSector - rebuilt.FromSector } });
                clips.Add(Kept(asRead, "As read", file, rebuilt.FromSector));
            }

            clips.Add(Kept(rebuilt, "Rebuilt", null));
        }

        return clips;

        ClipViewModel Kept(Clip clip, string? label, string? file, int offset = 0)
        {
            var key = (disc, track, clip.FromSector, clip.ToSector, string.Join(';', clip.Spots), $"{label} {file}");
            if (_clips.TryGetValue(key, out var known))
            {
                known.Offer(item);
                return known;
            }

            return _clips[key] = new ClipViewModel(this, clip, item, label, file, offset);
        }
    }

    /// <summary>
    /// The kept clips of the attempts that change a place in a stretch of a track: the first such
    /// place as read, and each attempt's own first place there. None where its audio is not told.
    /// </summary>
    // @spec UI-589
    public (ClipViewModel? AsRead, IReadOnlyList<(AttemptView Attempt, ClipViewModel Clip)> Attempts) AttemptClips(
        DiscIdentity disc, ItemView item, TrackStretch stretch)
    {
        var found = new List<(AttemptView, ClipViewModel)>();
        if (item is not { Audio: { } audio, TrackNumber: { } track })
        {
            return (null, found);
        }

        ClipViewModel? asRead = null;
        foreach (var attempt in item.Attempts)
        {
            if (attempt.Places.FirstOrDefault(p => p.Attempt.Length > 0
                    && p.Place.StartSector < stretch.EndSector && p.Place.StartSector + p.Place.LengthSectors > stretch.StartSector) is not { } place)
            {
                continue;
            }

            if (asRead is null && place.AsRead.Length > 0)
            {
                asRead = Kept(place, "As read", place.AsRead);
            }

            found.Add((attempt, Kept(place, AttemptName(attempt.Number), place.Attempt)));
        }

        return (asRead, found);

        ClipViewModel Kept(AttemptPlace place, string label, string file)
        {
            var spot = new ClipSpot(place.Place.StartSector, place.Place.LengthSectors);
            var around = Clip.Group(new[] { spot }, audio.LengthSectors, AsReadClips.ContextSectors)[0];
            var clip = new Clip(0, around.ToSector - around.FromSector, new[] { spot with { StartSector = spot.StartSector - around.FromSector } });
            var key = (disc, track, clip.FromSector, clip.ToSector, string.Join(';', clip.Spots), $"{label} {file}");
            if (_clips.TryGetValue(key, out var known))
            {
                known.Offer(item);
                return known;
            }

            return _clips[key] = new ClipViewModel(this, clip, item, label, file);
        }
    }

    /// <summary>The kept clip of a guessed part as read, the part with five seconds either side. Serves UI-607.</summary>
    public ClipViewModel GuessAsRead(DiscIdentity disc, ItemView item, GuessView guess)
    {
        var length = item.Audio?.LengthSectors ?? guess.Part.EndSector;
        var spot = new ClipSpot(guess.Part.StartSector, guess.Part.LengthSectors);
        var around = Clip.Group(new[] { spot }, length, AsReadClips.ContextSectors)[0];
        var clip = new Clip(0, around.ToSector - around.FromSector, new[] { spot with { StartSector = spot.StartSector - around.FromSector } });
        var key = (disc, item.TrackNumber ?? 0, clip.FromSector, clip.ToSector, string.Join(';', clip.Spots), $"As read {guess.AsRead}");
        if (_clips.TryGetValue(key, out var known))
        {
            known.Offer(item);
            return known;
        }

        return _clips[key] = new ClipViewModel(this, clip, item, "As read", guess.AsRead.Length > 0 ? guess.AsRead : null);
    }

    private static string AttemptName(int number) => number switch
    {
        1 => "Attempt 1 · solved parts",
        2 => "Attempt 2 · solved and filled",
        _ => $"Attempt {number}",
    };

    /// <summary>The one clip of a whole track; none where its saved audio is not told.</summary>
    // @spec UI-272
    public IReadOnlyList<ClipViewModel> WholeTrack(DiscIdentity disc, ItemView item)
    {
        if (item is not { Audio: { } audio, TrackNumber: { } track })
        {
            return Array.Empty<ClipViewModel>();
        }

        var key = (disc, track, 0, audio.LengthSectors, "", "whole");
        if (_clips.TryGetValue(key, out var known))
        {
            known.Offer(item);
            return new[] { known };
        }

        return new[]
        {
            _clips[key] = new ClipViewModel(this, new Clip(0, audio.LengthSectors, Array.Empty<ClipSpot>()), item),
        };
    }

    /// <summary>Plays a clip from its start, or from a share of it, stopping whatever plays; does nothing where there is nothing to play.</summary>
    // @spec UI-179, UI-180
    public void Play(ClipViewModel clip, double share = 0)
    {
        if (clip.DisabledReason is not null || clip.Path is not { } path)
        {
            return;
        }

        Stop();
        _current = clip;
        clip.Started(share);
        _player.Play(path, clip.From + share * (clip.To - clip.From), clip.To);
    }

    // @spec UI-180
    public void Stop()
    {
        if (_current is not null)
        {
            _player.Stop();
            Finish(null);
        }
    }

    // @spec UI-183
    private void Finish(string? error)
    {
        var clip = _current;
        _current = null;
        clip?.Stopped(error);
    }
}
