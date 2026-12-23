using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

public enum CheckingStepState
{
    Done,
    Current,
    ToCome,
}

/// <summary>One step of a disc's reading. <see cref="Share"/> is how far along the current one is, from 0 to 1.</summary>
public sealed record CheckingStep(string Text, CheckingStepState State, double? Share = null)
{
    /// <summary>How much longer, on the current step only.</summary>
    public string? TimeLeft { get; init; }

    public bool IsCurrent => State == CheckingStepState.Current;

    public string Mark => State switch
    {
        CheckingStepState.Done => "✓",
        CheckingStepState.Current => "●",
        _ => "○",
    };
}

/// <summary>
/// What the window says once every track has been read and there is still reading to do: whether
/// the music is saved, what is being done, what is still to come and which tracks are settled.
/// </summary>
public sealed record CheckingPanel(
    string Headline,
    string Explanation,
    IReadOnlyList<CheckingStep> Steps,
    string? Matching,
    string? StillChecking,
    string? Repair,
    string? Footer,
    string Ring)
{
    private const int Rounds = 8;
    private const int RipsThatConfirm = 2;

    public bool Equals(CheckingPanel? other) =>
        other is not null
        && (Headline, Explanation, Matching, StillChecking, Repair, Footer, Ring)
            == (other.Headline, other.Explanation, other.Matching, other.StillChecking, other.Repair, other.Footer, other.Ring)
        && Steps.SequenceEqual(other.Steps);

    public override int GetHashCode() => HashCode.Combine(Headline, Explanation, Ring);

    /// <summary>Null until the first read of every track is done.</summary>
    // @spec UI-239, UI-240, UI-241, UI-242, UI-243, UI-244, UI-245, UI-246, UI-247
    internal static CheckingPanel? From(NowView? now)
    {
        if (now?.Stage is not { Stage: not ReadStage.FirstRead } stage) return null;

        var tracks = now.Items.Where(i => i.Part == PartKind.AudioTracks).ToList();
        var checking = tracks.Where(i => i.StillChecking).ToList();
        var matching = tracks.Where(i => i.Verdict is { Kind: TrackVerdictKind.Matches }).ToList();
        var found = now.RipLookup is { Outcome: RipLookupOutcome.Found };
        var total = now.Ring?.Total ?? tracks.Count;
        var placed = now.Ring?.Placed ?? 0;
        var saved = placed == total;

        var repair = stage.Repairing ? null : stage.Repair switch
        {
            RepairStatus.Rebuilt => Repaired(tracks.Where(i => i.Rebuilt is not null).ToList()),
            RepairStatus.NotYetPossible => null,
            RepairStatus.NotAvailable => "not available for this disc",
            _ => null,
        };

        return new CheckingPanel(
            saved ? Text($"All {total} tracks are saved to your library") : Text($"{placed} of {total} tracks saved so far"),
            saved ? Why(found, checking) + " You can eject any time." : Why(found, checking),
            StepsOf(now, stage, found ? SecondStep(tracks) : "Read every track again"),
            found && matching.Count > 0
                ? Text($"{matching.Count} {(matching.Count == 1 ? "matches" : "match")}: {Numbers(matching)}")
                : null,
            checking.Count > 0 ? "Still checking: " + Numbers(checking) : null,
            repair is not null ? "Repair from other copies: " + repair
                : !stage.Repairing && stage.Repair == RepairStatus.NotYetPossible ? TriedRepair(stage.Stage)
                : null,
            saved
                ? "If you eject or put in another disc, the saved files stay as they are, and checking carries on when this disc is back."
                : null,
            // @spec UI-261
            stage.Repairing
                ? Text($"Repairing\n{(int)((stage.Trying?.Share ?? 0) * 100)}%")
                : Text($"{tracks.Count - checking.Count} of {tracks.Count}\nchecked"));
    }

    /// <summary>Says that a repair was tried and fell short, and promises another only where one is coming.</summary>
    // @spec UI-250
    internal static string TriedRepair(ReadStage stage) => stage == ReadStage.Finish
        ? "The repair from other copies could not fix it. Nothing was changed."
        : "The repair from other copies could not fix it yet. Nothing was changed, and it will try again.";

    private static bool MatchesARip(ItemView item) => item.Verdict is { Kind: TrackVerdictKind.Matches };

    // @spec UI-241
    private static string Why(bool found, IReadOnlyList<ItemView> checking)
    {
        if (checking.Count == 0) return "Finishing up.";
        if (!found) return "Now reading them again to check them.";

        var once = checking.Count(MatchesARip);
        var differ = checking.Count - once;
        var differing = differ == 1
            ? "Now double-checking the 1 that doesn't match other people's copies"
            : Text($"Now double-checking the {differ} that don't match other people's copies");
        if (once == 0) return differing + ".";
        if (differ == 0)
        {
            return once == 1
                ? "Now reading 1 track again, because only one other rip matches it."
                : Text($"Now reading {once} tracks again, because only one other rip matches them.");
        }

        return differing + Text($", and the {once} that only one other rip matches.");
    }

    /// <summary>What the second read is of, judged by the tracks two rips have not confirmed.</summary>
    // @spec UI-242
    private static string SecondStep(IReadOnlyList<ItemView> tracks)
    {
        var unconfirmed = tracks.Where(i => i.Verdict is not { Kind: TrackVerdictKind.Matches, Rips: >= RipsThatConfirm }).ToList();
        var once = unconfirmed.Count(MatchesARip);
        return unconfirmed.Count > 0 && once == 0 ? "Read the ones that don't match again"
            : unconfirmed.Count > 0 && once == unconfirmed.Count ? "Read the ones with only one match again"
            : "Read the unconfirmed ones again";
    }

    private static IReadOnlyList<CheckingStep> StepsOf(NowView now, StageProgress stage, string second)
    {
        var spots = "Re-read the bad spots";
        var reads = stage.ReadsDone + stage.ReadsLeft;
        double? secondShare = null, roundsShare = null;

        if (stage.Stage == ReadStage.SecondRead)
        {
            var track = now.Step?.TrackNumber is { } number ? Text($"track {number}, ") : "";
            second += Text($" — {track}{stage.TracksLeft} left");
            secondShare = reads > 0 ? stage.ReadsDone / (double)reads : 0;
        }

        // @spec UI-251
        if (stage.Stage == ReadStage.Rounds && stage.OnlyStallingSpots)
        {
            spots = Text($"Trying the spots that stall the drive: {stage.UnsettledSpots} left");
        }
        else if (stage.Stage == ReadStage.Rounds)
        {
            spots += Text($" — round {stage.Round} of up to {Rounds}, {stage.UnsettledSpots} {(stage.UnsettledSpots == 1 ? "spot" : "spots")} left");
            roundsShare = Math.Max(0, stage.Round - 1) / (double)Rounds;
        }
        else
        {
            spots += Text($" (up to {Rounds} rounds)");
        }

        var timeLeft = now.Figures is { TimeLeft: { } left } figures
            ? DashboardViewModel.Left(left, figures.TimeLeftIsAtMost)
            : null;

        CheckingStep Step(string text, ReadStage at, double? share = null) => new(
            text,
            stage.Stage == at ? CheckingStepState.Current : stage.Stage > at ? CheckingStepState.Done : CheckingStepState.ToCome,
            share) { TimeLeft = stage.Stage == at ? timeLeft : null };

        var steps = new List<CheckingStep>
        {
            Step("Read and save every track", ReadStage.FirstRead),
            Step(second, ReadStage.SecondRead, secondShare),
            Step(spots, ReadStage.Rounds, roundsShare),
            Step("Finish", ReadStage.Finish),
        };

        // @spec UI-260
        if (stage.Repairing)
        {
            var text = "Work out a repair from other copies";
            if (stage.Trying is { } trying) text += Text($" — copy {trying.Copy} of {trying.Copies}");

            // It comes at the end of a stage, or before the finish.
            var at = stage.Stage == ReadStage.Finish ? 3 : (int)stage.Stage + 1;
            if (at < 4 && steps[at - 1].State == CheckingStepState.Current)
                steps[at - 1] = steps[at - 1] with { State = CheckingStepState.Done, Share = null, TimeLeft = null };
            if (at == 3 && steps[3].State == CheckingStepState.Current)
                steps[3] = steps[3] with { State = CheckingStepState.ToCome, TimeLeft = null };
            steps.Insert(at, new CheckingStep(text, CheckingStepState.Current, stage.Trying?.Share ?? 0));
        }

        return steps;
    }

    private static string Repaired(IReadOnlyList<ItemView> tracks) =>
        tracks.Count == 0 ? "repaired" : "repaired " + Numbers(tracks);

    /// <summary>`track 9`, or `tracks 1–6 and 9`.</summary>
    private static string Numbers(IReadOnlyList<ItemView> items)
    {
        var numbers = items.Select(i => i.TrackNumber ?? 0).Order().ToList();
        var runs = new List<(int From, int To)>();
        foreach (var number in numbers)
        {
            if (runs.Count > 0 && runs[^1].To == number - 1) runs[^1] = (runs[^1].From, number);
            else runs.Add((number, number));
        }

        // Two neighbours are read out one by one.
        var words = runs.SelectMany(r => r.To - r.From >= 2
            ? new[] { Text($"{r.From}–{r.To}") }
            : Enumerable.Range(r.From, r.To - r.From + 1).Select(n => Text($"{n}"))).ToList();
        var listed = words.Count == 1 ? words[0] : string.Join(", ", words.SkipLast(1)) + " and " + words[^1];
        return (numbers.Count == 1 ? "track " : "tracks ") + listed;
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
