using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class RipCheckTests
{
    private static readonly TrackVerdict Differs = new(TrackVerdictKind.Differs);
    private static readonly TrackVerdict CannotCompare = new(TrackVerdictKind.CannotCompare);
    private static readonly RipLookupResult Found = new(RipLookupOutcome.Found);

    private static TrackVerdict Matches(int rips) => new(TrackVerdictKind.Matches, rips);

    private static ItemView Track(int number, TrackVerdict? verdict = null, ItemDisplayState state = ItemDisplayState.PlacedChecked,
        params FlaggedRegion[] regions) =>
        Views.Track(number, $"Song {number}", state, null, regions) with { Verdict = verdict };

    private static FlaggedRegion Region(int start) => new(FlaggedRegionKind.Disagreement, start, 26, false);

    private static WindowHarness Showing(RipLookupResult? lookup, params ItemView[] items)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = Views.Now("Disc", items) with { RipLookup = lookup } });
        return h;
    }

    // @spec UI-184
    [Fact]
    public async Task The_setting_shows_and_sets_whether_to_compare()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView());
        Assert.True(h.Window.Main.CompareWithOtherRips);

        h.Show(Views.MainView() with { CompareWithOtherRips = false });
        Assert.False(h.Window.Main.CompareWithOtherRips);

        await h.Window.Main.SetCompareWithOtherRipsAsync(true);
        Assert.Equal(new[] { true }, h.Session.CompareRequests);
    }

    // @spec UI-185
    [Fact]
    public void A_row_says_how_many_rips_it_matches_or_that_it_differs()
    {
        var h = Showing(Found, Track(1, Matches(23)), Track(2, Matches(1)), Track(3, Differs), Track(4, CannotCompare), Track(5));

        var rows = h.Window.Main.Items;

        Assert.Equal(
            new[] { "matches 23 other rips", "matches 1 other rip", "differs from other rips", null, null },
            rows.Select(r => r.RipText));
        Assert.Equal(new[] { false, false, true, false, false }, rows.Select(r => r.RipDiffers));
    }

    // @spec UI-185
    [Fact]
    public void A_verdict_arriving_shows_on_the_row_already_there()
    {
        var h = Showing(null, Track(1));
        var row = h.Window.Main.Items[0];
        var raised = new List<string?>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        h.Show(Views.MainView() with { Now = Views.Now("Disc", Track(1, Differs)) });

        Assert.Same(row, h.Window.Main.Items[0]);
        Assert.Contains(nameof(ItemViewModel.RipText), raised);
        Assert.Contains(nameof(ItemViewModel.RipDiffers), raised);
    }

    // @spec UI-186
    [Fact]
    public void A_flagged_track_that_matches_shows_as_repaired()
    {
        var h = Showing(Found,
            Track(1, Matches(4), ItemDisplayState.Flagged, Region(75)),
            Track(2, Matches(4), ItemDisplayState.Flagged, Region(75), Region(750)),
            Track(3, Differs, ItemDisplayState.Flagged, Region(75), Region(750)));

        var rows = h.Window.Main.Items;

        Assert.Equal(new[] { "repaired", "repaired", "flagged" }, rows.Select(r => r.StateText));
        Assert.Equal(new[] { "✚", "✚", "⚠" }, rows.Select(r => r.Mark));
        Assert.NotEqual(ItemDisplayState.Flagged, rows[0].State);
        Assert.Equal(ItemDisplayState.Flagged, rows[2].State);
        Assert.Null(rows[0].VerifiedText);
        Assert.Null(rows[2].VerifiedText);
        Assert.Equal(new[] { null, "2 spots", "2 spots to check" }, rows.Select(r => r.SpotsText));
        Assert.Single(rows[0].RowRegions);
    }

    // @spec UI-221
    [Fact]
    public void A_finished_verified_track_says_so_before_its_counts()
    {
        var spot = new TrackSpot(RingMarkKind.Voted, 75, 26);
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            Finished = new[]
            {
                new FinishedEntry(Views.Disc, "Disc", DateTimeOffset.UnixEpoch, new[]
                {
                    Track(1, Matches(4), ItemDisplayState.Flagged, Region(75)) with { Spots = new[] { spot }, SoundsFine = true },
                    Track(2, Matches(4), ItemDisplayState.Flagged, Region(75)) with { SoundsFine = true },
                    Track(3, Differs, ItemDisplayState.Flagged, Region(75)) with { Spots = new[] { spot } },
                }, RipLookup: Found),
            },
        });

        var disc = h.Window.Main.FinishedDiscs[0];

        Assert.Equal(
            new[] { "verified against other rips · 1 extra check · 1 voted", "verified against other rips", "1 extra check · 1 voted" },
            disc.Tracks.Select(t => t.CountsText));
        Assert.Equal("verified", disc.Tracks[0].StateText);
        Assert.Equal("✔", disc.Tracks[0].Mark);
        Assert.Equal(new[] { "matches 4 other rips", "matches 4 other rips", "differs from other rips" }, disc.Tracks.Select(t => t.RipText));
        Assert.True(disc.Tracks[2].RipDiffers);
        Assert.Equal("2 of 3 tracks match other rips", disc.RipLine);
    }

    // @spec UI-187
    [Theory]
    [InlineData(RipLookupOutcome.Found, null, null, "1 of 3 tracks match other rips")]
    [InlineData(RipLookupOutcome.NotInDatabase, null, null, "Not in the rip database")]
    [InlineData(RipLookupOutcome.NoAnswer, LookupFailureCause.SiteError, 503, "The rip database is not answering (error 503)")]
    [InlineData(RipLookupOutcome.NoAnswer, LookupFailureCause.NoConnection, null, "No internet connection — not compared with other rips")]
    [InlineData(RipLookupOutcome.NoAnswer, LookupFailureCause.TimedOut, null, "The rip database took too long to answer")]
    public void The_disc_has_one_line_for_its_lookup(RipLookupOutcome outcome, LookupFailureCause? cause, int? status, string line)
    {
        var result = new RipLookupResult(outcome, cause is { } c ? new LookupFailure(c, status) : null);

        var h = Showing(result, Track(1, Matches(2)), Track(2, Differs), Track(3),
            Views.File("notes.mp3", ItemDisplayState.PlacedNotChecked));

        Assert.Equal(line, h.Window.Main.RipLine);
    }

    // @spec UI-187
    [Fact]
    public void A_disc_without_an_outcome_has_no_line()
    {
        var h = Showing(null, Track(1));

        Assert.Null(h.Window.Main.RipLine);
    }

    // @spec UI-187
    [Fact]
    public void A_finished_discs_line_follows_its_verdicts()
    {
        var h = new WindowHarness();
        FinishedEntry Entry(TrackVerdict? verdict) =>
            new(Views.Disc, "Disc", DateTimeOffset.UnixEpoch, new[] { Track(1, verdict) }, RipLookup: verdict is null ? null : Found);
        h.Show(Views.MainView() with { Finished = new[] { Entry(null) } });
        Assert.Null(h.Window.Main.FinishedDiscs[0].RipLine);

        h.Show(Views.MainView() with { Finished = new[] { Entry(Matches(3)) } });

        Assert.Equal("1 of 1 tracks match other rips", h.Window.Main.FinishedDiscs[0].RipLine);
        Assert.Equal("matches 3 other rips", h.Window.Main.FinishedDiscs[0].Tracks[0].RipText);
    }

    // @spec UI-188
    [Fact]
    public void The_activity_says_the_second_read_is_not_needed()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with
        {
            Activities = new[]
            {
                new TimedActivity(DateTimeOffset.UnixEpoch, new Activity(ActivityKind.MatchedOtherRips, 4, Rips: 23)),
                new TimedActivity(DateTimeOffset.UnixEpoch, new Activity(ActivityKind.MatchedOtherRips, 3, Rips: 2)),
            },
        });

        Assert.EndsWith("Track 4: matches 23 other rips — second read not needed", h.Window.Main.ActivityLines[0]);
        Assert.EndsWith("Track 3: matches 2 other rips — second read not needed", h.Window.Main.ActivityLines[1]);
    }
}
