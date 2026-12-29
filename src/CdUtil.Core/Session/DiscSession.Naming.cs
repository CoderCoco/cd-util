using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    /// <summary>Parts still looking up when Session stopped waiting for them.</summary>
    private readonly HashSet<(DiscIdentity Disc, PartKind Part)> _unanswered = new();

    private readonly Dictionary<(DiscIdentity Disc, PartKind Part), (string Album, string Artist, string DiscNumber)> _typed = new();
    /// <summary>How many answers the person has given for each part.</summary>
    private readonly Dictionary<(DiscIdentity Disc, PartKind Part), int> _answers = new();

    /// <summary>Discs already told that a pick failed, for as long as they still need a name.</summary>
    private readonly HashSet<DiscIdentity> _toldPickFailed = new();
    /// <summary>Discs already told of their close matches.</summary>
    private readonly HashSet<DiscIdentity> _toldToPick = new();
    private OpenQuestion? _question;
    private int _questionsShown;
    private TaskCompletionSource? _namingWait;

    /// <summary>The question on screen, and the parts of its disc to be asked about after it.</summary>
    private sealed record OpenQuestion(int Number, NamingQuestion Question, IReadOnlyList<PartKind> Next, bool OnlyUnnamed, bool WasUnnamed);

    private bool NoAnswer(DiscIdentity disc, DiscPart part) =>
        part.Naming.Status == NamingStatus.AwaitingAnswer
        || (part.Naming.Status == NamingStatus.LookingUp && _unanswered.Contains((disc, part.Kind)));

    private bool Unnamed(DiscIdentity disc, DiscPart part) => part.Naming.Status == NamingStatus.NeedsName || NoAnswer(disc, part);

    /// <summary>The parts to ask about, audio tracks first.</summary>
    // @spec SES-077, SES-078
    private List<PartKind> UnnamedParts(DiscRecordEntry entry) =>
        entry.Parts.Where(p => Unnamed(entry.Identity, p)).Select(p => p.Kind).OrderBy(k => k).ToList();

    // @spec SES-078, SES-107, SES-230
    public void OpenNamingQuestion(DiscIdentity disc, PartKind part)
    {
        if (_records.Get(disc) is not { } entry || entry.Parts.FirstOrDefault(p => p.Kind == part) is not { } asked)
        {
            return;
        }

        var next = new List<PartKind>();
        var named = !Unnamed(disc, asked);
        if (part == PartKind.AudioTracks && entry.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioFiles) is { } files
            && (Unnamed(disc, files) || (named && files.Naming.AppliedResult is not null)))
        {
            next.Add(PartKind.AudioFiles);
        }

        ShowQuestion(disc, part, NamingQuestionOrigin.Other, next, onlyUnnamed: !named);
        if (part == PartKind.AudioTracks && asked.Naming.Status == NamingStatus.AwaitingAnswer)
        {
            Fire(_naming.RetryAsync(RetryTrigger.QuestionOpened, disc, _closing.Token));
        }
    }

    // @spec SES-068, SES-069
    private void ShowQuestion(DiscIdentity disc, PartKind kind, NamingQuestionOrigin origin, IReadOnlyList<PartKind> next, bool onlyUnnamed)
    {
        var entry = _records.Get(disc)!;
        var part = entry.Parts.First(p => p.Kind == kind);
        var suggested = _naming.GetSuggestedText(disc, kind);
        var (album, artist, discNumber) = _typed.TryGetValue((disc, kind), out var typed)
            ? typed
            : (suggested.Album ?? "", suggested.Artist ?? "", "");
        var question = new NamingQuestion(
            disc,
            kind,
            entry.Parts.Count > 1,
            origin,
            entry.FirstInserted,
            part.Items.Count,
            LengthOf(entry, part),
            NoAnswer(disc, part),
            part.Naming.Candidates,
            album,
            artist,
            NoAnswer(disc, part) ? CauseOf(part.Naming) : null,
            discNumber);
        _question = new OpenQuestion(++_questionsShown, question, next, onlyUnnamed, Unnamed(disc, part));
        _events!.OpenNamingQuestion(question);
        Changed();
    }

    // A lookup still running is one Session has given up waiting for: it has not answered in time.
    // A record saved without a cause gives none.
    // @spec NAME-109, UI-159, UI-173
    private static LookupFailure? CauseOf(PartNaming naming) =>
        naming.Status == NamingStatus.AwaitingAnswer ? naming.Failure : new LookupFailure(LookupFailureCause.TimedOut);

    // @spec SES-069
    public void SetQuestionText(string album, string artist, string discNumber = "")
    {
        if (_question is { Question: var q })
        {
            _typed[(q.Disc, q.Part)] = (album, artist, discNumber);
            _question = _question with { Question = q with { AlbumText = album, ArtistText = artist, DiscNumberText = discNumber } };
        }
    }

    public async Task<TextSearchResult> SearchAsync(
        string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null) =>
        _question is { Question: var q }
            ? await _naming.SearchAsync(q.Disc, q.Part, album, artist, cancellationToken)
            : new TextSearchResult(true, Array.Empty<NamingCandidate>());

    /// <summary>
    /// The question stays open while the pick is fetched, and is closed only by success. One
    /// closed or replaced in the meantime is left to whatever did that, and a pick from it that
    /// did not succeed is not reported to the window.
    /// </summary>
    // @spec SES-078, SES-129, SES-130, SES-131, SES-133
    public async Task<bool> ChooseAsync(NamingCandidate choice, CancellationToken cancellationToken)
    {
        if (_question is not { Number: var number, Question: var q })
        {
            return true;
        }

        var answer = Answered(q.Disc, q.Part);
        if (!await _naming.ChooseAsync(q.Disc, q.Part, choice, cancellationToken))
        {
            // False tells the window the pick failed, which only the question it was made from shows.
            if (_question?.Number == number)
            {
                return false;
            }

            if (_answers[(q.Disc, q.Part)] == answer)
            {
                TellPickFailed(q.Disc, q.Part);
            }

            return true;
        }

        _typed.Remove((q.Disc, q.Part));
        if (_question is { } open && open.Number == number)
        {
            CloseQuestion();
            OpenNext(open);
        }

        Changed();
        return true;
    }

    private int Answered(DiscIdentity disc, PartKind part) =>
        _answers[(disc, part)] = _answers.GetValueOrDefault((disc, part)) + 1;

    /// <summary>A pick that failed with its question gone is told by notification.</summary>
    // @spec SES-133, SES-137, SES-138, SES-139
    private void TellPickFailed(DiscIdentity disc, PartKind part)
    {
        if (Closed
            || _records.Get(disc)?.Parts.FirstOrDefault(p => p.Kind == part) is not { } picked
            || !Unnamed(disc, picked)
            || !_toldPickFailed.Add(disc))
        {
            return;
        }

        _events!.PlaySound(SoundKind.NeedsName);
        _events.ShowNotification(new NotificationRequest(
            NotificationKind.NeedsName, "Couldn't get the album details for this disc. It still needs a name.", disc));
    }

    // @spec SES-078
    public async Task UseThisNameAnywayAsync(string album, string? artist, CancellationToken cancellationToken, int? discNumber = null)
    {
        if (_question is not { } open)
        {
            return;
        }

        CloseQuestion();
        Answered(open.Question.Disc, open.Question.Part);
        await _naming.UseThisNameAnywayAsync(open.Question.Disc, open.Question.Part, album, artist, cancellationToken, discNumber);
        _typed.Remove((open.Question.Disc, open.Question.Part));
        if (_question is null)
        {
            OpenNext(open);
        }

        Changed();
    }

    // @spec SES-380
    public Task EditSongsAsync(DiscIdentity disc, IReadOnlyList<SongEdit> songs, CancellationToken cancellationToken) =>
        _naming.EditSongsAsync(disc, songs, cancellationToken);

    // @spec SES-070, SES-078
    public void Later()
    {
        if (_question is not { } open)
        {
            return;
        }

        CloseQuestion();
        OpenNext(open);
        Changed();
    }

    private void CloseQuestion()
    {
        _question = null;
        _events!.CloseNamingQuestion();
        Changed();
    }

    private void OpenNext(OpenQuestion closed)
    {
        var disc = closed.Question.Disc;
        if (_records.Get(disc) is not { } entry)
        {
            return;
        }

        var next = closed.Next
            .Where(k => entry.Parts.Any(p => p.Kind == k && (!closed.OnlyUnnamed || Unnamed(disc, p))))
            .ToList();
        if (next.Count > 0)
        {
            ShowQuestion(disc, next[0], closed.Question.Origin, next.Skip(1).ToList(), closed.OnlyUnnamed);
        }
    }

    private const string PickNowText = "Which album is this? Pick it in the window. Reading carries on.";

    /// <summary>The close matches to offer for the disc being read; none once it is being asked about.</summary>
    // @spec SES-240, SES-243
    private IReadOnlyList<NamingCandidate> NameChoices(DiscIdentity disc)
    {
        if (_reading is not { } reading || reading.Identity != disc || ReadingAgain(reading.Mode)
            || (_question is { Question: var q } && q.Disc == disc && q.Part == PartKind.AudioTracks)
            || _records.Get(disc)?.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioTracks) is not { } part
            || part.Naming.Status != NamingStatus.NeedsName)
        {
            return Array.Empty<NamingCandidate>();
        }

        // Editions that read the same are one choice.
        return part.Naming.Candidates.DistinctBy(c => (c.AlbumArtist, c.AlbumTitle, c.Year)).ToList();
    }

    // @spec SES-241
    private void TellToPick(DiscIdentity disc)
    {
        if (NameChoices(disc).Count > 0 && _toldToPick.Add(disc))
        {
            _events!.PlaySound(SoundKind.NeedsName);
            _events.ShowNotification(new NotificationRequest(NotificationKind.NeedsName, PickNowText, disc));
        }
    }

    // @spec SES-242, SES-244
    public async Task<bool> ChooseNameAsync(DiscIdentity disc, NamingCandidate choice, CancellationToken cancellationToken)
    {
        if (_records.Get(disc)?.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioTracks) is not { } asked
            || !Unnamed(disc, asked))
        {
            return true;
        }

        var answer = Answered(disc, PartKind.AudioTracks);
        if (!await _naming.ChooseAsync(disc, PartKind.AudioTracks, choice, cancellationToken))
        {
            if (_answers[(disc, PartKind.AudioTracks)] != answer)
            {
                return true;
            }

            // With the choices gone and no question up, only a notification can say so.
            if (NameChoices(disc).Count == 0 && _question?.Question.Disc != disc)
            {
                TellPickFailed(disc, PartKind.AudioTracks);
            }

            return false;
        }

        _typed.Remove((disc, PartKind.AudioTracks));
        if (_question is { Question: var q } open && q.Disc == disc && q.Part == PartKind.AudioTracks)
        {
            CloseQuestion();
            OpenNext(open);
        }

        Changed();
        return true;
    }

    // @spec SES-066, SES-072, SES-231
    private void OnNamingChanged(NamingChangedEvent e)
    {
        if (e.Status != NamingStatus.LookingUp)
        {
            _unanswered.Remove((e.Disc, e.Part));
        }

        _namingWait?.TrySetResult();
        if (e is { Status: NamingStatus.NeedsName, Part: PartKind.AudioTracks })
        {
            TellToPick(e.Disc);
        }

        // A rename still pending when the disc finished held its marking back.
        // @spec SES-232
        if (e.Part == PartKind.AudioTracks && e.Status != NamingStatus.LookingUp)
        {
            MarkDamage(e.Disc);
        }

        // Renaming and retagging change what the placed files are and how big they are.
        _fileSizes.Clear();
        if (_records.Get(e.Disc)?.Parts.All(p => p.Naming.Status
            is NamingStatus.Confident or NamingStatus.ByPerson or NamingStatus.NotApplicable) == true)
        {
            _toldPickFailed.Remove(e.Disc);
        }

        if (e.Status == NamingStatus.Confident
            && _question is { WasUnnamed: true } open
            && open.Question.Disc == e.Disc && open.Question.Part == e.Part)
        {
            Log(e.Disc, "Named by a retried lookup; the question is withdrawn");
            CloseQuestion();
            OpenNext(open);
        }

        // Answered at last, but not surely: the question now has what was found.
        if (e.Status == NamingStatus.NeedsName
            && _question is { Question: { CouldNotLookUp: true } waiting } unanswered
            && waiting.Disc == e.Disc && waiting.Part == e.Part
            && _records.Get(e.Disc)?.Parts.FirstOrDefault(p => p.Kind == e.Part) is { } part)
        {
            _question = unanswered with
            {
                Question = waiting with { CouldNotLookUp = false, Failure = null, Candidates = part.Naming.Candidates },
            };
        }

        Changed();
    }
}
