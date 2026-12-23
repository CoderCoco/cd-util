using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

public sealed partial class MainViewModel
{
    private LastDiscViewModel? _lastDisc;

    /// <summary>
    /// The disc that left the drive last, to show until another goes in; null while a disc is in
    /// the drive or there is none to show.
    /// </summary>
    // @spec UI-370
    public LastDiscViewModel? LastDisc => _lastDisc;

    // @spec UI-370, UI-375
    private void UpdateLastDisc(SessionView view)
    {
        if (view.LastDisc is not { } last)
        {
            Set(ref _lastDisc, null, nameof(LastDisc));
        }
        else if (_lastDisc?.Disc.Disc == last.Entry.Disc)
        {
            _lastDisc.Update(last, view.Run);
        }
        else
        {
            Set(ref _lastDisc, new LastDiscViewModel(last, view.Run, _playback), nameof(LastDisc));
        }
    }
}
