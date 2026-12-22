using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

public class SpaceTests : LibraryTestBase
{
    private static readonly PartKind[] Tracks = { PartKind.AudioTracks };
    private static readonly PartKind[] Files = { PartKind.AudioFiles };
    private static readonly PartKind[] Both = { PartKind.AudioTracks, PartKind.AudioFiles };

    private Task<RoomCheck> Check(DiscDescription description, PartKind[] parts, SaveFolder? save = null) =>
        Sut.CheckRoomAsync(save ?? Save, description, parts, OutputFormats.Both, CancellationToken.None);

    // Ten 3-minute audio tracks: 30 minutes, 135,000 sectors.
    private const long CdAudioBytes = 135_000L * SectorBytes;

    private static void AssertCdEstimate(long needed) =>
        Assert.Equal(CdAudioBytes + (30 * 2_400_000) + (50 * Mb), needed);

    private static readonly (string, long)[] MixedFiles =
    {
        (@"music\", 0),
        (@"music\one.mp3", 300_000_000),
        (@"music\two.flac", 200_000_000),
        (@"music\three.ogg", 100_000_000),
        (@"music\cover.jpg", 90_000_000),
        (@"readme.txt", 70_000_000),
    };

    private static void AssertFilesEstimate(long needed) =>
        Assert.Equal(600_000_000 + (50 * Mb), needed);

    // @spec LIB-060
    [Fact]
    public async Task Estimates_an_audio_cd_as_uncompressed_audio_plus_2_4_MB_per_minute_plus_50_MB()
    {
        var check = await Check(AudioCd(10), Tracks);

        AssertCdEstimate(check.NeededBytes);
    }

    // @spec LIB-060
    [Fact]
    public async Task Leaves_data_tracks_out_of_an_audio_cd_estimate()
    {
        var tracks = Enumerable.Repeat((TrackType.Audio, SectorsPerMinute * 3), 10).Append((TrackType.Data, SectorsPerMinute * 20)).ToList();

        var check = await Check(Describe(tracks: tracks), Tracks);

        AssertCdEstimate(check.NeededBytes);
    }

    // @spec LIB-061
    [Fact]
    public async Task Estimates_a_file_disc_as_the_size_of_its_audio_files_plus_50_MB()
    {
        var check = await Check(Describe(label: "MIX", files: MixedFiles), Files);

        AssertFilesEstimate(check.NeededBytes);
    }

    // @spec LIB-067
    [Fact]
    public async Task Estimates_a_disc_claimed_by_both_handlers_as_the_sum_of_both_estimates()
    {
        var description = Describe(tracks: Enumerable.Repeat((TrackType.Audio, SectorsPerMinute * 3), 10).ToList(), label: "MIX", files: MixedFiles);

        var tracks = await Check(description, Tracks);
        var files = await Check(description, Files);
        var both = await Check(description, Both);

        AssertCdEstimate(tracks.NeededBytes);
        AssertFilesEstimate(files.NeededBytes);
        Assert.Equal(tracks.NeededBytes + files.NeededBytes, both.NeededBytes);
    }

    // @spec LIB-068
    [Fact]
    public async Task Estimates_a_disc_ripped_again_in_full_without_counting_the_files_it_will_replace()
    {
        var disc = SeedDisc("again", trackCount: 10, tracksNaming: Named("A", "B", Enumerable.Repeat("t", 10).ToList()), state: DiscState.Finished);
        for (var n = 1; n <= 10; n++)
        {
            Fs.SeedSparseFile(SeedPlaced(disc, LibraryTree.Flac, $@"FLAC\A\B\{n:00} - t.flac", n), 40 * Mb);
        }

        Fs.SetFreeBytes('E', 200 * Mb);

        var check = await Check(AudioCd(10), Tracks);

        AssertCdEstimate(check.NeededBytes);
        Assert.False(check.HasRoom);
        Assert.Equal(200 * Mb, check.FreeBytes);
    }

    // @spec LIB-062
    [Fact]
    public async Task Holds_a_reservation_for_each_started_disc_until_it_is_released()
    {
        Sut.Reserve(new DiscIdentity("a"), Save, 2 * Gb);
        Sut.Reserve(new DiscIdentity("b"), Save, 3 * Gb);
        Assert.Equal(95 * Gb, await FreeAfterReservations());

        Sut.ReleaseReservation(new DiscIdentity("a"));
        Assert.Equal(97 * Gb, await FreeAfterReservations());

        Sut.ReleaseReservation(new DiscIdentity("b"));
        Assert.Equal(100 * Gb, await FreeAfterReservations());
    }

    // @spec LIB-062
    [Fact]
    public async Task Reduces_a_reservation_as_the_discs_files_are_placed()
    {
        var disc = SeedAudioDisc("d1", 2);
        Sut.Reserve(disc, Save, 2 * Gb);

        var result = await PlaceTrack(disc, 1, AudioFormat.Flac, new byte[1_000_000]);

        Assert.Null(result.Error);
        var reservedNow = Fs.GetFreeBytes('E') - await FreeAfterReservations();
        Assert.Equal((2 * Gb) - 1_000_000, reservedNow);
    }

    // @spec LIB-063
    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    public async Task Reports_room_only_when_free_space_less_reservations_covers_the_estimate(long margin, bool expected)
    {
        var needed = (await Check(AudioCd(10), Tracks)).NeededBytes;
        Sut.Reserve(new DiscIdentity("other"), Save, Gb);
        Fs.SetFreeBytes('E', Gb + needed + margin);

        var check = await Check(AudioCd(10), Tracks);

        Assert.Equal(expected, check.HasRoom);
        Assert.Equal(needed + margin, check.FreeBytes);
    }

    // @spec LIB-063
    [Fact]
    public async Task Does_not_count_reservations_held_against_another_volume()
    {
        Fs.AttachVolume('G', 0x0000BEEF, "OTHER", 100 * Gb);
        Fs.SeedFolder(@"G:\Music");
        Sut.Reserve(new DiscIdentity("elsewhere"), new SaveFolder(@"G:\Music", 0x0000BEEF), 100 * Gb);

        var check = await Check(AudioCd(10), Tracks);

        Assert.True(check.HasRoom);
        Assert.Equal(100 * Gb, check.FreeBytes);
    }

    // @spec LIB-064
    [Theory]
    [InlineData(DiscState.Reading)]
    [InlineData(DiscState.Read)]
    public async Task Recomputes_a_reservation_at_start_for_a_disc_that_is_not_complete(DiscState state)
    {
        var disc = SeedDisc("pending", trackCount: 10, state: state);
        var estimate = (await Check(Entry(disc).Description, Tracks)).NeededBytes;

        await Sut.StartAsync(CancellationToken.None);

        Assert.Equal((100 * Gb) - estimate, await FreeAfterReservations());
    }

    // @spec LIB-064
    [Theory]
    [InlineData(DiscState.Finished, false)]
    [InlineData(DiscState.Reading, true)]
    public async Task Holds_no_reservation_at_start_for_a_complete_or_set_aside_disc(DiscState state, bool setAside)
    {
        SeedDisc("done", trackCount: 10, state: state, setAside: setAside);

        await Sut.StartAsync(CancellationToken.None);

        Assert.Equal(100 * Gb, await FreeAfterReservations());
    }

    private void SeedCompletedDisc(string id, long bytes)
    {
        var disc = SeedDisc(id, trackCount: 1, state: DiscState.Finished);
        Fs.SeedSparseFile(SeedPlaced(disc, LibraryTree.Mp3, $@"MP3\A\{id}\01 - t.mp3", 1), bytes / 4);
        Fs.SeedSparseFile(SeedPlaced(disc, LibraryTree.Flac, $@"FLAC\A\{id}\01 - t.flac", 1), bytes - (bytes / 4));
    }

    // @spec LIB-065
    [Fact]
    public async Task Reports_free_space_and_discs_remaining_from_the_average_of_completed_discs()
    {
        SeedCompletedDisc("one", 200 * Mb);
        SeedCompletedDisc("two", 300 * Mb);
        SeedCompletedDisc("three", 400 * Mb);
        Fs.SetFreeBytes('E', 9 * Gb);

        var space = await Sut.GetSpaceAsync(Save, OutputFormats.Both, CancellationToken.None);

        Assert.True(space.Reachable);
        Assert.Equal("MUSIC", space.VolumeLabel);
        Assert.Equal(9 * Gb, space.FreeBytes);
        Assert.Equal(30, space.EstimatedDiscsRemaining);
    }

    // @spec LIB-066
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Uses_450_MB_per_disc_until_three_discs_have_completed(int completed)
    {
        for (var i = 0; i < completed; i++)
        {
            SeedCompletedDisc("c" + i, 100 * Mb);
        }

        Fs.SetFreeBytes('E', 9 * Gb);

        var space = await Sut.GetSpaceAsync(Save, OutputFormats.Both, CancellationToken.None);

        Assert.Equal(20, space.EstimatedDiscsRemaining);
    }
}
