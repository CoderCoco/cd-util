using System.Text.Json.Serialization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>The content of a track's checkpoint file.</summary>
internal sealed class TrackCheckpoint
{
    public ReadPass Pass { get; set; } = ReadPass.First;

    /// <summary>The next sector to read, counted from the start of the track.</summary>
    public int NextSector { get; set; }

    public List<FlaggedRegion> Regions { get; set; } = new();

    /// <summary>Chunks the first pass got only after they were reported unreadable.</summary>
    public List<HardToReadRegion> HardRegions { get; set; } = new();

    /// <summary>Drops per 10-second stretch of the disc.</summary>
    public Dictionary<int, int> DropCounts { get; set; } = new();

    /// <summary>The read speed level in force.</summary>
    public ReadSpeedLevel SpeedLevel { get; set; }

    /// <summary>
    /// Read only: a checkpoint may say just that the speed was lowered, to 4x. Never written.
    /// </summary>
    // @spec RIP-060
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SpeedReduced
    {
        get => null;
        set
        {
            if (value == true) SpeedLevel = ReadSpeedLevel.Four;
        }
    }

    /// <summary>Sectors the last skip for repeated drops asked for; 0 once 10 seconds have been read cleanly.</summary>
    public int LastSkip { get; set; }

    public int CleanSectors { get; set; }

    /// <summary>Chunks given up in a row after slow failures; skipped audio counts as one.</summary>
    public int SlowGivenUp { get; set; }

    /// <summary>Sectors the last skip for slow failures asked for; 0 once 10 seconds have passed without one.</summary>
    public int SlowSkip { get; set; }

    /// <summary>Sectors passed with no slow failure since that skip.</summary>
    public int SlowPassed { get; set; }

    public bool AnyRead { get; set; }

    // @spec RIP-045
    public void AddRegion(FlaggedRegionKind kind, int start, int length, bool skipped)
    {
        if (length <= 0) return;
        if (Regions.Count > 0)
        {
            var last = Regions[^1];
            // Verification regions stay one per chunk; silence and skipped audio run together.
            if (last.Kind == kind && last.SkippedForDrops == skipped && last.StartSector + last.LengthSectors == start
                && (skipped || kind == FlaggedRegionKind.Unreadable))
            {
                Regions[^1] = last with { LengthSectors = last.LengthSectors + length };
                return;
            }
        }
        Regions.Add(new FlaggedRegion(kind, start, length, skipped));
    }

    /// <summary>Records a disagreement region whose audio was built by vote over so many reads.</summary>
    // @spec RIP-164
    public void AddVotedRegion(int start, int length, int votedReads)
        => Regions.Add(new FlaggedRegion(FlaggedRegionKind.Disagreement, start, length, SkippedForDrops: false, votedReads));

    public void AddHardRegion(int start, int length)
    {
        var region = new HardToReadRegion(start, length);
        if (!HardRegions.Contains(region)) HardRegions.Add(region);
    }

    public bool OverlapsHardRegion(int start, int length)
        => HardRegions.Any(r => r.StartSector < start + length && start < r.StartSector + r.LengthSectors);

    public bool IsSilent(int sector) => Regions.Any(r =>
        r.Kind == FlaggedRegionKind.Unreadable && sector >= r.StartSector && sector < r.StartSector + r.LengthSectors);

    /// <summary>Takes one sector out of the unreadable regions.</summary>
    public void RemoveSilence(int sector)
    {
        var index = Regions.FindIndex(r =>
            r.Kind == FlaggedRegionKind.Unreadable && sector >= r.StartSector && sector < r.StartSector + r.LengthSectors);
        if (index < 0) return;
        var region = Regions[index];
        Regions.RemoveAt(index);
        var after = region.StartSector + region.LengthSectors - sector - 1;
        if (after > 0) Regions.Insert(index, region with { StartSector = sector + 1, LengthSectors = after });
        var before = sector - region.StartSector;
        if (before > 0) Regions.Insert(index, region with { LengthSectors = before });
    }

    /// <summary>
    /// Forgets what was recorded at or after the next sector to read, since those sectors are read again.
    /// In the second pass the first pass's silence stays.
    /// </summary>
    public void ForgetFromNextSector()
    {
        var kept = new List<FlaggedRegion>();
        foreach (var r in Regions)
        {
            if ((Pass == ReadPass.Second && r.Kind == FlaggedRegionKind.Unreadable) || r.StartSector + r.LengthSectors <= NextSector)
                kept.Add(r);
            else if (r.StartSector < NextSector)
                kept.Add(r with { LengthSectors = NextSector - r.StartSector });
        }
        Regions = kept;
    }
}
