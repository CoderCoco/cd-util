using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class WaitingTests
{
    private const string Disconnected = "Save drive disconnected — files will be written when it returns";
    private const string Full = "Save drive is full — files will be written when there is room";
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static SessionHarness Paused(WaitingReason reason)
    {
        var h = SessionHarness.Reading(Disc);
        h.Pipeline(p => p.ReadingPaused(Disc.Id, reason));
        return h;
    }

    // @spec SES-110
    [Theory]
    [InlineData(WaitingReason.DriveDisconnected, "CD drive disconnected — waiting for it to come back")]
    [InlineData(WaitingReason.DriveNotResponding, "CD drive not responding — waiting")]
    [InlineData(WaitingReason.DiscRemoved, "Disc removed — put it back to continue")]
    [InlineData(WaitingReason.LocalDiskNearlyFull, "This computer's disk is nearly full")]
    [InlineData(WaitingReason.WaitingForEncoding, "Waiting for encoding to catch up")]
    public void Shows_the_reason_reading_is_paused_and_drops_it_when_reading_resumes(WaitingReason reason, string text)
    {
        var h = Paused(reason);

        Assert.Equal(reason, h.View.Status.WaitingReason);
        Assert.Equal(text, h.View.Status.Text);

        h.Pipeline(p => p.ReadingResumed(Disc.Id));

        Assert.Null(h.View.Status.WaitingReason);
    }

    // @spec SES-110
    [Fact]
    public void Shows_waiting_for_a_disc_when_there_is_nothing_to_read()
    {
        var h = SessionHarness.Started();

        Assert.Equal(WaitingReason.WaitingForDisc, h.View.Status.WaitingReason);
        Assert.Equal("Waiting for a disc", h.View.Status.Text);
    }

    // @spec SES-111
    [Fact]
    public void A_disconnected_drive_is_shown_ahead_of_waiting_for_encoding()
    {
        var h = Paused(WaitingReason.WaitingForEncoding);

        h.LoseDrive();

        Assert.Equal(WaitingReason.DriveDisconnected, h.View.Status.WaitingReason);
    }

    // @spec SES-111
    [Fact]
    public void A_removed_disc_is_shown_ahead_of_a_nearly_full_disk()
    {
        var h = Paused(WaitingReason.LocalDiskNearlyFull);

        h.TakeOut();

        Assert.Equal(WaitingReason.DiscRemoved, h.View.Status.WaitingReason);
    }

    // @spec SES-111
    [Fact]
    public void A_disconnected_drive_is_shown_ahead_of_a_removed_disc()
    {
        var h = SessionHarness.Reading(Disc);
        h.TakeOut();

        h.LoseDrive();

        Assert.Equal(WaitingReason.DriveDisconnected, h.View.Status.WaitingReason);
    }

    // @spec SES-111
    [Fact]
    public void An_unresponsive_drive_is_shown_ahead_of_a_removed_disc()
    {
        var h = SessionHarness.Reading(Disc);
        h.TakeOut();

        h.Pipeline(p => p.ReadingPaused(Disc.Id, WaitingReason.DriveNotResponding));

        Assert.Equal(WaitingReason.DriveNotResponding, h.View.Status.WaitingReason);
    }

    // @spec SES-115
    [Fact]
    public void A_full_save_drive_never_pauses_the_disc_being_read()
    {
        var h = SessionHarness.Reading(Disc);
        h.Library.Room = new RoomCheck(false, 700_000_000, 0);

        h.Pipeline(p => p.PlacementHeld(Disc.Id, LibraryErrorKind.SaveFull));

        Assert.Null(h.View.Status.WaitingReason);
        Assert.False(h.Handlers.ProcessCalls.Single().Token.IsCancellationRequested);
        Assert.True(h.View.DiscBeingRead);
    }

    // @spec SES-112, SES-113
    [Theory]
    [InlineData(LibraryErrorKind.SaveGone, SaveDriveCondition.Disconnected, Disconnected)]
    [InlineData(LibraryErrorKind.SaveFull, SaveDriveCondition.Full, Full)]
    public void Shows_the_save_drive_message_beside_the_waiting_reason_and_keeps_reading(
        LibraryErrorKind error, SaveDriveCondition condition, string text)
    {
        var h = Paused(WaitingReason.WaitingForEncoding);

        h.Pipeline(p => p.PlacementHeld(Disc.Id, error));

        Assert.Equal(new SaveDriveMessage(condition, text), h.View.SaveDriveMessage);
        Assert.Equal(WaitingReason.WaitingForEncoding, h.View.Status.WaitingReason);
        Assert.Equal("Waiting for encoding to catch up", h.View.Status.Text);
        Assert.False(h.Handlers.ProcessCalls.Single().Token.IsCancellationRequested);

        h.Pipeline(p => p.PlacementResumed(Disc.Id));
        Assert.Null(h.View.SaveDriveMessage);
    }

    // @spec SES-114
    [Theory]
    [InlineData(LibraryErrorKind.SaveGone)]
    [InlineData(LibraryErrorKind.SaveFull)]
    public void Plays_the_problem_sound_once_for_each_time_the_save_drive_holds_files(LibraryErrorKind error)
    {
        var h = SessionHarness.Reading(Disc);

        h.Pipeline(p => p.PlacementHeld(Disc.Id, error));
        h.Pipeline(p => p.PlacementHeld(Disc.Id, error));
        Assert.Equal(new[] { SoundKind.Problem }, h.Events.Sounds);

        h.Pipeline(p => p.PlacementResumed(Disc.Id));
        h.Pipeline(p => p.PlacementHeld(Disc.Id, error));
        Assert.Equal(new[] { SoundKind.Problem, SoundKind.Problem }, h.Events.Sounds);
    }

    // @spec SES-114
    [Theory]
    [InlineData(LibraryErrorKind.SaveGone)]
    [InlineData(LibraryErrorKind.SaveFull)]
    public void Plays_one_sound_however_many_discs_wait_on_the_save_folder(LibraryErrorKind error)
    {
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = new SessionHarness();
        h.Records.Put(first.Record().AllItems(ItemState.Read).NamingOfAllParts(Names.Confident()));
        h.Records.Put(second.Record().AllItems(ItemState.Read).NamingOfAllParts(Names.Confident()));
        h.Start();

        h.Pipeline(p => p.PlacementHeld(first.Id, error));
        h.Pipeline(p => p.PlacementHeld(second.Id, error));

        Assert.Equal(new[] { SoundKind.Problem }, h.Events.Sounds);
    }
}
