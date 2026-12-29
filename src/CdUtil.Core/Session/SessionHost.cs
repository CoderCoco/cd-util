using System.Collections.Concurrent;
using CdUtil.Core.Assistant;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>
/// Session on a thread of its own, and the stand-in the window uses for it: the same requests,
/// with the view held on the window's side and everything Session asks of the window delivered
/// through <c>window</c>. Its members are used on the window's thread only.
/// </summary>
// @spec SES-204
public sealed partial class SessionHost : ISession, IDisposable
{
    private static readonly TimeSpan BetweenViews = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(1);

    private readonly ISession _session;
    private readonly SynchronizationContext _window;
    private readonly IClock _clock;
    private readonly Action<Exception> _onError;
    private readonly WorkQueue _queue;
    private readonly CancellationTokenSource _disposed = new();

    // Touched on the window's thread only.
    private SessionView? _view;
    private ISessionEvents? _events;
    private int _questionShown;

    // Touched on Session's thread only.
    private Task _start = Task.CompletedTask;
    private bool _changed;
    private bool _gatheringFails;
    private int _handed;
    private int _questionsOpened;
    private int _questionOpen;

    // Written on Session's thread, read from any.
    private ViewSnapshot? _latest;

    /// <param name="window">Runs what is posted to it on the window's thread, in order.</param>
    /// <param name="onError">Told, on Session's thread, of an error that nothing there handled.</param>
    public SessionHost(ISession session, SynchronizationContext window, IClock clock, Action<Exception> onError)
    {
        _session = session;
        _window = window;
        _clock = clock;
        _onError = onError;
        _queue = new WorkQueue(Report);
    }

    /// <summary>Whether a view has been handed over yet; the first is once Session has started.</summary>
    public bool HasView => _view is not null;

    /// <summary>The newest view and when it was gathered, readable from any thread; null before the first.</summary>
    // @spec ASK-010, ASK-011
    public ViewSnapshot? Latest => Volatile.Read(ref _latest);

    /// <summary>The last view handed over.</summary>
    public SessionView View => _view ?? throw new InvalidOperationException("Session has handed over no view yet.");

    // @spec SES-120
    public Task<bool> StartAsync(ISessionEvents events, CancellationToken cancellationToken)
    {
        _events = events;
        var done = new TaskCompletionSource<bool>();
        using var begun = new ManualResetEventSlim();
        Task<bool>? start = null;
        _queue.Post(
            _ =>
            {
                try
                {
                    start = Begin(() => _session.StartAsync(new Outbox(this), cancellationToken));
                    _start = start;
                }
                finally
                {
                    begun.Set();
                }

                if (!RefusedOrFailed(start))
                {
                    _ = CompleteAsync(start, done);
                }
            },
            null);

        // Only as far as Session's first wait, by when it is known whether another instance runs.
        begun.Wait(CancellationToken.None);
        return RefusedOrFailed(start!) ? start! : done.Task;
    }

    /// <summary>Closes Session, waiting here no longer than <paramref name="timeout"/>.</summary>
    // @spec SES-202
    public bool CloseWithin(TimeSpan timeout)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Post(_ => _ = CloseAfterStartAsync(closed), null);
        return closed.Task.Wait(timeout);
    }

    public void RequestSetup() => Tell(_session.RequestSetup);

    public Task ChooseSetupAsync(DriveKey? drive, string? saveFolderPath, CancellationToken cancellationToken) =>
        Ask(() => _session.ChooseSetupAsync(drive, saveFolderPath, cancellationToken));

    public Task ConfirmSetupAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.ConfirmSetupAsync(cancellationToken));

    public Task CancelSetupAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.CancelSetupAsync(cancellationToken));

    public Task SetVerifyAsync(bool verify, CancellationToken cancellationToken) =>
        Ask(() => _session.SetVerifyAsync(verify, cancellationToken));

    public Task SetOutputFormatsAsync(OutputFormats formats, CancellationToken cancellationToken) =>
        Ask(() => _session.SetOutputFormatsAsync(formats, cancellationToken));

    public Task SetCompareWithOtherRipsAsync(bool compare, CancellationToken cancellationToken) =>
        Ask(() => _session.SetCompareWithOtherRipsAsync(compare, cancellationToken));

    public Task SetRepairAsync(bool repair, CancellationToken cancellationToken) =>
        Ask(() => _session.SetRepairAsync(repair, cancellationToken));

    public Task SetRepairOnCardAsync(bool onCard, CancellationToken cancellationToken) =>
        Ask(() => _session.SetRepairOnCardAsync(onCard, cancellationToken));

    public Task StopHereAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.StopHereAsync(cancellationToken));

    public Task JumpAheadAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.JumpAheadAsync(cancellationToken));

    public Task SkipTrackAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.SkipTrackAsync(cancellationToken));

    public Task EjectToCleanAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.EjectToCleanAsync(cancellationToken));

    public Task CarryOnWithoutCleaningAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.CarryOnWithoutCleaningAsync(cancellationToken));

    public Task<bool> ChooseNameAsync(DiscIdentity disc, NamingCandidate choice, CancellationToken cancellationToken) =>
        Ask(() => _session.ChooseNameAsync(disc, choice, cancellationToken));

    public Task SetEjectWhenReadAsync(bool ejectWhenRead, CancellationToken cancellationToken) =>
        Ask(() => _session.SetEjectWhenReadAsync(ejectWhenRead, cancellationToken));

    public Task RipAgainAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.RipAgainAsync(cancellationToken));

    public Task TryThoseAgainAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.TryThoseAgainAsync(cancellationToken));

    public Task ReadTrackAgainAsync(int trackNumber, CancellationToken cancellationToken) =>
        Ask(() => _session.ReadTrackAgainAsync(trackNumber, cancellationToken));

    public Task DeepReadTrackAsync(int trackNumber, CancellationToken cancellationToken) =>
        Ask(() => _session.DeepReadTrackAsync(trackNumber, cancellationToken));

    public Task SoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken) =>
        Ask(() => _session.SoundsFineAsync(disc, trackNumber, cancellationToken));

    public Task UseAttemptAsync(DiscIdentity disc, int trackNumber, int? attempt, CancellationToken cancellationToken) =>
        Ask(() => _session.UseAttemptAsync(disc, trackNumber, attempt, cancellationToken));

    public Task StartOverAsync(CancellationToken cancellationToken) =>
        Ask(() => _session.StartOverAsync(cancellationToken));

    public Task TryAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        Ask(() => _session.TryAgainAsync(disc, cancellationToken));

    public Task SaveTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken) =>
        Ask(() => _session.SaveTrackAgainAsync(disc, trackNumber, cancellationToken));

    public Task RepairAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        Ask(() => _session.RepairAgainAsync(disc, cancellationToken));

    public Task MarkPartAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken) =>
        Ask(() => _session.MarkPartAsync(disc, trackNumber, startSector, lengthSectors, cancellationToken));

    public Task RemovePartAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken) =>
        Ask(() => _session.RemovePartAsync(disc, trackNumber, startSector, lengthSectors, cancellationToken));

    public Task<int?> GuessAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, GuessKind kind, CancellationToken cancellationToken) =>
        Ask(() => _session.GuessAsync(disc, trackNumber, startSector, lengthSectors, kind, cancellationToken));

    public Task StopLearningAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        Ask(() => _session.StopLearningAsync(disc, cancellationToken));

    public Task TakeOutGuessAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken) =>
        Ask(() => _session.TakeOutGuessAsync(disc, trackNumber, startSector, lengthSectors, cancellationToken));

    public Task UndoSoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken) =>
        Ask(() => _session.UndoSoundsFineAsync(disc, trackNumber, cancellationToken));

    public Task HearSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, bool? fine, CancellationToken cancellationToken) =>
        Ask(() => _session.HearSectionAsync(disc, trackNumber, startSector, lengthSectors, fine, cancellationToken));

    public Task RateSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, int? rating, CancellationToken cancellationToken) =>
        Ask(() => _session.RateSectionAsync(disc, trackNumber, startSector, lengthSectors, rating, cancellationToken));

    public Task SplitSectionAsync(
        DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, IReadOnlyList<int> dividers, CancellationToken cancellationToken) =>
        Ask(() => _session.SplitSectionAsync(disc, trackNumber, startSector, lengthSectors, dividers, cancellationToken));

    public Task ForgetDiscAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        Ask(() => _session.ForgetDiscAsync(disc, cancellationToken));

    public void OpenNamingQuestion(DiscIdentity disc, PartKind part) =>
        Tell(() => _session.OpenNamingQuestion(disc, part));

    // @spec SES-203
    public void SetQuestionText(string album, string artist, string discNumber = "")
    {
        var question = _questionShown;
        Tell(() =>
        {
            if (IsOpen(question))
            {
                _session.SetQuestionText(album, artist, discNumber);
            }
        });
    }

    // @spec SES-203
    public Task<TextSearchResult> SearchAsync(
        string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null)
    {
        var question = _questionShown;
        var progress = retrying is null ? null : new WindowProgress(_window, retrying);
        return Ask(() => IsOpen(question)
            ? _session.SearchAsync(album, artist, cancellationToken, progress)
            : Task.FromResult(new TextSearchResult(false, Array.Empty<NamingCandidate>())));
    }

    /// <summary>A pick from a question that has gone has nobody to tell, so it is not a failure.</summary>
    // @spec SES-131, SES-203
    public Task<bool> ChooseAsync(NamingCandidate choice, CancellationToken cancellationToken)
    {
        var question = _questionShown;
        return Ask(() => IsOpen(question) ? _session.ChooseAsync(choice, cancellationToken) : Task.FromResult(true));
    }

    // @spec SES-203
    public Task UseThisNameAnywayAsync(string album, string? artist, CancellationToken cancellationToken, int? discNumber = null)
    {
        var question = _questionShown;
        return Ask(() => IsOpen(question)
            ? _session.UseThisNameAnywayAsync(album, artist, cancellationToken, discNumber)
            : Task.CompletedTask);
    }

    // @spec SES-203
    public void Later()
    {
        var question = _questionShown;
        Tell(() =>
        {
            if (IsOpen(question))
            {
                _session.Later();
            }
        });
    }

    public Task EditSongsAsync(DiscIdentity disc, IReadOnlyList<SongEdit> songs, CancellationToken cancellationToken) =>
        Ask(() => _session.EditSongsAsync(disc, songs, cancellationToken));

    public Task<string> MakeReportAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        Ask(() => _session.MakeReportAsync(disc, cancellationToken));

    public Task<DiscRecordEntry?> GetDiscRecordAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        Ask(() => _session.GetDiscRecordAsync(disc, cancellationToken));

    public Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) =>
        Ask(() => _session.LookAgainAsync(disc, cancellationToken));

    public Task<string> GetReportTextAsync(string reportPath, CancellationToken cancellationToken) =>
        Ask(() => _session.GetReportTextAsync(reportPath, cancellationToken));

    public Task CloseAsync(CancellationToken cancellationToken) => Ask(() => _session.CloseAsync(cancellationToken));

    /// <summary>Ends Session's thread once the work it is on is done. What is still queued is dropped.</summary>
    public void Dispose()
    {
        _disposed.Cancel();
        _queue.Stop(DisposeWait);
    }

    private static bool RefusedOrFailed(Task<bool> start) =>
        start.IsCompleted && !(start.IsCompletedSuccessfully && start.Result);

    /// <summary>A failure before the first wait is a failed task too.</summary>
    private static Task<T> Begin<T>(Func<Task<T>> request)
    {
        try
        {
            return request();
        }
        catch (Exception error)
        {
            return Task.FromException<T>(error);
        }
    }

    // ---- requests ----

    /// <summary>A request with no answer. Its failure is an error nothing handled.</summary>
    // @spec SES-196, SES-199
    private void Tell(Action request) => _queue.Post(
        _ =>
        {
            try
            {
                request();
            }
            finally
            {
                if (_changed)
                {
                    HandOver();
                }
            }
        },
        null);

    private Task Ask(Func<Task> request) => Ask(async () =>
    {
        await request();
        return true;
    });

    // @spec SES-196
    private Task<T> Ask<T>(Func<Task<T>> request)
    {
        var done = new TaskCompletionSource<T>();
        _queue.Post(_ => _ = CompleteAsync(Begin(request), done), null);
        return done.Task;
    }

    /// <summary>Passes on how a request ended, behind a view that shows its effect.</summary>
    // @spec SES-199
    private async Task CompleteAsync<T>(Task<T> request, TaskCompletionSource<T> done)
    {
        Action complete;
        try
        {
            var result = await request;
            complete = () => done.TrySetResult(result);
        }
        catch (OperationCanceledException cancelled)
        {
            complete = () => done.TrySetCanceled(cancelled.CancellationToken);
        }
        catch (Exception error)
        {
            complete = () => done.TrySetException(error);
        }

        HandOver();
        ToWindow(complete);
    }

    private async Task CloseAfterStartAsync(TaskCompletionSource closed)
    {
        try
        {
            // Session closes nothing before it has started. A failed start is told to who asked for it.
            await _start.ContinueWith(
                _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            await _session.CloseAsync(CancellationToken.None);
        }
        catch (Exception error)
        {
            Report(error);
        }
        finally
        {
            closed.TrySetResult();
        }
    }

    private bool IsOpen(int question) => question == _questionOpen;

    // ---- views ----

    // @spec SES-197, SES-198
    private void Changed()
    {
        if (!_changed)
        {
            _changed = true;
            HandOverAfter(BetweenViews);
        }
    }

    /// <summary>Gathers a view and hands it over now, which starts the waits afresh.</summary>
    // @spec SES-201
    private void HandOver()
    {
        _handed++;
        _changed = false;
        HandOverAfter(Heartbeat);
        if (Gather() is { } view)
        {
            Volatile.Write(ref _latest, new ViewSnapshot(view, _clock.Now));
            ToWindow(() =>
            {
                _view = view;
                _events!.ViewChanged();
            });
        }
    }

    /// <summary>Hands a view over when the time has passed, unless one has been by then.</summary>
    private async void HandOverAfter(TimeSpan wait)
    {
        var handed = _handed;
        try
        {
            await _clock.DelayAsync(wait, _disposed.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (handed == _handed)
        {
            HandOver();
        }
    }

    /// <summary>
    /// Null when it fails. One failure is reported, not one a second until it is over.
    /// </summary>
    // @spec DIAG-031
    private SessionView? Gather()
    {
        try
        {
            var view = _session.View;
            _gatheringFails = false;
            return view;
        }
        catch (Exception error)
        {
            if (!_gatheringFails)
            {
                _gatheringFails = true;
                Report(error);
            }

            return null;
        }
    }

    private void ToWindow(Action action) => _window.Post(_ => action(), null);

    // @spec DIAG-031
    private void Report(Exception error)
    {
        try
        {
            _onError(error);
        }
        catch (Exception)
        {
            // Session outlives a report that fails.
        }
    }

    /// <summary>What Session tells the window, put on the window's thread in the order told.</summary>
    // @spec SES-200
    private sealed class Outbox(SessionHost host) : ISessionEvents
    {
        public void ViewChanged() => host.Changed();

        public void ShowNotification(NotificationRequest request) => Send(events => events.ShowNotification(request));

        public void PlaySound(SoundKind sound) => Send(events => events.PlaySound(sound));

        public void OpenNamingQuestion(NamingQuestion question)
        {
            var number = ++host._questionsOpened;
            host._questionOpen = number;
            Send(events =>
            {
                host._questionShown = number;
                events.OpenNamingQuestion(question);
            });
        }

        public void CloseNamingQuestion()
        {
            host._questionOpen = 0;
            Send(events =>
            {
                host._questionShown = 0;
                events.CloseNamingQuestion();
            });
        }

        public void BringToFront() => Send(events => events.BringToFront());

        private void Send(Action<ISessionEvents> tell)
        {
            host.HandOver();
            host.ToWindow(() => tell(host._events!));
        }
    }

    private sealed class WindowProgress(SynchronizationContext window, IProgress<LookupAttempt> inner) : IProgress<LookupAttempt>
    {
        public void Report(LookupAttempt value) => window.Post(_ => inner.Report(value), null);
    }

    /// <summary>One thread that runs what is posted to it, one piece at a time.</summary>
    private sealed class WorkQueue : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _work = new();
        private readonly Action<Exception> _onError;
        private readonly Thread _thread;
        private volatile bool _stopped;

        public WorkQueue(Action<Exception> onError)
        {
            _onError = onError;
            _thread = new Thread(Run) { IsBackground = true, Name = "Session" };
            _thread.Start();
        }

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _work.Add((d, state));
            }
            catch (InvalidOperationException)
            {
                // Stopped: the app is on its way out, and work still ending elsewhere has nowhere to go.
            }
        }

        public override void Send(SendOrPostCallback d, object? state) =>
            throw new NotSupportedException("Nothing waits for Session's thread.");

        public override SynchronizationContext CreateCopy() => this;

        public void Stop(TimeSpan wait)
        {
            _stopped = true;
            _work.CompleteAdding();
            if (Thread.CurrentThread != _thread)
            {
                _thread.Join(wait);
            }
        }

        private void Run()
        {
            SetSynchronizationContext(this);
            foreach (var (work, state) in _work.GetConsumingEnumerable())
            {
                if (_stopped)
                {
                    return;
                }

                try
                {
                    work(state);
                }
                catch (Exception error)
                {
                    _onError(error);
                }
            }
        }
    }
}
