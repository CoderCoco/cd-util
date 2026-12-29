using CdUtil.Core.Contracts;

namespace CdUtil.Core.RipPipeline;

/// <summary>A jump or skip is waiting, and the reading has got to its next request of the drive.</summary>
internal sealed class PassAskedException : Exception;

/// <summary>A track being read again was skipped, so its reading ends with nothing.</summary>
internal sealed class TrackSkippedException : Exception;

/// <summary>
/// Jumping ahead in the track being read, and skipping the rest of it. A request is held until the
/// read in hand has ended, and acted on before the drive is asked for anything more.
/// </summary>
internal sealed partial class DiscReader
{
    /// <summary>5 seconds of audio.</summary>
    private const int JumpSectors = 375;

    private sealed class PassAsk
    {
        public required int Track { get; init; }
        public int Jumps { get; set; }
        public bool Skip { get; set; }
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object _askGate = new();
    private PassAsk? _asked;
    private bool _asksClosed;

    /// <summary>A step is under way that acts on a request.</summary>
    private bool _passable;

    /// <summary>The track being read already has files in the library, which a skip keeps.</summary>
    private bool _again;

    /// <summary>Completes once the request has been acted on or will not be.</summary>
    // @spec RIP-285, RIP-286
    public Task Ask(int track, PassRequest what)
    {
        lock (_askGate)
        {
            if (_asksClosed || _track?.Number != track) return Task.CompletedTask;
            _asked ??= new PassAsk { Track = track };
            if (what == PassRequest.Skip) _asked.Skip = true;
            else _asked.Jumps++;
            return _asked.Done.Task;
        }
    }

    public void CloseAsks()
    {
        lock (_askGate)
        {
            _asksClosed = true;
            _asked?.Done.TrySetResult();
            _asked = null;
        }
    }

    /// <summary>Drops a request for a track that is no longer the one being read.</summary>
    private void ForgetAsksForOtherTracks()
    {
        lock (_askGate)
        {
            if (_asked is null || _asked.Track == _track.Number) return;
            _asked.Done.TrySetResult();
            _asked = null;
        }
    }

    // @spec RIP-284
    private void ThrowIfPassAsked()
    {
        if (!_passable) return;
        lock (_askGate)
            if (_asked is not null) throw new PassAskedException();
    }

    private PassAsk TakeAsk()
    {
        lock (_askGate)
        {
            var ask = _asked!;
            _asked = null;
            return ask;
        }
    }

    /// <summary>
    /// Acts on the request waiting, the reading being at <paramref name="from"/> in the track.
    /// Returns the sector reading may carry on from.
    /// </summary>
    // @spec RIP-287, RIP-288, RIP-289, RIP-290, RIP-291, RIP-293, RIP-294, RIP-296
    private async Task<int> PassAsync(int from)
    {
        var ask = TakeAsk();
        try
        {
            if (ask.Skip && _again) throw new TrackSkippedException();

            var left = Math.Max(0, _track.LengthSectors - from);
            var first = _stage == ReadStage.FirstRead;
            // A skip in the first read takes all that is left; later it passes only where it is stuck.
            var wanted = ask.Skip && first ? left : (long)Math.Max(1, ask.Jumps) * JumpSectors;
            var length = (int)Math.Min(wanted, left);
            var rounds = _stage == ReadStage.Rounds;

            _diagnostics.Log(LogLevel.Info, "RipPipeline", Disc, ask.Skip
                ? $"Track {_track.Number}: skipped at sector {from}"
                : $"Track {_track.Number}: jumped {length} sectors at sector {from}");

            if (!rounds && length > 0) LeaveOut(from, length, skippedForDrops: false);
            if (length > 0)
            {
                _checkpoint.Passed.Add(new[] { from, from + length });
                _checkpoint.Slow.Add(new[] { from, from + length });
            }
            foreach (var spot in _checkpoint.Spots.ToList())
                if (ask.Skip || (spot.Start >= from && spot.Start < from + length))
                    // What was just left out is flagged already.
                    if (rounds || spot.Start < from || spot.Start >= from + length) GiveUpSpot(spot);
                    else DropSpot(spot);

            if (!rounds) _checkpoint.NextSector = ask.Skip ? _track.LengthSectors : from + length;
            if (ask.Skip)
            {
                _checkpoint.Skipped = true;
                _checkpoint.SecondDone = true;
                await _changeSpots(_track.Number, item => item.Skipped ? item : item with { Skipped = true });
            }

            _work = null;
            _holding = false;
            await ApplyLevelAsync();
            if (!rounds) ReportProgress();
            await SaveCheckpointAsync();
            return ask.Skip ? _track.LengthSectors : from + length;
        }
        finally
        {
            ask.Done.TrySetResult();
        }
    }
}
