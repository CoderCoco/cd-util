using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class ReadAgainTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    /// <summary>A finished disc with one flagged track, back in the drive.</summary>
    private static SessionHarness Reinserted(bool eject = true)
    {
        var h = new SessionHarness();
        h.Settings.Current = h.Settings.Current! with { EjectWhenRead = eject };
        h.Records.Put(Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()).Flagged(PartKind.AudioTracks, 1));
        h.Start();
        h.Insert(Disc);
        return h;
    }

    // @spec SES-050
    [Fact]
    public void Read_again_actions_are_not_offered_once_the_disc_has_left_the_drive()
    {
        var h = Reinserted();
        Assert.Contains(DiscAction.RipAgain, h.OfferedActions);

        h.TakeOut();

        Assert.DoesNotContain(DiscAction.RipAgain, h.OfferedActions);
        Assert.DoesNotContain(DiscAction.TryThoseAgain, h.OfferedActions);
        h.ActExpectingRefusal(() => h.Session.RipAgainAsync(None));
        h.ActExpectingRefusal(() => h.Session.TryThoseAgainAsync(None));
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-050
    [Fact]
    public void Read_again_actions_are_not_offered_while_a_disc_is_being_read()
    {
        var h = Reinserted();

        h.Act(() => h.Session.RipAgainAsync(None));

        Assert.DoesNotContain(DiscAction.RipAgain, h.OfferedActions);
        Assert.DoesNotContain(DiscAction.TryThoseAgain, h.OfferedActions);
        h.ActExpectingRefusal(() => h.Session.TryThoseAgainAsync(None));
        Assert.Single(h.Handlers.ProcessCalls);
    }

    // @spec SES-051
    [Fact]
    public void Rip_again_checks_for_room_and_then_reads_the_whole_disc_afresh()
    {
        var h = Reinserted();

        h.Act(() => h.Session.RipAgainAsync(None));

        var check = h.Log.LastIndexOf("Library.CheckRoom");
        var process = h.Log.IndexOf("Handlers.Process:disc-A:RipAgain");
        Assert.True(check >= 0 && process > check, string.Join(", ", h.Log));
    }

    // @spec SES-051
    [Fact]
    public void Rip_again_does_not_read_a_disc_there_is_no_room_for()
    {
        var h = Reinserted();
        h.Library.Room = new RoomCheck(false, 700_000_000, 100_000_000);

        h.ActExpectingRefusal(() => h.Session.RipAgainAsync(None));

        Assert.NotEmpty(h.Library.RoomChecks);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-052
    [Fact]
    public void Rip_again_leaves_the_existing_library_files_in_place()
    {
        var h = Reinserted();
        var before = h.Records.Get(Disc.Id)!.Parts.SelectMany(p => p.Items).SelectMany(i => i.LibraryFiles).ToList();

        h.Act(() => h.Session.RipAgainAsync(None));

        var entry = h.Records.Get(Disc.Id)!;
        Assert.Equal(before, entry.Parts.SelectMany(p => p.Items).SelectMany(i => i.LibraryFiles));
        Assert.All(entry.States(), s => Assert.Equal(ItemState.Placed, s));
        Assert.DoesNotContain(h.Files.DeletedFiles, f => f.EndsWith(".mp3") || f.EndsWith(".flac"));
    }

    // @spec SES-053
    [Fact]
    public void Try_those_again_has_only_the_flagged_and_unreadable_items_read_again()
    {
        var h = Reinserted();

        h.Act(() => h.Session.TryThoseAgainAsync(None));

        Assert.Equal(ReadMode.TryThoseAgain, h.Handlers.ProcessCalls.Single().Mode);
        Assert.Equal(Disc.Id, h.Handlers.ProcessCalls.Single().Disc);
    }

    // @spec SES-055
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reading_again_keeps_the_names_and_folders_and_looks_nothing_up(bool ripAgain)
    {
        var h = Reinserted();
        var naming = h.Records.Get(Disc.Id)!.NamingOf(PartKind.AudioTracks);
        var folders = h.Records.Get(Disc.Id)!.OwnedLeafFolders;
        var retries = h.Naming.RetryCalls.Count;

        h.Act(() => ripAgain ? h.Session.RipAgainAsync(None) : h.Session.TryThoseAgainAsync(None));
        h.EndReading(Disc, DiscReadEnd.ReadingComplete);

        Assert.Empty(h.Naming.BeginCalls);
        Assert.Equal(retries, h.Naming.RetryCalls.Count);
        Assert.Equal(naming, h.Records.Get(Disc.Id)!.NamingOf(PartKind.AudioTracks));
        Assert.Equal(folders, h.Records.Get(Disc.Id)!.OwnedLeafFolders);
        Assert.Empty(h.Records.Created);
    }

    // @spec SES-056
    [Fact]
    public void A_disc_read_again_stays_finished_and_counts_as_the_disc_being_read()
    {
        var h = Reinserted();

        h.Act(() => h.Session.RipAgainAsync(None));

        Assert.Equal(DiscState.Finished, h.Records.Get(Disc.Id)!.State);
        Assert.True(h.View.DiscBeingRead);
        Assert.Equal(Disc.Id, h.View.Now!.Disc);
    }

    // @spec SES-057
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Completing_a_read_again_signals_like_a_named_disc_read_for_the_first_time(bool eject, int expectedEjects)
    {
        var h = Reinserted(eject);
        h.Change(Disc, e => e with { Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i with { FlaggedRegions = Array.Empty<FlaggedRegion>() }).ToList() }).ToList() });
        h.Act(() => h.Session.RipAgainAsync(None));

        h.EndReading(Disc, DiscReadEnd.ReadingComplete);

        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
        Assert.Equal("Blur – Parklife is read. Next disc.", h.Events.Notifications.Single().Text);
        Assert.Equal(expectedEjects, h.Drive.Ejects);
    }
}
