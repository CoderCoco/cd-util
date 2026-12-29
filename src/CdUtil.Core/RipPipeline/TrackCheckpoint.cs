using System.Text.Json;
using System.Text.Json.Serialization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>The content of a track's checkpoint file.</summary>
internal sealed class TrackCheckpoint
{
    // @spec DATA-001
    [JsonPropertyName(DataVersions.DataVersion.PropertyName)]
    public int SchemaVersion { get; set; } = DataVersions.DataVersion.Current;

    /// <summary>What this build does not know, written back as it was.</summary>
    // @spec DATA-003
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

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

    /// <summary>Where in the track the rounds' reads of spots have stalled the drive, once for each stall.</summary>
    public List<int> StallSectors { get; set; } = new();

    /// <summary>Spots the second read found, waiting to be settled in the rounds.</summary>
    public List<Spot> Spots { get; set; } = new();

    /// <summary>The second read has nothing left to do.</summary>
    /// <summary>Audio left unread after slow failures, as start and end sectors: it is not retried at the end.</summary>
    public List<int[]> Slow { get; set; } = new();

    public bool SecondDone { get; set; }

    /// <summary>Audio the person jumped over, as start and end sectors: no read asks for it again.</summary>
    public List<int[]> Passed { get; set; } = new();

    /// <summary>The person skipped the rest of the track.</summary>
    public bool Skipped { get; set; }

    /// <summary>The parts the second read covers, as start and end sectors; null until it starts.</summary>
    public List<int[]>? SecondRanges { get; set; }

    /// <summary>Stored audio has changed since the track's files were last made.</summary>
    public bool Changed { get; set; }

    /// <summary>A spot has settled or been voted since the track was last compared.</summary>
    public bool Settled { get; set; }

    /// <summary>Disc repair has put the track right.</summary>
    public bool Repaired { get; set; }

    /// <summary>
    /// A checkpoint that has both reads done and only the given-up parts left to settle, in chunks,
    /// each a spot that is held to no limit on stalls meant for a whole disc.
    /// </summary>
    public static TrackCheckpoint ForDeepRead(int sectors, IReadOnlyList<FlaggedRegion> regions)
    {
        const int Chunk = 26;
        var parts = new List<(int Start, int End)>();
        foreach (var r in regions.Where(r => r.Stalled).OrderBy(r => r.StartSector))
        {
            var end = Math.Min(sectors, r.StartSector + r.LengthSectors);
            if (parts.Count > 0 && r.StartSector <= parts[^1].End)
                parts[^1] = (parts[^1].Start, Math.Max(parts[^1].End, end));
            else parts.Add((r.StartSector, end));
        }

        var spots = new List<Spot>();
        foreach (var (start, end) in parts)
            for (var at = start; at < end; at += Chunk)
            {
                var length = Math.Min(Chunk, end - at);
                spots.Add(new Spot { Start = at, Length = length, ChunkStart = at, ChunkLength = length, Differed = true, Deep = true });
            }

        return new TrackCheckpoint
        {
            Pass = ReadPass.Second,
            NextSector = sectors,
            AnyRead = true,
            SecondDone = true,
            SecondRanges = new List<int[]>(),
            // A region the parts cover is settled, or flagged again, by this read.
            Regions = regions.Where(r => !parts.Any(p => r.StartSector >= p.Start && r.StartSector + r.LengthSectors <= p.End)).ToList(),
            Spots = spots,
        };
    }

    // @spec RIP-045
    public void AddRegion(FlaggedRegionKind kind, int start, int length, bool skipped, bool stalled = false)
    {
        if (length <= 0) return;
        if (Regions.Count > 0)
        {
            var last = Regions[^1];
            // Verification regions stay one per chunk; silence and skipped audio run together.
            if (last.Kind == kind && last.SkippedForDrops == skipped && last.Stalled == stalled && last.StartSector + last.LengthSectors == start
                && (skipped || kind == FlaggedRegionKind.Unreadable))
            {
                Regions[^1] = last with { LengthSectors = last.LengthSectors + length };
                return;
            }
        }
        Regions.Add(new FlaggedRegion(kind, start, length, skipped, Stalled: stalled));
    }

    /// <summary>Records a disagreement region whose audio was built by vote over so many reads.</summary>
    // @spec RIP-164
    public void AddVotedRegion(int start, int length, int votedReads, bool stalled = false)
        => Regions.Add(new FlaggedRegion(FlaggedRegionKind.Disagreement, start, length, SkippedForDrops: false, votedReads, stalled));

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
        if (Pass == ReadPass.Second) Spots.RemoveAll(s => s.Start >= NextSector);
    }
}

/// <summary>A piece of a track whose reads have not agreed. The reads themselves are in a file beside the audio.</summary>
internal sealed class Spot
{
    /// <summary>The piece compared, within the track.</summary>
    public int Start { get; set; }
    public int Length { get; set; }

    /// <summary>The chunk it is part of.</summary>
    public int ChunkStart { get; set; }
    public int ChunkLength { get; set; }

    /// <summary>Identical reads needed to settle it.</summary>
    public int Needed { get; set; } = 2;

    /// <summary>Re-reads made.</summary>
    public int Tries { get; set; }

    /// <summary>Some read has differed from what is stored.</summary>
    public bool Differed { get; set; }

    /// <summary>Unreadable answers since it was last read.</summary>
    public int Unread { get; set; }

    /// <summary>A slow failure has left it one more attempt.</summary>
    public bool OneMore { get; set; }

    public bool RetryReported { get; set; }

    /// <summary>A read of it dropped the drive or failed slowly: it waits until the other spots are done.</summary>
    public bool SetAside { get; set; }

    /// <summary>A read of it, or of the audio around it, has failed: it is read alone from then on.</summary>
    public bool NoRunUp { get; set; }

    /// <summary>Reads of it, or around it, that stalled the drive.</summary>
    public int Stalls { get; set; }

    /// <summary>Asked for by hand: it is read past the limits on stalls.</summary>
    public bool Deep { get; set; }
}
