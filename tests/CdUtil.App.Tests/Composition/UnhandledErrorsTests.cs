using System.IO;
using CdUtil.App.Composition;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Tests.Composition;

/// <summary>What happens to an error nothing handled, with exit, time and notifications faked.</summary>
public class UnhandledErrorsTests
{
    private const string StillRunning = "Something went wrong. The app is still running; details are in the log.";

    private readonly List<Exception> _reported = new();
    private readonly List<int> _exits = new();
    private readonly List<NotificationRequest> _notifications = new();
    private readonly ManualClock _clock = new();

    public enum Source
    {
        Background,
        Window,
    }

    private UnhandledErrors Errors(Func<Exception, Task>? report = null) => new(
        report ?? (error =>
        {
            lock (_reported)
            {
                _reported.Add(error);
            }

            return Task.CompletedTask;
        }),
        _exits.Add,
        _clock,
        _notifications.Add);

    private static void Raise(UnhandledErrors errors, Source source, string message)
    {
        var error = new InvalidOperationException(message);
        if (source == Source.Background)
        {
            errors.OnBackgroundError(error);
        }
        else
        {
            errors.OnDispatcherError(error);
        }
    }

    private IEnumerable<string> Reported => _reported.Select(e => e.Message);

    // @spec DIAG-012, DIAG-031
    [Theory]
    [InlineData(Source.Background)]
    [InlineData(Source.Window)]
    public void An_error_that_is_not_fatal_is_reported_and_the_app_keeps_running(Source source)
    {
        Raise(Errors(), source, "boom");

        Assert.Equal(new[] { "boom" }, Reported);
        Assert.Empty(_exits);
    }

    // @spec DIAG-012
    [Fact]
    public void Every_error_is_reported_not_only_the_first()
    {
        var errors = Errors();

        Raise(errors, Source.Window, "first");
        Raise(errors, Source.Background, "second");

        Assert.Equal(new[] { "first", "second" }, Reported);
    }

    // @spec DIAG-032
    [Theory]
    [InlineData(Source.Background)]
    [InlineData(Source.Window)]
    public void Keeping_running_shows_a_problem_notification(Source source)
    {
        Raise(Errors(), source, "boom");

        Assert.Equal(new[] { new NotificationRequest(NotificationKind.Problem, StillRunning, null) }, _notifications);
    }

    // @spec DIAG-032
    [Fact]
    public void The_notification_is_shown_at_most_once_a_minute()
    {
        var errors = Errors();
        Raise(errors, Source.Window, "first");

        _clock.Now += TimeSpan.FromSeconds(30);
        Raise(errors, Source.Background, "second");
        _clock.Now += TimeSpan.FromSeconds(29);
        Raise(errors, Source.Window, "third");

        Assert.Single(_notifications);

        _clock.Now += TimeSpan.FromSeconds(2);
        Raise(errors, Source.Window, "fourth");

        Assert.Equal(2, _notifications.Count);
        Assert.Equal(new[] { "first", "second", "third", "fourth" }, Reported);
    }

    // @spec DIAG-033
    [Fact]
    public void A_fatal_error_is_reported_before_control_goes_back_to_the_runtime()
    {
        var written = false;
        var errors = Errors(async _ =>
        {
            await Task.Delay(100);
            written = true;
        });

        errors.OnFatalError(new InvalidOperationException("fatal"));

        Assert.True(written);
        Assert.Empty(_notifications);
    }

    // @spec DIAG-033
    [Fact]
    public void A_fatal_error_is_reported_even_after_one_the_app_survived()
    {
        var errors = Errors();
        Raise(errors, Source.Window, "survived");

        errors.OnFatalError(new InvalidOperationException("fatal"));

        Assert.Equal(new[] { "survived", "fatal" }, Reported);
    }

    // @spec DIAG-034
    [Theory]
    [InlineData(Source.Background)]
    [InlineData(Source.Window)]
    public void An_error_before_the_main_window_is_shown_says_the_app_has_to_close_and_exits(Source source)
    {
        var messages = new List<string>();
        var errors = new UnhandledErrors(
            error => { _reported.Add(error); return Task.CompletedTask; },
            _exits.Add, _clock, _notifications.Add, () => false, messages.Add);

        Raise(errors, source, "boom");

        Assert.Equal(new[] { "boom" }, Reported);
        Assert.Contains("has to close", Assert.Single(messages));
        Assert.Equal(new[] { 1 }, _exits);
        Assert.Empty(_notifications);
    }

    // @spec DIAG-035
    [Theory]
    [InlineData(Source.Background)]
    [InlineData(Source.Window)]
    public void A_report_that_fails_leaves_the_app_running_without_saying_it_has_to_close(Source source)
    {
        var messages = new List<string>();
        var errors = new UnhandledErrors(
            _ => throw new IOException("disk full"),
            _exits.Add, _clock, _notifications.Add, () => true, messages.Add);

        Raise(errors, source, "boom");

        Assert.Empty(messages);
        Assert.Empty(_exits);
        Assert.Equal(new[] { new NotificationRequest(NotificationKind.Problem, StillRunning, null) }, _notifications);
    }

    private sealed class ManualClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 3, 14, 10, 0, 0, TimeSpan.Zero);

        public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken) =>
            Task.Delay(Timeout.Infinite, cancellationToken);
    }
}
