using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

internal sealed partial class FakeNaming : INaming
{
    private readonly List<string> _log;
    private readonly List<TaskCompletionSource<bool>> _heldRetries = new();

    public FakeNaming(List<string> log) => _log = log;

    public List<(DiscIdentity Disc, PartKind Part)> BeginCalls { get; } = new();

    public List<DiscIdentity> LookAgainCalls { get; } = new();

    public Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        LookAgainCalls.Add(disc);
        return Task.CompletedTask;
    }

    public List<(RetryTrigger Trigger, DiscIdentity? Disc)> RetryCalls { get; } = new();

    /// <summary>When true a retry stays running until the test calls <see cref="FinishRetries"/>.</summary>
    public bool HoldRetries { get; set; }

    public List<(DiscIdentity Disc, bool Mark)> MarkCalls { get; } = new();

    public Task MarkDamageAsync(DiscIdentity disc, bool mark, CancellationToken cancellationToken)
    {
        MarkCalls.Add((disc, mark));
        return Task.CompletedTask;
    }

    public int CompletePendingCalls { get; private set; }

    public Dictionary<(DiscIdentity, PartKind), SuggestedText> Suggested { get; } = new();

    public TextSearchResult SearchAnswer { get; set; } = new(true, Array.Empty<NamingCandidate>());

    public List<(DiscIdentity Disc, PartKind Part, string Album, string? Artist)> SearchCalls { get; } = new();

    public List<(DiscIdentity Disc, PartKind Part, NamingCandidate Choice)> ChooseCalls { get; } = new();

    public List<(DiscIdentity Disc, PartKind Part, string Album, string? Artist)> UseAnywayCalls { get; } = new();

    /// <summary>What Naming does once the person has answered: set by the harness to record the name and raise the change.</summary>
    public Action<DiscIdentity, PartKind, string, string>? OnAnswered { get; set; }

    public event EventHandler<NamingChangedEvent>? NamingChanged;

    public Task BeginAsync(DiscIdentity disc, PartKind part, CancellationToken cancellationToken)
    {
        BeginCalls.Add((disc, part));
        return Task.CompletedTask;
    }

    public Task RetryAsync(RetryTrigger trigger, DiscIdentity? disc, CancellationToken cancellationToken)
    {
        _log.Add($"Naming.Retry:{trigger}");
        RetryCalls.Add((trigger, disc));
        if (!HoldRetries)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource<bool>();
        _heldRetries.Add(tcs);
        return tcs.Task;
    }

    public void FinishRetries()
    {
        foreach (var tcs in _heldRetries.ToList())
        {
            tcs.TrySetResult(true);
        }

        _heldRetries.Clear();
    }

    public SuggestedText GetSuggestedText(DiscIdentity disc, PartKind part) =>
        Suggested.TryGetValue((disc, part), out var text) ? text : new SuggestedText(null, null);

    public Task<TextSearchResult> SearchAsync(DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null)
    {
        SearchCalls.Add((disc, part, album, artist));
        return Task.FromResult(SearchAnswer);
    }

    /// <summary>When true, a pick does not succeed: nothing is recorded and false is returned.</summary>
    public bool PickFails { get; set; }

    /// <summary>When set, a pick is still being fetched until the test completes this; true applies it.</summary>
    public TaskCompletionSource<bool>? HeldPick { get; set; }

    public List<(DiscIdentity Disc, IReadOnlyList<SongEdit> Songs)> SongEdits { get; } = new();

    public Task EditSongsAsync(DiscIdentity disc, IReadOnlyList<SongEdit> songs, CancellationToken cancellationToken)
    {
        SongEdits.Add((disc, songs));
        return Task.CompletedTask;
    }

    public async Task<bool> ChooseAsync(DiscIdentity disc, PartKind part, NamingCandidate choice, CancellationToken cancellationToken)
    {
        ChooseCalls.Add((disc, part, choice));
        if (PickFails || (HeldPick is { } held && !await held.Task))
        {
            return false;
        }

        OnAnswered?.Invoke(disc, part, choice.AlbumArtist, choice.AlbumTitle);
        return true;
    }

    public Task<GivenName?> GiveNameToCopiedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Session names no files.");

    public Task WriteTagsToCopiedFileAsync(string localFilePath, DiscIdentity disc, string discPath, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Session writes no tags.");

    public Task WriteTagsToPlacedFileAsync(DiscIdentity disc, string discPath, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Session writes no tags.");

    public Task UseThisNameAnywayAsync(DiscIdentity disc, PartKind part, string album, string? artist, CancellationToken cancellationToken, int? discNumber = null)
    {
        UseAnywayCalls.Add((disc, part, album, artist));
        OnAnswered?.Invoke(disc, part, artist ?? "Unknown Artist", album);
        return Task.CompletedTask;
    }

    public Task WriteTagsToEncodedFileAsync(string localFilePath, DiscIdentity disc, int trackNumber, NamingResult? result, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Session writes no tags.");

    public Task FillInAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;

    public TaskCompletionSource? HoldCompletePending { get; set; }

    public Task CompletePendingAsync(CancellationToken cancellationToken)
    {
        _log.Add("Naming.CompletePending");
        CompletePendingCalls++;
        return HoldCompletePending?.Task ?? Task.CompletedTask;
    }

    public void RaiseNamingChanged(DiscIdentity disc, PartKind part, NamingStatus status) =>
        NamingChanged?.Invoke(this, new NamingChangedEvent(disc, part, status));
}
