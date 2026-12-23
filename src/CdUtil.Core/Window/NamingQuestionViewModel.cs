using System.Collections.ObjectModel;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>The two boxes of the naming question.</summary>
public enum NamingBox
{
    Album,
    Artist,
}

/// <summary>The speak button beside one box of the naming question.</summary>
// @spec UI-046
public sealed class SpeakButtonViewModel : ViewModelBase
{
    private const string NothingHeardMessage = "Didn't catch that — try again";
    private const string NoMicrophoneMessage = "No microphone found";
    private const string StartingMessage = "Getting ready…";
    private const string RecordingMessage = "Listening…";
    private const string TranscribingMessage = "Working out what was said…";

    private readonly ISpeechToText _speech;
    private readonly NamingBox _box;
    private bool _isListening;
    private bool _isRecording;
    private string? _message;
    private bool _closed;

    public SpeakButtonViewModel(ISpeechToText speech, NamingBox box)
    {
        _speech = speech;
        _box = box;
        _speech.AvailabilityChanged += OnAvailabilityChanged;
    }

    /// <summary>Raised with the text heard for this button's box.</summary>
    internal event Action<string>? TextHeard;

    public NamingBox Box => _box;

    // @spec UI-048
    public bool IsEnabled => _speech.IsAvailable;

    /// <summary>Why the button is disabled, shown on hover; null when enabled.</summary>
    public string? DisabledReason => _speech.IsAvailable ? null : _speech.UnavailableReason;

    // @spec UI-047
    public bool IsListening => _isListening;

    /// <summary>True while the microphone is being recorded for this box.</summary>
    // @spec UI-163
    public bool IsRecording => _isRecording;

    /// <summary>
    /// What is shown beside the button: how a running listen is getting on, why one produced
    /// no text, or that there is no microphone; otherwise null.
    /// </summary>
    public string? Message => _speech.IsMicrophoneMissing ? NoMicrophoneMessage : _message;

    /// <summary>
    /// The button was clicked. When not listening, starts a listen; the task completes when
    /// that listen has ended and its result is shown. When listening, stops the listen.
    /// </summary>
    // @spec UI-047, UI-050, UI-051, UI-163
    public async Task ClickAsync()
    {
        if (_closed)
        {
            return;
        }

        if (_isListening)
        {
            _speech.StopListening();
            return;
        }

        if (!IsEnabled)
        {
            return;
        }

        Set(ref _isListening, true, nameof(IsListening));
        Set(ref _message, StartingMessage, nameof(Message));
        ListenResult result;
        try
        {
            result = await _speech.ListenAsync(CancellationToken.None, new Stages(this));
        }
        finally
        {
            Set(ref _isListening, false, nameof(IsListening));
            Set(ref _isRecording, false, nameof(IsRecording));
            Set(ref _message, null, nameof(Message));
        }

        if (_closed)
        {
            return;
        }

        switch (result.Outcome)
        {
            case ListenOutcome.Text when result.Text is not null:
                TextHeard?.Invoke(result.Text);
                break;
            case ListenOutcome.NothingHeard:
                Set(ref _message, NothingHeardMessage, nameof(Message));
                break;
            case ListenOutcome.NoMicrophone:
                Set(ref _message, NoMicrophoneMessage, nameof(Message));
                break;
            case ListenOutcome.Failed:
                Set(ref _message, result.FailureReason, nameof(Message));
                break;
        }
    }

    /// <summary>The question has gone: stop listening and ignore whatever comes of it.</summary>
    internal void Close()
    {
        _closed = true;
        _speech.AvailabilityChanged -= OnAvailabilityChanged;
        if (_isListening)
        {
            _speech.StopListening();
        }
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e)
    {
        Raise(nameof(IsEnabled));
        Raise(nameof(DisabledReason));
        Raise(nameof(Message));
    }

    private void Reached(ListenStage stage)
    {
        if (_closed || !_isListening)
        {
            return;
        }

        Set(ref _isRecording, stage == ListenStage.Recording, nameof(IsRecording));
        Set(ref _message, stage == ListenStage.Recording ? RecordingMessage : TranscribingMessage, nameof(Message));
    }

    /// <summary>Told at once, on the thread that says so, unlike <see cref="Progress{T}"/>.</summary>
    private sealed class Stages(SpeakButtonViewModel button) : IProgress<ListenStage>
    {
        public void Report(ListenStage value) => button.Reached(value);
    }
}

/// <summary>The naming question: "What album is this?".</summary>
// @spec UI-001, UI-002
public sealed class NamingQuestionViewModel : ViewModelBase
{
    private const string JustCameOutLine = "The disc that just came out";
    private const string NoMatchSentence =
        "No match was found for this disc. Type the name, or leave it for later.";
    private const string NoSureMatchSentence =
        "No sure match was found for this disc. Pick one below or type the name.";
    private const string FilesSentence =
        "This disc's name could not be read from its files. Type the name, or leave it for later.";
    private const string TryLaterSentence = "Type the name, or leave it and the lookup is tried again later.";
    private const string SearchingText = "Searching…";
    private const string NoAlbumToSearchText = "Type an album name to search";
    private const string PickFailedSentence =
        "Couldn't get that album's details. Check the internet connection and pick it again.";

    private readonly ISession _session;
    private NamingQuestion _question;
    private readonly IClock? _clock;
    private readonly ObservableCollection<NamingCandidate> _matches;
    private IReadOnlyList<NamingCandidate> _candidates;
    private bool _showingSearchResults;
    private NamingCandidate? _selectedMatch;
    private string _albumText;
    private string _artistText;
    private string _discNumberText;
    private bool _searching;
    private bool _matchesExchanged;
    private string? _searchStatus;
    private bool _fetchingPick;
    private string? _pickFailedMessage;
    private bool _closed;

    public NamingQuestionViewModel(ISession session, ISpeechToText speech, NamingQuestion question, IClock? clock = null)
    {
        _clock = clock;
        _session = session;
        _question = question;
        _candidates = question.Candidates;
        _matches = new ObservableCollection<NamingCandidate>(question.Candidates);
        // @spec UI-054
        _albumText = question.AlbumText;
        _artistText = question.ArtistText;
        _discNumberText = question.DiscNumberText;

        // @spec UI-046, UI-049
        AlbumSpeak = new SpeakButtonViewModel(speech, NamingBox.Album);
        AlbumSpeak.TextHeard += text =>
        {
            AlbumText = text;
            SelectTextRequested?.Invoke(NamingBox.Album);
        };
        ArtistSpeak = new SpeakButtonViewModel(speech, NamingBox.Artist);
        ArtistSpeak.TextHeard += text =>
        {
            ArtistText = text;
            SelectTextRequested?.Invoke(NamingBox.Artist);
        };
    }

    /// <summary>Raised when the contents of a box are to be selected for editing.</summary>
    public event Action<NamingBox>? SelectTextRequested;

    /// <summary>Which disc the question is for.</summary>
    // @spec UI-040
    public string FirstLine => _question.Origin == NamingQuestionOrigin.DiscJustCameOut
        ? JustCameOutLine
        : $"The disc inserted {TimeText.Moment(_question.Inserted, _clock?.Now)}";

    /// <summary>The count and total length of the part asked about.</summary>
    // @spec UI-041
    public string Summary
    {
        get
        {
            var noun = _question.Part == PartKind.AudioTracks ? "track" : "file";
            var plural = _question.ItemCount == 1 ? "" : "s";
            var summary = $"{_question.ItemCount} {noun}{plural} · {TimeText.Length(_question.TotalLength)}";

            // When the first line does not give the insert time, it goes here.
            return _question.Origin == NamingQuestionOrigin.DiscJustCameOut
                ? $"{summary} · inserted {TimeText.Moment(_question.Inserted, _clock?.Now)}"
                : summary;
        }
    }

    /// <summary>Which part of the disc the question is about, when the disc has both; otherwise null.</summary>
    public string? WhichPartText => !_question.DiscHasBothParts
        ? null
        : _question.Part == PartKind.AudioTracks
            ? "This is about the disc's audio tracks."
            : "This is about the disc's files.";

    /// <summary>Why a name is being asked for.</summary>
    // @spec UI-042, UI-159, UI-173
    public string WhyAskedText => this switch
    {
        { _matches.Count: > 0 } => NoSureMatchSentence,
        // A disc's files are only ever named from what they hold.
        { _question.Part: PartKind.AudioFiles } => FilesSentence,
        { _question.CouldNotLookUp: true } => $"{Sentence(_question.Failure)} {TryLaterSentence}",
        _ => NoMatchSentence,
    };

    /// <summary>False while a search runs, and while a pick is being fetched.</summary>
    // @spec UI-160
    public bool CanSearch => !_searching && !_fetchingPick;

    /// <summary>How the running search is getting on, or how the last one ended; otherwise null.</summary>
    // @spec UI-160, UI-161
    public string? SearchStatus => _searchStatus;

    private static string Sentence(LookupFailure? failure) => failure switch
    {
        { Cause: LookupFailureCause.SiteError, HttpStatus: var status } =>
            $"The lookup site is not answering (error {status}).",
        { Cause: LookupFailureCause.NoConnection } => "No internet connection.",
        { Cause: LookupFailureCause.TimedOut } => "The lookup site took too long to answer.",
        _ => "The lookup got no answer.",
    };

    /// <summary>True when the question is to appear in front of other windows without taking keyboard focus.</summary>
    // @spec UI-052
    public bool ShowInFrontWithoutFocus => _question.Origin == NamingQuestionOrigin.DiscJustCameOut;

    /// <summary>The candidates, or the search results once a search has been run.</summary>
    // @spec UI-043, UI-044
    public IReadOnlyList<NamingCandidate> Matches => _matches;

    public bool ShowingSearchResults => _showingSearchResults;

    public NamingCandidate? SelectedMatch
    {
        get => _selectedMatch;
        set
        {
            if (Set(ref _selectedMatch, value))
            {
                Raise(nameof(CanConfirm));

                // @spec UI-162
                if (value is not null && _matchesExchanged)
                {
                    AlbumText = value.AlbumTitle;
                    ArtistText = value.AlbumArtist;
                }
            }
        }
    }

    // @spec UI-088
    public bool CanConfirm => _selectedMatch is not null && !_fetchingPick;

    /// <summary>False while a pick is being fetched: no searching, no Use this name anyway.</summary>
    // @spec UI-088
    public bool CanAnswer => !_fetchingPick;

    /// <summary>What is shown after a pick that did not succeed; otherwise null.</summary>
    // @spec UI-087
    public string? PickFailedMessage => _pickFailedMessage;

    public string AlbumText
    {
        get => _albumText;
        set
        {
            if (Set(ref _albumText, value ?? ""))
            {
                Raise(nameof(CanUseThisNameAnyway));
                KeepText();
            }
        }
    }

    public string ArtistText
    {
        get => _artistText;
        set
        {
            if (Set(ref _artistText, value ?? ""))
            {
                KeepText();
            }
        }
    }

    /// <summary>Which disc of a set this is, or empty. Digits only.</summary>
    // @spec UI-254
    public string DiscNumberText
    {
        get => _discNumberText;
        set
        {
            var digits = new string((value ?? "").Where(char.IsAsciiDigit).Take(2).ToArray());
            if (Set(ref _discNumberText, digits))
            {
                KeepText();
            }

            // The box still holds what was refused until it is told to read again.
            if (digits != value)
            {
                Raise(nameof(DiscNumberText));
            }
        }
    }

    private int? DiscNumber => int.TryParse(_discNumberText, out var number) && number > 0 ? number : null;

    public SpeakButtonViewModel AlbumSpeak { get; }
    public SpeakButtonViewModel ArtistSpeak { get; }

    // @spec UI-045
    public bool CanUseThisNameAnyway => !string.IsNullOrWhiteSpace(_albumText);

    /// <summary>Confirms the selected match.</summary>
    // @spec UI-043, UI-087, UI-088
    public async Task ConfirmAsync()
    {
        if (_closed || _fetchingPick || _selectedMatch is not { } choice)
        {
            return;
        }

        SetPickFailed(null);
        SetFetchingPick(true);
        try
        {
            if (!await _session.ChooseAsync(choice, CancellationToken.None) && !_closed)
            {
                SetPickFailed(PickFailedSentence);
            }
        }
        finally
        {
            SetFetchingPick(false);
        }
    }

    // @spec UI-044, UI-160, UI-161
    public async Task SearchAsync()
    {
        if (_closed || !CanSearch)
        {
            return;
        }

        SetPickFailed(null);
        var album = _albumText.Trim();
        var artist = ArtistOrNull;
        if (album.Length == 0)
        {
            SetSearchStatus(NoAlbumToSearchText);
            return;
        }

        SetSearching(true);
        SetSearchStatus(SearchingText);
        TextSearchResult result;
        try
        {
            result = await _session.SearchAsync(_albumText, artist, CancellationToken.None, new Retries(this));
        }
        catch
        {
            SetSearchStatus(null);
            throw;
        }
        finally
        {
            SetSearching(false);
        }

        if (_closed)
        {
            return;
        }

        // A search that got no answer found nothing out, so what is listed stays.
        if (!result.Answered)
        {
            SetSearchStatus(Sentence(result.Failure));
            return;
        }

        SelectedMatch = null;
        _matchesExchanged = result.Exchanged;
        Sync(_matches, result.Results);
        Raise(nameof(WhyAskedText));
        Set(ref _showingSearchResults, true, nameof(ShowingSearchResults));
        SetSearchStatus(Outcome(result, album, artist?.Trim()));
    }

    private static string Outcome(TextSearchResult result, string album, string? artist)
    {
        if (result.Results.Count == 0)
        {
            return artist is null ? $"No matches for {album}" : $"No matches for {album} by {artist}";
        }

        var matches = result.Results.Count == 1 ? "1 match" : $"{result.Results.Count} matches";
        return result.Exchanged ? $"{matches} with album and artist the other way round" : matches;
    }

    private void SetSearching(bool searching)
    {
        _searching = searching;
        Raise(nameof(CanSearch));
    }

    private void SetSearchStatus(string? status) => Set(ref _searchStatus, status, nameof(SearchStatus));

    private void Retrying(LookupAttempt attempt)
    {
        if (_searching && !_closed)
        {
            SetSearchStatus(attempt.Number > 1
                ? $"{SearchingText} trying again ({attempt.Number} of {attempt.Allowed})"
                : SearchingText);
        }
    }

    /// <summary>Told at once, on the thread that says so, unlike <see cref="Progress{T}"/>.</summary>
    private sealed class Retries(NamingQuestionViewModel model) : IProgress<LookupAttempt>
    {
        public void Report(LookupAttempt value) => model.Retrying(value);
    }

    public Task UseThisNameAnywayAsync()
    {
        if (_closed || _fetchingPick || !CanUseThisNameAnyway)
        {
            return Task.CompletedTask;
        }

        SetPickFailed(null);
        return _session.UseThisNameAnywayAsync(_albumText, ArtistOrNull, CancellationToken.None, DiscNumber);
    }

    // @spec UI-053
    public void Later()
    {
        if (!_closed)
        {
            _session.Later();
        }
    }

    private string? ArtistOrNull => string.IsNullOrWhiteSpace(_artistText) ? null : _artistText;

    /// <summary>Takes up candidates Session has supplied since the question opened.</summary>
    internal void Update(NamingQuestion question)
    {
        if (question.Disc != _question.Disc || question.Part != _question.Part
            || (_candidates.SequenceEqual(question.Candidates) && question.CouldNotLookUp == _question.CouldNotLookUp))
        {
            return;
        }

        _question = question;
        Raise(nameof(WhyAskedText));
        _candidates = question.Candidates;
        if (!_showingSearchResults)
        {
            if (_selectedMatch is not null && !_candidates.Contains(_selectedMatch))
            {
                SelectedMatch = null;
            }

            Sync(_matches, _candidates);
            Raise(nameof(WhyAskedText));
        }
    }

    internal void Close()
    {
        _closed = true;
        SetPickFailed(null);
        AlbumSpeak.Close();
        ArtistSpeak.Close();
    }

    private void SetPickFailed(string? message) => Set(ref _pickFailedMessage, message, nameof(PickFailedMessage));

    private void SetFetchingPick(bool fetching)
    {
        _fetchingPick = fetching;
        Raise(nameof(CanSearch));
        Raise(nameof(CanConfirm));
        Raise(nameof(CanAnswer));
    }

    private void KeepText()
    {
        if (!_closed)
        {
            _session.SetQuestionText(_albumText, _artistText, _discNumberText);
        }
    }
}
