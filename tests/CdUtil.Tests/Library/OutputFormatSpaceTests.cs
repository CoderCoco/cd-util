using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

/// <summary>Room for a disc and discs remaining, by output format.</summary>
public class OutputFormatSpaceTests : LibraryTestBase
{
    private static readonly PartKind[] Tracks = { PartKind.AudioTracks };

    // Ten 3-minute audio tracks: 30 minutes, 135,000 sectors.
    private const long Flac = 135_000L * SectorBytes;
    private const long Mp3 = 30 * 2_400_000L;

    private async Task<long> Needed(OutputFormats formats) =>
        (await Sut.CheckRoomAsync(Save, AudioCd(10), Tracks, formats, CancellationToken.None)).NeededBytes;

    private async Task<int> Remaining(OutputFormats formats) =>
        (await Sut.GetSpaceAsync(Save, formats, CancellationToken.None)).EstimatedDiscsRemaining;

    private DiscIdentity SeedRipped(string id, long? mp3 = null, long? flac = null, DiscState state = DiscState.Finished)
    {
        var disc = SeedDisc(id, trackCount: 1, state: state);
        if (mp3 is { } m) Fs.SeedSparseFile(SeedPlaced(disc, LibraryTree.Mp3, $@"MP3\A\{id}\01 - t.mp3", 1), m);
        if (flac is { } f) Fs.SeedSparseFile(SeedPlaced(disc, LibraryTree.Flac, $@"FLAC\A\{id}\01 - t.flac", 1), f);
        return disc;
    }

    // @spec LIB-060
    [Theory]
    [InlineData(OutputFormats.Mp3, Mp3)]
    [InlineData(OutputFormats.Flac, Flac)]
    [InlineData(OutputFormats.Both, Mp3 + Flac)]
    public async Task Estimates_an_audio_cd_for_the_formats_it_will_be_made_in(OutputFormats formats, long audio)
    {
        Assert.Equal(audio + (50 * Mb), await Needed(formats));
    }

    // @spec LIB-064
    [Fact]
    public async Task Recomputes_a_reservation_for_the_discs_own_formats()
    {
        var disc = SeedDisc("pending", trackCount: 10);
        Store.Change(disc, e => e with { OutputFormats = OutputFormats.Mp3 });

        await Sut.StartAsync(CancellationToken.None);

        Assert.Equal((100 * Gb) - Mp3 - (50 * Mb), await FreeAfterReservations());
    }

    // @spec LIB-066
    [Theory]
    [InlineData(OutputFormats.Mp3, 130)]
    [InlineData(OutputFormats.Flac, 320)]
    [InlineData(OutputFormats.Both, 450)]
    public async Task Uses_a_fixed_figure_for_each_format_with_too_few_discs(OutputFormats formats, int megabytes)
    {
        SeedRipped("one", mp3: 10 * Mb, flac: 10 * Mb);
        SeedRipped("two", mp3: 10 * Mb, flac: 10 * Mb);
        Fs.SetFreeBytes('E', 100L * megabytes * Mb);

        Assert.Equal(100, await Remaining(formats));
    }

    // @spec LIB-065, LIB-066, LIB-080
    [Fact]
    public async Task Learns_each_format_from_the_discs_that_have_files_of_it()
    {
        SeedRipped("one", mp3: 90 * Mb);
        SeedRipped("two", mp3: 100 * Mb);
        SeedRipped("three", mp3: 110 * Mb);
        SeedRipped("four", flac: 200 * Mb);
        SeedRipped("five", flac: 200 * Mb);
        Fs.SetFreeBytes('E', 42 * Gb);

        Assert.Equal(420, await Remaining(OutputFormats.Mp3));
        Assert.Equal(131, await Remaining(OutputFormats.Flac));
        Assert.Equal(100, await Remaining(OutputFormats.Both));

        SeedRipped("six", flac: 200 * Mb);

        Assert.Equal(210, await Remaining(OutputFormats.Flac));
        Assert.Equal(140, await Remaining(OutputFormats.Both));
    }

    // @spec LIB-080
    [Fact]
    public async Task Leaves_out_incomplete_discs_copied_files_and_files_no_longer_there()
    {
        SeedRipped("one", mp3: 100 * Mb);
        SeedRipped("two", mp3: 100 * Mb);
        SeedRipped("unfinished", mp3: 900 * Mb, state: DiscState.Reading);
        var gone = SeedDisc("gone", trackCount: 1, state: DiscState.Finished);
        Fs.DeleteFile(SeedPlaced(gone, LibraryTree.Mp3, @"MP3\A\gone\01 - t.mp3", 1));
        var copied = SeedDisc("copied", discPaths: new[] { "a.mp3" }, state: DiscState.Finished);
        Fs.SeedSparseFile(SeedPlaced(copied, LibraryTree.Mp3, @"MP3\A\copied\a.mp3", "a.mp3"), 900 * Mb);
        Fs.SetFreeBytes('E', 13 * Gb);

        // Only two audio CDs count, so the fixed figure still stands.
        Assert.Equal(100, await Remaining(OutputFormats.Mp3));

        SeedRipped("three", mp3: 160 * Mb);

        Assert.Equal(108, await Remaining(OutputFormats.Mp3));
    }
}
