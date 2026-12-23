using System.Diagnostics;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscRepair;

/// <summary>
/// The arithmetic of one try: on the graphics card while it may be used and works, and on the
/// processor from the first piece of work it fails, takes too long or cannot be had.
/// </summary>
internal sealed class RepairMath : IDisposable
{
    private const string Component = "DiscRepair";

    /// <summary>The longest one piece of work may take on the card before the rest goes to the processor.</summary>
    private static readonly TimeSpan PieceLimit = TimeSpan.FromSeconds(2);

    private readonly IDiagnostics _diagnostics;
    private readonly object _gate = new();
    private IRepairCard? _card;

    private RepairMath(IRepairCard? card, IDiagnostics diagnostics)
    {
        _card = card;
        _diagnostics = diagnostics;
    }

    /// <summary>Whether the card is still doing the work.</summary>
    public bool OnCard
    {
        get
        {
            lock (_gate) return _card is not null;
        }
    }

    // @spec REPAIR-050, REPAIR-052, REPAIR-053
    public static RepairMath For(IRepairCards? cards, bool useCard, IDiagnostics diagnostics)
    {
        if (!useCard || cards is null) return new RepairMath(null, diagnostics);
        IRepairCard? card;
        try
        {
            card = cards.Open();
        }
        catch (Exception error)
        {
            card = null;
            diagnostics.Log(LogLevel.Warning, Component, null,
                $"the graphics card could not be opened ({error.GetType().Name}: {error.Message}), so the processor does the repair");
            return new RepairMath(null, diagnostics);
        }

        if (card is null)
            diagnostics.Log(LogLevel.Info, Component, null, "no graphics card can be used, so the processor does the repair");
        else
            diagnostics.Log(LogLevel.Info, Component, null, $"repair arithmetic on {card.Name}");
        return new RepairMath(card, diagnostics);
    }

    /// <summary>The syndromes of whole rows, from none.</summary>
    public void Syndromes(ReadOnlySpan<ushort> rows, int levels, Span<ushort> into)
    {
        lock (_gate)
        {
            if (_card is { } card)
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    card.Syndromes(rows, levels, into);
                    TooLong(watch);
                    return;
                }
                catch (Exception error)
                {
                    Failed(error);
                }
            }
        }

        ProcessorMath.Syndromes(rows, levels, into);
    }

    /// <summary>The roots of each locator, null where it does not have as many as its degree.</summary>
    public int[]?[] Roots(IReadOnlyList<ushort[]> locators, int rows)
    {
        if (locators.Count == 0) return Array.Empty<int[]?>();
        lock (_gate)
        {
            if (_card is { } card && locators.All(l => l.Length is >= 2 and <= 9))
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    var found = card.Roots(locators, rows);
                    TooLong(watch);
                    return found;
                }
                catch (Exception error)
                {
                    Failed(error);
                }
            }
        }

        return ProcessorMath.Roots(locators, rows);
    }

    /// <summary>Every guess of each set's three words.</summary>
    public void Guess(ReadOnlySpan<uint> sets, Span<uint> results)
    {
        if (sets.Length == 0) return;
        lock (_gate)
        {
            if (_card is { } card)
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    card.Guess(sets, results);
                    TooLong(watch);
                    return;
                }
                catch (Exception error)
                {
                    Failed(error);
                }
            }
        }

        ProcessorMath.Guess(sets, results);
    }

    private void TooLong(Stopwatch watch)
    {
        if (watch.Elapsed <= PieceLimit) return;
        Drop($"the graphics card took {watch.Elapsed.TotalSeconds:0.0} s over one piece of work, so the processor does the rest");
    }

    private void Failed(Exception error) =>
        Drop($"the graphics card failed ({error.GetType().Name}: {error.Message}), so the processor does the rest");

    private void Drop(string why)
    {
        var card = _card;
        _card = null;
        _diagnostics.Log(LogLevel.Warning, Component, null, why);
        try
        {
            card?.Dispose();
        }
        catch (Exception)
        {
            // A lost card may fail to let go as well.
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            try
            {
                _card?.Dispose();
            }
            catch (Exception)
            {
                // As above.
            }

            _card = null;
        }
    }
}
