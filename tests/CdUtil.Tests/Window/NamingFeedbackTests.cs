using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>What the naming question says about why it asks, about a search and about listening.</summary>
public class NamingFeedbackTests
{
    private static readonly NamingCandidate FoundOne = new("release-8", "Massive Attack", "Blue Lines", 1991, 9);
    private static readonly NamingCandidate FoundTwo = new("release-9", "Massive Attack", "Blue Lines", 2012, 9);

    private readonly WindowHarness h = new();

    private NamingQuestionViewModel Ask(string album = "Blue Lines", string artist = "Massive Attack") =>
        h.Ask(Views.Question() with { AlbumText = album, ArtistText = artist });

    private static TextSearchResult NoAnswer(LookupFailureCause cause, int? status = null) =>
        new(false, Array.Empty<NamingCandidate>(), new LookupFailure(cause, status));

    // @spec UI-159
    [Fact]
    public void A_disc_that_was_not_found_is_said_to_have_no_match()
    {
        var q = h.Ask(Views.Question());

        Assert.Equal("No match was found for this disc. Type the name, or leave it for later.", q.WhyAskedText);
    }

    // @spec UI-159
    [Theory]
    [InlineData(LookupFailureCause.SiteError, 503,
        "The lookup site is not answering (error 503). Type the name, or leave it and the lookup is tried again later.")]
    [InlineData(LookupFailureCause.NoConnection, null,
        "No internet connection. Type the name, or leave it and the lookup is tried again later.")]
    [InlineData(LookupFailureCause.TimedOut, null,
        "The lookup site took too long to answer. Type the name, or leave it and the lookup is tried again later.")]
    public void A_disc_that_could_not_be_looked_up_says_why(LookupFailureCause cause, int? status, string expected)
    {
        var q = h.Ask(Views.Question() with { CouldNotLookUp = true, Failure = new LookupFailure(cause, status) });

        Assert.Equal(expected, q.WhyAskedText);
    }

    // @spec UI-173
    [Fact]
    public void With_possible_matches_listed_it_asks_for_one_to_be_picked()
    {
        var q = h.Ask(Views.Question() with { Candidates = new[] { FoundOne, FoundTwo } });

        Assert.Equal("No sure match was found for this disc. Pick one below or type the name.", q.WhyAskedText);
    }

    // @spec UI-173
    [Fact]
    public async Task Matches_a_search_lists_change_why_it_is_asked()
    {
        h.Session.SearchResult = new TextSearchResult(true, new[] { FoundOne });
        var q = Ask();
        var changed = new List<string?>();
        q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await q.SearchAsync();

        Assert.Equal("No sure match was found for this disc. Pick one below or type the name.", q.WhyAskedText);
        Assert.Contains(nameof(q.WhyAskedText), changed);
    }

    // @spec UI-173
    [Fact]
    public void A_files_part_is_said_to_have_no_name_in_its_files()
    {
        var q = h.Ask(Views.Question() with { Part = PartKind.AudioFiles });

        Assert.Equal("This disc's name could not be read from its files. Type the name, or leave it for later.", q.WhyAskedText);
    }

    // @spec UI-173
    [Fact]
    public void A_lookup_with_no_recorded_cause_is_said_to_have_got_no_answer()
    {
        var q = h.Ask(Views.Question() with { CouldNotLookUp = true });

        Assert.Equal("The lookup got no answer. Type the name, or leave it and the lookup is tried again later.", q.WhyAskedText);
    }

    // @spec UI-160
    [Fact]
    public async Task While_a_search_runs_search_is_disabled_and_the_window_says_searching()
    {
        h.Session.HeldSearch = new TaskCompletionSource<TextSearchResult>();
        var q = Ask();
        Assert.True(q.CanSearch);
        Assert.Null(q.SearchStatus);
        var changed = new List<string?>();
        q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        var search = q.SearchAsync();

        Assert.False(q.CanSearch);
        Assert.Equal("Searching…", q.SearchStatus);
        Assert.Contains(nameof(q.CanSearch), changed);
        Assert.Contains(nameof(q.SearchStatus), changed);
        await q.SearchAsync();
        Assert.Single(h.Session.Searches);

        h.Session.HeldSearch.SetResult(new TextSearchResult(true, new[] { FoundOne }));
        await search.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(q.CanSearch);
    }

    // @spec UI-160
    [Fact]
    public async Task A_further_attempt_is_shown_with_its_number_until_the_request_gets_through()
    {
        h.Session.HeldSearch = new TaskCompletionSource<TextSearchResult>();
        var q = Ask();
        var search = q.SearchAsync();

        h.Session.Retrying!.Report(new LookupAttempt(2, 4));
        Assert.Equal("Searching… trying again (2 of 4)", q.SearchStatus);

        h.Session.Retrying.Report(new LookupAttempt(1, 4));
        Assert.Equal("Searching…", q.SearchStatus);

        h.Session.HeldSearch.SetResult(new TextSearchResult(true, new[] { FoundOne }));
        await search.WaitAsync(TimeSpan.FromSeconds(5));
        h.Session.Retrying.Report(new LookupAttempt(3, 4));

        Assert.Equal("1 match", q.SearchStatus);
    }

    // @spec UI-161
    [Theory]
    [InlineData(false, "2 matches")]
    [InlineData(true, "2 matches with album and artist the other way round")]
    public async Task A_search_that_finds_matches_says_how_many(bool exchanged, string expected)
    {
        h.Session.SearchResult = new TextSearchResult(true, new[] { FoundOne, FoundTwo }, Exchanged: exchanged);
        var q = Ask();

        await q.SearchAsync();

        Assert.Equal(expected, q.SearchStatus);
    }

    // @spec UI-161
    [Theory]
    [InlineData("Blue Lines", "Massive Attack", "No matches for Blue Lines by Massive Attack")]
    [InlineData("Blue Lines", " ", "No matches for Blue Lines")]
    public async Task A_search_that_finds_nothing_names_what_was_searched(string album, string artist, string expected)
    {
        h.Session.HeldSearch = new TaskCompletionSource<TextSearchResult>();
        var q = Ask(album, artist);
        var search = q.SearchAsync();
        q.AlbumText = "Something else";

        h.Session.HeldSearch.SetResult(new TextSearchResult(true, Array.Empty<NamingCandidate>()));
        await search.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(expected, q.SearchStatus);
    }

    // @spec UI-161
    [Theory]
    [InlineData(LookupFailureCause.SiteError, 503, "The lookup site is not answering (error 503).")]
    [InlineData(LookupFailureCause.NoConnection, null, "No internet connection.")]
    [InlineData(LookupFailureCause.TimedOut, null, "The lookup site took too long to answer.")]
    public async Task A_search_without_an_answer_says_why_and_keeps_what_was_listed(
        LookupFailureCause cause, int? status, string expected)
    {
        h.Session.SearchResult = NoAnswer(cause, status);
        var q = h.Ask(Views.Question() with { Candidates = new[] { FoundOne }, AlbumText = "Blue Lines" });

        await q.SearchAsync();

        Assert.Equal(expected, q.SearchStatus);
        Assert.Equal(new[] { FoundOne }, q.Matches);
        Assert.True(q.CanSearch);
    }

    // @spec UI-162
    [Fact]
    public async Task Choosing_a_match_found_the_other_way_round_fills_the_fields_from_it()
    {
        h.Session.SearchResult = new TextSearchResult(true, new[] { FoundOne }, Exchanged: true);
        var q = Ask("Massive Attack", "Blue Lines");
        await q.SearchAsync();
        Assert.Equal(("Massive Attack", "Blue Lines"), (q.AlbumText, q.ArtistText));

        q.SelectedMatch = q.Matches[0];

        Assert.Equal(("Blue Lines", "Massive Attack"), (q.AlbumText, q.ArtistText));
        Assert.Equal(("Blue Lines", "Massive Attack"), h.Session.QuestionTexts.Last());
    }

    // @spec UI-162
    [Fact]
    public async Task Choosing_a_match_found_as_typed_leaves_the_fields()
    {
        h.Session.SearchResult = new TextSearchResult(true, new[] { FoundOne });
        var q = Ask("blue", "massive");
        await q.SearchAsync();

        q.SelectedMatch = q.Matches[0];

        Assert.Equal(("blue", "massive"), (q.AlbumText, q.ArtistText));
    }

    // @spec UI-163, UI-047
    [Fact]
    public async Task A_listen_shows_recording_then_working_out_what_was_said()
    {
        var q = Ask();

        var click = q.AlbumSpeak.ClickAsync();

        // The press shows at once, though the microphone is not yet recording.
        Assert.True(q.AlbumSpeak.IsListening);
        Assert.False(q.AlbumSpeak.IsRecording);
        Assert.False(string.IsNullOrEmpty(q.AlbumSpeak.Message));

        h.Speech.Report(ListenStage.Recording);
        Assert.True(q.AlbumSpeak.IsRecording);
        Assert.Equal("Listening…", q.AlbumSpeak.Message);
        Assert.False(q.ArtistSpeak.IsRecording);
        Assert.Null(q.ArtistSpeak.Message);

        h.Speech.Report(ListenStage.Transcribing);
        Assert.False(q.AlbumSpeak.IsRecording);
        Assert.Equal("Working out what was said…", q.AlbumSpeak.Message);

        h.Speech.Finish(new ListenResult(ListenOutcome.Text, "Mezzanine", null));
        await click.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(q.AlbumSpeak.IsRecording);
        Assert.Null(q.AlbumSpeak.Message);
    }

    // @spec UI-163, UI-050
    [Fact]
    public async Task A_listen_that_gives_no_text_says_it_was_not_caught()
    {
        var q = Ask();
        var click = q.ArtistSpeak.ClickAsync();
        h.Speech.Report(ListenStage.Recording);

        h.Speech.Finish(new ListenResult(ListenOutcome.NothingHeard, null, null));
        await click.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(q.ArtistSpeak.IsRecording);
        Assert.Equal("Didn't catch that — try again", q.ArtistSpeak.Message);
    }

    // @spec UI-163
    [Fact]
    public async Task A_listen_that_finds_no_microphone_says_so()
    {
        var q = Ask();
        var click = q.AlbumSpeak.ClickAsync();

        h.Speech.Finish(new ListenResult(ListenOutcome.NoMicrophone, null, null));
        await click.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("No microphone found", q.AlbumSpeak.Message);
    }

    // The button is disabled then, so the words have to be there without a press.
    // @spec UI-163
    [Fact]
    public void Without_a_microphone_both_fields_say_so_until_one_is_there()
    {
        h.Speech.SetMicrophoneMissing(true);
        var q = Ask();
        Assert.Equal("No microphone found", q.AlbumSpeak.Message);
        Assert.Equal("No microphone found", q.ArtistSpeak.Message);
        var changed = new List<string?>();
        q.AlbumSpeak.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        h.Speech.SetMicrophoneMissing(false);

        Assert.Null(q.AlbumSpeak.Message);
        Assert.Contains(nameof(q.AlbumSpeak.Message), changed);
    }
}
