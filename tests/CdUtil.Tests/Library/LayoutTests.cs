using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

public class LayoutTests : LibraryTestBase
{
    private static readonly string[] ParklifeTitles = { "Girls & Boys", "Tracy Jacks", "End of a Century" };

    // @spec LIB-002
    [Fact]
    public async Task Places_a_ripped_mp3_under_MP3_artist_album_with_a_two_digit_track_number()
    {
        var disc = SeedAudioDisc("d1", 3, Named("Blur", "Parklife", ParklifeTitles));
        var content = Bytes("mp3 audio of track three");

        var result = await PlaceTrack(disc, 3, AudioFormat.Mp3, content);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife\03 - End of a Century.mp3");
        Assert.Equal(content, Fs.ReadAllBytes(@"E:\Music\MP3\Blur\Parklife\03 - End of a Century.mp3"));
    }

    // @spec LIB-002
    [Fact]
    public async Task Places_a_ripped_flac_under_FLAC_artist_album_with_a_two_digit_track_number()
    {
        var disc = SeedAudioDisc("d1", 3, Named("Blur", "Parklife", ParklifeTitles));
        var content = Bytes("flac audio of track two");

        var result = await PlaceTrack(disc, 2, AudioFormat.Flac, content);

        AssertPlacedAt(result, LibraryTree.Flac, @"FLAC\Blur\Parklife\02 - Tracy Jacks.flac");
        Assert.Equal(content, Fs.ReadAllBytes(@"E:\Music\FLAC\Blur\Parklife\02 - Tracy Jacks.flac"));
    }

    // @spec LIB-003
    [Theory]
    [InlineData("mp3", LibraryTree.Mp3, @"MP3\The Band\Stage Fright\04 - The Shape I'm In.mp3")]
    [InlineData("flac", LibraryTree.Flac, @"FLAC\The Band\Stage Fright\04 - The Shape I'm In.flac")]
    [InlineData("ogg", LibraryTree.Other, @"Other\The Band\Stage Fright\04 - The Shape I'm In.ogg")]
    [InlineData("m4a", LibraryTree.Other, @"Other\The Band\Stage Fright\04 - The Shape I'm In.m4a")]
    [InlineData("wav", LibraryTree.Other, @"Other\The Band\Stage Fright\04 - The Shape I'm In.wav")]
    public async Task Places_a_named_copied_file_in_the_tree_for_its_type(string extension, LibraryTree tree, string expected)
    {
        var discPath = @"folder\whatever." + extension;
        var disc = SeedFileDisc("f1", "MIXTAPE", discPath);
        var content = Bytes("copied audio");

        var result = await PlaceCopied(disc, discPath, new CopiedFileNames("The Band", "Stage Fright", 4, "The Shape I'm In", null), content);

        AssertPlacedAt(result, tree, expected);
        Assert.Equal(content, Fs.ReadAllBytes(Abs(expected)));
    }

    // @spec LIB-004
    [Fact]
    public async Task Places_ripped_files_in_a_Disc_N_folder_when_the_album_has_more_than_one_disc()
    {
        var disc = SeedAudioDisc("d1", 3, Named("Blur", "Parklife", ParklifeTitles, discNumber: 2, discCount: 2));

        var mp3 = await PlaceTrack(disc, 1, AudioFormat.Mp3);
        var flac = await PlaceTrack(disc, 1, AudioFormat.Flac);

        AssertPlacedAt(mp3, LibraryTree.Mp3, @"MP3\Blur\Parklife\Disc 2\01 - Girls & Boys.mp3");
        AssertPlacedAt(flac, LibraryTree.Flac, @"FLAC\Blur\Parklife\Disc 2\01 - Girls & Boys.flac");
    }

    // @spec LIB-004
    [Fact]
    public async Task Uses_no_Disc_N_folder_when_the_album_has_one_disc()
    {
        var disc = SeedAudioDisc("d1", 3, Named("Blur", "Parklife", ParklifeTitles, discNumber: 1, discCount: 1));

        var result = await PlaceTrack(disc, 1, AudioFormat.Mp3);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Girls & Boys.mp3");
    }

    // @spec LIB-004
    [Fact]
    public async Task Places_a_copied_file_in_a_Disc_N_folder_when_the_request_asks_for_one()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", "a.mp3");

        var result = await PlaceCopied(disc, "a.mp3", new CopiedFileNames("The Band", "Anthology", 6, "The Weight", 3));

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\The Band\Anthology\Disc 3\06 - The Weight.mp3");
    }

    // @spec LIB-005
    [Fact]
    public async Task Uses_Various_Artists_as_the_album_artist_folder_of_a_compilation()
    {
        var naming = new NamingResult(
            "Various Artists",
            "Now 29",
            1994,
            null,
            null,
            new[] { new NamedTrack(1, "Love Is All Around", "Wet Wet Wet"), new NamedTrack(2, "Parklife", "Blur") },
            null,
            NamingSource.Online,
            "release-2");
        var disc = SeedAudioDisc("d1", 2, naming);

        var result = await PlaceTrack(disc, 2, AudioFormat.Mp3);

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\Various Artists\Now 29\02 - Parklife.mp3");
    }

    // @spec LIB-005
    [Fact]
    public async Task Uses_the_album_artist_not_the_track_artist_as_the_album_artist_folder()
    {
        var naming = new NamingResult(
            "Santana",
            "Supernatural",
            1999,
            null,
            null,
            new[] { new NamedTrack(1, "Smooth", "Santana feat. Rob Thomas") },
            null,
            NamingSource.Online,
            "release-3");
        var disc = SeedAudioDisc("d1", 1, naming);

        var result = await PlaceTrack(disc, 1, AudioFormat.Flac);

        AssertPlacedAt(result, LibraryTree.Flac, @"FLAC\Santana\Supernatural\01 - Smooth.flac");
    }

    // @spec LIB-006
    [Fact]
    public async Task Uses_placeholder_names_while_an_audio_cd_has_no_name()
    {
        var disc = SeedAudioDisc("d1", 12);
        NamingResult? handedToTagging = Named("not", "called", new[] { "yet" });

        var first = await PlaceTrack(disc, 1, AudioFormat.Mp3, tag: (naming, _) =>
        {
            handedToTagging = naming;
            return Task.CompletedTask;
        });
        var twelfth = await PlaceTrack(disc, 12, AudioFormat.Flac);

        Assert.Null(handedToTagging);
        AssertPlacedAt(first, LibraryTree.Mp3, @"MP3\Unknown Artist\Unknown Album (2026-03-04 0907)\01 - Track 01.mp3");
        AssertPlacedAt(twelfth, LibraryTree.Flac, @"FLAC\Unknown Artist\Unknown Album (2026-03-04 0907)\12 - Track 12.flac");
    }

    // @spec LIB-007
    [Fact]
    public async Task Places_a_copied_file_without_names_under_Discs_label_keeping_its_path_on_the_disc()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", @"Rock\Old\song one.mp3", "top.wma");
        var content = Bytes("song one");

        var nested = await PlaceCopied(disc, @"Rock\Old\song one.mp3", null, content);
        var top = await PlaceCopied(disc, "top.wma", null);

        AssertPlacedAt(nested, LibraryTree.Discs, @"Discs\MIXTAPE\Rock\Old\song one.mp3");
        AssertPlacedAt(top, LibraryTree.Discs, @"Discs\MIXTAPE\top.wma");
        Assert.Equal(content, Fs.ReadAllBytes(@"E:\Music\Discs\MIXTAPE\Rock\Old\song one.mp3"));
    }

    // @spec LIB-008
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Uses_Disc_and_the_first_inserted_time_when_a_file_disc_has_no_usable_label(bool noVolumeAtAll)
    {
        var disc = SeedDisc("f1", discPaths: new[] { @"a\b.mp3" }, label: "", noVolume: noVolumeAtAll);

        var result = await PlaceCopied(disc, @"a\b.mp3", null);

        AssertPlacedAt(result, LibraryTree.Discs, @"Discs\Disc (2026-03-04 0907)\a\b.mp3");
    }

    // @spec LIB-009
    [Fact]
    public async Task Names_a_copied_file_with_names_but_no_track_number_by_its_title_alone()
    {
        var disc = SeedFileDisc("f1", "MIXTAPE", "x.ogg");

        var result = await PlaceCopied(disc, "x.ogg", new CopiedFileNames("Nick Drake", "Pink Moon", null, "Place to Be", null));

        AssertPlacedAt(result, LibraryTree.Other, @"Other\Nick Drake\Pink Moon\Place to Be.ogg");
    }

    // @spec LIB-010
    [Fact]
    public async Task Records_and_returns_library_paths_relative_to_the_save_folder()
    {
        var tracks = SeedAudioDisc("d1", 3, Named("Blur", "Parklife", ParklifeTitles));
        var files = SeedFileDisc("f1", "MIXTAPE", @"a\b.mp3");

        var track = await PlaceTrack(tracks, 1, AudioFormat.Mp3);
        var file = await PlaceCopied(files, @"a\b.mp3", null);

        Assert.Equal(@"MP3\Blur\Parklife\01 - Girls & Boys.mp3", track.Placed!.RelativePath);
        Assert.Equal(@"Discs\MIXTAPE\a\b.mp3", file.Placed!.RelativePath);
        Assert.Contains(new LibraryFile(LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Girls & Boys.mp3"), TrackItem(tracks, 1).LibraryFiles);
        Assert.Contains(new LibraryFile(LibraryTree.Discs, @"Discs\MIXTAPE\a\b.mp3"), FileItem(files, @"a\b.mp3").LibraryFiles);
        Assert.All(Entry(tracks).OwnedLeafFolders, f => Assert.False(f.StartsWith(@"E:", StringComparison.OrdinalIgnoreCase)));
    }
}
