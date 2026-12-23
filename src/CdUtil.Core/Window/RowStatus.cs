using System.Globalization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>How a row's status is shown: as its state has it, always, as a track still waited on, or as settled well.</summary>
public enum RowTone
{
    Usual,
    Shown,
    Waiting,
    Good,
}

/// <summary>What the disc's reading in stages says about its rows; <see cref="None"/> for a disc not being read so.</summary>
/// <param name="StepTrack">The track the drive is reading this moment.</param>
/// <param name="Stopped">The person has confirmed stopping here.</param>
internal sealed record RowContext(StageProgress? Stage, int? StepTrack, RipLookupResult? Lookup, bool Stopped)
{
    public static readonly RowContext None = new(null, null, null, false);

    public static RowContext For(NowView? now, bool stopped) => new(
        now?.Stage,
        now?.Step is { Kind: StepKind.Checking or StepKind.FirstRead or StepKind.ReReading or StepKind.Retrying
            or StepKind.ReadingBySector or StepKind.TryingSilenceAgain } step ? step.TrackNumber : null,
        now?.RipLookup,
        stopped);
}

/// <summary>Where a track stands in its disc's reading, where that is the one thing its row has to say.</summary>
internal enum RowStanding
{
    /// <summary>The row says what its state says.</summary>
    Usual,
    WillReadAgain,
    ReadingAgain,
    ReadTwice,
    Comparing,
    NotCheckedYet,
    Repairing,
    Finishing,
    NotFullyChecked,
    Matched,
    NotMatched,
}

/// <summary>
/// The one status of a track's row and what hovering it says. A track is said to be going to be
/// read again only where reading of it is still to come.
/// </summary>
internal static class RowStatus
{
    // @spec UI-230, UI-570, UI-571, UI-572, UI-573, UI-574, UI-577
    public static RowStanding Of(ItemView item, RowContext context)
    {
        var stage = context.Stage;
        if (item.StillChecking && item.State != ItemDisplayState.Failed)
        {
            if (item.State is ItemDisplayState.Reading or ItemDisplayState.Checking) return RowStanding.ReadingAgain;
            if (stage is null) return RowStanding.NotFullyChecked;
            if (stage.Repairing) return RowStanding.Repairing;
            if (context.Stopped || stage.Stage == ReadStage.Finish) return RowStanding.Finishing;

            if (stage.Stage != ReadStage.FirstRead && item.TrackNumber is { } number)
            {
                // Its record says so only when the whole stage ends.
                if (stage.SecondReads?.GetValueOrDefault(number) is { Unsettled.Count: 0 } read
                    && item.Audio is { LengthSectors: var length } && read.Sectors >= length)
                {
                    return RowStanding.ReadTwice;
                }

                return context.StepTrack == number ? RowStanding.ReadingAgain : RowStanding.WillReadAgain;
            }

            // A comparison still to come may yet prove the track, and save its second read.
            if (item.Verdict is null)
            {
                if (context.Lookup is null) return RowStanding.NotCheckedYet;
                if (context.Lookup.Outcome == RipLookupOutcome.Found
                    && !item.FlaggedRegions.Any(r => r.Kind == FlaggedRegionKind.Unreadable))
                {
                    return RowStanding.Comparing;
                }
            }

            return RowStanding.WillReadAgain;
        }

        if (stage is null || item.Rebuilt is not null || item.SoundsFine || !RipWords.IsPlaced(item.State))
        {
            return RowStanding.Usual;
        }

        return item.Verdict?.Kind switch
        {
            TrackVerdictKind.Matches => RowStanding.Matched,
            TrackVerdictKind.Differs => RowStanding.NotMatched,
            _ => RowStanding.Usual,
        };
    }

    public static bool IsWaiting(RowStanding standing) =>
        standing is not (RowStanding.Usual or RowStanding.Matched or RowStanding.NotMatched);

    public static RowTone Tone(RowStanding standing) => standing switch
    {
        RowStanding.Usual => RowTone.Usual,
        RowStanding.Matched => RowTone.Good,
        RowStanding.NotMatched => RowTone.Shown,
        _ => RowTone.Waiting,
    };

    /// <summary>The status in words; null where the row says what its state says.</summary>
    public static string? Words(ItemView item, RowStanding standing) => standing switch
    {
        RowStanding.WillReadAgain => item.Verdict switch
        {
            { Kind: TrackVerdictKind.Matches, Rips: 1 } => "matched 1 rip, will read again",
            { Kind: TrackVerdictKind.Matches } => "matched, will read again",
            _ => "will read again",
        },
        RowStanding.ReadingAgain => "reading again",
        RowStanding.ReadTwice => "read twice",
        RowStanding.Comparing => "comparing",
        RowStanding.NotCheckedYet => "not checked yet",
        RowStanding.Repairing => "trying a repair",
        RowStanding.Finishing => "finishing up",
        RowStanding.NotFullyChecked => "saved, not fully checked",
        RowStanding.Matched => "matched",
        RowStanding.NotMatched => "not matched",
        _ => null,
    };

    /// <summary>How the track compares with other rips and why it has its status; null where there is nothing to add.</summary>
    // @spec UI-575, UI-296
    public static string? Hover(ItemView item, RowContext context, RowStanding standing, bool notChanged)
    {
        if (standing == RowStanding.Usual && (context.Stage is null || (item.Verdict is null && item.Rebuilt is null)))
        {
            return null;
        }

        var compared = Compared(item, context.Lookup);
        var text = standing switch
        {
            RowStanding.Comparing => "Being compared with other rips.",
            RowStanding.NotCheckedYet => "Not compared with other rips yet.",
            RowStanding.WillReadAgain => Why(compared, item, "it will be read again"),
            RowStanding.ReadingAgain => Why(compared, item, "it is being read again"),
            RowStanding.ReadTwice => Then(compared, "It has been read twice; the result comes at the end of this step."),
            RowStanding.Repairing => Then(compared, "A repair from other copies is being tried."),
            RowStanding.Finishing => Then(compared, "The reading of this disc is finishing."),
            RowStanding.NotFullyChecked => Then(compared, "It is not being read now."),
            _ => compared is null ? null : compared + ".",
        };
        return notChanged && item.Verdict?.Kind == TrackVerdictKind.Differs && context.Stage is not null
            ? text + " A repair from other copies did not change it."
            : text;
    }

    private static string? Compared(ItemView item, RipLookupResult? lookup)
    {
        if (item.Rebuilt is not null || item.Verdict?.Kind == TrackVerdictKind.Matches)
        {
            var row = RipWords.Row(item)!;
            return char.ToUpperInvariant(row[0]) + row[1..];
        }

        if (item.Verdict is { Kind: TrackVerdictKind.Differs, Compared: var with })
        {
            return with > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Differs from other rips (compared with {with})")
                : "Differs from other rips";
        }

        return lookup?.Outcome switch
        {
            RipLookupOutcome.NotInDatabase => "This disc is not in the rip database",
            RipLookupOutcome.NoAnswer => "The rip database gave no answer",
            RipLookupOutcome.Found when item.Verdict is not null => "Could not be compared with other rips",
            _ => null,
        };
    }

    private static string Why(string? compared, ItemView item, string outcome) =>
        compared is null ? char.ToUpperInvariant(outcome[0]) + outcome[1..] + " to be sure."
        : item.Verdict is { Kind: TrackVerdictKind.Matches, Rips: 1 } ? $"{compared}; it takes 2 to be sure, so {outcome}."
        : item.Verdict is { Kind: TrackVerdictKind.Matches } ? $"{compared}, and {outcome}."
        : $"{compared}, so {outcome}.";

    private static string Then(string? compared, string after) => compared is null ? after : $"{compared}. {after}";
}
