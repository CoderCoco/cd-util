using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>The save drive is looked at every 10 seconds while any disc is unfinished.</summary>
public class SaveDriveCheckTests
{
    private const string Disconnected = "Save drive disconnected — files will be written when it returns";
    private const string Full = "Save drive is full — files will be written when there is room";
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private static readonly SaveFolder Other = new(@"D:\Other", SessionHarness.SaveSerial);

    private static DiscRecordEntry Waiting(string id, SaveFolder? folder = null) =>
        TestDisc.AudioCd(id).Record(saveFolder: folder).AllItems(ItemState.Read).NamingOfAllParts(Names.Confident());

    // @spec SES-132, SES-112
    [Fact]
    public void A_save_folder_that_goes_away_with_no_other_event_is_shown_within_10_seconds_and_cleared_as_promptly()
    {
        var h = SessionHarness.Reading(TestDisc.AudioCd("disc-A"));
        h.Library.Unreachable.Add(SessionHarness.Save);

        h.Advance(Interval);

        Assert.Equal(new SaveDriveMessage(SaveDriveCondition.Disconnected, Disconnected), h.View.SaveDriveMessage);
        Assert.Null(h.View.Status.WaitingReason);

        h.Library.Unreachable.Remove(SessionHarness.Save);
        h.Advance(Interval);

        Assert.Null(h.View.SaveDriveMessage);
    }

    // @spec SES-132, SES-113
    [Fact]
    public void A_full_save_volume_is_shown_only_while_files_wait_to_be_placed_on_it()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        h.Library.Full.Add(SessionHarness.Save);

        h.Advance(Interval);

        Assert.Null(h.View.SaveDriveMessage);

        h.Change(disc, e => e.Items(PartKind.AudioTracks, ItemState.Read, ItemState.Reading, ItemState.Pending));
        h.Advance(Interval);

        Assert.Equal(new SaveDriveMessage(SaveDriveCondition.Full, Full), h.View.SaveDriveMessage);
        Assert.Null(h.View.Status.WaitingReason);

        h.Library.Full.Remove(SessionHarness.Save);
        h.Advance(Interval);

        Assert.Null(h.View.SaveDriveMessage);
    }

    // @spec SES-132, SES-113
    [Fact]
    public void A_full_message_from_a_held_placement_is_removed_once_there_is_room()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(Waiting("disc-A"));
        h.Start();
        h.Library.Full.Add(SessionHarness.Save);
        h.Pipeline(p => p.PlacementHeld(disc.Id, LibraryErrorKind.SaveFull));
        h.Advance(Interval);
        Assert.Equal(SaveDriveCondition.Full, h.View.SaveDriveMessage!.Condition);

        h.Library.Full.Remove(SessionHarness.Save);
        h.Advance(Interval);

        Assert.Null(h.View.SaveDriveMessage);
    }

    // @spec SES-132
    [Fact]
    public void Each_unfinished_discs_own_save_folder_is_asked_about_every_10_seconds()
    {
        var h = new SessionHarness();
        h.Records.Put(Waiting("disc-A"));
        h.Records.Put(TestDisc.AudioCd("disc-B").Record(saveFolder: Other));
        h.Start();

        for (var round = 0; round < 3; round++)
        {
            h.Library.ReachableChecks.Clear();

            h.Advance(Interval);

            Assert.Contains(SessionHarness.Save, h.Library.ReachableChecks);
            Assert.Contains(Other, h.Library.ReachableChecks);
        }
    }

    // @spec SES-135
    [Fact]
    public void A_disc_with_no_file_waiting_shows_no_full_message_however_little_space_there_is()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        h.Library.Full.Add(SessionHarness.Save);
        h.Change(disc, e => e.Items(PartKind.AudioTracks, ItemState.Read, ItemState.Reading, ItemState.Pending));
        h.Advance(Interval);
        Assert.Equal(SaveDriveCondition.Full, h.View.SaveDriveMessage?.Condition);

        h.Change(disc, e => e.Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Reading, ItemState.Pending));
        h.Advance(Interval);

        Assert.Null(h.View.SaveDriveMessage);
    }

    // @spec SES-136
    [Fact]
    public void Discs_set_aside_are_left_out_of_the_check()
    {
        var h = new SessionHarness();
        h.Records.Put(Waiting("disc-A"));
        h.Records.Put(Waiting("disc-B", Other) with { SetAside = true });
        h.Library.Unreachable.Add(Other);
        h.Library.Full.Add(Other);
        h.Start();
        h.Library.ReachableChecks.Clear();

        h.Advance(Interval);

        Assert.Contains(SessionHarness.Save, h.Library.ReachableChecks);
        Assert.DoesNotContain(Other, h.Library.ReachableChecks);
        Assert.Null(h.View.SaveDriveMessage);
    }

    // @spec SES-132
    [Fact]
    public void No_checks_are_made_while_no_disc_is_unfinished()
    {
        var h = new SessionHarness();
        h.Records.Put(TestDisc.AudioCd("disc-A").Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()));
        h.Start();
        h.Library.ReachableChecks.Clear();

        h.Advance(TimeSpan.FromMinutes(1));

        Assert.Empty(h.Library.ReachableChecks);
    }

    // @spec SES-132
    [Fact]
    public void Checks_stop_once_the_last_unfinished_disc_has_completed()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        h.Named(disc);
        h.ReadToEnd(disc);
        h.CompleteDisc(disc);
        h.Advance(Interval);
        h.Library.ReachableChecks.Clear();

        h.Advance(TimeSpan.FromMinutes(1));

        Assert.Empty(h.Library.ReachableChecks);
    }

    // @spec SES-132, SES-114
    [Theory]
    [InlineData(SaveDriveCondition.Disconnected)]
    [InlineData(SaveDriveCondition.Full)]
    public void The_problem_sound_plays_once_however_many_checks_find_the_same_trouble(SaveDriveCondition condition)
    {
        var h = new SessionHarness();
        h.Records.Put(Waiting("disc-A"));
        h.Records.Put(Waiting("disc-B"));
        h.Start();
        (condition == SaveDriveCondition.Full ? h.Library.Full : h.Library.Unreachable).Add(SessionHarness.Save);

        h.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(condition, h.View.SaveDriveMessage?.Condition);
        Assert.Equal(new[] { SoundKind.Problem }, h.Events.Sounds);
    }
}
