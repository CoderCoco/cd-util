using System.Collections.Concurrent;
using System.Diagnostics;
using CdUtil.Core.Contracts;
using CdUtil.Core.Session;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>
/// Session on its own thread, seen from the window's side. The window here is a queue the test
/// runs by hand, and the clock moves only when the test moves it.
/// </summary>
public class SessionHostTests
{
    // @spec SES-204
    [Fact]
    public void Everything_Session_does_stays_on_one_thread_that_is_not_the_windows()
    {
        using var h = new Harness();
        h.Start();

        h.Finish(h.Host.SetVerifyAsync(true, default));

        Assert.NotEmpty(h.Inner.Threads);
        Assert.Single(h.Inner.Threads.Distinct());
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, h.Inner.Threads);
    }

    // @spec SES-204
    [Fact]
    public void The_window_reads_its_view_without_asking_Session()
    {
        using var h = new Harness();
        h.Start();
        var gathered = h.Inner.ViewsGathered;

        var view = h.Host.View;

        Assert.Same(h.Inner.Current, view);
        Assert.Equal(gathered, h.Inner.ViewsGathered);
    }

    // @spec SES-120
    [Fact]
    public void Another_instance_running_is_known_as_soon_as_start_returns()
    {
        using var h = new Harness();
        h.Inner.Starts = false;

        var start = h.Host.StartAsync(h.Events, default);

        Assert.True(start.IsCompletedSuccessfully);
        Assert.False(start.Result);
    }

    // @spec SES-196
    [Fact]
    public void Requests_return_at_once_and_are_begun_in_the_order_made()
    {
        using var h = new Harness();
        h.Start();
        using var release = new ManualResetEventSlim();
        h.Inner.Hold = release;

        var first = h.Host.SetVerifyAsync(true, default);
        h.Host.RequestSetup();
        var third = h.Host.SetEjectWhenReadAsync(true, default);

        Assert.False(first.IsCompleted);
        Assert.False(third.IsCompleted);
        release.Set();
        h.Finish(third);
        Assert.Equal(new[] { "SetVerify", "RequestSetup", "SetEject" }, h.Inner.Calls);
    }

    // @spec SES-196
    [Fact]
    public void A_long_request_does_not_hold_up_the_next()
    {
        using var h = new Harness();
        h.Start();
        var search = h.Host.SearchAsync("album", null, default);

        h.Finish(h.Host.SetVerifyAsync(true, default));

        Assert.False(search.IsCompleted);
        h.Inner.SearchDone.SetResult(new TextSearchResult(true, Array.Empty<NamingCandidate>()));
        h.Finish(search);
    }

    // @spec SES-196
    [Fact]
    public void Progress_of_a_search_reaches_the_window_on_its_own_thread()
    {
        using var h = new Harness();
        h.Start();
        var progress = new RecordingProgress();

        _ = h.Host.SearchAsync("album", null, default, progress);
        h.Until(() => progress.Reports.Count == 1);

        Assert.Equal(Environment.CurrentManagedThreadId, progress.Reports[0].Thread);
    }

    // @spec SES-197
    [Fact]
    public void A_change_reaches_the_window_within_a_tenth_of_a_second()
    {
        using var h = new Harness();
        h.Start();

        var changed = h.Inner.Change();
        h.Advance(100);

        Assert.Same(changed, h.Host.View);
        Assert.Same(changed, h.Events.Views.Last());
    }

    // @spec SES-197, SES-198
    [Fact]
    public void Changes_close_together_are_gathered_once_and_handed_over_a_tenth_of_a_second_after_the_last_view()
    {
        using var h = new Harness();
        h.Start();
        var last = h.Inner.Change();
        h.Advance(100);
        Assert.Same(last, h.Host.View);
        var handed = h.Events.Views.Count;
        var gathered = h.Inner.ViewsGathered;

        for (var i = 0; i < 49; i++)
        {
            h.Inner.Change();
        }

        var newest = h.Inner.Change();
        h.Advance(99);
        Assert.Equal(handed, h.Events.Views.Count);
        h.Advance(1);

        Assert.Equal(handed + 1, h.Events.Views.Count);
        Assert.Equal(gathered + 1, h.Inner.ViewsGathered);
        Assert.Same(newest, h.Host.View);
    }

    // @spec SES-199
    [Fact]
    public void A_request_is_done_only_once_its_view_is_in_the_window_without_waiting_out_the_tenth()
    {
        using var h = new Harness();
        h.Start();
        h.Inner.Change();
        h.Advance(100);

        var request = h.Host.SetVerifyAsync(true, default);
        var done = request.ContinueWith(
            _ => h.Host.View, default, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        h.Finish(done);

        Assert.Same(h.Inner.Current, done.Result);
    }

    // @spec SES-199
    [Fact]
    public void A_request_that_fails_fails_for_whoever_made_it()
    {
        using var h = new Harness();
        h.Start();
        h.Inner.Failure = new InvalidOperationException("no");

        var request = h.Host.SetVerifyAsync(true, default);
        h.Until(() => request.IsCompleted);

        Assert.Same(h.Inner.Failure, request.Exception!.InnerException);
    }

    // @spec SES-200
    [Theory]
    [InlineData("notification")]
    [InlineData("sound")]
    [InlineData("open question")]
    [InlineData("close question")]
    [InlineData("front")]
    public void What_Session_asks_of_the_window_comes_after_a_view_of_every_change_before_it(string asked)
    {
        using var h = new Harness();
        h.Start();
        h.Inner.Change();
        h.Advance(100);

        var changed = h.Inner.Change(then: events => Ask(events, asked));
        h.Until(() => h.Events.Log.Contains(asked));

        var at = h.Events.Log.IndexOf(asked);
        Assert.Equal("view", h.Events.Log[at - 1]);
        Assert.Same(changed, h.Events.Views.Last());
    }

    // @spec SES-201
    [Fact]
    public void A_view_is_handed_over_every_second_with_nothing_changed()
    {
        using var h = new Harness();
        h.Start();
        var handed = h.Events.Views.Count;

        for (var second = 0; second < 3; second++)
        {
            h.Advance(1000);
        }

        Assert.True(h.Events.Views.Count >= handed + 3, $"{h.Events.Views.Count - handed} views in 3 s.");
    }

    // @spec SES-203
    [Theory]
    [InlineData("SetQuestionText", true)]
    [InlineData("Choose", true)]
    [InlineData("UseAnyway", true)]
    [InlineData("Later", true)]
    [InlineData("Search", true)]
    [InlineData("SetQuestionText", false)]
    [InlineData("Later", false)]
    public void A_request_from_a_question_that_has_gone_is_left_alone(string request, bool replaced)
    {
        using var h = new Harness();
        h.Start();
        h.Inner.OnSession(() => h.Inner.Events!.OpenNamingQuestion(Question(1)));
        h.Until(() => h.Events.Log.Contains("open question"));

        // The window has not heard yet.
        h.Inner.OnSession(() =>
        {
            if (replaced)
            {
                h.Inner.Events!.OpenNamingQuestion(Question(2));
            }
            else
            {
                h.Inner.Events!.CloseNamingQuestion();
            }
        });
        var made = Make(h.Host, request);
        h.Finish(made);
        h.Finish(h.Host.SetVerifyAsync(true, default));

        Assert.Equal(new[] { "SetVerify" }, h.Inner.Calls);
    }

    // @spec SES-203
    [Theory]
    [InlineData("SetQuestionText")]
    [InlineData("Choose")]
    [InlineData("UseAnyway")]
    [InlineData("Later")]
    public void A_request_from_the_question_on_screen_reaches_Session(string request)
    {
        using var h = new Harness();
        h.Start();
        h.Inner.OnSession(() => h.Inner.Events!.OpenNamingQuestion(Question(1)));
        h.Until(() => h.Events.Log.Contains("open question"));

        h.Finish(Make(h.Host, request));
        h.Finish(h.Host.SetVerifyAsync(true, default));

        Assert.Equal(new[] { request, "SetVerify" }, h.Inner.Calls);
    }

    // @spec DIAG-031
    [Fact]
    public void An_error_on_Sessions_thread_is_reported_and_Session_carries_on()
    {
        using var h = new Harness();
        h.Start();
        var error = new InvalidOperationException("boom");

        h.Inner.OnSession(() => h.Inner.Context!.Post(_ => throw error, null));
        h.Until(() => h.Errors.Count == 1);
        h.Finish(h.Host.SetVerifyAsync(true, default));

        Assert.Same(error, h.Errors.Single());
    }

    // @spec DIAG-031
    [Fact]
    public void An_error_in_a_request_nothing_waits_for_is_reported_and_Session_carries_on()
    {
        using var h = new Harness();
        h.Start();
        h.Inner.Failure = new InvalidOperationException("boom");

        h.Host.RequestSetup();
        h.Until(() => h.Errors.Count == 1);
        h.Finish(h.Host.SetEjectWhenReadAsync(true, default));

        Assert.Same(h.Inner.Failure, h.Errors.Single());
    }

    // @spec DIAG-031, SES-201
    [Fact]
    public void An_error_in_gathering_a_view_is_reported_once_and_views_come_again_when_it_is_over()
    {
        using var h = new Harness();
        h.Start();
        var error = new InvalidOperationException("boom");
        h.Inner.ViewFailure = error;

        h.Inner.Change();
        h.Advance(3000);
        Assert.Same(error, Assert.Single(h.Errors));

        h.Inner.ViewFailure = null;
        h.Advance(1000);
        Assert.Same(h.Inner.Current, h.Host.View);
    }

    // @spec SES-131, SES-203
    [Fact]
    public void A_pick_from_a_question_that_has_gone_is_not_reported_as_failed()
    {
        using var h = new Harness();
        h.Start();
        h.Inner.OnSession(() => h.Inner.Events!.OpenNamingQuestion(Question(1)));
        h.Until(() => h.Events.Log.Contains("open question"));

        h.Inner.OnSession(() => h.Inner.Events!.OpenNamingQuestion(Question(2)));
        var pick = h.Host.ChooseAsync(new NamingCandidate("id", "artist", "album", null, 1), default);
        h.Finish(pick);

        Assert.True(pick.Result);
    }

    // @spec SES-123
    [Fact]
    public void What_Session_notifies_on_closing_is_with_the_window_before_closing_is_done()
    {
        using var h = new Harness();
        h.Start();
        h.Inner.NotifiesAtClose = true;

        var notified = h.Host.CloseAsync(default).ContinueWith(
            _ => h.Events.Log.Contains("notification"),
            default, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        h.Finish(notified);

        Assert.True(notified.Result);
    }

    // @spec SES-202
    [Fact]
    public void Closing_with_a_limit_waits_for_Session_to_close()
    {
        using var h = new Harness();
        h.Start();

        Assert.True(h.Host.CloseWithin(TimeSpan.FromSeconds(2)));

        Assert.Contains("Close", h.Inner.Calls);
    }

    // @spec SES-202
    [Fact]
    public void Closing_with_a_limit_gives_up_at_the_limit()
    {
        using var h = new Harness();
        h.Start();
        h.Inner.CloseHangs = true;
        var waited = Stopwatch.StartNew();

        Assert.False(h.Host.CloseWithin(TimeSpan.FromMilliseconds(200)));

        Assert.InRange(waited.ElapsedMilliseconds, 150, 2000);
    }

    private static void Ask(ISessionEvents events, string asked)
    {
        switch (asked)
        {
            case "notification":
                events.ShowNotification(new NotificationRequest(NotificationKind.Problem, "text", null));
                break;
            case "sound":
                events.PlaySound(default);
                break;
            case "open question":
                events.OpenNamingQuestion(Question(1));
                break;
            case "close question":
                events.CloseNamingQuestion();
                break;
            default:
                events.BringToFront();
                break;
        }
    }

    private static Task Make(SessionHost host, string request)
    {
        switch (request)
        {
            case "SetQuestionText":
                host.SetQuestionText("album", "artist");
                return Task.CompletedTask;
            case "Choose":
                return host.ChooseAsync(new NamingCandidate("id", "artist", "album", null, 1), default);
            case "UseAnyway":
                return host.UseThisNameAnywayAsync("album", null, default);
            case "Search":
                return host.SearchAsync("album", null, default);
            default:
                host.Later();
                return Task.CompletedTask;
        }
    }

    private static NamingQuestion Question(int number) => new(
        new DiscIdentity($"disc-{number}"), PartKind.AudioTracks, false, NamingQuestionOrigin.Other,
        DateTimeOffset.UnixEpoch, 1, TimeSpan.FromMinutes(1), false, Array.Empty<NamingCandidate>(), "", "");

    // @spec ASK-010, ASK-011
    [Fact]
    public void The_latest_view_can_be_read_from_any_thread_without_asking_Session()
    {
        using var h = new Harness();
        Assert.Null(h.Host.Latest);
        h.Start();
        var gathered = h.Inner.ViewsGathered;

        var latest = Task.Run(() => h.Host.Latest).GetAwaiter().GetResult();

        Assert.Same(h.Inner.Current, latest!.View);
        Assert.Equal(h.Clock.Now.Date, latest.At.Date);
        Assert.Equal(gathered, h.Inner.ViewsGathered);
    }

    private sealed class Harness : IDisposable
    {
        public Harness()
        {
            Host = new SessionHost(Inner, Window, Clock, error => Errors.Enqueue(error));
            Events = new RecordingEvents(() => Host.View);
        }

        public InnerSession Inner { get; } = new();

        public WindowQueue Window { get; } = new();

        public HandClock Clock { get; } = new();

        public ConcurrentQueue<Exception> Errors { get; } = new();

        public SessionHost Host { get; }

        public RecordingEvents Events { get; }

        /// <summary>Starts, and lets the tenth of a second after the first view pass.</summary>
        public void Start()
        {
            Finish(Host.StartAsync(Events, default));
            Advance(200);
        }

        public void Finish(Task task)
        {
            Until(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        public void Until(Func<bool> done)
        {
            var waited = Stopwatch.StartNew();
            while (!done())
            {
                Window.RunAll();
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(5), "Waited too long.");
                Thread.Sleep(1);
            }

            Window.RunAll();
        }

        /// <summary>Moves time on, letting both threads finish what falls due.</summary>
        public void Advance(int milliseconds)
        {
            var target = Clock.Now.AddMilliseconds(milliseconds);
            Settle();
            while (Clock.CompleteNextDue(target))
            {
                Settle();
            }

            Clock.MoveTo(target);
            Settle();
        }

        public void Dispose() => Host.Dispose();

        private void Settle()
        {
            for (var i = 0; i < 3; i++)
            {
                Inner.OnSession(() => { });
                Window.RunAll();
            }
        }
    }

    /// <summary>The window's thread: the test's own, running what was posted when it chooses to.</summary>
    private sealed class WindowQueue : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Work, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));

        public void RunAll()
        {
            while (_queue.TryDequeue(out var next))
            {
                next.Work(next.State);
            }
        }
    }

    private sealed class HandClock : IClock
    {
        private readonly object _gate = new();
        private readonly List<(DateTimeOffset Due, TaskCompletionSource Done)> _delays = new();
        private DateTimeOffset _now = new(2026, 3, 14, 10, 0, 0, TimeSpan.Zero);

        public DateTimeOffset Now
        {
            get
            {
                lock (_gate)
                {
                    return _now;
                }
            }
        }

        public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
        {
            if (duration <= TimeSpan.Zero && duration != Timeout.InfiniteTimeSpan)
            {
                return Task.CompletedTask;
            }

            var done = new TaskCompletionSource();
            lock (_gate)
            {
                _delays.Add((_now + duration, done));
            }

            cancellationToken.Register(() => done.TrySetCanceled(cancellationToken));
            return done.Task;
        }

        public bool CompleteNextDue(DateTimeOffset target)
        {
            TaskCompletionSource next;
            lock (_gate)
            {
                _delays.RemoveAll(d => d.Done.Task.IsCompleted);
                var due = _delays.Where(d => d.Due <= target).OrderBy(d => d.Due).ToList();
                if (due.Count == 0)
                {
                    return false;
                }

                _delays.Remove(due[0]);
                _now = due[0].Due > _now ? due[0].Due : _now;
                next = due[0].Done;
            }

            next.TrySetResult();
            return true;
        }

        public void MoveTo(DateTimeOffset time)
        {
            lock (_gate)
            {
                _now = time > _now ? time : _now;
            }
        }
    }

    private sealed class RecordingProgress : IProgress<LookupAttempt>
    {
        public List<(LookupAttempt Attempt, int Thread)> Reports { get; } = new();

        public void Report(LookupAttempt value) => Reports.Add((value, Environment.CurrentManagedThreadId));
    }

    private sealed class RecordingEvents(Func<SessionView> current) : ISessionEvents
    {
        public List<string> Log { get; } = new();

        public List<SessionView> Views { get; } = new();

        public void ViewChanged()
        {
            Log.Add("view");
            Views.Add(current());
        }

        public void ShowNotification(NotificationRequest request) => Log.Add("notification");

        public void PlaySound(SoundKind sound) => Log.Add("sound");

        public void OpenNamingQuestion(NamingQuestion question) => Log.Add("open question");

        public void CloseNamingQuestion() => Log.Add("close question");

        public void BringToFront() => Log.Add("front");
    }

    /// <summary>Session as the host drives it, noting the thread of everything asked of it.</summary>
    private sealed class InnerSession : ISession
    {
        public Task<DiscRecordEntry?> GetDiscRecordAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.FromResult<DiscRecordEntry?>(null);
        public Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) => Task.CompletedTask;
        private int _viewsGathered;

        public SessionView Current { get; private set; } = Views.MainView();

        public int ViewsGathered => Volatile.Read(ref _viewsGathered);

        public ConcurrentQueue<int> Threads { get; } = new();

        public List<string> Calls { get; } = new();

        public ISessionEvents? Events { get; private set; }

        public SynchronizationContext? Context { get; private set; }

        public bool Starts { get; set; } = true;

        public bool CloseHangs { get; set; }

        public bool NotifiesAtClose { get; set; }

        public Exception? Failure { get; set; }

        public Exception? ViewFailure { get; set; }

        public ManualResetEventSlim? Hold { get; set; }

        public TaskCompletionSource<TextSearchResult> SearchDone { get; } = new();

        public SessionView View
        {
            get
            {
                Threads.Enqueue(Environment.CurrentManagedThreadId);
                Interlocked.Increment(ref _viewsGathered);
                return ViewFailure is null ? Current : throw ViewFailure;
            }
        }

        /// <summary>Runs on Session's thread and waits for it.</summary>
        public void OnSession(Action action)
        {
            using var done = new ManualResetEventSlim();
            Context!.Post(
                _ =>
                {
                    action();
                    done.Set();
                },
                null);
            Assert.True(done.Wait(TimeSpan.FromSeconds(5)), "Session's thread did not answer.");
        }

        /// <summary>Changes the view on Session's thread, as a track being read would.</summary>
        public SessionView Change(Action<ISessionEvents>? then = null)
        {
            var view = Views.MainView();
            OnSession(() =>
            {
                Current = view;
                Events!.ViewChanged();
                then?.Invoke(Events!);
            });
            return view;
        }

        public async Task<bool> StartAsync(ISessionEvents events, CancellationToken cancellationToken)
        {
            Note(null);
            Events = events;
            Context = SynchronizationContext.Current;
            if (!Starts)
            {
                return false;
            }

            await Task.Delay(1, cancellationToken);
            Note(null);
            Events.ViewChanged();
            return true;
        }

        public void RequestSetup()
        {
            Note("RequestSetup");
            if (Failure is not null)
            {
                throw Failure;
            }
        }

        public Task ChooseSetupAsync(DriveKey? drive, string? saveFolderPath, CancellationToken cancellationToken) =>
            Done("ChooseSetup");

        public Task ConfirmSetupAsync(CancellationToken cancellationToken) => Done("ConfirmSetup");

        public Task CancelSetupAsync(CancellationToken cancellationToken) => Done("CancelSetup");

        public async Task SetVerifyAsync(bool verify, CancellationToken cancellationToken)
        {
            Hold?.Wait(TimeSpan.FromSeconds(5));
            Note("SetVerify");
            await Task.Yield();
            Note(null);
            if (Failure is not null)
            {
                throw Failure;
            }

            Current = Views.MainView();
            Events!.ViewChanged();
        }

        public Task SetOutputFormatsAsync(OutputFormats formats, CancellationToken cancellationToken) =>
            Done("SetOutputFormats");

        public Task SetCompareWithOtherRipsAsync(bool compare, CancellationToken cancellationToken) => Done("SetCompare");
        public Task SetRepairAsync(bool repair, CancellationToken cancellationToken) => Done("SetRepair");
        public Task SetRepairOnCardAsync(bool onCard, CancellationToken cancellationToken) => Done("SetRepairOnCard");
        public Task StopHereAsync(CancellationToken cancellationToken) => Done("StopHere");
        public Task JumpAheadAsync(CancellationToken cancellationToken) => Done("JumpAhead");
        public Task SkipTrackAsync(CancellationToken cancellationToken) => Done("SkipTrack");

        public Task EjectToCleanAsync(CancellationToken cancellationToken) => Done("EjectToClean");

        public Task CarryOnWithoutCleaningAsync(CancellationToken cancellationToken) => Done("CarryOnWithoutCleaning");
        public Task<bool> ChooseNameAsync(DiscIdentity disc, NamingCandidate choice, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task SetEjectWhenReadAsync(bool ejectWhenRead, CancellationToken cancellationToken) => Done("SetEject");

        public Task RipAgainAsync(CancellationToken cancellationToken) => Done("RipAgain");

        public Task TryThoseAgainAsync(CancellationToken cancellationToken) => Done("TryThoseAgain");

        public Task SoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken) => Done("SoundsFine");
        public Task UseAttemptAsync(DiscIdentity disc, int trackNumber, int? attempt, CancellationToken cancellationToken) => Done("UseAttempt");

        public Task RepairAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) => Done("RepairAgain");
        public Task MarkPartAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken) => Done("MarkPart");
        public Task RemovePartAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken) => Done("RemovePart");
        public async Task<int?> GuessAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, GuessKind kind, CancellationToken cancellationToken) { await Done("Guess"); return null; }
        public Task StopLearningAsync(DiscIdentity disc, CancellationToken cancellationToken) => Done("StopLearning");
        public Task TakeOutGuessAsync(DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, CancellationToken cancellationToken) => Done("TakeOutGuess");

        public Task ReadTrackAgainAsync(int trackNumber, CancellationToken cancellationToken) => Done("ReadTrackAgain");

        public Task DeepReadTrackAsync(int trackNumber, CancellationToken cancellationToken) => Done("DeepReadTrack");

        public Task StartOverAsync(CancellationToken cancellationToken) => Done("StartOver");

        public Task TryAgainAsync(DiscIdentity disc, CancellationToken cancellationToken) => Done("TryAgain");
        public Task SaveTrackAgainAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken) => Done("SaveTrackAgain");
        public Task UndoSoundsFineAsync(DiscIdentity disc, int trackNumber, CancellationToken cancellationToken) => Done("UndoSoundsFine");

        public Task HearSectionAsync(
            DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, bool? fine, CancellationToken cancellationToken) => Done("HearSection");

        public Task RateSectionAsync(
            DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, int? rating, CancellationToken cancellationToken) => Done("RateSection");

        public Task SplitSectionAsync(
            DiscIdentity disc, int trackNumber, int startSector, int lengthSectors, IReadOnlyList<int> dividers, CancellationToken cancellationToken) => Done("SplitSection");

        public Task ForgetDiscAsync(DiscIdentity disc, CancellationToken cancellationToken) => Done("Forget");

        public void OpenNamingQuestion(DiscIdentity disc, PartKind part) => Note("OpenNamingQuestion");

        public void SetQuestionText(string album, string artist, string discNumber = "") => Note("SetQuestionText");

        public Task<TextSearchResult> SearchAsync(
            string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null)
        {
            Note("Search");
            retrying?.Report(new LookupAttempt(1, 3));
            return SearchDone.Task;
        }

        public async Task<bool> ChooseAsync(NamingCandidate choice, CancellationToken cancellationToken)
        {
            await Done("Choose");
            return true;
        }

        public Task EditSongsAsync(DiscIdentity disc, IReadOnlyList<SongEdit> songs, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task UseThisNameAnywayAsync(string album, string? artist, CancellationToken cancellationToken, int? discNumber = null) =>
            Done("UseAnyway");

        public void Later() => Note("Later");

        public async Task<string> MakeReportAsync(DiscIdentity disc, CancellationToken cancellationToken)
        {
            await Done("MakeReport");
            return "path";
        }

        public async Task<string> GetReportTextAsync(string reportPath, CancellationToken cancellationToken)
        {
            await Done("GetReportText");
            return "text";
        }

        public Task CloseAsync(CancellationToken cancellationToken)
        {
            Note("Close");
            if (NotifiesAtClose)
            {
                Events!.ShowNotification(new NotificationRequest(NotificationKind.UnfinishedAtClose, "text", null));
            }

            return CloseHangs ? new TaskCompletionSource().Task : Task.CompletedTask;
        }

        private Task Done(string call)
        {
            Note(call);
            return Task.CompletedTask;
        }

        private void Note(string? call)
        {
            Threads.Enqueue(Environment.CurrentManagedThreadId);
            if (call is not null)
            {
                Calls.Add(call);
            }
        }
    }
}
