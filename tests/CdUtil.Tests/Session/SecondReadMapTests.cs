using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>The disc map keeps up with audio being read again.</summary>
public class SecondReadMapTests
{
    private const int T = TestDisc.TrackSectors;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static (int, DiscMapStatus)[] Runs(SessionHarness h) =>
        h.View.Now!.Map!.Runs.Select(r => (r.StartSector, r.Status)).ToArray();

    // Track 1 saved and still being checked, the other tracks not reached.
    private static SessionHarness Checking()
    {
        var h = SessionHarness.Reading(Disc);
        h.Change(Disc, e => e.Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Pending, ItemState.Pending));
        Set(h, i => i with { StillChecking = true });
        return h;
    }

    private static void Set(SessionHarness h, Func<DiscItem, DiscItem> change) =>
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber == 1 ? change(i) : i).ToList() }).ToList(),
        });

    private static SecondReadSoFar So(int sectors, params (int Start, int Length)[] unsettled) =>
        new(sectors, unsettled.Select(u => new UnsettledRange(u.Start, u.Length)).ToArray());

    private static void Report(SessionHarness h, ReadStage stage, SecondReadSoFar soFar) =>
        h.Pipeline(p => p.StageChanged(Disc.Id, new StageProgress(stage, 0, 3, 3, 0, 0, RepairStatus.NotNeeded, 0, 1, false)
        {
            SecondReads = new Dictionary<int, SecondReadSoFar> { [1] = soFar },
        }));

    // @spec SES-246
    [Fact]
    public void The_second_read_turns_what_it_passes_into_agreed_or_not_agreed_yet()
    {
        var h = Checking();

        Report(h, ReadStage.SecondRead, So(T / 2, (100, 26)));

        Assert.Equal(
            new[]
            {
                (0, DiscMapStatus.Agreed), (100, DiscMapStatus.Unsettled), (126, DiscMapStatus.Agreed),
                (T / 2, DiscMapStatus.ReadOnce), (T, DiscMapStatus.NotRead),
            },
            Runs(h));
    }

    // @spec SES-246
    [Fact]
    public void In_the_rounds_only_the_spots_that_differ_are_not_agreed()
    {
        var h = Checking();

        Report(h, ReadStage.Rounds, So(T, (100, 26), (300, 26)));
        Report(h, ReadStage.Rounds, So(T, (300, 26)));

        Assert.Equal(
            new[] { (0, DiscMapStatus.Agreed), (300, DiscMapStatus.Unsettled), (326, DiscMapStatus.Agreed), (T, DiscMapStatus.NotRead) },
            Runs(h));
    }

    // @spec SES-246
    [Fact]
    public void What_the_record_holds_of_the_second_read_shows_before_reading_reports()
    {
        var h = Checking();

        Set(h, i => i with { SecondRead = So(T, (100, 26)) });

        Assert.Equal(
            new[] { (0, DiscMapStatus.Agreed), (100, DiscMapStatus.Unsettled), (126, DiscMapStatus.Agreed), (T, DiscMapStatus.NotRead) },
            Runs(h));
    }
}
