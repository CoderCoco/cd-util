using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>The disc map: the whole disc as a list of runs.</summary>
public class DiscMapTests
{
    private const int T = TestDisc.TrackSectors;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static DiscMap Map(SessionHarness h) => h.View.Now!.Map!;

    private static (int, DiscMapStatus)[] Runs(SessionHarness h) => Map(h).Runs.Select(r => (r.StartSector, r.Status)).ToArray();

    private static SessionHarness With(TestDisc disc, params ItemState[] states)
    {
        var h = SessionHarness.Reading(disc);
        h.Change(disc, e => e.Items(PartKind.AudioTracks, states));
        return h;
    }

    private static void Progress(SessionHarness h, int track, ReadPass pass, double percent) =>
        h.Pipeline(p => p.ItemProgress(new ItemRef(Disc.Id, PartKind.AudioTracks, track, null), pass, percent));

    private static void Set(SessionHarness h, int track, Func<DiscItem, DiscItem> change) =>
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i.TrackNumber == track ? change(i) : i).ToList() }).ToList(),
        });

    // @spec SES-190
    [Fact]
    public void A_disc_with_nothing_read_is_one_run_with_its_track_starts()
    {
        var h = SessionHarness.Reading(Disc);

        Assert.Equal(new[] { (0, DiscMapStatus.NotRead) }, Runs(h));
        Assert.Equal(new[] { new DiscMapTrack(1, 0), new DiscMapTrack(2, T), new DiscMapTrack(3, 2 * T) }, Map(h).Tracks);
        Assert.Equal(3 * T, Map(h).EndSector);
    }

    // @spec SES-190
    [Fact]
    public void A_clean_finished_disc_is_a_single_run_in_the_finished_list()
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()));
        h.Start();

        var map = h.View.Finished.Single().Map!;

        Assert.Equal(new[] { new DiscMapRun(0, DiscMapStatus.Agreed) }, map.Runs);
        Assert.Equal(3 * T, map.EndSector);
    }

    // @spec SES-190
    [Fact]
    public void The_first_pass_leaves_what_it_delivered_read_once()
    {
        var h = With(Disc, ItemState.Reading, ItemState.Pending, ItemState.Pending);

        Progress(h, 1, ReadPass.First, 50);

        Assert.Equal(new[] { (0, DiscMapStatus.ReadOnce), (T / 2, DiscMapStatus.NotRead) }, Runs(h));
    }

    // @spec SES-190
    [Fact]
    public void The_check_turns_what_it_has_passed_into_agreed()
    {
        var h = With(Disc, ItemState.Placed, ItemState.Reading, ItemState.Pending);

        Progress(h, 2, ReadPass.Second, 50);

        Assert.Equal(
            new[] { (0, DiscMapStatus.Agreed), (T + T / 2, DiscMapStatus.ReadOnce), (2 * T, DiscMapStatus.NotRead) },
            Runs(h));
    }

    // @spec SES-190
    [Fact]
    public void Audio_read_without_being_checked_stays_read_once()
    {
        var h = With(Disc, ItemState.Read, ItemState.Pending, ItemState.Pending);
        h.Change(Disc, e => e with { VerifyOn = false });

        Assert.Equal(new[] { (0, DiscMapStatus.ReadOnce), (T, DiscMapStatus.NotRead) }, Runs(h));
    }

    // @spec SES-190
    [Fact]
    public void Each_spot_kind_is_a_run_at_its_place_on_the_disc()
    {
        var h = With(Disc, ItemState.Placed, ItemState.Placed, ItemState.Placed);
        Set(h, 2, i => i with
        {
            Checked = false,
            RecoveredRegions = new[] { new RecoveredRegion(100, 10) },
            HardToReadRegions = new[] { new HardToReadRegion(200, 10) },
            FlaggedRegions = new[]
            {
                new FlaggedRegion(FlaggedRegionKind.Disagreement, 300, 10, false),
                new FlaggedRegion(FlaggedRegionKind.Unchecked, 400, 10, false),
                new FlaggedRegion(FlaggedRegionKind.Unreadable, 500, 10, false),
            },
        });

        Assert.Equal(
            new[]
            {
                (0, DiscMapStatus.Agreed),
                (T + 100, DiscMapStatus.MatchedOnReread), (T + 110, DiscMapStatus.Agreed),
                (T + 200, DiscMapStatus.ThreeReads), (T + 210, DiscMapStatus.Agreed),
                (T + 300, DiscMapStatus.Voted), (T + 310, DiscMapStatus.Agreed),
                (T + 400, DiscMapStatus.NotChecked), (T + 410, DiscMapStatus.Agreed),
                (T + 500, DiscMapStatus.Silence), (T + 510, DiscMapStatus.Agreed),
            },
            Runs(h));
    }

    // @spec SES-188, SES-190
    [Fact]
    public void A_later_kind_covers_an_earlier_one_and_runs_of_one_status_join()
    {
        var h = With(Disc, ItemState.Placed, ItemState.Placed, ItemState.Placed);
        Set(h, 1, i => i with
        {
            FlaggedRegions = new[]
            {
                new FlaggedRegion(FlaggedRegionKind.Disagreement, 100, 100, false),
                new FlaggedRegion(FlaggedRegionKind.Disagreement, 200, 50, false),
                new FlaggedRegion(FlaggedRegionKind.Unreadable, 150, 20, false),
            },
        });

        Assert.Equal(
            new[]
            {
                (0, DiscMapStatus.Agreed),
                (100, DiscMapStatus.Voted), (150, DiscMapStatus.Silence), (170, DiscMapStatus.Voted),
                (250, DiscMapStatus.Agreed),
            },
            Runs(h));
    }

    // @spec SES-190
    [Fact]
    public void A_track_that_could_not_be_read_is_silence()
    {
        var h = With(Disc, ItemState.Unreadable, ItemState.Pending, ItemState.Pending);

        Assert.Equal(new[] { (0, DiscMapStatus.Silence), (T, DiscMapStatus.NotRead) }, Runs(h));
    }

    // @spec SES-190
    [Fact]
    public void The_map_starts_at_the_first_audio_sector()
    {
        var h = SessionHarness.Reading(Disc);
        h.Change(Disc, e =>
        {
            var toc = e.Description.TableOfContents.Value!;
            var tracks = toc.Tracks.Select(t => t.Number == 1 ? t with { Type = TrackType.Data } : t).ToList();
            return e with { Description = e.Description with { TableOfContents = e.Description.TableOfContents with { Value = toc with { Tracks = tracks } } } };
        });

        Assert.Equal(new[] { (T, DiscMapStatus.NotRead) }, Runs(h));
        Assert.Equal(new[] { 2, 3 }, Map(h).Tracks.Select(t => t.Number));
    }

    // @spec SES-190
    [Fact]
    public void Data_after_the_audio_is_not_on_the_map_and_a_disc_of_files_has_none()
    {
        var both = TestDisc.Both("disc-C");

        Assert.Equal(3 * T, Map(SessionHarness.Reading(both)).EndSector);
        Assert.Null(SessionHarness.Reading(TestDisc.FileDisc("disc-F")).View.Now!.Map);
    }
}
