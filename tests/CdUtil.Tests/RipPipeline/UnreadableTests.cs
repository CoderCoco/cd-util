using CdUtil.Core.Contracts;
using CdUtil.Tests.RipPipeline.Fakes;
using static CdUtil.Tests.RipPipeline.RipRig;

namespace CdUtil.Tests.RipPipeline;

/// <summary>Unreadable chunks, the read from elsewhere, and flagged regions.</summary>
public class UnreadableTests
{
    private const int Bad = 2620;
    private const int BadChunk = 2600;

    private static bool IsChunk(AudioRead r) => r.Start == BadChunk && r.Count == Chunk;

    /// <summary>Makes reads of audio already behind the bad chunk unreadable, up to a number of them.</summary>
    private static void FailReadsElsewhere(RipRig rig, int howMany)
    {
        var armed = false;
        var failed = 0;
        rig.Drive.Intercept = (start, count) =>
        {
            if (start <= Bad && Bad < start + count)
            {
                armed = true;
                return null;
            }
            if (!armed || start + count > BadChunk || failed >= howMany) return null;
            failed++;
            return DriveFailureKind.Unreadable;
        };
    }

    // @spec RIP-012
    [Fact]
    public async Task Produces_files_for_a_track_with_any_readable_sector_however_much_is_flagged()
    {
        var rig = new RipRig().Insert(verify: false, 52, 52);
        var bad = Enumerable.Range(52, 51).ToArray();
        foreach (var s in bad) rig.Drive.FailSector(s, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(ItemState.Placed, rig.ItemOf(2).State);
        Assert.Equal(Truth(52, 52, bad), rig.Audio(2));
        Assert.True(rig.Library.Files.ContainsKey((2, AudioFormat.Mp3)));
    }

    // @spec RIP-013
    [Fact]
    public async Task Marks_a_track_with_no_readable_sector_unreadable_and_produces_nothing()
    {
        var rig = new RipRig().Insert(verify: true, 1300, 52);
        foreach (var s in Enumerable.Range(1300, 52)) rig.Drive.FailSector(s, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(ItemState.Unreadable, rig.ItemOf(2).State);
        Assert.DoesNotContain(rig.Library.Attempts, a => a.Track == 2);
        Assert.False(rig.Fs.FileExists(Pcm(2)));
        Assert.False(rig.Fs.FileExists(State(2)));
    }

    // @spec RIP-040
    [Fact]
    public async Task Retries_an_unreadable_chunk_up_to_8_times_reading_elsewhere_in_between()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        // Two in the first read, then the read again and its 8 retries.
        var attempts = rig.Drive.Reads.Where(r => IsChunk(r)).ToList();
        Assert.Equal(11, attempts.Count);
        for (var i = 1; i < attempts.Count; i++)
            Assert.Contains(rig.Drive.Reads, r => r.Seq > attempts[i - 1].Seq && r.Seq < attempts[i].Seq && !r.Overlaps(BadChunk, Chunk));
    }

    // @spec RIP-041
    [Fact]
    public async Task Reads_a_stubborn_chunk_one_sector_at_a_time_with_2_attempts_each()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        var lastChunkAttempt = rig.Drive.Reads.Last(r => IsChunk(r));
        var singles = rig.Drive.Reads.Where(r => r.Seq > lastChunkAttempt.Seq && r.Count == 1 && r.Overlaps(BadChunk, Chunk)).ToList();
        Assert.Equal(Enumerable.Range(BadChunk, 26), singles.Select(r => r.Start).Distinct().OrderBy(s => s));
        Assert.Equal(2, singles.Count(r => r.Start == Bad));
        Assert.Equal(27, singles.Count);
    }

    // @spec RIP-042
    [Fact]
    public async Task Stores_one_sector_of_silence_for_a_sector_that_stays_unreadable()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        Assert.Equal(Truth(0, 3900, Bad), rig.Audio(1));
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, Bad, 1, false), Assert.Single(rig.Regions(1)));
    }

    // @spec RIP-043
    [Fact]
    public async Task Reads_between_retries_from_audio_already_read_successfully()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        var attempts = rig.Drive.Reads.Where(r => IsChunk(r)).ToList();
        // Between the first read's two attempts; by the time of the later retries the whole disc has been read.
        var between = rig.Drive.Reads.Where(r => r.Seq > attempts[0].Seq && r.Seq < attempts[1].Seq && !IsChunk(r)).ToList();
        Assert.NotEmpty(between);
        Assert.All(between, r => Assert.True(r.End <= BadChunk, $"read {r.Start}..{r.End} had not been read before"));
    }

    // @spec RIP-044
    [Fact]
    public async Task Treats_a_drop_on_the_read_from_elsewhere_as_a_drop()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 8);
        var armed = false;
        var dropped = false;
        rig.Drive.Intercept = (start, count) =>
        {
            if (start <= Bad && Bad < start + count) { armed = true; return null; }
            if (!armed || dropped) return null;
            dropped = true;
            return DriveFailureKind.DriveGone;
        };

        await rig.ReadToEnd();

        Assert.Single(rig.Guard.Waits);
        Assert.Empty(rig.Regions(1));
        // The 8th retry is still a whole-chunk read, so the dropped attempt was not counted.
        Assert.DoesNotContain(rig.Drive.Reads, r => r.Count == 1 && r.Covers(Bad));
        Assert.Equal(Truth(0, 3900), rig.Audio(1));
    }

    // @spec RIP-047
    [Fact]
    public async Task Tries_another_part_of_the_disc_when_the_read_from_elsewhere_is_unreadable()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 1);
        FailReadsElsewhere(rig, howMany: 2);

        await rig.ReadToEnd();

        var attempts = rig.Drive.Reads.Where(r => IsChunk(r)).ToList();
        var between = rig.Drive.Reads.Where(r => r.Seq > attempts[0].Seq && r.Seq < attempts[1].Seq).ToList();
        Assert.True(between.Count >= 3);
        Assert.Equal(3, between.Take(3).Select(r => r.Start).Distinct().Count());
        Assert.Null(between[2].Failure);
        Assert.Empty(rig.Guard.Waits);
    }

    // @spec RIP-048
    [Fact]
    public async Task Treats_3_unreadable_places_elsewhere_as_a_drop_that_does_not_count_as_a_retry()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable, toRead: 8);
        FailReadsElsewhere(rig, howMany: 3);
        var readsElsewhereAtDrop = -1;
        rig.Guard.OnWait = () => readsElsewhereAtDrop = rig.Drive.Reads.Count(r => r.Failure is not null && !IsChunk(r));

        await rig.ReadToEnd();

        Assert.Equal(3, readsElsewhereAtDrop);
        Assert.Single(rig.Guard.Waits);
        Assert.Empty(rig.Regions(1));
        Assert.DoesNotContain(rig.Drive.Reads, r => r.Count == 1 && r.Covers(Bad));
        Assert.Equal(Truth(0, 3900), rig.Audio(1));
    }

    // @spec RIP-048
    [Fact]
    public async Task Counts_each_such_drop_toward_skipping_the_position_being_retried()
    {
        var rig = new RipRig().Insert(verify: false, 3900);
        rig.Drive.FailSector(Bad, DriveFailureKind.Unreadable);
        FailReadsElsewhere(rig, howMany: 9);

        await rig.ReadToEnd();

        Assert.Equal(3, rig.Guard.Waits.Count);
        Assert.Equal(new FlaggedRegion(FlaggedRegionKind.Unreadable, BadChunk, 75, true, Stalled: true), Assert.Single(rig.Regions(1)));
    }

    // @spec RIP-045
    [Fact]
    public async Task Records_each_regions_kind_offset_within_the_track_length_and_skip_mark()
    {
        var rig = new RipRig().Insert(verify: false, 1300, 1300);
        rig.Drive.FailSector(1300 + 620, DriveFailureKind.Unreadable);
        rig.Drive.FailSector(1300 + 621, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        var regions = rig.Regions(2);
        Assert.All(regions, r => Assert.Equal(FlaggedRegionKind.Unreadable, r.Kind));
        Assert.All(regions, r => Assert.False(r.SkippedForDrops));
        Assert.Equal(620, regions.Min(r => r.StartSector));
        Assert.Equal(2, regions.Sum(r => r.LengthSectors));
    }

    // @spec RIP-046
    [Fact]
    public async Task Marks_a_track_with_a_region_flagged()
    {
        var rig = new RipRig().Insert(verify: false, 1300, 1300);
        rig.Drive.FailSector(1300 + 620, DriveFailureKind.Unreadable);

        await rig.ReadToEnd();

        var flagged = Assert.Single(rig.Events.Of("Flagged"));
        Assert.Equal(new ItemRef(Disc, PartKind.AudioTracks, 2, null), flagged.Data);
        Assert.NotEmpty(rig.Regions(2));
        Assert.Empty(rig.Regions(1));
    }
}
