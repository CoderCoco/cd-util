using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>Stages and repair: the setting, stopping early, and how far the reading has got.</summary>
public sealed partial class DiscSession
{
    private static readonly TimeSpan StageEstimateAfter = TimeSpan.FromSeconds(15);

    // @spec SES-216
    public async Task SetRepairAsync(bool repair, CancellationToken cancellationToken)
    {
        _settings = _settings with { Repair = repair };
        await _settingsStore.SaveAsync(_settings, cancellationToken);
        Changed();
    }

    // @spec SES-283
    public async Task SetRepairOnCardAsync(bool onCard, CancellationToken cancellationToken)
    {
        _settings = _settings with { RepairOnCard = onCard };
        await _settingsStore.SaveAsync(_settings, cancellationToken);
        Changed();
    }

    // @spec SES-219, SES-220
    public Task StopHereAsync(CancellationToken cancellationToken)
    {
        if (_reading is { } run && CanStopHere(run))
        {
            Log(run.Identity, "Stopping here");
            Fire(_rip.EndReadingEarlyAsync(run.Identity));
        }

        return Task.CompletedTask;
    }

    // @spec SES-217, SES-218
    public void StageChanged(DiscIdentity disc, StageProgress progress) => Run(() =>
    {
        if (_reading is not { } run || run.Identity != disc)
        {
            return;
        }

        // @spec SES-235
        if (progress.Stage == ReadStage.Rounds)
        {
            run.RoundShare = Math.Max(run.RoundShare, Math.Max(0, progress.Round - 1) / 8.0);
        }

        if (run.Stage?.Stage != progress.Stage)
        {
            run.StageStarted = _clock.Now;
            run.StageReads = 0;
        }
        else
        {
            // Each round counts its reads from none.
            run.StageReads += progress.ReadsDone >= run.Stage.ReadsDone
                ? progress.ReadsDone - run.Stage.ReadsDone
                : progress.ReadsDone;
        }

        if (run.Stage is { Repairing: true } && !progress.Repairing)
        {
            // The speed from before the repair is stale, and the wait for the next one starts here.
            run.Speed = null;
            RestartStall(run);
        }

        if (progress.Repairing && run.Stage is not { Repairing: true })
        {
            run.RepairStarted = _clock.Now;
        }

        run.Stage = progress;
        Changed();
    });

    private bool CanStopHere(ReadingRun run) =>
        !run.Abandoned && run.Stage is { Stage: not ReadStage.FirstRead };

    /// <summary>The time left in the stage, from the average time its reads have taken.</summary>
    // @spec SES-167, SES-224
    private TimeSpan? StageTimeLeft(ReadingRun run)
    {
        var elapsed = _clock.Now - run.StageStarted;
        // Reads that stall the drive take far longer than the average of the others.
        return run.Stage is { ReadsLeft: > 0, OnlyStallingSpots: false } stage && run.StageReads > 0 && elapsed >= StageEstimateAfter
            ? elapsed * ((double)stage.ReadsLeft / run.StageReads)
            : null;
    }
}
