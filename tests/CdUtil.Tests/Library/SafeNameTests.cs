using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Library;

public class SafeNameTests : LibraryTestBase
{
    private static string Repeat(char c, int count) => new(c, count);

    /// <summary>A run of letters in which every position is recognisable, so a cut shows where it fell.</summary>
    private static string Letters(int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => (char)('a' + (i % 26))));

    // @spec LIB-020
    [Fact]
    public async Task Replaces_each_forbidden_character_with_an_underscore_in_folder_and_file_names()
    {
        var result = await PlaceNamedFile("AC/DC", "What? \"Live\": <1>|2*", 5, "a\\b\u0007c\td");

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\AC_DC\What_ _Live__ _1__2_\05 - a_b_c_d.mp3");
    }

    // @spec LIB-020
    [Fact]
    public async Task Replaces_forbidden_characters_in_the_names_of_a_ripped_disc()
    {
        var disc = SeedAudioDisc("d1", 1, Named("Guns N' Roses", "Use Your Illusion I/II", new[] { "Who: Me?" }));

        var result = await PlaceTrack(disc, 1, AudioFormat.Flac);

        AssertPlacedAt(result, LibraryTree.Flac, @"FLAC\Guns N' Roses\Use Your Illusion I_II\01 - Who_ Me_.flac");
    }

    // @spec LIB-021
    [Fact]
    public async Task Removes_leading_and_trailing_spaces_and_trailing_dots()
    {
        var result = await PlaceNamedFile("R.E.M.", "  Out of Time  ", 7, "Wait...");

        AssertPlacedAt(result, LibraryTree.Mp3, @"MP3\R.E.M\Out of Time\07 - Wait.mp3");
    }

    // @spec LIB-021
    [Fact]
    public async Task Removes_leading_and_trailing_spaces_and_trailing_dots_from_a_file_name_that_is_a_title_alone()
    {
        var result = await PlaceNamedFile("Artist", "Album", null, "  Etc.  ", "ogg");

        AssertPlacedAt(result, LibraryTree.Other, @"Other\Artist\Album\Etc.ogg");
    }

    // @spec LIB-022
    [Theory]
    [InlineData("CON")]
    [InlineData("con")]
    [InlineData("Prn")]
    [InlineData("AUX")]
    [InlineData("nul")]
    [InlineData("COM1")]
    [InlineData("com9")]
    [InlineData("LPT1")]
    [InlineData("Lpt9")]
    public async Task Appends_an_underscore_to_a_folder_name_that_is_a_reserved_device_name(string reserved)
    {
        var result = await PlaceNamedFile(reserved, reserved, 1, "Song");

        AssertPlacedAt(result, LibraryTree.Mp3, $@"MP3\{reserved}_\{reserved}_\01 - Song.mp3");
    }

    // @spec LIB-022
    [Theory]
    [InlineData("NUL", "NUL_.ogg")]
    [InlineData("com5", "com5_.ogg")]
    [InlineData("Lpt3", "Lpt3_.ogg")]
    public async Task Appends_the_underscore_before_the_extension_of_a_file_name_that_is_a_reserved_device_name(string title, string expectedFileName)
    {
        var result = await PlaceNamedFile("Artist", "Album", null, title, "ogg");

        AssertPlacedAt(result, LibraryTree.Other, @"Other\Artist\Album\" + expectedFileName);
    }

    // @spec LIB-022
    [Theory]
    [InlineData("COM10")]
    [InlineData("CONSOLE")]
    [InlineData("LPT")]
    public async Task Leaves_a_name_that_only_resembles_a_reserved_device_name_alone(string name)
    {
        var result = await PlaceNamedFile(name, name, null, name, "ogg");

        AssertPlacedAt(result, LibraryTree.Other, $@"Other\{name}\{name}\{name}.ogg");
    }

    // @spec LIB-023
    [Theory]
    [InlineData("...")]
    [InlineData("   ")]
    [InlineData("")]
    public async Task Uses_an_underscore_for_a_name_that_is_empty_after_being_made_safe(string emptyish)
    {
        var result = await PlaceNamedFile(emptyish, emptyish, null, emptyish, "ogg");

        AssertPlacedAt(result, LibraryTree.Other, @"Other\_\_\_.ogg");
    }

    // @spec LIB-024
    [Fact]
    public async Task Limits_a_folder_name_to_100_characters()
    {
        var result = await PlaceNamedFile("Artist", Letters(150), 1, "Song");

        AssertPlacedAt(result, LibraryTree.Mp3, $@"MP3\Artist\{Letters(100)}\01 - Song.mp3");
    }

    // @spec LIB-024
    [Fact]
    public async Task Limits_a_file_name_to_100_characters_not_counting_its_extension()
    {
        var result = await PlaceNamedFile("Artist", "Album", null, Letters(150), "flac");

        AssertPlacedAt(result, LibraryTree.Flac, $@"FLAC\Artist\Album\{Letters(100)}.flac");
    }

    // @spec LIB-024
    [Fact]
    public async Task Removes_trailing_spaces_and_dots_again_after_shortening()
    {
        var album = Repeat('b', 98) + ". " + Repeat('c', 20);
        var title = Repeat('t', 99) + " " + Repeat('u', 20);

        var result = await PlaceNamedFile("Artist", album, null, title, "ogg");

        AssertPlacedAt(result, LibraryTree.Other, $@"Other\Artist\{Repeat('b', 98)}\{Repeat('t', 99)}.ogg");
    }

    // @spec LIB-025
    [Fact]
    public async Task Shortens_the_title_until_a_path_over_240_characters_fits()
    {
        // E:\Music\MP3\ is 13 characters; two 90-character folders with their separators add 182;
        // "01 - " and ".mp3" add 9. That leaves 36 characters for the title.
        var artist = Repeat('r', 90);
        var album = Repeat('l', 90);

        var result = await PlaceNamedFile(artist, album, 1, Letters(80));

        var expected = $@"MP3\{artist}\{album}\01 - {Letters(36)}.mp3";
        Assert.Equal(240, Abs(expected).Length);
        AssertPlacedAt(result, LibraryTree.Mp3, expected);
    }

    // @spec LIB-025
    [Fact]
    public async Task Leaves_a_title_alone_when_the_path_is_exactly_240_characters()
    {
        var artist = Repeat('r', 90);
        var album = Repeat('l', 90);

        var result = await PlaceNamedFile(artist, album, 1, Letters(36));

        var expected = $@"MP3\{artist}\{album}\01 - {Letters(36)}.mp3";
        Assert.Equal(240, Abs(expected).Length);
        AssertPlacedAt(result, LibraryTree.Mp3, expected);
    }

    // @spec LIB-026
    [Theory]
    [InlineData(" nul. ", "nul_")] // trimmed before the reserved-name check
    [InlineData("CON.", "CON_")] // trimmed before the reserved-name check
    [InlineData("..", "_")] // trimmed before the empty check
    public async Task Applies_the_safe_name_steps_in_order(string given, string expected)
    {
        var result = await PlaceNamedFile(given, given, 1, "Song");

        AssertPlacedAt(result, LibraryTree.Mp3, $@"MP3\{expected}\{expected}\01 - Song.mp3");
    }

    // @spec LIB-026
    [Fact]
    public async Task Applies_the_length_limit_after_the_other_safe_name_steps()
    {
        // Leading spaces are removed before the limit is applied, so the 100 characters kept are
        // letters; replacing happens first, so the kept name starts with the underscore.
        var album = "   ?" + Letters(150);

        var result = await PlaceNamedFile("Artist", album, 1, "Song");

        AssertPlacedAt(result, LibraryTree.Mp3, $@"MP3\Artist\_{Letters(99)}\01 - Song.mp3");
    }

    // @spec LIB-027
    [Fact]
    public async Task Shortens_an_album_folder_name_so_that_it_still_fits_with_its_numeric_suffix()
    {
        var album = Repeat('a', 100);
        SeedLibraryFolder($@"MP3\Artist\{album}", "01 - Theirs.mp3");

        var result = await PlaceNamedFile("Artist", album, 1, "Song");

        AssertPlacedAt(result, LibraryTree.Mp3, $@"MP3\Artist\{Repeat('a', 96)} (2)\01 - Song.mp3");
    }

    // @spec LIB-027
    [Fact]
    public async Task Shortens_a_file_name_so_that_it_still_fits_with_its_numeric_suffix()
    {
        var title = Repeat('t', 100);
        var disc = SeedFileDisc("f1", "MIXTAPE", "one.ogg", "two.ogg");
        var names = new CopiedFileNames("Artist", "Album", null, title, null);

        var first = await PlaceCopied(disc, "one.ogg", names);
        var second = await PlaceCopied(disc, "two.ogg", names);

        AssertPlacedAt(first, LibraryTree.Other, $@"Other\Artist\Album\{title}.ogg");
        AssertPlacedAt(second, LibraryTree.Other, $@"Other\Artist\Album\{Repeat('t', 96)} (2).ogg");
    }

    // @spec LIB-028
    [Fact]
    public async Task Shortens_the_album_folder_for_every_file_of_the_disc_when_a_10_character_title_is_not_enough()
    {
        // The save folder path is 60 characters. \MP3\ adds 5, the 100-character artist folder and
        // its separator 101, "01 - ", a 10-character title and ".mp3" 19. That leaves 54
        // characters for the album folder and its separator takes one more: 240 in all.
        var save = new SaveFolder(@"E:\" + Repeat('s', 57), SaveSerial);
        Fs.SeedFolder(save.Path);
        var artist = Repeat('r', 100);
        var album = Letters(100);
        var disc = SeedDisc("f1", discPaths: new[] { "long.mp3", "short.mp3" }, save: save);

        var longOne = await PlaceCopied(disc, "long.mp3", new CopiedFileNames(artist, album, 1, Letters(80), null));
        var shortOne = await PlaceCopied(disc, "short.mp3", new CopiedFileNames(artist, album, 2, "B", null));

        var expectedLong = $@"MP3\{artist}\{Letters(54)}\01 - {Letters(10)}.mp3";
        Assert.Equal(240, Abs(expectedLong, save).Length);
        AssertPlacedAt(longOne, LibraryTree.Mp3, expectedLong, save);
        AssertPlacedAt(shortOne, LibraryTree.Mp3, $@"MP3\{artist}\{Letters(54)}\02 - B.mp3", save);
    }

    // @spec LIB-029
    [Fact]
    public async Task Refuses_a_placement_whose_path_cannot_be_made_to_fit_in_240_characters()
    {
        // The save folder path is 120 characters. \MP3\ adds 5, the artist folder 101, a
        // 10-character album folder 11, and "01 - ", a 10-character title and ".mp3" 19: 256.
        var save = new SaveFolder(@"E:\" + Repeat('s', 117), SaveSerial);
        Fs.SeedFolder(save.Path);

        var result = await PlaceNamedFile(Repeat('r', 100), Letters(100), 1, Letters(80), save: save);

        Assert.Null(result.Placed);
        Assert.NotNull(result.Error);
        Assert.Equal(LibraryErrorKind.PathTooLong, result.Error!.Kind);
        Assert.NotEqual(LibraryErrorKind.SaveGone, result.Error.Kind);
        Assert.NotEqual(LibraryErrorKind.SaveFull, result.Error.Kind);
        Assert.Empty(Fs.FilesUnder(save.Path));
    }
}
