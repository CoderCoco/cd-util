using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The section's playhead: placing it, and playing from it.</summary>
public sealed partial class SectionViewModel
{
    /// <summary>With less than this left, half a second, playing starts over.</summary>
    private const int NothingLeft = SectorsPerSecond / 2;

    private bool _playing;
    private bool _scrubbing;
    private string? _piecesText;

    /// <summary>Whether anything of the section is playing: its clip, a piece, or it as it was read.</summary>
    // @spec UI-458
    public bool IsPlaying => _playing;

    /// <summary>What the play button is called where it cannot be seen: "Play 2:37 – 2:50 · 6 spots".</summary>
    // @spec UI-467
    public string PlayLabel => $"{(_playing ? "Pause" : "Play")} {Text}";

    /// <summary>"In 4 pieces · 3 rated"; null while the section is whole.</summary>
    // @spec UI-456, UI-470
    public string? PiecesText => _piecesText;

    /// <summary>The play button was pressed.</summary>
    // @spec UI-453, UI-454
    public void TogglePlay()
    {
        if (Sounding is { } clip)
        {
            clip.Toggle();
        }
        else
        {
            PlayFromPlayhead(Clip);
        }
    }

    // @spec UI-453, UI-454
    internal void TogglePlay(PieceViewModel piece)
    {
        if (piece.Clip.IsPlaying)
        {
            piece.Clip.Toggle();
        }
        else
        {
            PlayFromPlayhead(piece.Clip);
        }
    }

    /// <summary>The playhead is being dragged over this share of the bar; what plays is not moved yet.</summary>
    // @spec UI-452
    public void DragPlayhead(double position)
    {
        _scrubbing = true;
        MovePlayhead(SectorAt(position));
    }

    /// <summary>The playhead was let go.</summary>
    // @spec UI-452
    public void DropPlayhead()
    {
        if (!_scrubbing)
        {
            return;
        }

        _scrubbing = false;
        if (Sounding is not { } sounding)
        {
            return;
        }

        var clip = sounding == Clip || sounding == _asRead ? sounding
            : _pieces.FirstOrDefault(p => p.StartSector <= _playhead && _playhead < p.StartSector + p.LengthSectors)?.Clip ?? Clip;
        if (_playhead + NothingLeft > HeardOf(clip).EndSector)
        {
            sounding.Toggle();
        }
        else
        {
            PlayFromPlayhead(clip);
        }
    }

    /// <summary>Drags the playhead by so many seconds, from the start where it has not been placed.</summary>
    // @spec UI-455
    public void StepPlayhead(int seconds) =>
        DragPlayhead(ShareOf((_playhead ?? _shown.StartSector) + seconds * SectorsPerSecond));

    /// <summary>Drags a divider by so many seconds.</summary>
    // @spec UI-455
    public void StepDivider(DividerViewModel divider, int seconds) =>
        DragDivider(divider, ShareOf(divider.Sector + seconds * SectorsPerSecond));

    private ClipViewModel? Sounding => _heard.FirstOrDefault(c => c.IsPlaying);

    /// <summary>What a clip plays, in sectors within the track.</summary>
    private TrackStretch HeardOf(ClipViewModel clip) =>
        // Audio kept as it was read starts where the rebuilt clip does.
        (clip == _asRead ? Clip : clip).Heard;

    private void PlayFromPlayhead(ClipViewModel clip)
    {
        var heard = HeardOf(clip);
        clip.PlayFrom(_playhead is { } at && at > heard.StartSector && at + NothingLeft <= heard.EndSector
            ? (double)(at - heard.StartSector) / heard.LengthSectors
            : 0);
    }

    private void MovePlayhead(int sector)
    {
        _playhead = Math.Clamp(sector, _shown.StartSector, _shown.EndSector);
        Raise(nameof(Playhead));
        Raise(nameof(PositionText));
        Raise(nameof(CanSplitAtPlayhead));
    }

    private void TakePlaying()
    {
        if (Set(ref _playing, Sounding is not null, nameof(IsPlaying)))
        {
            Raise(nameof(PlayLabel));
        }

        foreach (var piece in _pieces)
        {
            piece.SayPlaying();
        }
    }

    private void TakePiecesText() => Set(
        ref _piecesText,
        IsSplit
            ? string.Create(CultureInfo.InvariantCulture, $"In {_pieces.Count} pieces · {_pieces.Count(p => p.Rating is not null)} rated")
            : null,
        nameof(PiecesText));
}

public sealed partial class PieceViewModel
{
    /// <summary>What the piece's play button is called where it cannot be seen: "Play 2:51 – 2:55".</summary>
    // @spec UI-467
    public string PlayLabel => $"{(Clip.IsPlaying ? "Pause" : "Play")} {TimesText}";

    /// <summary>The piece's play button was pressed.</summary>
    // @spec UI-453, UI-454
    public void TogglePlay() => _section.TogglePlay(this);

    internal void SayPlaying() => Raise(nameof(PlayLabel));
}
