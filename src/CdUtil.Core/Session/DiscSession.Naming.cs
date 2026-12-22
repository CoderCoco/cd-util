using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    /// <summary>Parts still looking up when Session stopped waiting for them.</summary>
    private readonly HashSet<(DiscIdentity Disc, PartKind Part)> _unanswered = new();

    private readonly Dictionary<(DiscIdentity Disc, PartKind Part), (string Album, string Artist)> _typed = new();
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

    // @spec SES-078, SES-107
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
    }

    // @spec SES-068, SES-069
    private void ShowQuestion(DiscIdentity disc, PartKind kind, NamingQuestionOrigin origin, IReadOnlyList<PartKind> next, bool onlyUnnamed)
    {
        var entry = _records.Get(disc)!;
        var part = entry.Parts.First(p => p.Kind == kind);
        var suggested = _naming.GetSuggestedText(disc, kind);
        var (album, artist) = _typed.TryGetValue((disc, kind), out var typed)
            ? typed
            : (suggested.Album ?? "", suggested.Artist ?? "");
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
            artist);
        _question = new OpenQuestion(++_questionsShown, question, next, onlyUnnamed, Unnamed(disc, part));
        _events!.OpenNamingQuestion(question);
        Changed();
    }

    // @spec SES-069
    public void SetQuestionText(string album, string artist)
    {
        if (_question is { Question: var q })
        {
            _typed[(q.Disc, q.Part)] = (album, artist);
            _question = _question with { Question = q with { AlbumText = album, ArtistText = artist } };
        }
    }

    public async Task<TextSearchResult> SearchAsync(string album, string? artist, CancellationToken cancellationToken) =>
        _question is { Question: var q }
            ? await _naming.SearchAsync(q.Disc, q.Part, album, artist, cancellationToken)
            : new TextSearchResult(true, Array.Empty<NamingCandidate>());

    /// <summary>
    /// The question stays open while the pick is fetched, and is closed only by success. One
    /// closed or replaced in the meantime is left to whatever did that, and a pick from it that
    /// did not succeed is not reported.
    /// </summary>
    // @spec SES-078, SES-129, SES-130, SES-131
    public async Task<bool> ChooseAsync(NamingCandidate choice, CancellationToken cancellationToken)
    {
        if (_question is not { Number: var number, Question: var q })
        {
            return true;
        }

        if (!await _naming.ChooseAsync(q.Disc, q.Part, choice, cancellationToken))
        {
            // False tells the window the pick failed, which only the question it was made from shows.
            return _question?.Number != number;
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

    // @spec SES-078
    public async Task UseThisNameAnywayAsync(string album, string? artist, CancellationToken cancellationToken)
    {
        if (_question is not { } open)
        {
            return;
        }

        CloseQuestion();
        await _naming.UseThisNameAnywayAsync(open.Question.Disc, open.Question.Part, album, artist, cancellationToken);
        _typed.Remove((open.Question.Disc, open.Question.Part));
        if (_question is null)
        {
            OpenNext(open);
        }

        Changed();
    }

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

    // @spec SES-066, SES-072
    private void OnNamingChanged(NamingChangedEvent e)
    {
        if (e.Status != NamingStatus.LookingUp)
        {
            _unanswered.Remove((e.Disc, e.Part));
        }

        _namingWait?.TrySetResult();
        if (e.Status == NamingStatus.Confident
            && _question is { WasUnnamed: true } open
            && open.Question.Disc == e.Disc && open.Question.Part == e.Part)
        {
            Log(e.Disc, "Named by a retried lookup; the question is withdrawn");
            CloseQuestion();
            OpenNext(open);
        }

        Changed();
    }
}
