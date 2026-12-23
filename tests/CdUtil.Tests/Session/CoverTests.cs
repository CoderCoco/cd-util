using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>The disc's cover as Session passes it between Naming and the Window.</summary>
public class CoverTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    // @spec SES-310, SES-311
    [Fact]
    public void The_now_view_carries_the_cover_and_is_renewed_when_it_changes()
    {
        var h = SessionHarness.Reading(Disc);
        Assert.Null(h.View.Now!.Cover);
        var changes = h.Events.ViewChanges;
        var cover = new DiscCover(CoverState.Downloading, 40, null, "Parklife", "Blur");

        h.Raise(() => h.Naming.SetCover(Disc.Id, cover));

        Assert.Equal(cover, h.View.Now!.Cover);
        Assert.True(h.Events.ViewChanges > changes);
    }

    // @spec SES-312
    [Fact]
    public async Task A_search_and_a_picture_go_to_naming_and_the_reading_goes_on()
    {
        var h = SessionHarness.Reading(Disc);
        var before = h.View.Status;

        await h.Session.SearchCoversAsync(Disc.Id, "Parklife Blur", new Progress<CoverChoice>(), CancellationToken.None);
        var used = await h.Session.UseCoverAsync(Disc.Id, new byte[] { 1 }, CancellationToken.None);

        Assert.True(used);
        Assert.Equal((Disc.Id, "Parklife Blur"), Assert.Single(h.Naming.CoverSearches));
        Assert.Equal(Disc.Id, Assert.Single(h.Naming.CoversUsed).Disc);
        Assert.Equal(before, h.View.Status);
    }
}
