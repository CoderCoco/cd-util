using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>
/// Asking for a damaged disc to be cleaned: once, and early where the first read is struggling.
/// What was damaged is read afresh when the disc is back, and the better read of each track is kept.
/// </summary>
public sealed partial class AudioRipPipeline
{
    private const string Before = ".before";
    private const int StrugglingPlaces = 3;
    private const int StrugglingSectors = 750;
    private const int StrugglingDrops = 3;

    /// <summary>Whether a damaged disc is asked to be cleaned.</summary>
    public bool AsksToClean { get; init; }

    private static bool Lost(FlaggedRegion region) => region.Kind == FlaggedRegionKind.Unreadable || region.SkippedForDrops;

    private static int LostSectors(TrackCheckpoint checkpoint) => checkpoint.Regions.Where(Lost).Sum(r => r.LengthSectors);

    private static bool PassedOver(TrackCheckpoint checkpoint) => checkpoint.Skipped || checkpoint.Passed.Count > 0;

    /// <summary>The tracks that would not read, and those that differ while others match.</summary>
    // @spec RIP-218
    private (List<int> Unreadable, List<int> Differing) Damage(DiscIdentity disc)
    {
        // @spec RIP-298
        var items = AudioItems(disc)
            .Where(i => !i.Skipped && !(LoadCheckpoint(disc, StatePath(disc, i.TrackNumber!.Value)) is { } c && PassedOver(c)))
            .ToList();
        var unreadable = items.Where(i => i.State == ItemState.Unreadable
                || (LoadCheckpoint(disc, StatePath(disc, i.TrackNumber!.Value))?.Regions ?? i.FlaggedRegions.ToList()).Any(Lost))
            .Select(i => i.TrackNumber!.Value).ToList();
        var differing = items.Any(i => i.Verdict is { Kind: TrackVerdictKind.Matches })
            ? items.Where(i => i.Verdict is { Kind: TrackVerdictKind.Differs }).Select(i => i.TrackNumber!.Value).ToList()
            : new List<int>();
        return (unreadable, differing);
    }

    // @spec RIP-222
    public async Task<CleaningAsk> SetAsideToCleanAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        var (unreadable, differing) = Damage(disc);
        var ask = new CleaningAsk(Answered: true, unreadable, differing);
        await _record.UpdateAsync(disc, e => e with { Cleaning = ask }, cancellationToken);

        foreach (var track in unreadable.Union(differing))
        {
            var state = StatePath(disc, track);
            if (LoadCheckpoint(disc, state) is not { } checkpoint) continue;
            var item = AudioItems(disc).First(i => i.TrackNumber == track);
            var pcm = PcmPath(disc, track);

            // A first read not finished is simply begun again.
            var whole = item.State is not (ItemState.Pending or ItemState.Reading) || checkpoint.Pass == ReadPass.Second;
            if (whole && _fs.FileExists(pcm))
            {
                CopyFile(pcm, pcm + Before);
                _fs.MoveFile(state, state + Before, replace: true);
            }
            else
            {
                _fs.DeleteFile(state);
            }

            await UpdateItemAsync(disc, track, i => i with { Verdict = null }, cancellationToken);
        }

        return ask;
    }

    private void CopyFile(string from, string to)
    {
        using var input = _fs.OpenRead(from);
        using var output = _fs.OpenWrite(to, WriteMode.Create);
        input.CopyTo(output);
    }

    /// <summary>Lets go of what a track was before the disc was cleaned.</summary>
    private void DeleteBefore(DiscIdentity disc, int track)
    {
        DeleteIfExists(StatePath(disc, track) + Before);
        DeleteIfExists(PcmPath(disc, track) + Before);
    }
}
