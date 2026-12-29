using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

public sealed partial class MainViewModel
{
    // Typed and not saved, for as long as the app runs.
    private readonly Dictionary<DiscIdentity, IReadOnlyList<SongDraft>> _songDrafts = new();

    /// <summary>The disc's songs to be edited; null when the disc has no name to edit them under.</summary>
    // @spec UI-661
    public async Task<EditSongsViewModel?> OpenSongEditorAsync(DiscIdentity disc)
    {
        var record = await _session.GetDiscRecordAsync(disc, CancellationToken.None);
        var applied = record?.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioTracks)?.Naming.AppliedResult;
        return applied is null ? null : new EditSongsViewModel(_session, disc, applied, _songDrafts);
    }
}
