using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming.Fakes;

/// <summary>Answers GETs from canned routes and notes every request with the fake time it was made.</summary>
internal sealed class FakeHttpTransport : IHttpTransport
{
    private readonly FakeClock clock;
    private readonly List<(Func<Uri, bool> Match, int Status, byte[] Body)> routes = new();

    public FakeHttpTransport(FakeClock clock) => this.clock = clock;

    public sealed record Request(Uri Address, string UserAgent, DateTimeOffset At);

    public List<Request> Requests { get; } = new();

    /// <summary>One scripted answer; it arrives after <paramref name="After"/> of fake time.</summary>
    public sealed record Answer(int Status, string Body = "{}", TimeSpan After = default, bool Never = false);

    private readonly List<(Func<Uri, bool> Match, Queue<Answer> Answers)> scripts = new();

    /// <summary>Answers matching requests with these in turn; the last one then keeps repeating.</summary>
    public void Script(Func<Uri, bool> match, params Answer[] answers)
        => scripts.Add((match, new Queue<Answer>(answers)));

    /// <summary>When true, a request never answers until it is cancelled.</summary>
    public bool Hang { get; set; }

    /// <summary>When set, every request fails with this.</summary>
    public Exception? Failure { get; set; }

    public void Json(Func<Uri, bool> match, string json, int status = 200)
        => routes.Add((match, status, Encoding.UTF8.GetBytes(json)));

    public void Bytes(Func<Uri, bool> match, byte[] body, int status = 200)
        => routes.Add((match, status, body));

    public Task<HttpGetResponse> GetAsync(Uri address, string userAgent, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(new Request(address, userAgent, clock.Now));
        }

        if (Failure is not null)
        {
            return Task.FromException<HttpGetResponse>(Failure);
        }

        if (Hang)
        {
            var never = new TaskCompletionSource<HttpGetResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            cancellationToken.Register(() => never.TrySetCanceled(cancellationToken));
            return never.Task;
        }

        foreach (var script in scripts)
        {
            if (script.Match(address))
            {
                Answer answer;
                lock (Requests)
                {
                    answer = script.Answers.Count > 1 ? script.Answers.Dequeue() : script.Answers.Peek();
                }

                return ScriptedAsync(answer, cancellationToken);
            }
        }

        foreach (var route in routes)
        {
            if (route.Match(address))
            {
                return Task.FromResult(new HttpGetResponse(route.Status, route.Body));
            }
        }

        return Task.FromResult(new HttpGetResponse(404, Encoding.UTF8.GetBytes("{\"error\":\"Not Found\",\"help\":\"\"}")));
    }

    private async Task<HttpGetResponse> ScriptedAsync(Answer answer, CancellationToken cancellationToken)
    {
        if (answer.Never)
        {
            var never = new TaskCompletionSource<HttpGetResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            cancellationToken.Register(() => never.TrySetCanceled(cancellationToken));
            return await never.Task;
        }

        await clock.DelayAsync(answer.After, cancellationToken);
        return new HttpGetResponse(answer.Status, Encoding.UTF8.GetBytes(answer.Body));
    }
}
