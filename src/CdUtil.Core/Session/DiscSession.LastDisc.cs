using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

/// <summary>The disc that left the drive last, kept on view until another goes in.</summary>
public sealed partial class DiscSession
{
    /// <summary>
    /// The disc that left the drive last, null for one with no record, and when its media was
    /// removed. Null while none has left since the app started.
    /// </summary>
    private (DiscIdentity? Disc, DateTimeOffset? CameOut)? _left;

    /// <summary>Notes which disc is leaving, before what is known of the drive is forgotten.</summary>
    // @spec SES-321, SES-323
    private void NoteLeaving(bool removed)
    {
        // Nothing is known to be leaving where Session had not yet identified what was there.
        if (!_mediaPresent || (_current is null && _reading is null))
        {
            return;
        }

        var identity = _current is { } current ? current.Identity : _reading!.Identity;
        _left = (identity, removed ? _clock.Now : null);
    }

    // @spec SES-320, SES-322, SES-324, SES-325
    private LastDiscView? LastDisc()
    {
        if (_mediaPresent || _reading is not null || _current is not null)
        {
            return null;
        }

        var identity = _left is { } left
            ? left.Disc
            : _records.GetFinished()
                .Where(e => e.Parts.Any(p => p.Items.Any(i => i.State == ItemState.Placed)))
                .MaxBy(e => e.FirstInserted)?.Identity;
        if (identity is not { } id || _records.Get(id) is not { SetAside: false } entry)
        {
            return null;
        }

        var described = FinishedEntryOf(entry, _files.ListVolumes());
        var figures = Figures(entry, described.Ring) with { TimeLeft = null };
        if (entry.RipFigures is { } rip)
        {
            figures = figures with { TimeSpent = rip.TimeSpent, ReReading = rip.ReReading, ExtraReads = rip.ExtraReads };
        }

        var tally = TallyOf(id);
        var samples = tally.LastRead.Select(s => s.Sample).ToArray();
        var speeds = new SpeedHistory(samples, tally.Maximum, samples.Length > 0 ? samples[^1].Time : _clock.Now);
        return new LastDiscView(described, _left?.CameOut, figures, speeds);
    }
}
