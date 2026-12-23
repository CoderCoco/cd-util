using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

// The one Needs a name card that is open to its disc details.
public sealed partial class MainViewModel
{
    private DiscDetailsViewModel? _discDetails;

    /// <summary>The details of the open card; null when no card is open.</summary>
    public DiscDetailsViewModel? DiscDetails => _discDetails;

    /// <summary>Opens a card's details, or closes them when they are the ones open.</summary>
    // @spec UI-340
    public async Task ToggleDiscDetailsAsync(NeedsNameEntry entry)
    {
        if (_discDetails?.Disc == entry.Disc)
        {
            ShowDiscDetails(null);
            return;
        }

        if (entry.Part != PartKind.AudioTracks
            || await _session.GetDiscRecordAsync(entry.Disc, CancellationToken.None) is not { } record
            || record.Description.TableOfContents.Value is null)
        {
            return;
        }

        var details = new DiscDetailsViewModel(_session, _shell, entry.Disc);
        details.Update(record);
        ShowDiscDetails(details);
    }

    private void ShowDiscDetails(DiscDetailsViewModel? details) => Set(ref _discDetails, details, nameof(DiscDetails));

    private async Task RefreshDiscDetailsAsync()
    {
        if (_discDetails is not { } open)
        {
            return;
        }

        if (!_needsName.Any(e => e.Disc == open.Disc && e.Part == PartKind.AudioTracks))
        {
            ShowDiscDetails(null);
            return;
        }

        await open.RefreshAsync();
    }
}
