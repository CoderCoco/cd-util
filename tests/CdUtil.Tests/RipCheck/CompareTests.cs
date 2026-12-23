using System.Diagnostics;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.RipCheck;

public class CompareTests
{
    private static readonly TrackVerdict Differs = new(TrackVerdictKind.Differs);
    private static readonly TrackVerdict CannotCompare = new(TrackVerdictKind.CannotCompare);

    private static TrackVerdict Matches(int rips) => new(TrackVerdictKind.Matches, rips);

    [Fact]
    public void The_plain_crc_of_these_tests_gives_the_published_check_value()
        => Assert.Equal(0xCBF43926u, Brute.Crc(Encoding.ASCII.GetBytes("123456789")));

    // Every shift of the range is planted as an entry of its own; the offsets found show each of
    // the searched checksums equals the plainly computed one. Track 1 loses its first samples and
    // track 3 its last.
    // @spec CHECK-007, CHECK-008, CHECK-009
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task The_checksum_at_every_shift_is_that_of_the_shifted_samples(int track)
    {
        var rig = new Rig();
        var disc = new Disc(32, 1, 23, 13, 25);
        var shifts = Enumerable.Range(-Brute.Margin, 2 * Brute.Margin + 1).ToArray();
        var entries = shifts
            .Select(o => new RipEntry(1, 0, 5880, Enumerable.Repeat(disc.Crc(track, o), 3).ToArray()))
            .ToArray();
        var lookup = disc.Lookup(entries);

        var comparison = await rig.Compare(lookup, track, disc);

        var offsets = lookup.Offsets;
        Assert.Equal(shifts.Length, offsets.Count);
        Assert.All(Enumerable.Range(0, shifts.Length), i => Assert.Equal(shifts[i], offsets[i]));
        Assert.Equal(Matches(shifts.Length), comparison.Verdict);
    }

    // @spec CHECK-007
    [Fact]
    public async Task A_track_shorter_than_the_range_of_shifts_is_still_matched()
    {
        var rig = new Rig();
        var disc = new Disc(0, 2, 30, 4, 30);
        var lookup = disc.Lookup(disc.Entry(2, -4000));

        Assert.Equal(Matches(2), (await rig.Compare(lookup, 2, disc)).Verdict);
        Assert.Equal(-4000, lookup.Offsets[0]);
    }

    // @spec CHECK-009
    [Theory]
    [InlineData(5880)]
    [InlineData(-5880)]
    public async Task A_shift_outside_the_range_is_not_found(int shift)
    {
        var rig = new Rig();
        var disc = new Disc(0, 3, 40, 40, 40);

        var comparison = await rig.Compare(disc.Lookup(disc.Entry(2, shift)), 2, disc);

        Assert.Equal(CannotCompare, comparison.Verdict);
    }

    // @spec CHECK-009
    [Theory]
    [InlineData(230, 30)]
    [InlineData(-230, -30)]
    public async Task Of_several_shifts_that_match_the_nearest_zero_is_taken(int planted, int expected)
    {
        var rig = new Rig();
        var disc = new Disc(0, 4, 40, 40, 40);
        // The audio repeats every 100 samples.
        for (var i = 400; i < disc.Data.Length; i++) disc.Data[i] = disc.Data[i - 400];
        var lookup = disc.Lookup(disc.Entry(1, planted));

        await rig.Compare(lookup, 2, disc);

        Assert.Equal(expected, lookup.Offsets[0]);
    }

    // @spec CHECK-010, CHECK-012
    [Fact]
    public async Task With_the_offset_known_other_shifts_are_not_tried()
    {
        var rig = new Rig();
        var disc = new Disc(0, 5, 40, 40, 40);
        var entry = disc.Entry(4, 12);
        var crcs = entry.TrackCrcs.ToArray();
        crcs[2] = disc.Crc(3, 13);
        var lookup = disc.Lookup(entry with { TrackCrcs = crcs });

        Assert.Equal(Matches(4), (await rig.Compare(lookup, 2, disc)).Verdict);
        Assert.Equal(Differs with { Compared = 4 }, (await rig.Compare(lookup, 3, disc)).Verdict);
        Assert.Equal(12, lookup.Offsets[0]);
    }

    // @spec CHECK-011
    [Fact]
    public async Task A_match_counts_the_rips_of_every_entry_that_has_it_at_its_offset()
    {
        var rig = new Rig();
        var disc = new Disc(0, 6, 40, 40, 40);
        var lookup = disc.Lookup(disc.Entry(4, 12), disc.Entry(3, -700), disc.Entry(50, 12, 2));

        var comparison = await rig.Compare(lookup, 2, disc);

        Assert.Equal(Matches(7), comparison.Verdict);
        Assert.Equal(new[] { 12, -700 }, new[] { lookup.Offsets[0], lookup.Offsets[1] });
        Assert.False(lookup.Offsets.ContainsKey(2));
        // The third entry shows its offset on another track, and then counts there.
        Assert.Equal(Matches(57), (await rig.Compare(lookup, 3, disc)).Verdict);
        Assert.Equal(12, lookup.Offsets[2]);
    }

    // Two pressings of one disc sit at different offsets; the second is still looked for once the
    // first is known.
    // @spec CHECK-009, CHECK-010, CHECK-011
    [Fact]
    public async Task An_entry_whose_offset_is_not_yet_known_is_still_searched_for()
    {
        var rig = new Rig();
        var disc = new Disc(0, 12, 40, 40, 40);
        var lookup = disc.Lookup(disc.Entry(3, -700, 1), disc.Entry(4, 12));

        Assert.Equal(Matches(4), (await rig.Compare(lookup, 1, disc)).Verdict);
        Assert.Equal(Matches(7), (await rig.Compare(lookup, 2, disc)).Verdict);
        Assert.Equal(-700, lookup.Offsets[0]);
    }

    // @spec CHECK-008, CHECK-010
    [Theory]
    [InlineData(6)]
    [InlineData(-27)]
    [InlineData(3696)]
    public async Task The_first_and_last_tracks_match_at_the_offset_another_track_showed(int offset)
    {
        var rig = new Rig();
        var disc = new Disc(0, 13, 40, 40, 45);
        var lookup = disc.Lookup(disc.Entry(44, offset));
        await rig.Compare(lookup, 2, disc);

        Assert.Equal(Matches(44), (await rig.Compare(lookup, 1, disc)).Verdict);
        Assert.Equal(Matches(44), (await rig.Compare(lookup, 3, disc)).Verdict);
    }

    // @spec CHECK-008
    [Fact]
    public async Task A_data_track_after_the_audio_does_not_move_where_the_last_audio_track_is_cut()
    {
        var rig = new Rig();
        var disc = new Disc(0, 14, 40, 40, 45);
        var data = new TocTrack(4, 2, TrackType.Data, 125 + 11_400, 5_000);
        var toc = new TableOfContents(
            new[] { new TocSession(1, 1, 3, 125), new TocSession(2, 4, 4, data.StartSector + data.LengthSectors) },
            disc.Tracks.Append(data).ToArray(), Array.Empty<byte>());
        var lookup = new RipLookup(new RipLookupResult(RipLookupOutcome.Found), toc, new[] { disc.Entry(44, 6) });

        Assert.Equal(Matches(44), (await rig.Compare(lookup, 3, disc)).Verdict);
        Assert.Equal(6, lookup.Offsets[0]);
    }

    // @spec CHECK-012, CHECK-013
    [Fact]
    public async Task A_track_is_said_to_differ_only_once_another_track_has_matched()
    {
        var rig = new Rig();
        var disc = new Disc(0, 7, 40, 40, 40);
        var lookup = disc.Lookup(disc.Entry(4, 0, 1));

        Assert.Equal(CannotCompare, (await rig.Compare(lookup, 1, disc)).Verdict);
        Assert.Equal(Matches(4), (await rig.Compare(lookup, 2, disc)).Verdict);
        Assert.Equal(Differs with { Compared = 4 }, (await rig.Compare(lookup, 1, disc)).Verdict);
    }

    // @spec CHECK-013
    [Theory]
    [InlineData(RipLookupOutcome.NotInDatabase)]
    [InlineData(RipLookupOutcome.NoAnswer)]
    public async Task Without_entries_a_track_cannot_be_compared_and_no_audio_is_read(RipLookupOutcome outcome)
    {
        var rig = new Rig();
        var disc = new Disc(0, 8, 40, 40);

        var comparison = await rig.Compare(new RipLookup(new RipLookupResult(outcome), disc.Toc, Array.Empty<RipEntry>()), 1, disc);

        Assert.Equal(CannotCompare, comparison.Verdict);
        Assert.Equal(0, disc.Reads);
    }

    // @spec CHECK-014
    [Fact]
    public async Task Missing_neighbouring_sectors_give_no_verdict_and_are_named()
    {
        var rig = new Rig();
        var disc = new Disc(100, 9, 40, 40, 40);
        foreach (var sector in Enumerable.Range(100 + 80, 40)) disc.Missing.Add(sector);
        foreach (var sector in new[] { 100 + 30, 100 + 31, 100 + 39 }) disc.Missing.Add(sector);

        var comparison = await rig.Compare(disc.Lookup(disc.Entry(2, 0)), 2, disc);

        Assert.Null(comparison.Verdict);
        Assert.Equal(new[] { new SectorRange(130, 2), new SectorRange(139, 1), new SectorRange(180, 10) }, comparison.Lacking);
        Assert.Equal(0, disc.Reads);
    }

    // @spec CHECK-010, CHECK-014
    [Fact]
    public async Task At_a_known_offset_only_the_sectors_that_offset_needs_are_asked_for()
    {
        var rig = new Rig();
        var disc = new Disc(0, 10, 40, 40, 40);
        var lookup = disc.Lookup(disc.Entry(2, 6));
        await rig.Compare(lookup, 3, disc);
        foreach (var sector in Enumerable.Range(81, 39)) disc.Missing.Add(sector);
        foreach (var sector in Enumerable.Range(0, 40)) disc.Missing.Add(sector);

        var comparison = await rig.Compare(lookup, 2, disc);

        Assert.Equal(Matches(2), comparison.Verdict);
    }

    // @spec CHECK-015
    [Fact]
    public async Task The_shift_of_an_eighty_minute_track_is_searched_within_thirty_seconds()
    {
        var rig = new Rig();
        var disc = new LongDisc();
        var lookup = new RipLookup(new RipLookupResult(RipLookupOutcome.Found), disc.Toc,
            new[] { new RipEntry(1, 0, 5880, new uint[] { 0x12345678 }) });
        var watch = Stopwatch.StartNew();

        var comparison = await rig.Compare(lookup, 1, disc);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());
        Assert.Equal(CannotCompare, comparison.Verdict);
        // One pass: between them the shifts reach every sector.
        Assert.Equal(360_000, disc.SectorsRead);
    }

    /// <summary>80 minutes of one block of noise over and over, made as it is read.</summary>
    private sealed class LongDisc : IDiscAudio
    {
        private readonly byte[] _block = new byte[64 * 2352];

        public LongDisc() => new Random(11).NextBytes(_block);

        public int SectorsRead { get; private set; }

        public TableOfContents Toc => new(
            new[] { new TocSession(1, 1, 1, 360_000) },
            new[] { new TocTrack(1, 1, TrackType.Audio, 0, 360_000) }, Array.Empty<byte>());

        public bool Has(int sector) => sector is >= 0 and < 360_000;

        public void Read(int startSector, int sectorCount, Span<byte> into)
        {
            SectorsRead += sectorCount;
            for (var i = 0; i < sectorCount; i++)
                _block.AsSpan((startSector + i) % 64 * 2352, 2352).CopyTo(into.Slice(i * 2352));
        }
    }
}
