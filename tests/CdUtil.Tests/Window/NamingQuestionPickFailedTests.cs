using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class NamingQuestionPickFailedTests
{
    private const string Message =
        "Couldn't get that album's details. Check the internet connection and pick it again.";

    private static readonly NamingCandidate AlbumOne = new("release-1", "Artist A", "Album One", 1998, 15);
    private static readonly NamingCandidate AlbumTwo = new("release-2", "Artist B", "Album Two", 2003, 15);

    private readonly WindowHarness h = new();

    private NamingQuestionViewModel Ask() =>
        h.Ask(Views.Question() with { Candidates = new[] { AlbumOne, AlbumTwo }, AlbumText = "Album", ArtistText = "Artist" });

    private async Task<NamingQuestionViewModel> AskAndFailToPick()
    {
        var q = Ask();
        h.Session.ChooseResult = Task.FromResult(false);
        q.SelectedMatch = AlbumOne;
        await q.ConfirmAsync();
        return q;
    }

    // @spec UI-087
    [Fact]
    public async Task A_pick_that_did_not_succeed_leaves_the_question_open_and_says_so()
    {
        var q = Ask();
        var changed = new List<string?>();
        q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        h.Session.ChooseResult = Task.FromResult(false);
        q.SelectedMatch = AlbumOne;

        await q.ConfirmAsync();

        Assert.Same(q, h.Window.NamingQuestion);
        Assert.Equal(Message, q.PickFailedMessage);
        Assert.Contains(nameof(q.PickFailedMessage), changed);
        Assert.Equal(new[] { AlbumOne, AlbumTwo }, q.Matches);
        Assert.Equal(("Album", "Artist"), (q.AlbumText, q.ArtistText));
    }

    // @spec UI-087
    [Fact]
    public async Task The_message_is_gone_as_soon_as_the_person_picks_again()
    {
        var q = await AskAndFailToPick();
        Assert.Equal(Message, q.PickFailedMessage);
        var pending = new TaskCompletionSource<bool>();
        h.Session.ChooseResult = pending.Task;
        q.SelectedMatch = AlbumTwo;

        var pick = q.ConfirmAsync();

        Assert.Null(q.PickFailedMessage);
        pending.SetResult(true);
        await pick.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(q.PickFailedMessage);
    }

    // @spec UI-087
    [Fact]
    public async Task The_message_is_gone_when_the_person_searches()
    {
        var q = await AskAndFailToPick();
        Assert.Equal(Message, q.PickFailedMessage);

        await q.SearchAsync();

        Assert.Null(q.PickFailedMessage);
    }

    // @spec UI-087
    [Fact]
    public async Task The_message_is_gone_once_the_person_closes_the_question()
    {
        var q = await AskAndFailToPick();
        Assert.Equal(Message, q.PickFailedMessage);

        q.Later();
        var reopened = Ask();

        Assert.Null(reopened.PickFailedMessage);
    }

    // @spec UI-087
    [Fact]
    public async Task The_message_is_gone_when_the_person_uses_this_name_anyway()
    {
        var q = await AskAndFailToPick();
        Assert.Equal(Message, q.PickFailedMessage);

        await q.UseThisNameAnywayAsync();

        Assert.Null(q.PickFailedMessage);
    }

    // @spec UI-088
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_a_pick_is_being_fetched_confirming_searching_and_use_anyway_are_disabled(bool succeeds)
    {
        var q = Ask();
        var pending = new TaskCompletionSource<bool>();
        h.Session.ChooseResult = pending.Task;
        q.SelectedMatch = AlbumOne;
        var changed = new List<string?>();
        q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        var pick = q.ConfirmAsync();

        Assert.False(q.CanConfirm);
        Assert.False(q.CanAnswer);
        Assert.Contains(nameof(q.CanConfirm), changed);
        Assert.Contains(nameof(q.CanAnswer), changed);
        await q.ConfirmAsync();
        await q.SearchAsync();
        await q.UseThisNameAnywayAsync();
        Assert.Equal(1, h.Session.SearchAndNamingActions);

        changed.Clear();
        pending.SetResult(succeeds);
        await pick.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(q.CanConfirm);
        Assert.True(q.CanAnswer);
        Assert.Contains(nameof(q.CanConfirm), changed);
        Assert.Contains(nameof(q.CanAnswer), changed);
    }

    // @spec UI-088
    [Fact]
    public async Task Later_stays_available_while_a_pick_is_being_fetched()
    {
        var q = Ask();
        var pending = new TaskCompletionSource<bool>();
        h.Session.ChooseResult = pending.Task;
        q.SelectedMatch = AlbumOne;
        var pick = q.ConfirmAsync();

        q.Later();

        Assert.Equal(1, h.Session.LaterCalls);
        Assert.Null(h.Window.NamingQuestion);
        pending.SetResult(false);
        await pick.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(q.PickFailedMessage);
    }
}
