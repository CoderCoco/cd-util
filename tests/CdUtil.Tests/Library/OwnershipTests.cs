using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

public class OwnershipTests : LibraryTestBase
{
    private static readonly string[] Titles = { "Girls & Boys", "Tracy Jacks", "End of a Century" };

    private DiscIdentity ParklifeDisc(string id = "d1") => SeedAudioDisc(id, 3, Named("Blur", "Parklife", Titles));

    // @spec LIB-030
    [Fact]
    public async Task Creates_a_missing_leaf_folder_and_records_it_as_owned_by_the_disc()
    {
        var disc = ParklifeDisc();
        Assert.False(Fs.HasFolder(@"E:\Music\MP3\Blur\Parklife"));

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        Assert.Null(result.Error);
        Assert.True(Fs.DirectoryExists(@"E:\Music\MP3\Blur\Parklife"));
        Assert.Contains(@"MP3\Blur\Parklife", Entry(disc).OwnedLeafFolders);
        Assert.Equal(disc, Store.GetOwnerOfLeafFolder(Save, @"MP3\Blur\Parklife"));
    }

    // @spec LIB-031
    [Fact]
    public async Task Uses_an_existing_leaf_folder_that_the_disc_owns()
    {
        var disc = ParklifeDisc();
        var suffixed = new List<AlbumFolderSuffixedEvent>();
        Sut.AlbumFolderSuffixed += (_, e) => suffixed.Add(e);
        await PlaceTrack(disc, 1, AudioFormat.Mp3);

        var second = await PlaceTrack(disc, 2, AudioFormat.Mp3);

        AssertPlacedAt(second, LibraryTree.Mp3, @"MP3\Blur\Parklife\02 - Tracy Jacks.mp3");
        Assert.True(Fs.HasFile(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3"));
        Assert.Empty(suffixed);
    }

    // @spec LIB-031
    [Fact]
    public async Task Uses_a_leaf_folder_recorded_as_owned_by_the_disc_before_this_run()
    {
        var disc = ParklifeDisc();
        Store.Change(disc, e => e with { OwnedLeafFolders = new[] { @"MP3\Blur\Parklife" } });
        Fs.SeedFolder(@"E:\Music\MP3\Blur\Parklife");

        var result = await PlaceTrack(disc, 3, AudioFormat.Mp3);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife\03 - End of a Century.mp3");
    }

    // @spec LIB-032
    [Fact]
    public async Task Suffixes_the_album_folder_when_the_leaf_folder_belongs_to_another_disc()
    {
        SeedOtherDiscOwning("other", @"MP3\Blur\Parklife", "01 - Girls & Boys.mp3");
        var disc = ParklifeDisc();

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife (2)\01 - Girls & Boys.mp3");
    }

    // @spec LIB-032
    [Fact]
    public async Task Suffixes_the_album_folder_when_the_leaf_folder_is_of_unknown_origin()
    {
        SeedLibraryFolder(@"FLAC\Blur\Parklife");
        var disc = ParklifeDisc();

        var result = await PlaceTrack(disc, 1, AudioFormat.Flac);

        AssertPlacedAt(result, LibraryTree.Flac, @"FLAC\Blur\Parklife (2)\01 - Girls & Boys.flac");
    }

    // @spec LIB-032
    [Fact]
    public async Task Suffixes_the_album_folder_when_the_leaf_folder_is_taken_in_another_tree_only()
    {
        SeedLibraryFolder(@"FLAC\Blur\Parklife", "01 - Girls & Boys.flac");
        var disc = ParklifeDisc();

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife (2)\01 - Girls & Boys.mp3");
    }

    // @spec LIB-032
    [Fact]
    public async Task Chooses_the_smallest_suffix_that_is_free_or_owned_in_every_tree()
    {
        SeedLibraryFolder(@"MP3\Blur\Parklife", "01 - Girls & Boys.mp3");
        SeedOtherDiscOwning("other", @"FLAC\Blur\Parklife (2)", "01 - Girls & Boys.flac");
        var disc = ParklifeDisc();

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife (3)\01 - Girls & Boys.mp3");
    }

    // @spec LIB-032
    [Fact]
    public async Task Suffixes_the_album_folder_not_the_Disc_N_folder()
    {
        SeedLibraryFolder(@"MP3\Blur\Parklife\Disc 2", "01 - Girls & Boys.mp3");
        var disc = SeedAudioDisc("d1", 3, Named("Blur", "Parklife", Titles, discNumber: 2, discCount: 2));

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife (2)\Disc 2\01 - Girls & Boys.mp3");
    }

    // @spec LIB-033
    [Fact]
    public async Task Uses_the_same_suffixed_album_folder_in_every_tree()
    {
        SeedLibraryFolder(@"MP3\Blur\Parklife", "01 - Girls & Boys.mp3");
        var disc = ParklifeDisc();

        var mp3 = await PlaceTrack(disc, 1, AudioFormat.Mp3);
        var flac = await PlaceTrack(disc, 1, AudioFormat.Flac);

        AssertPlacedAt(mp3, LibraryTree.Mp3, @"MP3\Blur\Parklife (2)\01 - Girls & Boys.mp3");
        AssertPlacedAt(flac, LibraryTree.Flac, @"FLAC\Blur\Parklife (2)\01 - Girls & Boys.flac");
        Assert.False(Fs.HasFolder(@"E:\Music\FLAC\Blur\Parklife"));
    }

    // @spec LIB-034
    [Fact]
    public async Task Reports_that_a_numeric_suffix_was_added_to_a_discs_album_folder()
    {
        SeedLibraryFolder(@"MP3\Blur\Parklife", "01 - Girls & Boys.mp3");
        var disc = ParklifeDisc();
        var suffixed = new List<AlbumFolderSuffixedEvent>();
        Sut.AlbumFolderSuffixed += (_, e) => suffixed.Add(e);

        await PlaceTrack(disc, 1, AudioFormat.Mp3);

        Assert.NotEmpty(suffixed);
        Assert.All(suffixed, e => Assert.Equal(disc, e.Disc));
        Assert.All(suffixed, e => Assert.Contains("Parklife (2)", e.FolderUsed));
    }

    // @spec LIB-035
    [Fact]
    public async Task Replaces_an_existing_file_with_a_newer_version_of_the_same_track_in_the_same_format()
    {
        var disc = ParklifeDisc();
        await PlaceTrack(disc, 1, AudioFormat.Mp3, Bytes("first read"));
        await PlaceTrack(disc, 1, AudioFormat.Flac, Bytes("first read, lossless"));

        var again = await PlaceTrack(disc, 1, AudioFormat.Mp3, Bytes("second read, better"));

        AssertPlacedAt(again, LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Girls & Boys.mp3");
        Assert.Equal(Bytes("second read, better"), Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3"));
        Assert.Equal(new[] { @"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3" }, Fs.FilesUnder(@"E:\Music\MP3"));
        Assert.Equal(Bytes("first read, lossless"), Fs.ReadAllBytes(@"E:\Music\FLAC\Blur\Parklife\01 - Girls & Boys.flac"));
        Assert.Single(TrackItem(disc, 1).LibraryFiles, f => f.Tree == LibraryTree.Mp3);
    }

    // @spec LIB-035
    [Fact]
    public async Task Replaces_an_existing_file_with_a_newer_version_of_the_same_copied_file()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", @"a\one.mp3");
        await PlaceCopied(disc, @"a\one.mp3", null, Bytes("first copy"));

        var again = await PlaceCopied(disc, @"a\one.mp3", null, Bytes("second copy"));

        AssertPlacedAt(again, LibraryTree.Discs, @"Discs\MIXTAPE\a\one.mp3");
        Assert.Equal(Bytes("second copy"), Fs.ReadAllBytes(@"E:\Music\Discs\MIXTAPE\a\one.mp3"));
        Assert.Equal(new[] { @"E:\Music\Discs\MIXTAPE\a\one.mp3" }, Fs.FilesUnder(@"E:\Music\Discs"));
    }

    // @spec LIB-036
    [Fact]
    public async Task Placing_never_touches_a_file_in_a_leaf_folder_the_disc_does_not_own()
    {
        SeedOtherDiscOwning("other", @"MP3\Blur\Parklife", "01 - Girls & Boys.mp3");
        var theirs = Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3");
        var disc = ParklifeDisc();

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3, Bytes("mine"));

        Assert.Null(result.Error);
        Assert.Equal(theirs, Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3"));
        Assert.Equal(new[] { @"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3" }, Fs.FilesUnder(@"E:\Music\MP3\Blur\Parklife"));
        Assert.Empty(ChangesUnder(@"E:\Music\MP3\Blur\Parklife"));
    }

    // @spec LIB-036
    [Fact]
    public async Task Renaming_never_touches_a_file_in_a_leaf_folder_the_disc_does_not_own()
    {
        SeedOtherDiscOwning("other", @"MP3\Blur\Parklife", "01 - Girls & Boys.mp3");
        var theirs = Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3");
        var disc = SeedAudioDisc("d1", 3);
        await PlaceTrack(disc, 1, AudioFormat.Mp3, Bytes("mine"));
        var naming = Named("Blur", "Parklife", Titles);
        Store.Change(disc, e => e with { Parts = e.Parts.Select(p => p with { Naming = p.Naming with { AppliedResult = naming, Status = NamingStatus.ByPerson } }).ToList() });
        Journal.Clear();

        var error = await Sut.RenamePartAsync(disc, PartKind.AudioTracks, naming, null, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(theirs, Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3"));
        Assert.Equal(new[] { @"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3" }, Fs.FilesUnder(@"E:\Music\MP3\Blur\Parklife"));
        Assert.Empty(ChangesUnder(@"E:\Music\MP3\Blur\Parklife"));
    }

    // @spec LIB-036
    [Fact]
    public async Task Rewriting_never_touches_a_file_in_a_leaf_folder_the_disc_does_not_own()
    {
        SeedOtherDiscOwning("other", @"MP3\Blur\Parklife", "01 - Girls & Boys.mp3");
        var theirs = Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3");
        var disc = ParklifeDisc();

        await Sut.RewriteFileAsync(
            disc,
            @"MP3\Blur\Parklife\01 - Girls & Boys.mp3",
            (copy, _) =>
            {
                Fs.SeedFile(copy, Bytes("retagged by the wrong disc"));
                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(theirs, Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3"));
        Assert.Empty(ChangesUnder(@"E:\Music\MP3\Blur\Parklife"));
    }

    // @spec LIB-037
    [Fact]
    public async Task Carries_out_two_placements_for_the_same_disc_one_after_the_other()
    {
        var disc = ParklifeDisc();
        var firstInside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var letFirstGo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new object();
        var order = new List<int>();
        var inside = 0;
        var mostInside = 0;

        Func<NamingResult?, CancellationToken, Task> Tagging(int track) => async (_, _) =>
        {
            lock (gate)
            {
                inside++;
                mostInside = Math.Max(mostInside, inside);
                order.Add(track);
            }

            if (track == 1)
            {
                firstInside.TrySetResult();
                await letFirstGo.Task;
            }

            lock (gate)
            {
                inside--;
            }
        };

        var first = PlaceTrack(disc, 1, AudioFormat.Mp3, tag: Tagging(1));
        await firstInside.Task.WaitAsync(Guard);
        var second = PlaceTrack(disc, 2, AudioFormat.Mp3, tag: Tagging(2));
        for (var i = 0; i < 50; i++)
        {
            await Task.Yield();
        }

        lock (gate)
        {
            Assert.Equal(new[] { 1 }, order);
        }

        Assert.False(second.IsCompleted);

        letFirstGo.SetResult();
        var firstResult = await first.WaitAsync(Guard);
        var secondResult = await second.WaitAsync(Guard);

        Assert.Null(firstResult.Error);
        Assert.Null(secondResult.Error);
        Assert.Equal(new[] { 1, 2 }, order);
        Assert.Equal(1, mostInside);
    }

    // @spec LIB-037
    [Fact]
    public async Task Does_not_rename_a_discs_folders_while_a_placement_for_that_disc_is_in_progress()
    {
        var disc = SeedAudioDisc("d1", 3);
        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var letGo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var naming = Named("Blur", "Parklife", Titles);

        var placing = PlaceTrack(disc, 1, AudioFormat.Mp3, tag: async (_, _) =>
        {
            inside.TrySetResult();
            await letGo.Task;
        });
        await inside.Task.WaitAsync(Guard);
        var renaming = Sut.RenamePartAsync(disc, PartKind.AudioTracks, naming, null, CancellationToken.None);
        for (var i = 0; i < 50; i++)
        {
            await Task.Yield();
        }

        Assert.False(renaming.IsCompleted);
        Assert.False(Fs.HasFolder(@"E:\Music\MP3\Blur"));

        letGo.SetResult();
        var placed = await placing.WaitAsync(Guard);
        var error = await renaming.WaitAsync(Guard);

        // The placement saw no name and went first; the rename then moved what it placed.
        Assert.Equal($@"MP3\Unknown Artist\{PlaceholderAlbum}\01 - Track 01.mp3", placed.Placed!.RelativePath);
        Assert.Null(error);
        Assert.Equal(new[] { @"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3" }, Fs.FilesUnder(@"E:\Music\MP3"));
    }

    // @spec LIB-038
    [Fact]
    public async Task Keeps_two_copied_files_that_would_share_a_path_apart_with_a_number_before_the_extension()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", @"a\one.mp3", @"b\one.mp3", @"c\one.mp3");
        var names = new CopiedFileNames("The Band", "Stage Fright", 4, "The Shape I'm In", null);

        var first = await PlaceCopied(disc, @"a\one.mp3", names, Bytes("first"));
        var second = await PlaceCopied(disc, @"b\one.mp3", names, Bytes("second"));
        var third = await PlaceCopied(disc, @"c\one.mp3", names, Bytes("third"));

        AssertPlacedAt(first, LibraryTree.Mp3, @"MP3\The Band\Stage Fright\04 - The Shape I'm In.mp3");
        AssertPlacedAt(second, LibraryTree.Mp3, @"MP3\The Band\Stage Fright\04 - The Shape I'm In (2).mp3");
        AssertPlacedAt(third, LibraryTree.Mp3, @"MP3\The Band\Stage Fright\04 - The Shape I'm In (3).mp3");
        Assert.Equal(Bytes("first"), Fs.ReadAllBytes(@"E:\Music\MP3\The Band\Stage Fright\04 - The Shape I'm In.mp3"));
        Assert.Equal(Bytes("second"), Fs.ReadAllBytes(@"E:\Music\MP3\The Band\Stage Fright\04 - The Shape I'm In (2).mp3"));
    }

    // @spec LIB-038
    [Fact]
    public async Task Keeps_a_ripped_track_and_a_copied_file_that_would_share_a_path_apart()
    {
        var disc = SeedDisc("both", trackCount: 3, discPaths: new[] { "extra.mp3" }, tracksNaming: Named("Blur", "Parklife", Titles));

        var ripped = await PlaceTrack(disc, 1, AudioFormat.Mp3, Bytes("ripped"));
        var copied = await PlaceCopied(disc, "extra.mp3", new CopiedFileNames("Blur", "Parklife", 1, "Girls & Boys", null), Bytes("copied"));

        AssertPlacedAt(ripped, LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Girls & Boys.mp3");
        AssertPlacedAt(copied, LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Girls & Boys (2).mp3");
        Assert.Equal(Bytes("ripped"), Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\01 - Girls & Boys.mp3"));
    }

    // @spec LIB-039
    [Fact]
    public async Task Judges_each_album_folder_of_a_disc_separately()
    {
        SeedLibraryFolder(@"MP3\The Band\Stage Fright", "01 - Strawberry Wine.mp3");
        var disc = SeedFileDisc("f1", "MIXTAPE", "one.mp3", "two.mp3", "three.mp3");

        var taken = await PlaceCopied(disc, "one.mp3", new CopiedFileNames("The Band", "Stage Fright", 4, "The Shape I'm In", null));
        var free = await PlaceCopied(disc, "two.mp3", new CopiedFileNames("The Band", "Cahoots", 1, "Life Is a Carnival", null));
        var takenAgain = await PlaceCopied(disc, "three.mp3", new CopiedFileNames("The Band", "Stage Fright", 5, "The W.S. Walcott Medicine Show", null));

        AssertPlacedAt(taken, LibraryTree.Mp3, @"MP3\The Band\Stage Fright (2)\04 - The Shape I'm In.mp3");
        AssertPlacedAt(free, LibraryTree.Mp3, @"MP3\The Band\Cahoots\01 - Life Is a Carnival.mp3");
        AssertPlacedAt(takenAgain, LibraryTree.Mp3, @"MP3\The Band\Stage Fright (2)\05 - The W.S. Walcott Medicine Show.mp3");
        Assert.Contains(@"MP3\The Band\Stage Fright (2)", Entry(disc).OwnedLeafFolders);
        Assert.Contains(@"MP3\The Band\Cahoots", Entry(disc).OwnedLeafFolders);
    }

    // @spec LIB-044
    [Fact]
    public async Task Owns_the_disc_label_folder_under_Discs_and_everything_beneath_it()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", @"Rock\one.mp3", @"Jazz\Late\two.mp3");

        var one = await PlaceCopied(disc, @"Rock\one.mp3", null);
        var two = await PlaceCopied(disc, @"Jazz\Late\two.mp3", null);

        AssertPlacedAt(one, LibraryTree.Discs, @"Discs\MIXTAPE\Rock\one.mp3");
        AssertPlacedAt(two, LibraryTree.Discs, @"Discs\MIXTAPE\Jazz\Late\two.mp3");
        Assert.Equal(new[] { @"Discs\MIXTAPE" }, Entry(disc).OwnedLeafFolders);
    }

    // @spec LIB-044
    [Fact]
    public async Task Suffixes_the_disc_label_folder_when_it_belongs_to_another_disc()
    {
        SeedOtherDiscOwning("other", @"Discs\MIXTAPE", "theirs.mp3");
        var suffixed = new List<AlbumFolderSuffixedEvent>();
        var disc = SeedFileDisc("f1", "MIXTAPE", @"Rock\one.mp3", @"Jazz\two.mp3");

        var one = await PlaceCopied(disc, @"Rock\one.mp3", null);
        var two = await PlaceCopied(disc, @"Jazz\two.mp3", null);

        AssertPlacedAt(one, LibraryTree.Discs, @"Discs\MIXTAPE (2)\Rock\one.mp3");
        AssertPlacedAt(two, LibraryTree.Discs, @"Discs\MIXTAPE (2)\Jazz\two.mp3");
        Assert.Equal(new[] { @"E:\Music\Discs\MIXTAPE\theirs.mp3" }, Fs.FilesUnder(@"E:\Music\Discs\MIXTAPE"));
        Assert.Equal(new[] { @"Discs\MIXTAPE (2)" }, Entry(disc).OwnedLeafFolders);
    }

    // @spec LIB-044
    [Fact]
    public async Task Suffixes_the_disc_label_folder_when_a_folder_of_unknown_origin_has_its_name()
    {
        SeedLibraryFolder(@"Discs\MIXTAPE\Rock");
        var disc = SeedFileDisc("f1", "MIXTAPE", @"Jazz\two.mp3");

        var result = await PlaceCopied(disc, @"Jazz\two.mp3", null);

        AssertPlacedAt(result, LibraryTree.Discs, @"Discs\MIXTAPE (2)\Jazz\two.mp3");
    }
}
