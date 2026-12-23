using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

public class DiscDetailsTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static SessionHarness Read(TestDisc disc, PartNaming naming, bool failsCodes = false)
    {
        var h = SessionHarness.Started();
        h.Drive.FailsCodes = failsCodes;
        h.Insert(disc);
        h.NamingBecomes(disc, PartKind.AudioTracks, naming);
        Assert.Empty(h.Drive.CodeReads);
        h.ReadToEnd(disc);
        return h;
    }

    // @spec SES-300, SES-302
    [Fact]
    public void An_unnamed_disc_has_its_codes_read_once_it_is_read_and_before_the_tray_opens()
    {
        var disc = TestDisc.AudioCd("disc-A");

        var h = Read(disc, Names.NeedsName());

        Assert.Equal(new[] { (1, 0) }, h.Drive.CodeReads);
        Assert.Equal(1, h.Drive.Ejects);
        var entry = h.Act(() => h.Session.GetDiscRecordAsync(disc.Id, None));
        Assert.Equal("0743215587240", entry!.Codes!.Barcode.Value);
    }

    // @spec SES-302
    [Fact]
    public void A_named_disc_is_not_asked_for_its_codes()
        => Assert.Empty(Read(TestDisc.AudioCd("disc-A"), Names.Confident()).Drive.CodeReads);

    // @spec SES-304
    [Fact]
    public void Codes_that_cannot_be_read_change_nothing_about_how_the_disc_finishes()
    {
        var h = Read(TestDisc.AudioCd("disc-A"), Names.NeedsName(), failsCodes: true);

        Assert.Equal(1, h.Drive.Ejects);
        Assert.Equal(new[] { SoundKind.NeedsName }, h.Events.Sounds);
    }

    // @spec SES-326
    [Fact]
    public void Reading_a_track_again_while_the_codes_are_read_abandons_them_and_keeps_the_disc_in()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Started();
        h.Drive.SitsOnCodes = true;
        h.Insert(disc);
        h.NamingBecomes(disc, PartKind.AudioTracks, Names.NeedsName());
        h.ReadToEnd(disc);
        Assert.Single(h.Drive.CodeReads);

        h.Act(() => h.Session.ReadTrackAgainAsync(1, None));

        Assert.Equal(1, h.Drive.CodesAbandoned);
        Assert.Equal(0, h.Drive.Ejects);
        Assert.Equal(2, h.Handlers.ProcessCalls.Count);
    }

    // @spec SES-303
    [Fact]
    public void A_read_disc_that_needs_a_name_has_missing_codes_read_when_it_arrives_again()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = Read(disc, Names.NeedsName(), failsCodes: true);
        h.TakeOut();
        h.Drive.FailsCodes = false;

        h.Insert(disc);

        Assert.NotNull(h.Records.Get(disc.Id)!.Codes);
    }

    // @spec SES-301
    [Fact]
    public void Looking_again_asks_Naming_and_tells_the_window()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = Read(disc, Names.NeedsName());
        var views = h.Events.ViewChanges;

        h.Act(() => h.Session.LookAgainAsync(disc.Id, None));

        Assert.Equal(new[] { disc.Id }, h.Naming.LookAgainCalls);
        Assert.True(h.Events.ViewChanges > views);
    }
}
