namespace CdUtil.Core.Window;

/// <summary>
/// Where the disc map's mark is between the sectors it is given: on its way to the latest, which
/// it reaches after as long as that one took to arrive. Times are from any fixed start.
/// </summary>
// @spec UI-227, UI-228
public sealed class MarkGlide
{
    private const int LongestMove = 750;
    private static readonly TimeSpan LongestTime = TimeSpan.FromMilliseconds(500);

    private int? _to;
    private double _from;
    private TimeSpan _began;
    private TimeSpan _takes;

    public void MoveTo(int? sector, TimeSpan now)
    {
        if (sector == _to)
        {
            return;
        }

        if (sector is { } next && _to is { } last && next > last && next - last <= LongestMove)
        {
            var since = now - _began;
            _from = At(now)!.Value;
            _takes = since < LongestTime ? since : LongestTime;
        }
        else
        {
            _takes = TimeSpan.Zero;
        }

        _to = sector;
        _began = now;
    }

    public double? At(TimeSpan now) =>
        _to is not { } to ? null
        : Moving(now) ? _from + (to - _from) * ((now - _began) / _takes)
        : to;

    public bool Moving(TimeSpan now) => _to is not null && now - _began < _takes;
}
