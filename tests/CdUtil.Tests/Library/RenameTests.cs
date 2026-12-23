using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

public class RenameTests : LibraryTestBase
{
    private static readonly string[] Titles = { "Girls & Boys", "Tracy Jacks" };

    private const string OldMp3 = @"MP3\Unknown Artist\" + PlaceholderAlbum;
    private const string OldFlac = @"FLAC\Unknown Artist\" + PlaceholderAlbum;

    /// <summary>An unnamed two-track disc with <paramref name="placedTracks"/> tracks already in both trees.</summary>
    private DiscIdentity PlaceholderDisc(int placedTracks = 2)
    {
        var disc = SeedAudioDisc("d1", 2);
        for (var n = 1; n <= placedTracks; n++)
        {
            SeedPlaced(disc, LibraryTree.Mp3, $@"{OldMp3}\{n:00} - Track {n:00}.mp3", n, Bytes("mp3 " + n));
            SeedPlaced(disc, LibraryTree.Flac, $@"{OldFlac}\{n:00} - Track {n:00}.flac", n, Bytes("flac " + n));
        }

        return disc;
    }

    private Task<LibraryError?> Rename(DiscIdentity disc, PartKind part, NamingResult naming, params RenamedFile[] files)
    {
        ApplyNaming(disc, part, naming);
        return Sut.RenamePartAsync(disc, part, naming, part == PartKind.AudioFiles ? files : null, CancellationToken.None);
    }

    // @spec LIB-050
    [Fact]
    public async Task Moves_every_ripped_file_to_the_new_album_path_under_its_new_name_in_every_tree()
    {
        var disc = PlaceholderDisc();

        var error = await Rename(disc, PartKind.AudioTracks, Named("Blur", "Parklife", Titles));

        Assert.Null(error);
        Assert.Equal(
            new[]
            {
                Abs(@"FLAC\Blur\Parklife\01 - Girls & Boys.flac"),
                Abs(@"FLAC\Blur\Parklife\02 - Tracy Jacks.flac"),
                Abs(@"MP3\Blur\Parklife\01 - Girls & Boys.mp3"),
                Abs(@"MP3\Blur\Parklife\02 - Tracy Jacks.mp3"),
            },
            Fs.FilesUnder(Save.Path));
        Assert.Equal(Bytes("mp3 2"), Fs.ReadAllBytes(Abs(@"MP3\Blur\Parklife\02 - Tracy Jacks.mp3")));
        Assert.Equal(Bytes("flac 1"), Fs.ReadAllBytes(Abs(@"FLAC\Blur\Parklife\01 - Girls & Boys.flac")));
        Assert.Equal(
            new[] { @"FLAC\Blur\Parklife\02 - Tracy Jacks.flac", @"MP3\Blur\Parklife\02 - Tracy Jacks.mp3" },
            TrackItem(disc, 2).LibraryFiles.Select(f => f.RelativePath).OrderBy(p => p, StringComparer.Ordinal));
    }

    // @spec LIB-004
    [Fact]
    public async Task A_disc_number_without_a_disc_count_gets_a_Disc_N_folder()
    {
        var disc = PlaceholderDisc(1);

        await Rename(disc, PartKind.AudioTracks, Named("Blur", "Parklife", Titles, discNumber: 1));

        Assert.Equal(
            new[] { Abs(@"FLAC\Blur\Parklife\Disc 1\01 - Girls & Boys.flac"), Abs(@"MP3\Blur\Parklife\Disc 1\01 - Girls & Boys.mp3") },
            Fs.FilesUnder(Save.Path));
    }

    // @spec LIB-081
    [Fact]
    public async Task Renaming_a_suffixed_second_disc_with_its_number_moves_it_beside_the_first()
    {
        var first = SeedAudioDisc("first", 1);
        SeedPlaced(first, LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Girls & Boys.mp3", 1, Bytes("one"));
        var second = SeedAudioDisc("second", 1);
        SeedPlaced(second, LibraryTree.Mp3, @"MP3\Blur\Parklife (2)\01 - Girls & Boys.mp3", 1, Bytes("two"));

        var error = await Rename(second, PartKind.AudioTracks, Named("Blur", "Parklife", Titles, discNumber: 2));

        Assert.Null(error);
        Assert.Equal(
            new[] { Abs(@"MP3\Blur\Parklife\01 - Girls & Boys.mp3"), Abs(@"MP3\Blur\Parklife\Disc 2\01 - Girls & Boys.mp3") }.Order(),
            Fs.FilesUnder(Save.Path).Order());
        Assert.False(Fs.DirectoryExists(Abs(@"MP3\Blur\Parklife (2)")));
    }

    // @spec LIB-050
    [Fact]
    public async Task Moves_ripped_files_into_a_Disc_N_folder_when_the_new_name_has_more_than_one_disc()
    {
        var disc = PlaceholderDisc(1);

        var error = await Rename(disc, PartKind.AudioTracks, Named("Blur", "Parklife", Titles, discNumber: 2, discCount: 2));

        Assert.Null(error);
        Assert.Equal(
            new[] { Abs(@"FLAC\Blur\Parklife\Disc 2\01 - Girls & Boys.flac"), Abs(@"MP3\Blur\Parklife\Disc 2\01 - Girls & Boys.mp3") },
            Fs.FilesUnder(Save.Path));
    }

    // @spec LIB-054
    [Fact]
    public async Task Moves_a_file_that_was_under_Discs_to_the_new_album_path_under_its_new_name()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", @"Rock\song.mp3");
        SeedPlaced(disc, LibraryTree.Discs, @"Discs\MIXTAPE\Rock\song.mp3", @"Rock\song.mp3", Bytes("song"));

        var error = await Rename(disc, PartKind.AudioFiles, Named("Blur", "Parklife", new[] { "Girls & Boys" }), new RenamedFile(@"Rock\song.mp3", 1, "Girls & Boys"));

        Assert.Null(error);
        Assert.Equal(new[] { Abs(@"MP3\Blur\Parklife\01 - Girls & Boys.mp3") }, Fs.FilesUnder(Save.Path));
        Assert.Equal(Bytes("song"), Fs.ReadAllBytes(Abs(@"MP3\Blur\Parklife\01 - Girls & Boys.mp3")));
        Assert.Equal(new LibraryFile(LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Girls & Boys.mp3"), Assert.Single(FileItem(disc, @"Rock\song.mp3").LibraryFiles));
    }

    // @spec LIB-054
    [Fact]
    public async Task Names_each_moved_file_as_the_rename_request_gives_it()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", "a.mp3");
        SeedPlaced(disc, LibraryTree.Discs, @"Discs\MIXTAPE\a.mp3", "a.mp3");

        var error = await Rename(disc, PartKind.AudioFiles, Named("Blur", "Parklife", Titles), new RenamedFile("a.mp3", 7, "Elsewhere"));

        Assert.Null(error);
        Assert.Equal(new[] { Abs(@"MP3\Blur\Parklife\07 - Elsewhere.mp3") }, Fs.FilesUnder(Save.Path));
    }

    // @spec LIB-054
    [Fact]
    public async Task Leaves_copied_files_that_were_not_under_Discs_where_they_are()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", "a.mp3", "b.mp3");
        const string named = @"MP3\The Band\Stage Fright\04 - The Shape I'm In.mp3";
        SeedPlaced(disc, LibraryTree.Mp3, named, "a.mp3", Bytes("named"));
        SeedPlaced(disc, LibraryTree.Discs, @"Discs\MIXTAPE\b.mp3", "b.mp3", Bytes("unnamed"));

        var error = await Rename(disc, PartKind.AudioFiles, Named("Blur", "Parklife", Titles), new RenamedFile("b.mp3", 2, "Tracy Jacks"));

        Assert.Null(error);
        Assert.Equal(Bytes("named"), Fs.ReadAllBytes(Abs(named)));
        Assert.Empty(ChangesUnder(Abs(@"MP3\The Band")));
        Assert.False(Fs.HasFile(Abs(@"Discs\MIXTAPE\b.mp3")));
        var moved = Assert.Single(Fs.FilesUnder(Abs(@"MP3\Blur\Parklife")));
        Assert.Equal(Bytes("unnamed"), Fs.ReadAllBytes(moved));
    }

    // @spec LIB-051
    [Fact]
    public async Task Suffixes_the_new_folder_in_every_tree_when_it_is_not_owned_by_the_disc()
    {
        SeedOtherDiscOwning("other", @"FLAC\Blur\Parklife", "01 - Girls & Boys.flac");
        var theirs = Fs.ReadAllBytes(Abs(@"FLAC\Blur\Parklife\01 - Girls & Boys.flac"));
        var disc = PlaceholderDisc(1);
        var suffixed = new List<AlbumFolderSuffixedEvent>();
        Sut.AlbumFolderSuffixed += (_, e) => suffixed.Add(e);

        var error = await Rename(disc, PartKind.AudioTracks, Named("Blur", "Parklife", Titles));

        Assert.Null(error);
        Assert.True(Fs.HasFile(Abs(@"MP3\Blur\Parklife (2)\01 - Girls & Boys.mp3")));
        Assert.True(Fs.HasFile(Abs(@"FLAC\Blur\Parklife (2)\01 - Girls & Boys.flac")));
        Assert.Equal(theirs, Fs.ReadAllBytes(Abs(@"FLAC\Blur\Parklife\01 - Girls & Boys.flac")));
        Assert.Contains(@"MP3\Blur\Parklife (2)", Entry(disc).OwnedLeafFolders);
        Assert.NotEmpty(suffixed);
    }

    // @spec LIB-052
    [Fact]
    public async Task Removes_folders_left_empty_by_a_rename_but_never_a_tree_root()
    {
        var disc = PlaceholderDisc();

        var error = await Rename(disc, PartKind.AudioTracks, Named("Blur", "Parklife", Titles));

        Assert.Null(error);
        Assert.False(Fs.HasFolder(Abs(@"MP3\Unknown Artist")));
        Assert.False(Fs.HasFolder(Abs(@"FLAC\Unknown Artist")));
        Assert.True(Fs.HasFolder(Abs("MP3")));
        Assert.True(Fs.HasFolder(Abs("FLAC")));
    }

    // @spec LIB-052
    [Fact]
    public async Task Keeps_a_parent_folder_that_still_holds_something()
    {
        SeedLibraryFolder(@"MP3\Unknown Artist\Unknown Album (2025-01-01 1200)", "01 - Track 01.mp3");
        var disc = PlaceholderDisc(1);

        var error = await Rename(disc, PartKind.AudioTracks, Named("Blur", "Parklife", Titles));

        Assert.Null(error);
        Assert.False(Fs.HasFolder(Abs(OldMp3)));
        Assert.True(Fs.HasFolder(Abs(@"MP3\Unknown Artist")));
        Assert.True(Fs.HasFile(Abs(@"MP3\Unknown Artist\Unknown Album (2025-01-01 1200)\01 - Track 01.mp3")));
    }

    // @spec LIB-053
    [Fact]
    public async Task Places_the_remaining_tracks_of_a_renamed_part_in_the_new_folder()
    {
        SeedLibraryFolder(@"MP3\Blur\Parklife", "01 - Theirs.mp3");
        var disc = PlaceholderDisc(1);
        await Rename(disc, PartKind.AudioTracks, Named("Blur", "Parklife", Titles));

        var result = await PlaceTrack(disc, 2, AudioFormat.Mp3);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife (2)\02 - Tracy Jacks.mp3");
    }

    // @spec LIB-053
    [Fact]
    public async Task Places_the_remaining_unnamed_files_of_a_renamed_part_in_the_new_album_folder()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", "a.mp3", "b.mp3");
        SeedPlaced(disc, LibraryTree.Discs, @"Discs\MIXTAPE\a.mp3", "a.mp3");
        await Rename(disc, PartKind.AudioFiles, Named("Blur", "Parklife", Titles), new RenamedFile("a.mp3", 1, "Girls & Boys"));

        var result = await PlaceCopied(disc, "b.mp3", null);

        Assert.Null(result.Error);
        Assert.StartsWith(@"MP3\Blur\Parklife\", result.Placed!.RelativePath);
        Assert.True(Fs.HasFile(Abs(result.Placed.RelativePath)));
        Assert.False(Fs.HasFolder(Abs(@"Discs\MIXTAPE")));
    }

    // @spec LIB-053, NAME-061
    [Fact]
    public async Task A_file_placed_by_name_after_a_rename_joins_the_renamed_files_even_in_a_suffixed_folder()
    {
        SeedOtherDiscOwning("other", @"MP3\Blur\Parklife", "01 - Theirs.mp3");
        var disc = SeedFileDisc("f1", "MIXTAPE", "a.mp3", "b.mp3");
        SeedPlaced(disc, LibraryTree.Discs, @"Discs\MIXTAPE\a.mp3", "a.mp3");
        await Rename(disc, PartKind.AudioFiles, Named("Blur", "Parklife", Titles), new RenamedFile("a.mp3", 1, "Girls & Boys"));

        var result = await PlaceCopied(disc, "b.mp3", new CopiedFileNames("Blur", "Parklife", 2, "Tracy Jacks", null));

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife (2)\02 - Tracy Jacks.mp3");
    }
}
