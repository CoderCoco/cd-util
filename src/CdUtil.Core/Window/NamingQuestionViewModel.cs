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
    private const string NothingHeardMessage = "Didn't catch that";

    private readonly ISpeechToText _speech;
    private readonly NamingBox _box;
    private bool _isListening;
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

    /// <summary>What is shown beside the button after a listen that produced no text; otherwise null.</summary>
    public string? Message => _message;

    /// <summary>
    /// The button was clicked. When not listening, starts a listen; the task completes when
    /// that listen has ended and its result is shown. When listening, stops the listen.
    /// </summary>
    // @spec UI-047, UI-050, UI-051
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

        Set(ref _message, null, nameof(Message));
        Set(ref _isListening, true, nameof(IsListening));
        ListenResult result;
        try
        {
            result = await _speech.ListenAsync(CancellationToken.None);
        }
        finally
        {
            Set(ref _isListening, false, nameof(IsListening));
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
    }
}

/// <summary>The naming question: "What album is this?".</summary>
// @spec UI-001, UI-002
public sealed class NamingQuestionViewModel : ViewModelBase
{
    private const string JustCameOutLine = "The disc that just came out";
    private const string CouldNotLookUpSentence =
        "I couldn't look this one up. Type the name now, or leave it and I'll try again later.";
    private const string PickFailedSentence =
        "Couldn't get that album's details. Check the internet connection and pick it again.";

    private readonly ISession _session;
    private readonly NamingQuestion _question;
    private readonly ObservableCollection<NamingCandidate> _matches;
    private IReadOnlyList<NamingCandidate> _candidates;
    private bool _showingSearchResults;
    private NamingCandidate? _selectedMatch;
    private string _albumText;
    private string _artistText;
    private int _searchNumber;
    private bool _fetchingPick;
    private string? _pickFailedMessage;
    private bool _closed;

    public NamingQuestionViewModel(ISession session, ISpeechToText speech, NamingQuestion question)
    {
        _session = session;
        _question = question;
        _candidates = question.Candidates;
        _matches = new ObservableCollection<NamingCandidate>(question.Candidates);
        // @spec UI-054
        _albumText = question.AlbumText;
        _artistText = question.ArtistText;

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
        : $"The disc inserted at {TimeText.TimeOfDay(_question.Inserted)}";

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
                ? $"{summary} · inserted {TimeText.TimeOfDay(_question.Inserted)}"
                : summary;
        }
    }

    /// <summary>Which part of the disc the question is about, when the disc has both; otherwise null.</summary>
    public string? WhichPartText => !_question.DiscHasBothParts
        ? null
        : _question.Part == PartKind.AudioTracks
            ? "This is about the disc's audio tracks."
            : "This is about the disc's files.";

    /// <summary>The could-not-look-up sentence, when the question was opened for that; otherwise null.</summary>
    // @spec UI-042
    public string? CouldNotLookUpText => _question.CouldNotLookUp ? CouldNotLookUpSentence : null;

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

    // @spec UI-044
    public async Task SearchAsync()
    {
        if (_closed || _fetchingPick)
        {
            return;
        }

        SetPickFailed(null);
        var number = ++_searchNumber;
        var result = await _session.SearchAsync(_albumText, ArtistOrNull, CancellationToken.None);

        // A search that got no answer found nothing out, so what is listed stays.
        if (_closed || number != _searchNumber || !result.Answered)
        {
            return;
        }

        SelectedMatch = null;
        Sync(_matches, result.Results);
        Set(ref _showingSearchResults, true, nameof(ShowingSearchResults));
    }

    public Task UseThisNameAnywayAsync()
    {
        if (_closed || _fetchingPick || !CanUseThisNameAnyway)
        {
            return Task.CompletedTask;
        }

        SetPickFailed(null);
        return _session.UseThisNameAnywayAsync(_albumText, ArtistOrNull, CancellationToken.None);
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
            || _candidates.SequenceEqual(question.Candidates))
        {
            return;
        }

        _candidates = question.Candidates;
        if (!_showingSearchResults)
        {
            if (_selectedMatch is not null && !_candidates.Contains(_selectedMatch))
            {
                SelectedMatch = null;
            }

            Sync(_matches, _candidates);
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
        Raise(nameof(CanConfirm));
        Raise(nameof(CanAnswer));
    }

    private void KeepText()
    {
        if (!_closed)
        {
            _session.SetQuestionText(_albumText, _artistText);
        }
    }
}
