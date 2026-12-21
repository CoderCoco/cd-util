using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class SpaceTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static SessionHarness Held()
    {
        var h = SessionHarness.Started();
        h.Library.Room = new RoomCheck(false, 700_000_000, 100_000_000);
        h.Insert(TestDisc.AudioCd("disc-A"));
        return h;
    }

    private static string Words(SessionHarness h) => string.Join(" | ", h.Shown);

    // @spec SES-041, SES-115
    [Fact]
    public void A_disc_with_no_room_is_not_started_and_is_left_in_the_tray_with_one_problem_sound()
    {
        var h = Held();

        Assert.Empty(h.Records.Created);
        Assert.Empty(h.Handlers.ProcessCalls);
        Assert.Equal(WaitingReason.NotEnoughSpaceOnSaveDrive, h.View.Status.WaitingReason);
        Assert.Contains(h.Shown, l => l.StartsWith("Not enough space on "));
        Assert.True(Words(h).Count(char.IsDigit) >= 2, Words(h));
        Assert.Equal(new[] { SoundKind.Problem }, h.Events.Sounds);
        Assert.Equal(0, h.Drive.Ejects);
    }

    // @spec SES-041
    [Fact]
    public void A_disc_with_no_room_names_the_save_drive_by_its_letter()
    {
        var h = Held();

        Assert.Contains(h.Shown, l => l.StartsWith("Not enough space on D:"));
    }

    // @spec SES-042
    [Fact]
    public void Room_is_checked_again_when_free_space_changes()
    {
        var h = Held();
        var before = h.Library.RoomChecks.Count;

        h.Raise(() => h.Library.RaiseFreeSpaceIncreased(SessionHarness.Save));

        Assert.True(h.Library.RoomChecks.Count > before);
    }

    // @spec SES-042
    [Fact]
    public void Room_is_checked_against_the_new_folder_when_the_save_folder_is_changed()
    {
        var h = Held();

        h.Act(() => h.Session.RequestSetup());
        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, @"D:\Other", None));
        h.Act(() => h.Session.ConfirmSetupAsync(None));

        Assert.Equal(@"D:\Other", h.Library.RoomChecks.Last().SaveFolder.Path);
    }

    // @spec SES-045
    [Fact]
    public void A_held_disc_starts_by_itself_once_there_is_room()
    {
        var h = Held();
        h.Library.Room = new RoomCheck(true, 700_000_000, 900_000_000);

        h.Raise(() => h.Library.RaiseFreeSpaceIncreased(SessionHarness.Save));

        Assert.Equal("disc-A", h.Records.Created.Single().Identity.Value);
        Assert.Equal("disc-A", h.Handlers.ProcessCalls.Single().Disc.Value);
        Assert.DoesNotContain(h.Shown, l => l.StartsWith("Not enough space on "));
    }

    // @spec SES-046
    [Fact]
    public void A_held_disc_that_still_does_not_fit_has_its_figures_updated_silently()
    {
        var h = Held();
        var before = Words(h);
        h.Library.Room = new RoomCheck(false, 700_000_000, 400_000_000);

        h.Raise(() => h.Library.RaiseFreeSpaceIncreased(SessionHarness.Save));

        Assert.NotEqual(before, Words(h));
        Assert.Contains(h.Shown, l => l.StartsWith("Not enough space on "));
        Assert.Equal(new[] { SoundKind.Problem }, h.Events.Sounds);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-112, SES-115
    [Fact]
    public void An_unreachable_save_folder_is_not_a_lack_of_space_and_the_disc_is_started()
    {
        var h = SessionHarness.Started();
        h.Library.Unreachable.Add(SessionHarness.Save);
        h.Library.Room = new RoomCheck(false, 700_000_000, 0);

        h.Insert(TestDisc.AudioCd("disc-A"));

        Assert.Equal("disc-A", h.Handlers.ProcessCalls.Single().Disc.Value);
        Assert.DoesNotContain(h.Shown, l => l.StartsWith("Not enough space on "));
        Assert.Equal(SaveDriveCondition.Disconnected, h.View.SaveDriveMessage!.Condition);
    }

    // @spec SES-042, SES-045
    [Fact]
    public void Releasing_a_reservation_checks_a_held_disc_again()
    {
        var other = TestDisc.AudioCd("disc-B");
        var h = new SessionHarness();
        h.Records.Put(other.Record());
        h.Start();
        h.Library.Room = new RoomCheck(false, 700_000_000, 100_000_000);
        h.Insert(TestDisc.AudioCd("disc-A"));
        h.Library.Room = new RoomCheck(true, 700_000_000, 900_000_000);

        h.Act(() => h.Session.ForgetDiscAsync(other.Id, None));

        Assert.Equal("disc-A", h.Handlers.ProcessCalls.Single().Disc.Value);
    }
}
