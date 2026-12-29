using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session.Fakes;

/// <summary>Shared behaviour of the two readers as Session uses them: queueing at start and Try again.</summary>
internal abstract class FakeReaderBase
{
    private readonly List<string> _log;
    private readonly string _name;
    private readonly List<TaskCompletionSource<bool>> _heldTryAgain = new();

    protected FakeReaderBase(List<string> log, string name)
    {
        _log = log;
        _name = name;
    }

    public int QueueUnplacedCalls { get; private set; }

    public List<DiscIdentity> TriedAgain { get; } = new();

    /// <summary>When true a Try again stays running until the test calls <see cref="FinishTryAgain"/>.</summary>
    public bool HoldTryAgain { get; set; }

    public Task<PartReadResult> ReadPartAsync(IDiscHandlerContext context, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Session reads parts only through Disc handlers.");

    public Task QueueUnplacedAsync(CancellationToken cancellationToken)
    {
        _log.Add($"{_name}.QueueUnplaced");
        QueueUnplacedCalls++;
        return Task.CompletedTask;
    }

    public Task TryFailedAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        TriedAgain.Add(disc);
        if (!HoldTryAgain)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource<bool>();
        _heldTryAgain.Add(tcs);
        return tcs.Task;
    }

    public void FinishTryAgain()
    {
        foreach (var tcs in _heldTryAgain.ToList())
        {
            tcs.TrySetResult(true);
        }

        _heldTryAgain.Clear();
    }
}

internal sealed class FakeRipPipeline : FakeReaderBase, IRipPipeline
{
    public List<(DiscIdentity Disc, int Track)> TriedTracks { get; } = new();

    public Task TryFailedTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken)
    {
        TriedTracks.Add((disc, trackNumber));
        return Task.CompletedTask;
    }

    public FakeRipPipeline(List<string> log) : base(log, "Rip")
    {
    }

    public List<DiscIdentity> EndedEarly { get; } = new();

    public List<(DiscIdentity Disc, int Track, PassRequest What)> Passed { get; } = new();

    /// <summary>What a jump or skip waits on; completed unless a test sets another.</summary>
    public Task PassDone { get; set; } = Task.CompletedTask;

    public Task PassAsync(DiscIdentity disc, int track, PassRequest what)
    {
        Passed.Add((disc, track, what));
        return PassDone;
    }

    public List<DiscIdentity> FlaggedUnsettled { get; } = new();

    public IReadOnlyList<string> AsReadFiles(DiscIdentity disc, int track, RebuiltInfo rebuilt) => Array.Empty<string>();
    public string AttemptClip(DiscIdentity disc, int track, int attempt, RecoveredRegion place) => $"attempt{attempt}-{track}-{place.StartSector}.wav";

    public List<(DiscIdentity Disc, int Track, int? Attempt)> UsedAttempts { get; } = new();

    public Task UseAttemptAsync(DiscIdentity disc, int track, int? attempt, CancellationToken cancellationToken)
    {
        UsedAttempts.Add((disc, track, attempt));
        return Task.CompletedTask;
    }

    public List<(DiscIdentity Disc, int Track, TrackStretch Part, bool Marked)> Guessed { get; } = new();

    public List<GuessKind> GuessKinds { get; } = new();

    /// <summary>How many tracks each disc can learn from; 1 where not set.</summary>
    public int Learnable { get; set; } = 1;

    public bool Learnt { get; set; }

    /// <summary>The learning asked for, with what it reports to and its stop; held until <see cref="LearnAnswer"/> is set.</summary>
    public List<(DiscIdentity Disc, IProgress<double> Progress, CancellationToken Stop)> Learnings { get; } = new();

    public TaskCompletionSource<bool> LearnAnswer { get; set; } = new();

    public async Task<bool> LearnSoundAsync(DiscIdentity disc, IProgress<double> progress, CancellationToken cancellationToken)
    {
        Learnings.Add((disc, progress, cancellationToken));
        var stopped = new TaskCompletionSource<bool>();
        using (cancellationToken.Register(() => stopped.TrySetCanceled()))
            Learnt = await await Task.WhenAny(LearnAnswer.Task, stopped.Task);
        return Learnt;
    }

    public int SongsToLearnFrom(DiscIdentity disc) => Learnable;

    public bool HasLearnt(DiscIdentity disc) => Learnt;

    /// <summary>What a guess comes to; held until set where it is not.</summary>
    public TaskCompletionSource<int?> GuessAnswer { get; set; } = new();

    public Task<int?> UseGuessAsync(DiscIdentity disc, int track, TrackStretch part, bool marked, GuessKind kind, CancellationToken cancellationToken)
    {
        Guessed.Add((disc, track, part, marked));
        GuessKinds.Add(kind);
        return GuessAnswer.Task;
    }

    public List<(DiscIdentity Disc, int Track, TrackStretch Part)> TakenOut { get; } = new();

    /// <summary>What taking a guess out does besides being noted, such as forgetting it in the record.</summary>
    public Action<DiscIdentity, int, TrackStretch>? OnTakeOut { get; set; }

    public Task TakeOutGuessAsync(DiscIdentity disc, int track, TrackStretch part, CancellationToken cancellationToken)
    {
        TakenOut.Add((disc, track, part));
        OnTakeOut?.Invoke(disc, track, part);
        return Task.CompletedTask;
    }

    public string GuessClip(DiscIdentity disc, int track, TrackStretch part) => $"guess-{track}-{part.StartSector}.wav";

    public List<(DiscIdentity Disc, int Track)> GuessesDropped { get; } = new();

    public void DropGuesses(DiscIdentity disc, int track) => GuessesDropped.Add((disc, track));

    public List<DiscIdentity> RepairsTried { get; } = new();

    /// <summary>What a try again comes to; held until set where it is not.</summary>
    public TaskCompletionSource<RetryResult> RepairAnswer { get; set; } = new();

    public IProgress<RetryProgress>? RepairProgress { get; private set; }

    public Task<RetryResult> RepairAgainAsync(DiscIdentity disc, IProgress<RetryProgress>? progress, CancellationToken cancellationToken)
    {
        RepairsTried.Add(disc);
        RepairProgress = progress;
        return RepairAnswer.Task;
    }

    /// <summary>The discs set aside to be cleaned, and what each is said to need.</summary>
    public List<DiscIdentity> SetAside { get; } = new();

    public CleaningAsk Ask { get; set; } = new(true, new[] { 2 }, Array.Empty<int>());

    public Task<CleaningAsk> SetAsideToCleanAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        SetAside.Add(disc);
        return Task.FromResult(Ask);
    }

    public Task EndReadingEarlyAsync(DiscIdentity disc)
    {
        EndedEarly.Add(disc);
        return Task.CompletedTask;
    }

    public Task FlagUnsettledAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        FlaggedUnsettled.Add(disc);
        return Task.CompletedTask;
    }
}

internal sealed class FakeFileDiscCopy : FakeReaderBase, IFileDiscCopy
{
    public FakeFileDiscCopy(List<string> log) : base(log, "Copy")
    {
    }
}

internal sealed class FakeWorkingFiles : IWorkingFiles
{
    public List<DiscIdentity> Deleted { get; } = new();

    /// <summary>When set, deleting a disc's working files fails with it.</summary>
    public Exception? DeleteFailure { get; set; }

    public string GetDiscFolder(DiscIdentity disc) => @"C:\LocalData\work\" + disc.Value;

    public Task DeleteDiscAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        if (DeleteFailure is not null)
        {
            return Task.FromException(DeleteFailure);
        }

        Deleted.Add(disc);
        return Task.CompletedTask;
    }

    public Task WaitUntilReadingMayProceedAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;

    public void SetHeld(ItemRef item, bool held)
    {
    }

    public void QueueBackgroundWork(DiscIdentity disc, Func<CancellationToken, Task> job)
    {
    }
}
