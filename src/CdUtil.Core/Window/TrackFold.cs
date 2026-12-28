using System.Collections.ObjectModel;
using System.Globalization;

namespace CdUtil.Core.Window;

/// <summary>
/// Whether a track's block is open, and how far its sections are shown. A badly damaged track has
/// well over a hundred, so players are given only as they are asked for.
/// </summary>
public sealed class TrackFold : ViewModelBase
{
    private const int Page = 10;

    private readonly ObservableCollection<SectionViewModel> _players = new();
    private IReadOnlyList<SectionViewModel> _all = Array.Empty<SectionViewModel>();
    private bool _open;
    private int _shown = Page;

    // @spec UI-632
    public bool IsOpen => _open;

    /// <summary>The sections shown: none while folded.</summary>
    // @spec UI-633
    public IReadOnlyList<SectionViewModel> Players => _players;

    /// <summary>The words of the button that shows more; null where there is no more, or the block is folded.</summary>
    public string? MoreText => _open ? MoreOf(_all) : null;

    public void Toggle()
    {
        _open = !_open;
        Raise(nameof(IsOpen));
        Show();
    }

    // @spec UI-633
    public void ShowMore()
    {
        _shown += Page;
        Show();
    }

    /// <summary>Takes the track's sections as they now stand.</summary>
    // @spec UI-634
    internal void Take(IReadOnlyList<SectionViewModel> sections)
    {
        if (!_all.SequenceEqual(sections))
        {
            _all = sections;
            Show();
        }
    }

    /// <summary>As many of these sections as have been asked for.</summary>
    internal IReadOnlyList<SectionViewModel> First(IReadOnlyList<SectionViewModel> sections) =>
        sections.Count <= _shown ? sections : sections.Take(_shown).ToArray();

    internal string? MoreOf(IReadOnlyList<SectionViewModel> sections) => More(sections.Count - _shown);

    internal static string? More(int left) =>
        left > 0 ? string.Create(CultureInfo.InvariantCulture, $"Show more ({left} left)") : null;

    private void Show()
    {
        var wanted = _open ? Math.Min(_shown, _all.Count) : 0;
        while (_players.Count > wanted)
        {
            _players.RemoveAt(_players.Count - 1);
        }

        for (var i = 0; i < wanted; i++)
        {
            if (i == _players.Count)
            {
                _players.Add(_all[i]);
            }
            else if (!ReferenceEquals(_players[i], _all[i]))
            {
                _players[i] = _all[i];
            }
        }

        Raise(nameof(MoreText));
    }
}
