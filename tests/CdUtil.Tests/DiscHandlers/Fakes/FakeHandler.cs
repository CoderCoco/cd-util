using CdUtil.Core.Contracts;

namespace CdUtil.Tests.DiscHandlers.Fakes;

/// <summary>
/// A handler whose answer the test fixes and whose reading ends when the test says so
/// (<see cref="Reading"/>). While it is "reading", the test uses its <see cref="Context"/>
/// exactly as a real handler would.
/// </summary>
internal sealed class FakeHandler : IDiscHandler
{
    private readonly List<string>? _log;

    public FakeHandler(string name, PartKind part, bool claims, List<string>? log = null)
    {
        Name = name;
        Part = part;
        _log = log;
        OnInspect = _ => new HandlerInspection(claims, claims ? $"{name} takes this disc" : $"{name} has no use for this disc");
    }

    public string Name { get; }

    public PartKind Part { get; }

    public Func<DiscDescription, HandlerInspection> OnInspect { get; set; }

    public List<DiscDescription> Inspected { get; } = new();

    public List<IDiscHandlerContext> Contexts { get; } = new();

    public CancellationToken ProcessToken { get; private set; }

    /// <summary>Complete this to end the handler's reading.</summary>
    public TaskCompletionSource<PartReadResult> Reading { get; } = new();

    public bool Started => Contexts.Count > 0;

    public IDiscHandlerContext Context => Contexts[^1];

    public HandlerInspection Inspect(DiscDescription description)
    {
        Inspected.Add(description);
        _log?.Add($"inspect:{Name}");
        return OnInspect(description);
    }

    public Task<PartReadResult> ProcessAsync(IDiscHandlerContext context, CancellationToken cancellationToken)
    {
        Contexts.Add(context);
        ProcessToken = cancellationToken;
        _log?.Add($"process:{Name}");
        return Reading.Task;
    }
}
