using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class SetupTests
{
    private const string OtherPath = @"D:\Other";
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec SES-001
    [Fact]
    public void Stays_in_setup_and_reads_no_disc_until_both_settings_are_valid()
    {
        var h = new SessionHarness().FirstRun();
        var disc = TestDisc.AudioCd("disc-A");
        h.PlaceInDrive(disc);

        h.Start();
        h.Raise(() => h.Drives.RaiseMediaArrived(SessionHarness.DriveK, SessionHarness.DriveLetter));

        Assert.NotNull(h.View.Setup);
        Assert.Empty(h.Handlers.MediaArrivedCalls);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-001
    [Fact]
    public void Pressing_Start_with_an_invalid_save_folder_stays_in_setup_and_reads_no_disc()
    {
        var h = new SessionHarness().FirstRun();
        h.PlaceInDrive(TestDisc.AudioCd("disc-A"));
        h.Files.FailCreateFolder = true;
        h.Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, @"D:\CannotMake", None));
        h.ActExpectingRefusal(() => h.Session.ConfirmSetupAsync(None));

        Assert.NotNull(h.View.Setup);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-001
    [Fact]
    public void Pressing_Start_with_both_settings_valid_leaves_setup()
    {
        var h = new SessionHarness().FirstRun().Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));
        h.Act(() => h.Session.ConfirmSetupAsync(None));

        Assert.Null(h.View.Setup);
    }

    // @spec SES-002
    [Fact]
    public void Shows_setup_on_first_run()
    {
        var h = new SessionHarness().FirstRun().Start();

        Assert.NotNull(h.View.Setup);
        Assert.False(h.View.Setup!.CanCancel);
    }

    // @spec SES-003
    [Fact]
    public void Shows_setup_at_start_when_the_remembered_drive_is_not_attached()
    {
        var h = new SessionHarness();
        h.Drives.Remove(SessionHarness.DriveK);

        h.Start();

        Assert.NotNull(h.View.Setup);
    }

    // @spec SES-003
    [Fact]
    public void Shows_setup_at_start_when_the_remembered_save_folder_is_not_reachable()
    {
        var h = new SessionHarness().SaveFolderGone().Start();

        Assert.NotNull(h.View.Setup);
    }

    // @spec SES-003
    [Fact]
    public void Does_not_show_setup_at_start_when_the_remembered_drive_and_save_folder_are_both_there()
    {
        var h = SessionHarness.Started();

        Assert.Null(h.View.Setup);
    }

    // @spec SES-004
    [Fact]
    public void Shows_setup_when_the_person_asks_for_it()
    {
        var h = SessionHarness.Started();

        h.Act(() => h.Session.RequestSetup());

        Assert.NotNull(h.View.Setup);
    }

    // @spec SES-005
    [Fact]
    public void A_chosen_drive_that_is_not_in_the_drive_list_is_invalid()
    {
        var h = new SessionHarness().FirstRun().Start();

        h.Act(() => h.Session.ChooseSetupAsync(new DriveKey("NOT-ATTACHED"), SessionHarness.SavePath, None));

        Assert.NotNull(h.View.Setup!.DriveInvalidReason);
        Assert.False(h.View.Setup!.CanStart);
    }

    // @spec SES-005
    [Fact]
    public void A_chosen_drive_that_is_in_the_drive_list_is_valid()
    {
        var h = new SessionHarness().FirstRun().Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));

        Assert.Null(h.View.Setup!.DriveInvalidReason);
        Assert.True(h.View.Setup!.CanStart);
    }

    // @spec SES-005
    [Fact]
    public void A_drive_that_left_the_drive_list_before_Start_was_pressed_is_not_accepted()
    {
        var h = new SessionHarness().FirstRun().Start();
        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));
        h.LoseDrive();

        h.ActExpectingRefusal(() => h.Session.ConfirmSetupAsync(None));

        Assert.NotNull(h.View.Setup);
    }

    // @spec SES-006
    [Fact]
    public void A_save_folder_that_does_not_exist_but_can_be_created_is_valid()
    {
        var h = new SessionHarness().FirstRun().Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, @"D:\New Folder", None));
        Assert.Null(h.View.Setup!.SaveFolderInvalidReason);
        Assert.True(h.View.Setup!.CanStart);

        h.Act(() => h.Session.ConfirmSetupAsync(None));
        Assert.Null(h.View.Setup);
    }

    // @spec SES-006
    [Fact]
    public void A_save_folder_that_cannot_be_created_is_invalid()
    {
        var h = new SessionHarness().FirstRun();
        h.Files.FailCreateFolder = true;
        h.Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, @"D:\New Folder", None));

        Assert.NotNull(h.View.Setup!.SaveFolderInvalidReason);
        Assert.False(h.View.Setup!.CanStart);
    }

    // @spec SES-006
    [Fact]
    public void A_save_folder_a_test_file_cannot_be_written_to_is_invalid()
    {
        var h = new SessionHarness().FirstRun();
        h.Files.FailWrite = true;
        h.Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));

        Assert.NotNull(h.View.Setup!.SaveFolderInvalidReason);
        Assert.False(h.View.Setup!.CanStart);
    }

    // @spec SES-006
    [Fact]
    public void A_save_folder_a_test_file_cannot_be_deleted_from_is_invalid()
    {
        var h = new SessionHarness().FirstRun();
        h.Files.FailDeleteFile = true;
        h.Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));

        Assert.NotNull(h.View.Setup!.SaveFolderInvalidReason);
        Assert.False(h.View.Setup!.CanStart);
    }

    // @spec SES-006
    [Fact]
    public void A_save_folder_on_the_selected_optical_drive_is_invalid()
    {
        var h = new SessionHarness().FirstRun();
        h.Files.AddVolume(SessionHarness.DriveLetter, 0x1234, "MY_DISC");
        h.Files.AddFolder(@"E:\Music");
        h.Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, @"E:\Music", None));

        Assert.NotNull(h.View.Setup!.SaveFolderInvalidReason);
        Assert.False(h.View.Setup!.CanStart);
    }

    // @spec SES-006
    [Fact]
    public void Checking_a_save_folder_writes_a_test_file_into_it_and_deletes_it_again()
    {
        var h = new SessionHarness().FirstRun().Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));
        h.Act(() => h.Session.ConfirmSetupAsync(None));

        Assert.Contains(h.Files.WrittenFiles, f => f.StartsWith(SessionHarness.SavePath + @"\", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(h.Files.Files, f => f.StartsWith(SessionHarness.SavePath + @"\", StringComparison.OrdinalIgnoreCase));
    }

    // @spec SES-006
    [Fact]
    public void At_start_a_remembered_save_folder_that_cannot_be_written_to_is_not_valid()
    {
        var h = new SessionHarness();
        h.Files.FailWrite = true;

        h.Start();

        Assert.NotNull(h.View.Setup);
    }

    // @spec SES-007
    [Fact]
    public void Preselects_the_only_attached_drive_and_still_waits_for_Start()
    {
        var h = new SessionHarness().FirstRun();
        h.PlaceInDrive(TestDisc.AudioCd("disc-A"));
        h.Start();

        Assert.Equal(SessionHarness.DriveK, h.View.Setup!.SelectedDrive);

        h.Act(() => h.Session.ChooseSetupAsync(h.View.Setup!.SelectedDrive, SessionHarness.SavePath, None));

        Assert.NotNull(h.View.Setup);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-007
    [Fact]
    public void Preselects_no_drive_when_two_are_attached()
    {
        var h = new SessionHarness().FirstRun();
        h.Drives.Drives.Add(Fakes.FakeOpticalDrives.Info(new DriveKey("DRV-2"), 'F'));

        h.Start();

        Assert.Null(h.View.Setup!.SelectedDrive);
    }

    // @spec SES-008
    [Fact]
    public void Setup_shows_the_chosen_folders_free_space_and_estimated_discs_remaining()
    {
        var h = new SessionHarness().FirstRun();
        h.Library.Space = new SaveFolderSpace(true, "MUSIC", 12_345_678_900, 27);
        h.Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));

        Assert.Equal(12_345_678_900, h.View.Setup!.SaveFolderSpace!.FreeBytes);
        Assert.Equal(27, h.View.Setup!.SaveFolderSpace!.EstimatedDiscsRemaining);
    }

    // @spec SES-009
    [Fact]
    public void Work_left_from_earlier_discs_is_set_going_while_setup_is_showing()
    {
        var h = new SessionHarness();
        h.Drives.Remove(SessionHarness.DriveK);

        h.Start();

        Assert.NotNull(h.View.Setup);
        Assert.Equal(1, h.Naming.CompletePendingCalls);
        Assert.Equal(1, h.Rip.QueueUnplacedCalls);
        Assert.Equal(1, h.Copy.QueueUnplacedCalls);
        Assert.Contains((RetryTrigger.AppStart, (DiscIdentity?)null), h.Naming.RetryCalls);
    }

    // @spec SES-009
    [Fact]
    public void A_disc_left_finishing_completes_while_setup_is_showing()
    {
        var h = new SessionHarness();
        var earlier = TestDisc.AudioCd("disc-earlier");
        h.Records.Put(earlier.Record().AllItems(ItemState.Read).NamingOfAllParts(Names.Confident()));
        h.Drives.Remove(SessionHarness.DriveK);
        h.Start();

        h.CompleteDisc(earlier);

        Assert.NotNull(h.View.Setup);
        Assert.Contains(h.View.Finished, f => f.Disc == earlier.Id);
        Assert.DoesNotContain(earlier.Id, h.Working.Deleted);
    }

    // @spec SES-010
    [Fact]
    public void The_drive_and_save_folder_cannot_be_changed_while_a_disc_is_being_read()
    {
        var h = SessionHarness.Reading(TestDisc.AudioCd("disc-A"));
        h.Drives.Drives.Add(Fakes.FakeOpticalDrives.Info(new DriveKey("DRV-2"), 'F'));

        h.Act(() => h.Session.RequestSetup());
        h.ActExpectingRefusal(() => h.Session.ChooseSetupAsync(new DriveKey("DRV-2"), OtherPath, None));
        h.ActExpectingRefusal(() => h.Session.ConfirmSetupAsync(None));

        Assert.Equal(SessionHarness.Save, h.View.SaveFolder);
        Assert.Equal(SessionHarness.DriveK, h.View.SelectedDrive!.Details.DriveKey);
        Assert.DoesNotContain(h.Settings.Saved, s => s.SaveFolder?.Path == OtherPath || s.Drive == new DriveKey("DRV-2"));
    }

    // @spec SES-010
    [Fact]
    public void The_drive_and_save_folder_can_be_changed_while_no_disc_is_being_read()
    {
        var h = SessionHarness.Started();
        h.Drives.Drives.Add(Fakes.FakeOpticalDrives.Info(new DriveKey("DRV-2"), 'F'));

        h.Act(() => h.Session.RequestSetup());
        h.Act(() => h.Session.ChooseSetupAsync(new DriveKey("DRV-2"), OtherPath, None));
        h.Act(() => h.Session.ConfirmSetupAsync(None));

        Assert.Null(h.View.Setup);
        Assert.Equal(OtherPath, h.View.SaveFolder!.Path);
        Assert.Equal(new DriveKey("DRV-2"), h.View.SelectedDrive!.Details.DriveKey);
    }

    // @spec SES-011
    [Fact]
    public void A_new_save_folder_is_used_for_discs_started_afterwards_and_not_for_discs_already_started()
    {
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = SessionHarness.Reading(first);
        h.Named(first);
        h.ReadToEnd(first);
        h.TakeOut();

        h.Act(() => h.Session.RequestSetup());
        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, OtherPath, None));
        h.Act(() => h.Session.ConfirmSetupAsync(None));
        h.Insert(second);

        Assert.Equal(OtherPath, h.Records.Created.Single(c => c.Identity == second.Id).SaveFolder.Path);
        Assert.Equal(SessionHarness.SaveSerial, h.Records.Created.Single(c => c.Identity == second.Id).SaveFolder.VolumeSerialNumber);
        Assert.Equal(SessionHarness.Save, h.Records.Get(first.Id)!.SaveFolder);
    }

    // @spec SES-012
    [Fact]
    public void Verify_and_eject_when_read_are_on_by_default()
    {
        var h = new SessionHarness().FirstRun().Start();

        Assert.True(h.View.Verify);
        Assert.True(h.View.EjectWhenRead);
    }

    // @spec SES-012
    [Fact]
    public void Remembers_the_drive_and_save_folder_when_setup_is_confirmed()
    {
        var h = new SessionHarness().FirstRun().Start();

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, SessionHarness.SavePath, None));
        h.Act(() => h.Session.ConfirmSetupAsync(None));

        var remembered = h.Settings.Current!;
        Assert.Equal(SessionHarness.DriveK, remembered.Drive);
        Assert.Equal(SessionHarness.Save, remembered.SaveFolder);
        Assert.True(remembered.Verify);
        Assert.True(remembered.EjectWhenRead);
    }

    // @spec SES-012
    [Fact]
    public void Remembers_the_Verify_setting_when_it_is_changed()
    {
        var h = SessionHarness.Started();

        h.Act(() => h.Session.SetVerifyAsync(false, None));

        Assert.False(h.View.Verify);
        Assert.False(h.Settings.Current!.Verify);
        Assert.True(h.Settings.Current!.EjectWhenRead);
        Assert.Equal(SessionHarness.Save, h.Settings.Current!.SaveFolder);
    }

    // @spec SES-012
    [Fact]
    public void Remembers_the_eject_when_read_setting_when_it_is_changed()
    {
        var h = SessionHarness.Started();

        h.Act(() => h.Session.SetEjectWhenReadAsync(false, None));

        Assert.False(h.View.EjectWhenRead);
        Assert.False(h.Settings.Current!.EjectWhenRead);
        Assert.True(h.Settings.Current!.Verify);
    }

    // @spec SES-012
    [Fact]
    public void Uses_the_Verify_and_eject_settings_remembered_from_an_earlier_run()
    {
        var h = new SessionHarness();
        h.Settings.Current = h.Settings.Current! with { Verify = false, EjectWhenRead = false };

        h.Start();

        Assert.Null(h.View.Setup);
        Assert.False(h.View.Verify);
        Assert.False(h.View.EjectWhenRead);
    }

    // @spec SES-013
    [Fact]
    public void A_drive_lost_while_running_shows_a_waiting_reason_and_not_setup()
    {
        var h = SessionHarness.Started();

        h.LoseDrive();

        Assert.Null(h.View.Setup);
        Assert.Equal(WaitingReason.DriveDisconnected, h.View.Status.WaitingReason);
    }

    // @spec SES-013
    [Fact]
    public void A_save_folder_lost_while_running_shows_the_save_drive_message_and_not_setup()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        h.Named(disc);
        h.ReadToEnd(disc);

        h.Library.Unreachable.Add(SessionHarness.Save);
        h.Files.RemoveVolume('D');
        h.Raise(() => h.Files.RaiseVolumesChanged());
        h.Pipeline(p => p.PlacementHeld(disc.Id, LibraryErrorKind.SaveGone));

        Assert.Null(h.View.Setup);
        Assert.Equal(SaveDriveCondition.Disconnected, h.View.SaveDriveMessage!.Condition);
    }

    // @spec SES-014
    [Fact]
    public void A_disc_arriving_while_setup_is_open_at_the_persons_request_is_not_started()
    {
        var h = SessionHarness.Started();
        h.Act(() => h.Session.RequestSetup());

        h.Insert(TestDisc.AudioCd("disc-A"));

        Assert.NotNull(h.View.Setup);
        Assert.Empty(h.Handlers.ProcessCalls);
        Assert.Empty(h.Records.Created);
    }

    // @spec SES-014
    [Fact]
    public void A_disc_being_read_carries_on_while_setup_is_open_at_the_persons_request()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        h.Named(disc);

        h.Act(() => h.Session.RequestSetup());

        Assert.NotNull(h.View.Setup);
        Assert.False(h.Handlers.ProcessCalls.Single().Ended);
        Assert.False(h.Handlers.ProcessCalls.Single().Token.IsCancellationRequested);
        Assert.True(h.View.DiscBeingRead);

        h.ReadToEnd(disc);
        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
    }

    // @spec SES-014
    [Fact]
    public void Setup_opened_at_the_persons_request_offers_Cancel_which_leaves_every_setting_as_it_was()
    {
        var h = SessionHarness.Started();
        h.Act(() => h.Session.RequestSetup());
        Assert.True(h.View.Setup!.CanCancel);

        h.Act(() => h.Session.ChooseSetupAsync(SessionHarness.DriveK, OtherPath, None));
        h.Act(() => h.Session.CancelSetupAsync(None));

        Assert.Null(h.View.Setup);
        Assert.Equal(SessionHarness.Save, h.View.SaveFolder);
        Assert.DoesNotContain(h.Settings.Saved, s => s.SaveFolder?.Path == OtherPath);
    }

    // @spec SES-015
    [Fact]
    public void Closing_requested_setup_with_Cancel_treats_a_disc_waiting_in_the_drive_as_arriving()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Started();
        h.Act(() => h.Session.RequestSetup());
        h.Insert(disc);

        h.Act(() => h.Session.CancelSetupAsync(None));

        Assert.Equal(disc.Id, h.Handlers.ProcessCalls.Single().Disc);
    }

    // @spec SES-015
    [Fact]
    public void Closing_requested_setup_with_Start_treats_a_disc_waiting_in_the_drive_as_arriving()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Started();
        h.Act(() => h.Session.RequestSetup());
        h.Insert(disc);

        h.Act(() => h.Session.ConfirmSetupAsync(None));

        Assert.Equal(disc.Id, h.Handlers.ProcessCalls.Single().Disc);
    }

    // @spec SES-015
    [Fact]
    public void Closing_requested_setup_does_not_treat_a_disc_that_is_being_read_as_arriving()
    {
        var h = SessionHarness.Reading(TestDisc.AudioCd("disc-A"));
        h.Act(() => h.Session.RequestSetup());

        h.Act(() => h.Session.CancelSetupAsync(None));

        Assert.Single(h.Handlers.MediaArrivedCalls);
        Assert.Single(h.Handlers.ProcessCalls);
    }

    // @spec SES-126
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_started_disc_takes_the_Verify_setting_in_effect_as_its_Verify_mode(bool verify)
    {
        var h = new SessionHarness();
        h.Settings.Current = h.Settings.Current! with { Verify = verify };
        h.Start();

        h.Insert(TestDisc.AudioCd("disc-A"));

        Assert.Equal(verify, h.Records.Created.Single().VerifyOn);
    }

    // @spec SES-016
    [Fact]
    public void A_Verify_change_applies_to_discs_started_afterwards_and_not_to_a_disc_already_started()
    {
        var first = TestDisc.AudioCd("disc-A");
        var second = TestDisc.AudioCd("disc-B");
        var h = SessionHarness.Reading(first);

        h.Act(() => h.Session.SetVerifyAsync(false, None));
        Assert.True(h.Records.Get(first.Id)!.VerifyOn);

        h.Named(first);
        h.ReadToEnd(first);
        h.TakeOut();
        h.Insert(second);

        Assert.True(h.Records.Created.Single(c => c.Identity == first.Id).VerifyOn);
        Assert.False(h.Records.Created.Single(c => c.Identity == second.Id).VerifyOn);
        Assert.True(h.Records.Get(first.Id)!.VerifyOn);
    }
}
