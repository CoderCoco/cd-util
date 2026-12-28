using System.Text.Json;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

/// <summary>
/// The one place online requests leave from: both typed clients share one gate, so pacing,
/// the user-agent and the wait for an answer are the same for every request. The app must
/// create exactly one.
/// </summary>
// @spec NAME-001, NAME-040, NAME-080, NAME-081
public sealed class OnlineGate
{
    /// <summary>The project's public web page, sent as the contact in the user-agent.</summary>
    public const string ProjectPage = "https://github.com/CoderCoco/cd-util";

    private static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan[] BusyWaits =
        { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8) };

    private readonly IHttpTransport transport;
    private readonly IClock clock;
    private readonly IDiagnostics? diagnostics;
    private readonly string userAgent;
    private readonly SemaphoreSlim turn = new(1, 1);
    private DateTimeOffset nextSend = DateTimeOffset.MinValue;

    public OnlineGate(IHttpTransport transport, IClock clock, ISystemInfo systemInfo, IDiagnostics? diagnostics = null)
    {
        this.transport = transport;
        this.clock = clock;
        this.diagnostics = diagnostics;
        userAgent = UserAgentFor(systemInfo);
    }

    /// <summary>
    /// Name, version and the project's public page as the contact the lookup services ask for;
    /// nothing about the person, the machine or the disc.
    /// </summary>
    // @spec NAME-081, CHECK-002
    internal static string UserAgentFor(ISystemInfo systemInfo)
        => $"{systemInfo.AppName}/{systemInfo.AppVersion} ( {ProjectPage} )";

    /// <summary>
    /// One GET, sent again while the server says it is busy; not answered when the request
    /// failed, timed out or stayed busy.
    /// </summary>
    // @spec NAME-089, NAME-090, NAME-091, NAME-109, NAME-110
    // @spec DIAG-007, NAME-117
    public async Task<OnlineReply<HttpGetResponse>> GetAsync(
        Uri address, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null,
        IProgress<double>? received = null)
    {
        // The turn is kept until the final answer, so nothing else leaves while this request
        // waits to be repeated.
        await turn.WaitAsync(cancellationToken);
        try
        {
            for (var repeats = 0; ; repeats++)
            {
                var wait = nextSend == DateTimeOffset.MinValue ? TimeSpan.Zero : nextSend - clock.Now;
                if (wait > TimeSpan.Zero)
                {
                    // Capped so that a wall clock set back cannot stall naming.
                    await clock.DelayAsync(wait < Spacing ? wait : Spacing, cancellationToken);
                }

                var sent = clock.Now;
                nextSend = sent + Spacing;
                var reply = await SendOnceAsync(address, sent, received, cancellationToken);
                var attempts = BusyWaits.Length + 1;
                if (!reply.Answered || !IsBusy(reply.Value!.StatusCode))
                {
                    if (repeats > 0 && reply.Answered)
                    {
                        // Through at last: what follows is not a further attempt.
                        retrying?.Report(new LookupAttempt(1, attempts));
                    }

                    return reply with { Busy = repeats > 0 };
                }

                if (repeats == BusyWaits.Length)
                {
                    var status = reply.Value.StatusCode;
                    return new OnlineReply<HttpGetResponse>(
                        false, null, $"HTTP {status}", new LookupFailure(LookupFailureCause.SiteError, status)) { Busy = true };
                }

                // Told before the wait, which is the long part of trying again.
                retrying?.Report(new LookupAttempt(repeats + 2, attempts));
                await clock.DelayAsync(BusyWaits[repeats], cancellationToken);
            }
        }
        finally
        {
            turn.Release();
        }
    }

    private static bool IsBusy(int status) => status is 500 or 503 or 429;

    // One send with its own limit for the answer, logged with its outcome.
    private async Task<OnlineReply<HttpGetResponse>> SendOnceAsync(
        Uri address, DateTimeOffset sent, IProgress<double>? received, CancellationToken cancellationToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var send = Send(address, received, request.Token);

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var limit = clock.DelayAsync(AnswerLimit, timer.Token);
        var first = await Task.WhenAny(send, limit);
        if (first != send)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request.Cancel();
            _ = send.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return Failed(address, sent, "timed out", LookupFailureCause.TimedOut);
        }

        timer.Cancel();
        try
        {
            var response = await send;
            var level = IsBusy(response.StatusCode) ? LogLevel.Warning : LogLevel.Info;
            var why = IsBusy(response.StatusCode) ? Explanation(response.Body) : null;
            Log(level, address, sent, $"HTTP {response.StatusCode}" + (why is null ? "" : ": " + why));
            return new OnlineReply<HttpGetResponse>(true, response, null);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            // A transport with a time limit of its own says so by cancelling.
            var cause = error is OperationCanceledException or TimeoutException
                ? LookupFailureCause.TimedOut
                : LookupFailureCause.NoConnection;
            return Failed(address, sent, $"failed: {error.GetType().Name}: {error.Message}", cause);
        }
    }

    // What a busy answer says of itself: the "error" of its JSON, if it has one.
    private static string? Explanation(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement is { ValueKind: JsonValueKind.Object } root
                   && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<HttpGetResponse> Send(Uri address, IProgress<double>? received, CancellationToken cancellationToken)
        => received is not null && transport is IProgressHttpTransport telling
            ? await telling.GetWithProgressAsync(address, userAgent, received, cancellationToken)
            : await transport.GetAsync(address, userAgent, cancellationToken);

    private OnlineReply<HttpGetResponse> Failed(Uri address, DateTimeOffset sent, string outcome, LookupFailureCause cause)
    {
        Log(LogLevel.Warning, address, sent, outcome);
        return new OnlineReply<HttpGetResponse>(false, null, outcome, new LookupFailure(cause));
    }

    private void Log(LogLevel level, Uri address, DateTimeOffset sent, string outcome)
        => diagnostics?.Log(level, "Naming", null,
            $"request {address.AbsoluteUri} -> {outcome} ({(long)(clock.Now - sent).TotalMilliseconds} ms)");
}
