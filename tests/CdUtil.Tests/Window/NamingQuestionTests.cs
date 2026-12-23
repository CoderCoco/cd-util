using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class NamingQuestionTests
{
    private static readonly NamingCandidate AlbumOne = new("release-1", "Artist A", "Album One", 1998, 15);
    private static readonly NamingCandidate AlbumTwo = new("release-2", "Artist B", "Album Two", 2003, 15);
    private static readonly NamingCandidate FoundOne = new("release-8", "Massive Attack", "Blue Lines", 1991, 9);
    private static readonly NamingCandidate FoundTwo = new("release-9", "Massive Attack", "Blue Lines", 2012, 9);

    // @spec UI-040
    [Fact]
    public void Opened_by_a_disc_finishing_its_first_line_is_The_disc_that_just_came_out()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question() with { Origin = NamingQuestionOrigin.DiscJustCameOut });

        Assert.Equal("The disc that just came out", q.FirstLine);
    }

    // @spec UI-040
    [Fact]
    public void Opened_any_other_way_its_first_line_tells_the_disc_by_when_it_was_inserted()
    {
        var h = new WindowHarness();
        var morning = Views.Question() with
        {
            Origin = NamingQuestionOrigin.Other,
            Inserted = new DateTimeOffset(2026, 12, 21, 10, 5, 0, TimeSpan.Zero),
        };
        var afternoon = morning with { Inserted = new DateTimeOffset(2026, 12, 21, 15, 42, 0, TimeSpan.Zero) };

        var morningLine = h.Ask(morning).FirstLine;
        var afternoonLine = h.Ask(afternoon).FirstLine;

        Assert.False(string.IsNullOrWhiteSpace(morningLine));
        Assert.NotEqual("The disc that just came out", morningLine);
        Assert.NotEqual("The disc that just came out", afternoonLine);
        Assert.NotEqual(morningLine, afternoonLine);
    }

    // @spec UI-041
    [Fact]
    public void Shows_the_track_count_and_total_length_of_an_audio_track_part()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question() with
        {
            Part = PartKind.AudioTracks,
            ItemCount = 15,
            TotalLength = new TimeSpan(0, 58, 12),
        });

        Assert.Contains("15 tracks", q.Summary);
        Assert.Contains("58:12", q.Summary);
    }

    // @spec UI-041
    [Fact]
    public void Shows_the_file_count_and_total_length_of_an_audio_file_part()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question() with
        {
            Part = PartKind.AudioFiles,
            ItemCount = 7,
            TotalLength = new TimeSpan(0, 31, 4),
        });

        Assert.Contains("7 files", q.Summary);
        Assert.Contains("31:04", q.Summary);
    }

    // @spec UI-041
    [Fact]
    public void Says_which_part_it_is_asking_about_when_the_disc_has_both()
    {
        var h = new WindowHarness();

        var tracks = h.Ask(Views.Question() with { DiscHasBothParts = true, Part = PartKind.AudioTracks }).WhichPartText;
        var files = h.Ask(Views.Question() with { DiscHasBothParts = true, Part = PartKind.AudioFiles }).WhichPartText;

        Assert.False(string.IsNullOrWhiteSpace(tracks));
        Assert.False(string.IsNullOrWhiteSpace(files));
        Assert.NotEqual(tracks, files);
    }

    // @spec UI-054
    [Fact]
    public void Starts_with_the_album_and_artist_text_session_gives_it()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question() with { AlbumText = "Blue Lines", ArtistText = "Massive Attack" });

        Assert.Equal("Blue Lines", q.AlbumText);
        Assert.Equal("Massive Attack", q.ArtistText);
    }

    // @spec UI-054
    [Fact]
    public void What_the_person_types_is_told_to_session_so_it_can_be_kept()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "", ArtistText = "Massive Attack" });

        q.AlbumText = "Mezzanine";

        Assert.Equal(("Mezzanine", "Massive Attack"), h.Session.QuestionTexts.Last());

        q.ArtistText = "Massive";

        Assert.Equal(("Mezzanine", "Massive"), h.Session.QuestionTexts.Last());
    }

    // @spec UI-042, UI-159
    [Fact]
    public void Opened_because_a_lookup_got_no_answer_it_adds_that_the_disc_could_not_be_looked_up()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question() with
        {
            CouldNotLookUp = true,
            Failure = new LookupFailure(LookupFailureCause.NoConnection),
        });

        Assert.Equal(
            "No internet connection. Type the name, or leave it and the lookup is tried again later.",
            q.WhyAskedText);
    }

    // @spec UI-042
    [Fact]
    public void Opened_for_any_other_cause_it_does_not_say_the_disc_could_not_be_looked_up()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question() with { CouldNotLookUp = false });

        Assert.DoesNotContain("tried again later", q.WhyAskedText);
    }

    // @spec UI-043
    [Fact]
    public void Lists_the_candidates_with_none_chosen()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question() with { Candidates = new[] { AlbumOne, AlbumTwo } });

        Assert.Equal(new[] { AlbumOne, AlbumTwo }, q.Matches);
        Assert.False(q.ShowingSearchResults);
        Assert.Null(q.SelectedMatch);
        Assert.False(q.CanConfirm);
    }

    // @spec UI-043
    [Fact]
    public async Task Choosing_a_candidate_and_confirming_gives_that_choice_to_session()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { Candidates = new[] { AlbumOne, AlbumTwo } });

        q.SelectedMatch = AlbumTwo;
        Assert.True(q.CanConfirm);
        Assert.Empty(h.Session.Choices);

        await q.ConfirmAsync();

        Assert.Equal(new[] { AlbumTwo }, h.Session.Choices);
    }

    // @spec UI-044
    [Fact]
    public async Task A_search_shows_its_results_in_place_of_the_candidates()
    {
        var h = new WindowHarness();
        h.Session.SearchResult = new TextSearchResult(true, new[] { FoundOne, FoundTwo });
        var q = h.Ask(Views.Question() with { Candidates = new[] { AlbumOne, AlbumTwo } });
        q.AlbumText = "Blue Lines";
        q.ArtistText = "Massive Attack";

        await q.SearchAsync();

        Assert.Equal(new[] { ("Blue Lines", (string?)"Massive Attack") }, h.Session.Searches);
        Assert.True(q.ShowingSearchResults);
        Assert.Equal(new[] { FoundOne, FoundTwo }, q.Matches);
        Assert.Equal("Massive Attack", q.Matches[1].AlbumArtist);
        Assert.Equal("Blue Lines", q.Matches[1].AlbumTitle);
        Assert.Equal(2012, q.Matches[1].Year);
        Assert.Equal(9, q.Matches[1].TrackCount);
    }

    // @spec UI-044, UI-043
    [Fact]
    public async Task A_search_result_can_be_chosen_and_confirmed()
    {
        var h = new WindowHarness();
        h.Session.SearchResult = new TextSearchResult(true, new[] { FoundOne, FoundTwo });
        var q = h.Ask(Views.Question() with { Candidates = new[] { AlbumOne } });
        q.AlbumText = "Blue Lines";
        await q.SearchAsync();

        q.SelectedMatch = FoundOne;
        await q.ConfirmAsync();

        Assert.Equal(new[] { FoundOne }, h.Session.Choices);
    }

    // @spec UI-045
    [Fact]
    public void Use_this_name_anyway_is_shown_only_while_the_album_box_has_text()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "", ArtistText = "Massive Attack" });
        Assert.False(q.CanUseThisNameAnyway);

        q.AlbumText = "Mezzanine";
        Assert.True(q.CanUseThisNameAnyway);

        q.AlbumText = "";
        Assert.False(q.CanUseThisNameAnyway);
    }

    // @spec UI-045
    [Theory]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void Use_this_name_anyway_is_not_shown_for_an_album_box_holding_only_whitespace(string album)
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "Mezzanine" });

        q.AlbumText = album;

        Assert.False(q.CanUseThisNameAnyway);
    }

    // @spec UI-045
    [Fact]
    public async Task Use_this_name_anyway_gives_the_typed_album_and_artist_to_session()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "Home Recordings", ArtistText = "Aunt May" });

        await q.UseThisNameAnywayAsync();

        Assert.Equal(new[] { ("Home Recordings", (string?)"Aunt May") }, h.Session.UseAnywayRequests);
    }

    // @spec UI-254
    [Theory]
    [InlineData("2", "2", 2)]
    [InlineData("disc 12x3", "12", 12)]
    [InlineData("0", "0", null)]
    [InlineData("", "", null)]
    public async Task The_disc_number_box_keeps_two_digits_and_goes_with_the_typed_name(string typed, string kept, int? sent)
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "Gold" });

        q.DiscNumberText = typed;
        await q.UseThisNameAnywayAsync();

        Assert.Equal(kept, q.DiscNumberText);
        Assert.Equal(new[] { sent }, h.Session.UseAnywayDiscNumbers);
    }

    // @spec UI-254
    [Fact]
    public void The_disc_number_box_starts_with_what_was_typed_before()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { DiscNumberText = "2" });

        Assert.Equal("2", q.DiscNumberText);
    }

    // @spec UI-046
    [Fact]
    public void Offers_a_speak_button_beside_the_album_box_and_beside_the_artist_box()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question());

        Assert.Equal(NamingBox.Album, q.AlbumSpeak.Box);
        Assert.Equal(NamingBox.Artist, q.ArtistSpeak.Box);
        Assert.True(q.AlbumSpeak.IsEnabled);
        Assert.True(q.ArtistSpeak.IsEnabled);
    }

    // @spec UI-047
    [Fact]
    public async Task A_speak_button_shows_listening_while_speech_listens_for_its_box()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question());

        var listening = q.ArtistSpeak.ClickAsync();

        Assert.Equal(1, h.Speech.ListenCalls);
        Assert.True(q.ArtistSpeak.IsListening);
        Assert.False(q.AlbumSpeak.IsListening);

        h.Speech.Finish(new ListenResult(ListenOutcome.Text, "Portishead", null));
        await listening;

        Assert.False(q.ArtistSpeak.IsListening);
    }

    // @spec UI-047
    [Fact]
    public async Task Clicking_a_listening_speak_button_stops_the_listening()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question());
        var listening = q.AlbumSpeak.ClickAsync();

        await q.AlbumSpeak.ClickAsync();

        Assert.Equal(1, h.Speech.StopCalls);
        Assert.Equal(1, h.Speech.ListenCalls);

        h.Speech.Finish(new ListenResult(ListenOutcome.Text, "Dummy", null));
        await listening;

        Assert.False(q.AlbumSpeak.IsListening);
        Assert.Equal("Dummy", q.AlbumText);
    }

    // @spec UI-048
    [Fact]
    public void While_speech_is_unavailable_both_speak_buttons_are_disabled_with_the_reason()
    {
        var h = new WindowHarness();
        h.Speech.SetAvailability(false, "No microphone found");

        var q = h.Ask(Views.Question());

        Assert.False(q.AlbumSpeak.IsEnabled);
        Assert.False(q.ArtistSpeak.IsEnabled);
        Assert.Equal("No microphone found", q.AlbumSpeak.DisabledReason);
        Assert.Equal("No microphone found", q.ArtistSpeak.DisabledReason);
    }

    // @spec UI-048
    [Fact]
    public void Speak_buttons_follow_speech_becoming_unavailable_and_available_again()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question());
        Assert.True(q.AlbumSpeak.IsEnabled);
        Assert.Null(q.AlbumSpeak.DisabledReason);

        h.Speech.SetAvailability(false, "No microphone found");

        Assert.False(q.AlbumSpeak.IsEnabled);
        Assert.False(q.ArtistSpeak.IsEnabled);
        Assert.Equal("No microphone found", q.ArtistSpeak.DisabledReason);

        h.Speech.SetAvailability(true, null);

        Assert.True(q.AlbumSpeak.IsEnabled);
        Assert.True(q.ArtistSpeak.IsEnabled);
        Assert.Null(q.ArtistSpeak.DisabledReason);
    }

    // @spec UI-049
    [Fact]
    public async Task Spoken_text_replaces_the_album_boxs_contents_and_is_selected_and_nothing_else_happens()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "old album", ArtistText = "old artist", Candidates = new[] { AlbumOne } });
        var selected = new List<NamingBox>();
        q.SelectTextRequested += selected.Add;

        var listening = q.AlbumSpeak.ClickAsync();
        h.Speech.Finish(new ListenResult(ListenOutcome.Text, "Blue Lines", null));
        await listening;

        Assert.Equal("Blue Lines", q.AlbumText);
        Assert.Equal("old artist", q.ArtistText);
        Assert.Equal(new[] { NamingBox.Album }, selected);
        Assert.Equal(0, h.Session.SearchAndNamingActions);
        Assert.False(q.ShowingSearchResults);
        Assert.Null(q.AlbumSpeak.Message);
    }

    // @spec UI-049
    [Fact]
    public async Task Spoken_text_replaces_the_artist_boxs_contents_and_is_selected_and_nothing_else_happens()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "old album", ArtistText = "old artist" });
        var selected = new List<NamingBox>();
        q.SelectTextRequested += selected.Add;

        var listening = q.ArtistSpeak.ClickAsync();
        h.Speech.Finish(new ListenResult(ListenOutcome.Text, "Massive Attack", null));
        await listening;

        Assert.Equal("Massive Attack", q.ArtistText);
        Assert.Equal("old album", q.AlbumText);
        Assert.Equal(new[] { NamingBox.Artist }, selected);
        Assert.Equal(0, h.Session.SearchAndNamingActions);
    }

    // @spec UI-050
    [Fact]
    public async Task When_nothing_was_heard_Didnt_catch_that_shows_beside_that_boxs_speak_button()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "kept", ArtistText = "kept too" });

        var listening = q.AlbumSpeak.ClickAsync();
        h.Speech.Finish(new ListenResult(ListenOutcome.NothingHeard, null, null));
        await listening;

        Assert.Equal("Didn't catch that — try again", q.AlbumSpeak.Message);
        Assert.Null(q.ArtistSpeak.Message);
        Assert.False(q.AlbumSpeak.IsListening);
        Assert.Equal("kept", q.AlbumText);
    }

    // @spec UI-051
    [Fact]
    public async Task When_listening_failed_the_reason_shows_beside_that_boxs_speak_button()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { AlbumText = "kept", ArtistText = "kept too" });

        var listening = q.ArtistSpeak.ClickAsync();
        h.Speech.Finish(new ListenResult(ListenOutcome.Failed, null, "The speech model could not be loaded"));
        await listening;

        Assert.Equal("The speech model could not be loaded", q.ArtistSpeak.Message);
        Assert.Null(q.AlbumSpeak.Message);
        Assert.False(q.ArtistSpeak.IsListening);
        Assert.Equal("kept too", q.ArtistText);
    }

    // @spec UI-052
    [Fact]
    public void Opened_by_a_disc_finishing_it_is_to_appear_in_front_without_taking_keyboard_focus()
    {
        var h = new WindowHarness();

        var q = h.Ask(Views.Question() with { Origin = NamingQuestionOrigin.DiscJustCameOut });

        Assert.True(q.ShowInFrontWithoutFocus);
    }

    // @spec UI-053
    [Fact]
    public void Later_asks_session_and_the_question_closes()
    {
        var h = new WindowHarness();
        var q = h.Ask(Views.Question() with { Candidates = new[] { AlbumOne } });
        Assert.NotNull(h.Window.NamingQuestion);

        q.Later();

        Assert.Equal(1, h.Session.LaterCalls);
        Assert.Null(h.Window.NamingQuestion);
        Assert.Equal(0, h.Session.SearchAndNamingActions);
    }
}
