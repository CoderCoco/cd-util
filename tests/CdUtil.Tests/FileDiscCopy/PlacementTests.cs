using CdUtil.Core.Contracts;
using CdUtil.Tests.FileDiscCopy.Fakes;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>What is read from each file, what is asked of the library, and placement failures.</summary>
public sealed class PlacementTests
{
    private static async Task<PlaceCopiedFileRequest> RequestFor(string path, EmbeddedInfo? info)
    {
        var w = new CopyWorld();
        w.AddAudio(path, Small, info);
        w.SeedRecord();

        await w.ReadAndSettleAsync();

        return Assert.Single(w.Library.Calls).Request;
    }

    private static CopyWorld OneFile(string path = "a.mp3", EmbeddedInfo? info = null)
    {
        var w = new CopyWorld();
        w.AddAudio(path, Small, info ?? FullyTagged());
        w.SeedRecord();
        return w;
    }

    // @spec COPY-030
    [Fact]
    public async Task Reads_the_embedded_information_from_the_working_file()
    {
        var w = OneFile();

        await w.ReadAndSettleAsync();

        Assert.Contains(
            w.Tags.Reads,
            read => read.DiscPath == "a.mp3"
                && read.FilePath.StartsWith(w.DiscFolder + @"\", StringComparison.OrdinalIgnoreCase));
    }

    // @spec COPY-031
    [Theory]
    [InlineData("Song", "Album", true)]
    [InlineData(null, "Album", false)]
    [InlineData("Song", null, false)]
    [InlineData("   ", "Album", false)]
    [InlineData("Song", "   ", false)]
    [InlineData(null, null, false)]
    public async Task Has_names_only_when_album_and_title_are_both_present(string? title, string? album, bool hasNames)
    {
        var request = await RequestFor("a.mp3", Tagged(title, album, "Artist", track: 1));

        Assert.Equal(hasNames, request.Names != null);
    }

    // @spec COPY-040
    [Theory]
    [InlineData("disc folder\\a.mp3")]
    [InlineData("disc folder\\a.flac")]
    [InlineData("disc folder\\a.m4a")]
    public async Task Asks_for_a_named_file_to_go_under_artist_and_album_by_number_and_title(string path)
    {
        var request = await RequestFor(path, Tagged("Song", "Album", "Artist", "Album Artist", track: 7));

        Assert.Equal(new CopiedFileNames("Album Artist", "Album", 7, "Song", null), request.Names);
        Assert.Equal(path, request.DiscPath);
    }

    // @spec COPY-047
    [Theory]
    [InlineData(true, "Album Artist", "Artist", "Various Artists")]
    [InlineData(false, "Album Artist", "Artist", "Album Artist")]
    [InlineData(false, null, "Artist", "Artist")]
    [InlineData(false, null, null, "Unknown Artist")]
    public async Task Chooses_the_album_artist_folder(bool compilation, string? albumArtist, string? artist, string folder)
    {
        var request = await RequestFor(
            "a.mp3",
            Tagged("Song", "Album", artist, albumArtist, track: 1, compilation: compilation));

        Assert.Equal(folder, request.Names!.AlbumArtistFolder);
    }

    // @spec COPY-048
    [Theory]
    [InlineData(2, null, 2)]
    [InlineData(2, 2, 2)]
    [InlineData(1, 2, 1)]
    [InlineData(1, 1, null)]
    [InlineData(1, null, null)]
    [InlineData(null, 1, null)]
    [InlineData(null, 2, null)]
    [InlineData(null, null, null)]
    public async Task Asks_for_a_disc_folder_only_for_a_multi_disc_file(int? number, int? total, int? folder)
    {
        var request = await RequestFor("a.mp3", Tagged("Song", "Album", "Artist", discNumber: number, discTotal: total));

        Assert.Equal(folder, request.Names!.DiscFolderNumber);
    }

    // @spec COPY-041
    [Fact]
    public async Task Asks_for_an_unnamed_file_to_keep_its_path_and_name_from_the_disc()
    {
        var request = await RequestFor(@"Mixes\Summer\07 whatever.mp3", null);

        Assert.Null(request.Names);
        Assert.Equal(@"Mixes\Summer\07 whatever.mp3", request.DiscPath);
    }

    // @spec COPY-041
    [Fact]
    public async Task Requests_placement_of_an_unnamed_file_as_soon_as_it_is_read()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.AddAudio("b.mp3");
        w.SeedRecord();
        int? placedBeforeSecond = null;
        w.Drive.BeforeRead = (path, _, _) =>
        {
            if (path == "b.mp3" && placedBeforeSecond == null)
            {
                w.Work.StartQueued();
                placedBeforeSecond = w.Library.CallsFor("a.mp3").Count;
            }
        };

        await w.ReadAsync();

        Assert.Equal(1, placedBeforeSecond);
    }

    // @spec COPY-043
    [Theory]
    [InlineData(LibraryErrorKind.SaveGone)]
    [InlineData(LibraryErrorKind.SaveFull)]
    public async Task Holds_a_file_until_the_library_says_to_try_again(LibraryErrorKind kind)
    {
        var w = OneFile();
        var available = false;
        w.Library.Respond = (_, _) => available ? null : FakeLibrary.Error(kind);

        await w.ReadAndSettleAsync();

        Assert.Single(w.Library.Calls);
        Assert.Equal(ItemState.Read, w.State("a.mp3"));
        Assert.True(w.WorkingFolderHoldsCopyOf("a.mp3"));
        Assert.Contains((Disc, kind), w.Events.Held);

        available = true;
        if (kind == LibraryErrorKind.SaveGone)
        {
            w.Library.RaiseSaveFolderReachable(Save);
        }
        else
        {
            w.Library.RaiseFreeSpaceIncreased(Save);
        }

        await w.SettleAsync();

        Assert.Equal(2, w.Library.Calls.Count);
        Assert.Equal(ItemState.Placed, w.State("a.mp3"));
        Assert.Contains(Disc, w.Events.PlacementResumedFor);
    }

    // @spec COPY-043
    [Fact]
    public async Task Does_not_count_an_unreachable_save_folder_as_a_failure()
    {
        var w = OneFile();
        w.Library.Respond = (_, attempt) => attempt switch
        {
            <= 5 => FakeLibrary.Error(LibraryErrorKind.SaveGone),
            <= 7 => FakeLibrary.Error(LibraryErrorKind.Other),
            _ => null,
        };

        await w.ReadAndSettleAsync();
        for (var i = 0; i < 5; i++)
        {
            w.Library.RaiseSaveFolderReachable(Save);
            await w.DrainAsync();
        }

        Assert.Equal(8, w.Library.Calls.Count);
        Assert.Equal(ItemState.Placed, w.State("a.mp3"));
    }

    // @spec COPY-044
    [Theory]
    [InlineData(LibraryErrorKind.Other)]
    [InlineData(LibraryErrorKind.PathTooLong)]
    public async Task Marks_a_file_failed_after_two_retries_and_keeps_its_working_file(LibraryErrorKind kind)
    {
        var w = OneFile();
        w.Library.Respond = (_, _) => FakeLibrary.Error(kind);

        await w.ReadAsync();
        await w.DrainAsync();

        Assert.Equal(3, w.Library.Calls.Count);
        Assert.Equal(ItemState.Failed, w.State("a.mp3"));
        Assert.True(w.WorkingFolderHoldsCopyOf("a.mp3"));
        Assert.Equal(w.Ref("a.mp3"), Assert.Single(w.Events.Failed).Item);
    }

    // @spec COPY-044
    [Fact]
    public async Task Places_a_file_that_succeeds_on_the_second_retry()
    {
        var w = OneFile();
        w.Library.Respond = (_, attempt) => attempt < 3 ? FakeLibrary.Error(LibraryErrorKind.Other) : null;

        await w.ReadAsync();
        await w.DrainAsync();

        Assert.Equal(3, w.Library.Calls.Count);
        Assert.Equal(ItemState.Placed, w.State("a.mp3"));
        Assert.Empty(w.Events.Failed);
    }

    // @spec COPY-044
    [Fact]
    public async Task Tries_a_failed_file_again_from_its_kept_working_file_without_the_disc()
    {
        var w = OneFile();
        w.Library.Respond = (_, _) => FakeLibrary.Error(LibraryErrorKind.Other);
        await w.ReadAsync();
        await w.DrainAsync();

        var later = w.Fork();
        await later.Copier.TryFailedAgainAsync(Disc, CancellationToken.None);
        await later.SettleAsync();

        Assert.Empty(later.Drive.Reads);
        Assert.Equal(w.Source("a.mp3"), Assert.Single(later.Library.Calls).LocalContent);
        Assert.Equal(ItemState.Placed, later.State("a.mp3"));
    }

    // @spec COPY-045
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Records_a_placed_file_as_checked_and_then_deletes_its_working_file(bool verifyOn)
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Small, FullyTagged());
        w.SeedRecord(verifyOn: verifyOn);
        var statesAtDelete = new List<(ItemState State, bool Checked)>();
        w.Fs.BeforeDeleteFile = path =>
        {
            if (w.Fs.Peek(path) is { } content && content.AsSpan().SequenceEqual(w.Source("a.mp3")))
            {
                statesAtDelete.Add((w.State("a.mp3"), w.Item("a.mp3").Checked));
            }
        };

        await w.ReadAndSettleAsync();

        Assert.Equal(ItemState.Placed, w.State("a.mp3"));
        Assert.True(w.Item("a.mp3").Checked);
        Assert.False(w.WorkingFolderHoldsAnyPartOf("a.mp3"));
        Assert.Equal((ItemState.Placed, true), Assert.Single(statesAtDelete));
    }

    // @spec COPY-046
    [Fact]
    public async Task Queues_files_recorded_as_read_at_app_start_but_not_failed_ones()
    {
        var w = new CopyWorld();
        w.AddAudio("failed.mp3", Small, FullyTagged(1));
        w.AddAudio("waiting.mp3", Small, FullyTagged(2));
        w.SeedRecord();
        w.Library.Respond = (request, _) => FakeLibrary.Error(
            request.DiscPath == "failed.mp3" ? LibraryErrorKind.Other : LibraryErrorKind.SaveGone);
        await w.ReadAsync();
        await w.DrainAsync();

        var restarted = w.Fork();
        await restarted.Copier.QueueUnplacedAsync(CancellationToken.None);
        await restarted.SettleAsync();

        var call = Assert.Single(restarted.Library.Calls);
        Assert.Equal("waiting.mp3", call.Request.DiscPath);
        Assert.Equal("Title 2", call.Request.Names!.Title);
        Assert.Equal(w.Source("waiting.mp3"), call.LocalContent);
        Assert.Equal(ItemState.Placed, restarted.State("waiting.mp3"));
        Assert.Equal(ItemState.Failed, restarted.State("failed.mp3"));
        Assert.Empty(restarted.Drive.Reads);
    }

    // @spec COPY-057
    [Fact]
    public async Task Reports_a_part_that_becomes_complete_while_no_read_is_running_through_the_pipeline_events()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Small, FullyTagged());
        w.SeedRecord();
        w.Library.Respond = (_, _) => FakeLibrary.Error(LibraryErrorKind.SaveGone);
        await w.ReadAsync();
        await w.DrainAsync();

        var restarted = w.Fork();
        await restarted.Copier.QueueUnplacedAsync(CancellationToken.None);
        await restarted.SettleAsync();

        Assert.Equal(ItemState.Placed, restarted.State("a.mp3"));
        Assert.Equal((Disc, PartKind.AudioFiles), Assert.Single(restarted.Events.Completed));
    }

    // @spec COPY-053
    [Theory]
    [InlineData(null, true)]
    [InlineData(1999, false)]
    [InlineData(null, false)]
    public async Task Passes_a_named_file_lacking_a_cover_or_year_to_naming(int? year, bool cover)
    {
        var w = OneFile(info: Tagged("Song", "Album", "Artist", track: 1, year: year, cover: cover));

        await w.ReadAndSettleAsync();

        Assert.Contains(Disc, w.Naming.FillInCalls);
    }

    // @spec COPY-053
    [Fact]
    public async Task Does_not_delay_placement_for_fill_in()
    {
        var w = OneFile(info: Tagged("Song", "Album", "Artist", track: 1));
        w.Naming.FillInResult = new TaskCompletionSource<bool>().Task;

        await w.ReadAndSettleAsync();

        Assert.Single(w.Library.Calls);
        Assert.Equal(ItemState.Placed, w.State("a.mp3"));
        Assert.Contains(Disc, w.Naming.FillInCalls);
    }
}
