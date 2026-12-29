using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Window.Fakes;

/// <summary>Session as the Window sees it: a view the test sets and a record of every request.</summary>
internal sealed partial class FakeSession : ISession
{
    public SessionView View { get; set; } = Views.MainView();

    /// <summary>When set, Later answers the way Session does: by closing the question.</summary>
    public ISessionEvents? Events { get; set; }

    public string ReportText { get; set; } = "";

    public Dictionary<DiscIdentity, DiscRecordEntry> Records { get; } = new();
    public List<DiscIdentity> LookAgainRequests { get; } = new();

    /// <summary>When set, a look again stays running until it completes.</summary>
    public TaskCompletionSource? HeldLookAgain { get; set; }

    public Task<DiscRecordEntry?> GetDiscRecordAsync(DiscIdentity disc, CancellationToken cancellationToken)
        => Task.FromResult(Records.GetValueOrDefault(disc));

    public Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        LookAgainRequests.Add(disc);
        return HeldLookAgain?.Task ?? Task.CompletedTask;
    }
    public TextSearchResult SearchResult { get; set; } = new(true, Array.Empty<NamingCandidate>());

    public int RequestSetupCalls { get; private set; }
    public List<(DriveKey? Drive, string? Path)> SetupChoices { get; } = new();
    public int ConfirmSetupCalls { get; private set; }
    public int CancelSetupCalls { get; private set; }
    public List<bool> VerifyRequests { get; } = new();
    public List<bool> EjectWhenReadRequests { get; } = new();
    public List<OutputFormats> OutputFormatsRequests { get; } = new();
    public List<(DiscIdentity Disc, PartKind Part)> OpenQuestionRequests { get; } = new();
    public List<(string Album, string Artist)> QuestionTexts { get; } = new();
    public List<(string Album, string? Artist)> Searches { get; } = new();
    public List<NamingCandidate> Choices { get; } = new();
    public List<(string Album, string? Artist)> UseAnywayRequests { get; } = new();
    public int LaterCalls { get; private set; }
    public List<string> ReportTextRequests { get; } = new();
    public int OtherCalls { get; private set; }
    public int RipAgainCalls { get; private set; }
    public int TryThoseAgainCalls { get; private set; }
    public List<DiscIdentity> TryAgainRequests { get; } = new();
    public List<DiscIdentity> ForgetRequests { get; } = new();
    public List<DiscIdentity> MakeReportRequests { get; } = new();

    public Task<bool> StartAsync(ISessionEvents events, CancellationToken cancellationToken)
    {
        Events = events;
        return Task.FromResult(true);
    }

    public void RequestSetup() => RequestSetupCalls++;

    public Task ChooseSetupAsync(DriveKey? drive, string? saveFolderPath, CancellationToken cancellationToken)
    {
        SetupChoices.Add((drive, saveFolderPath));
        return Task.CompletedTask;
    }

    public Task ConfirmSetupAsync(CancellationToken cancellationToken)
    {
        ConfirmSetupCalls++;
        return Task.CompletedTask;
    }

    public Task CancelSetupAsync(CancellationToken cancellationToken)
    {
        CancelSetupCalls++;
        return Task.CompletedTask;
    }

    public Task SetVerifyAsync(bool verify, CancellationToken cancellationToken)
    {
        VerifyRequests.Add(verify);
        return Task.CompletedTask;
    }

    public Task SetOutputFormatsAsync(OutputFormats formats, CancellationToken cancellationToken)
    {
        OutputFormatsRequests.Add(formats);
        return Task.CompletedTask;
    }

    public List<bool> RepairRequests { get; } = new();

    public Task SetRepairAsync(bool repair, CancellationToken cancellationToken)
    {
        RepairRequests.Add(repair);
        return Task.CompletedTask;
    }

    public List<bool> RepairOnCardRequests { get; } = new();

    public Task SetRepairOnCardAsync(bool onCard, CancellationToken cancellationToken)
    {
        RepairOnCardRequests.Add(onCard);
        return Task.CompletedTask;
    }

    public int StopHereCalls { get; private set; }

    public Task EjectToCleanAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task CarryOnWithoutCleaningAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<bool> ChooseNameAsync(DiscIdentity disc, NamingCandidate choice, CancellationToken cancellationToken) => Task.FromResult(true);

    public int JumpCalls { get; private set; }

    public int SkipCalls { get; private set; }

    public Task JumpAheadAsync(CancellationToken cancellationToken)
    {
        JumpCalls++;
        return Task.CompletedTask;
    }

    public Task SkipTrackAsync(CancellationToken cancellationToken)
    {
        SkipCalls++;
        return Task.CompletedTask;
    }

    public Task StopHereAsync(CancellationToken cancellationToken)
    {
        StopHereCalls++;
        return Task.CompletedTask;
    }

    public List<bool> CompareRequests { get; } = new();

    public Task SetCompareWithOtherRipsAsync(bool compare, CancellationToken cancellationToken)
    {
        CompareRequests.Add(compare);
        return Task.CompletedTask;
    }

    public Task SetEjectWhenReadAsync(bool ejectWhenRead, CancellationToken cancellationToken)
    {
        EjectWhenReadRequests.Add(ejectWhenRead);
        return Task.CompletedTask;
    }

    public Task RipAgainAsync(CancellationToken cancellationToken)
    {
        RipAgainCalls++;
        return Other();
    }

    public int StartOverCalls { get; private set; }

    public List<int> TracksReadAgain { get; } = new();

    public List<int> TracksDeepRead { get; } = new();

    public Task DeepReadTrackAsync(int trackNumber, CancellationToken cancellationToken)
    {
        TracksDeepRead.Add(trackNumber);
        return Task.CompletedTask;
    }

    public Task ReadTrackAgainAsync(int trackNumber, CancellationToken cancellationToken)
    {
        TracksReadAgain.Add(trackNumber);
        return Task.CompletedTask;
    }

    public List<(DiscIdentity, int)> SoundsFineRequests { get; } = new();

    public Task SoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken)
    {
        SoundsFineRequests.Add((disc, trackNumber));
        return Task.CompletedTask;
    }

    public List<(DiscIdentity Disc, int Track, int? Attempt)> AttemptRequests { get; } = new();

    public Task UseAttemptAsync(DiscIdentity disc, int trackNumber, int? attempt, CancellationToken cancellationToken)
    {
        AttemptRequests.Add((disc, trackNumber, attempt));
        return Task.CompletedTask;
    }

    public List<(string Call, DiscIdentity Disc, int Track, TrackStretch Part)> PartRequests { get; } = new();

    /// <summary>What a guess comes to; held until set where it is not.</summary>
    public TaskCompletionSource<int?> GuessAnswer { get; set; } = new();

    public Task MarkPartAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken)
    {
        PartRequests.Add(("Mark", disc, trackNumber, new TrackStretch(startSector, lengthSectors)));
        return Task.CompletedTask;
    }

    public Task RemovePartAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken)
    {
        PartRequests.Add(("Remove", disc, trackNumber, new TrackStretch(startSector, lengthSectors)));
        return Task.CompletedTask;
    }

    public Task<int?> GuessAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, GuessKind kind, CancellationToken cancellationToken)
    {
        PartRequests.Add((kind == GuessKind.Ai ? "AiGuess" : "Guess", disc, trackNumber, new TrackStretch(startSector, lengthSectors)));
        return GuessAnswer.Task;
    }

    public Task StopLearningAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        PartRequests.Add(("StopLearning", disc, 0, default));
        return Task.CompletedTask;
    }

    public Task TakeOutGuessAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken)
    {
        PartRequests.Add(("TakeOut", disc, trackNumber, new TrackStretch(startSector, lengthSectors)));
        return Task.CompletedTask;
    }

    public List<(DiscIdentity Disc, IReadOnlyList<SongEdit> Songs)> SongEdits { get; } = new();

    public Task EditSongsAsync(DiscIdentity disc, IReadOnlyList<SongEdit> songs, CancellationToken cancellationToken)
    {
        SongEdits.Add((disc, songs));
        return Task.CompletedTask;
    }

    public List<DiscIdentity> RepairAgainRequests { get; } = new();

    public Task RepairAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        RepairAgainRequests.Add(disc);
        return Task.CompletedTask;
    }

    public Task StartOverAsync(CancellationToken cancellationToken)
    {
        StartOverCalls++;
        return Other();
    }

    public Task TryThoseAgainAsync(CancellationToken cancellationToken)
    {
        TryThoseAgainCalls++;
        return Other();
    }

    public Task TryAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        TryAgainRequests.Add(disc);
        return Other();
    }

    public List<(DiscIdentity Disc, int Track)> UndoRequests { get; } = new();

    public Task UndoSoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken)
    {
        UndoRequests.Add((disc, trackNumber));
        return Other();
    }

    public List<(DiscIdentity Disc, int Track, int Start, int Length, bool? Fine)> HeardRequests { get; } = new();

    public Task HearSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, bool? fine, CancellationToken cancellationToken)
    {
        HeardRequests.Add((disc, trackNumber, startSector, lengthSectors, fine));
        return Other();
    }

    public List<(DiscIdentity Disc, int Track, int Start, int Length, int? Rating)> RatingRequests { get; } = new();

    public Task RateSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, int? rating, CancellationToken cancellationToken)
    {
        RatingRequests.Add((disc, trackNumber, startSector, lengthSectors, rating));
        return Other();
    }

    public List<(DiscIdentity Disc, int Track, SectionSplit Split)> SplitRequests { get; } = new();

    public Task SplitSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, IReadOnlyList<int> dividers, CancellationToken cancellationToken)
    {
        SplitRequests.Add((disc, trackNumber, new SectionSplit(startSector, lengthSectors, dividers)));
        return Other();
    }

    public List<(DiscIdentity Disc, int Track)> SaveTrackRequests { get; } = new();

    public Task SaveTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken)
    {
        SaveTrackRequests.Add((disc, trackNumber));
        return Other();
    }

    public Task ForgetDiscAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        ForgetRequests.Add(disc);
        return Other();
    }

    public void OpenNamingQuestion(DiscIdentity disc, PartKind part) => OpenQuestionRequests.Add((disc, part));

    public void SetQuestionText(string album, string artist, string discNumber = "") => QuestionTexts.Add((album, artist));

    public List<int?> UseAnywayDiscNumbers { get; } = new();

    public Task<TextSearchResult> SearchAsync(
        string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null)
    {
        Searches.Add((album, artist));
        Retrying = retrying;
        return HeldSearch?.Task ?? Task.FromResult(SearchResult);
    }

    /// <summary>When set, a search stays running until the test completes this.</summary>
    public TaskCompletionSource<TextSearchResult>? HeldSearch { get; set; }

    /// <summary>What the latest search was given to report further attempts to.</summary>
    public IProgress<LookupAttempt>? Retrying { get; private set; }

    /// <summary>What a pick reports; a test can hold it unfinished.</summary>
    public Task<bool> ChooseResult { get; set; } = Task.FromResult(true);

    public Task<bool> ChooseAsync(NamingCandidate choice, CancellationToken cancellationToken)
    {
        Choices.Add(choice);
        return ChooseResult;
    }

    public Task UseThisNameAnywayAsync(string album, string? artist, CancellationToken cancellationToken, int? discNumber = null)
    {
        UseAnywayRequests.Add((album, artist));
        UseAnywayDiscNumbers.Add(discNumber);
        return Task.CompletedTask;
    }

    public void Later()
    {
        LaterCalls++;
        Events?.CloseNamingQuestion();
    }

    public Task<string> MakeReportAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        OtherCalls++;
        MakeReportRequests.Add(disc);
        return Task.FromResult("");
    }

    public Task<string> GetReportTextAsync(string reportPath, CancellationToken cancellationToken)
    {
        ReportTextRequests.Add(reportPath);
        return Task.FromResult(ReportText);
    }

    public Task CloseAsync(CancellationToken cancellationToken) => Other();

    /// <summary>Every search or naming action the person can take from the question.</summary>
    public int SearchAndNamingActions => Searches.Count + Choices.Count + UseAnywayRequests.Count;

    private Task Other()
    {
        OtherCalls++;
        return Task.CompletedTask;
    }
}
