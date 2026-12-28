using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>
/// What is happening this moment: the current step, and the speed of zero stated while nothing
/// arrives. Both are worked out from the clock when the view is built.
/// </summary>
public sealed partial class DiscSession
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ZeroEvery = TimeSpan.FromSeconds(2);

    /// <summary>The wait that is the current step, and when it began.</summary>
    private (StepKind Kind, DateTimeOffset Since)? _wait;

    // @spec SES-176
    private void UpdateStepWait()
    {
        var kind = WaitKind();
        if (kind is null)
        {
            _wait = null;
        }
        else if (_wait?.Kind != kind)
        {
            _wait = (kind.Value, _clock.Now);
        }
    }

    private StepKind? WaitKind()
    {
        if (_reading is null)
        {
            return _held is { } held && _current is { } current && current.Identity == held.Disc.Identity
                ? StepKind.WaitingForSaveDrive
                : null;
        }

        // A disc taken out is not being processed, so that wait is no step.
        return Waiting() switch
        {
            WaitingReason.NotEnoughSpaceOnSaveDrive => StepKind.WaitingForSaveDrive,
            WaitingReason.DriveDisconnected or WaitingReason.DriveNotResponding => StepKind.WaitingForDrive,
            WaitingReason.LocalDiskNearlyFull => StepKind.WaitingForLocalDisk,
            // @spec SES-178
            WaitingReason.WaitingForEncoding => StepKind.WaitingForConversion,
            _ => null,
        };
    }

    // @spec SES-176, SES-177, SES-185
    private CurrentStep? Step(DiscRecordEntry? entry)
    {
        var run = _reading;
        if (_startingOverSince is { } abandoned)
        {
            return new CurrentStep(StepKind.StartingOver, run?.Track, null, null, null, abandoned, _clock.Now);
        }

        if (run is { Abandoned: true })
        {
            return null;
        }

        if (run is null || Waiting() is not null)
        {
            return _wait is { } wait
                ? new CurrentStep(wait.Kind, run?.Track, null, null, null, wait.Since, _clock.Now)
                : null;
        }

        // @spec SES-236
        if (run.Stage is { Repairing: true })
        {
            return new CurrentStep(StepKind.Repairing, null, null, null, null, run.RepairStarted, _clock.Now);
        }

        if (!AudioBeingRead(entry) || run.Track is not { } track)
        {
            return null;
        }

        if (run.Spot is { } spot)
        {
            var kind = spot.Kind switch
            {
                ActivityKind.ReReadStarting => StepKind.ReReading,
                // @spec SES-178
                ActivityKind.ReadingBySector => StepKind.ReadingBySector,
                ActivityKind.TryingSilenceAgain => StepKind.TryingSilenceAgain,
                _ => StepKind.Retrying,
            };
            // @spec SES-237
            return new CurrentStep(kind, track, spot.PositionSectors, spot.Attempt, spot.AttemptLimit, run.LastReport, _clock.Now)
            {
                LeftIfStuck = run.Stage?.Stage == ReadStage.Rounds,
            };
        }

        var pass = run.Pass == ReadPass.Second ? StepKind.Checking : StepKind.FirstRead;
        // How far into the track the pass has got, so that the place said moves with it.
        var within = run.Progress is { } done && done.Item.TrackNumber == track && done.Pass == run.Pass
            && entry?.Description.TableOfContents.Value?.Tracks.FirstOrDefault(t => t.Number == track) is { } on
                ? (int?)(on.LengthSectors * Math.Clamp(done.Percent / 100, 0, 1))
                : null;
        return new CurrentStep(pass, track, within, null, null, run.LastReport, _clock.Now);
    }

    private bool AudioBeingRead(DiscRecordEntry? entry)
    {
        if (_reading is not { Abandoned: false } run || Waiting() is not null || run.Progress is { Item.Part: not PartKind.AudioTracks })
        {
            return false;
        }

        // Reading again leaves items as they were, so only a first read can tell from them that the tracks are done.
        var audio = entry?.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioTracks);
        return audio is not null
            // After the first read every track is read, and only the stage says the drive is still at work.
            && (run.Stage?.Stage is ReadStage.SecondRead or ReadStage.Rounds
                || ReadingAgain(run.Mode) || audio.Items.Any(i => i.ReadingAgain is not null || i.State is ItemState.Pending or ItemState.Reading));
    }

    private void NoteProgressStep(ReadingRun run, ItemRef item, ReadPass pass)
    {
        run.LastReport = _clock.Now;
        run.Spot = null;
        if (item.Part == PartKind.AudioTracks)
        {
            run.Track = item.TrackNumber;
            run.Pass = pass;
        }
    }

    private void NoteActivityStep(ReadingRun run, Activity activity)
    {
        // Zeros up to now keep the reason that held while they were passing.
        SettleZeros(run);
        run.LastReport = _clock.Now;
        if (activity.TrackNumber is not { } track)
        {
            return;
        }

        run.Track = track;
        run.Latest = (track, activity.Kind);
        // A silent stretch is over with anything later about the track.
        if (run.Spot is { Kind: ActivityKind.ReadingBySector or ActivityKind.TryingSilenceAgain })
        {
            run.Spot = null;
        }

        switch (activity.Kind)
        {
            case ActivityKind.PassStarted:
                run.Pass = activity.Pass ?? run.Pass;
                run.Spot = null;
                break;
            case ActivityKind.UnreadableRetrying or ActivityKind.ReReadStarting
                or ActivityKind.ReadingBySector or ActivityKind.TryingSilenceAgain:
                run.Spot = activity;
                break;
            case ActivityKind.SpotRead or ActivityKind.SpotSettled or ActivityKind.DisagreementRecorded or ActivityKind.RegionSkipped:
                run.Spot = null;
                break;
        }
    }

    /// <summary>Reading starts, or starts again: the wait for a speed begins afresh.</summary>
    private void RestartStall(ReadingRun run)
    {
        run.LastReport = _clock.Now;
        run.SpeedSince = _clock.Now;
        run.NextZero = _clock.Now + ZeroEvery;
    }

    // @spec SES-174
    private bool Stalled(ReadingRun run) => _clock.Now - run.SpeedSince >= StalledAfter;

    private static SlowReadReason StallReason(ReadingRun run) =>
        run.Latest is { Kind: ActivityKind.PassesDiffer or ActivityKind.ReReadStarting } latest && latest.Track == run.Track
            ? SlowReadReason.RereadingDamagedSpot
            : SlowReadReason.StrugglingToReadSpot;

    /// <summary>The zero entries due and not yet kept, within what the history holds.</summary>
    // @spec SES-175
    private IEnumerable<SpeedSecond> ZerosDue(ReadingRun run)
    {
        if (!Stalled(run) || !AudioBeingRead(_records.Get(run.Identity)))
        {
            yield break;
        }

        var rereading = StallReason(run) == SlowReadReason.RereadingDamagedSpot;
        var oldest = _clock.Now - SpeedHistoryKept;
        for (var time = run.NextZero; time <= _clock.Now; time += ZeroEvery)
        {
            if (time >= oldest)
            {
                yield return new SpeedSecond(SpeedSecond.Of(time), 0, 0, rereading);
            }
        }
    }

    /// <summary>Keeps the zeros of a stall, so that they stay in the history once it is over.</summary>
    private void SettleZeros(ReadingRun run)
    {
        var zeros = ZerosDue(run).ToList();
        if (zeros.Count == 0)
        {
            return;
        }

        var tally = TallyOf(run.Identity);
        tally.Speeds = Recent(tally.Speeds.AddRange(zeros));
        // Zeros come every 2 seconds from one time, so the next follows the last by that much.
        while (run.NextZero <= _clock.Now)
        {
            run.NextZero += ZeroEvery;
        }
    }
}
