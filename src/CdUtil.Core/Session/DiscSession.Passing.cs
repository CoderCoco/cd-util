using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>Jumping ahead in the track being read, and skipping the rest of it.</summary>
public sealed partial class DiscSession
{
    public Task JumpAheadAsync(CancellationToken cancellationToken) => Pass(PassRequest.Jump);

    public Task SkipTrackAsync(CancellationToken cancellationToken) => Pass(PassRequest.Skip);

    // @spec SES-361
    private Task Pass(PassRequest what)
    {
        if (_reading is not { Track: { } track } run || !CanPass(run))
        {
            return Task.CompletedTask;
        }

        // A skip that waits takes the place of any jump.
        if (run.Passing is { What: PassRequest.Skip })
        {
            return Task.CompletedTask;
        }

        Log(run.Identity, what == PassRequest.Skip ? $"Skipping track {track}" : $"Jumping ahead in track {track}");
        var done = _rip.PassAsync(run.Identity, track, what);
        run.Passing = done.IsCompleted ? null : (what, done);
        Fire(PassedAsync(run, done));
        Changed();
        return Task.CompletedTask;
    }

    // @spec SES-362
    private async Task PassedAsync(ReadingRun run, Task done)
    {
        if (done.IsCompleted)
        {
            return;
        }

        await done;
        Run(() =>
        {
            if (run.Passing is { } waiting && waiting.Done == done)
            {
                run.Passing = null;
                Changed();
            }
        });
    }

    /// <summary>
    /// A track is being read, or waits on the drive to be. Offered while waiting, since a drive
    /// that answers nothing is when it is wanted.
    /// </summary>
    // @spec SES-360
    private bool CanPass(ReadingRun run)
    {
        if (run.Abandoned || _startingOverSince is not null || run.Track is null
            || run.Stage is { Repairing: true } or { Stage: ReadStage.Finish }
            || run.Progress is { Item.Part: not PartKind.AudioTracks })
        {
            return false;
        }

        var audio = _records.Get(run.Identity)?.Parts.FirstOrDefault(p => p.Kind == PartKind.AudioTracks);
        return audio is not null
            && (run.Stage?.Stage is ReadStage.SecondRead or ReadStage.Rounds
                || ReadingAgain(run.Mode) || audio.Items.Any(i => i.ReadingAgain is not null || i.State is ItemState.Pending or ItemState.Reading));
    }
}
