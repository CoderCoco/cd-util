using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class SetupViewTests
{
    private static readonly OpticalDriveInfo Asus = Views.Drive('F', "ASUS", "BW-16D1HT", true, "serial-asus");
    private static readonly OpticalDriveInfo Lg = Views.Drive('G', "HL-DT-ST", "GP65NB60", false, "serial-lg");

    private static SessionView WithSetup(SetupView setup) => Views.MainView() with { Setup = setup };

    // @spec UI-010
    [Fact]
    public void Lists_every_attached_drive_with_its_letter_model_and_what_is_loaded()
    {
        var h = new WindowHarness();

        h.Show(WithSetup(Views.Setup() with { Drives = new[] { Asus, Lg } }));

        var drives = h.Window.Setup!.Drives;
        Assert.Equal(2, drives.Count);
        Assert.Equal('F', drives[0].Letter);
        Assert.Contains("BW-16D1HT", drives[0].Model);
        Assert.True(drives[0].MediaPresent);
        Assert.Equal('G', drives[1].Letter);
        Assert.Contains("GP65NB60", drives[1].Model);
        Assert.False(drives[1].MediaPresent);
    }

    // @spec UI-010
    [Fact]
    public void Updates_the_drive_list_as_drives_are_attached_and_removed()
    {
        var h = new WindowHarness();
        h.Show(WithSetup(Views.Setup() with { Drives = new[] { Asus } }));
        Assert.Equal(new[] { 'F' }, h.Window.Setup!.Drives.Select(d => d.Letter));

        h.Show(WithSetup(Views.Setup() with { Drives = new[] { Asus, Lg } }));
        Assert.Equal(new[] { 'F', 'G' }, h.Window.Setup!.Drives.Select(d => d.Letter));

        h.Show(WithSetup(Views.Setup() with { Drives = new[] { Lg } }));
        Assert.Equal(new[] { 'G' }, h.Window.Setup!.Drives.Select(d => d.Letter));
        Assert.Equal(new DriveKey("serial-lg"), h.Window.Setup!.Drives[0].Key);
    }

    // @spec UI-011
    [Fact]
    public async Task A_typed_or_browsed_save_folder_path_is_given_to_session_with_the_chosen_drive()
    {
        var h = new WindowHarness();
        h.Show(WithSetup(Views.Setup() with { Drives = new[] { Asus }, SelectedDrive = Asus.Details.DriveKey }));

        await h.Window.Setup!.SetSaveFolderPathAsync(@"I:\");

        Assert.Equal(new[] { ((DriveKey?)Asus.Details.DriveKey, (string?)@"I:\") }, h.Session.SetupChoices);
    }

    // @spec UI-011
    [Fact]
    public void Shows_the_save_folder_path_session_holds()
    {
        var h = new WindowHarness();

        h.Show(WithSetup(Views.Setup() with { SaveFolderPath = @"I:\Music" }));

        Assert.Equal(@"I:\Music", h.Window.Setup!.SaveFolderPath);
    }

    // @spec UI-001
    [Fact]
    public async Task Picking_a_drive_is_given_to_session_with_the_save_folder_path()
    {
        var h = new WindowHarness();
        h.Show(WithSetup(Views.Setup() with { Drives = new[] { Asus, Lg }, SaveFolderPath = @"I:\" }));

        await h.Window.Setup!.SelectDriveAsync(Lg.Details.DriveKey);

        Assert.Equal(new[] { ((DriveKey?)Lg.Details.DriveKey, (string?)@"I:\") }, h.Session.SetupChoices);
    }

    // @spec UI-012
    [Fact]
    public async Task An_invalid_drive_choice_disables_start_and_shows_its_reason()
    {
        var h = new WindowHarness();

        h.Show(WithSetup(Views.Setup() with
        {
            Drives = new[] { Asus },
            SaveFolderPath = @"I:\",
            DriveInvalidReason = "Choose a drive",
            CanStart = false,
        }));

        var setup = h.Window.Setup!;
        Assert.False(setup.CanStart);
        Assert.Equal("Choose a drive", setup.DriveInvalidReason);
        Assert.Null(setup.SaveFolderInvalidReason);

        await setup.StartAsync();
        Assert.Equal(0, h.Session.ConfirmSetupCalls);
    }

    // @spec UI-012
    [Fact]
    public void An_invalid_save_folder_disables_start_and_shows_its_reason()
    {
        var h = new WindowHarness();

        h.Show(WithSetup(Views.Setup() with
        {
            Drives = new[] { Asus },
            SelectedDrive = Asus.Details.DriveKey,
            SaveFolderPath = @"Q:\nowhere",
            SaveFolderInvalidReason = "That folder can't be reached",
            CanStart = false,
        }));

        var setup = h.Window.Setup!;
        Assert.False(setup.CanStart);
        Assert.Equal("That folder can't be reached", setup.SaveFolderInvalidReason);
        Assert.Null(setup.DriveInvalidReason);
    }

    // @spec UI-012
    [Fact]
    public async Task With_both_choices_valid_start_is_enabled_and_asks_session_to_start()
    {
        var h = new WindowHarness();
        h.Show(WithSetup(Views.Setup() with
        {
            Drives = new[] { Asus },
            SelectedDrive = Asus.Details.DriveKey,
            SaveFolderPath = @"I:\",
            SaveFolderSpace = new SaveFolderSpace(true, "SANDISK USB", 233_000_000_000, 550),
            CanStart = true,
        }));

        var setup = h.Window.Setup!;
        Assert.True(setup.CanStart);
        Assert.Null(setup.DriveInvalidReason);
        Assert.Null(setup.SaveFolderInvalidReason);

        await setup.StartAsync();
        Assert.Equal(1, h.Session.ConfirmSetupCalls);
    }

    // @spec UI-013
    [Fact]
    public void A_valid_save_folder_shows_its_volume_label_free_space_and_discs_remaining()
    {
        var h = new WindowHarness();

        h.Show(WithSetup(Views.Setup() with
        {
            SaveFolderPath = @"I:\",
            SaveFolderSpace = new SaveFolderSpace(true, "SANDISK USB", 233_000_000_000, 550),
        }));

        var setup = h.Window.Setup!;
        Assert.Equal("SANDISK USB", setup.VolumeLabel);
        Assert.Equal(233_000_000_000, setup.FreeBytes);
        Assert.Equal(550, setup.EstimatedDiscsRemaining);
    }

    // @spec UI-080
    [Fact]
    public async Task Cancel_is_offered_when_session_says_setup_was_opened_at_the_persons_request()
    {
        var h = new WindowHarness();
        h.Show(WithSetup(Views.Setup() with { CanCancel = true }));

        var setup = h.Window.Setup!;
        Assert.True(setup.CanCancel);

        await setup.CancelAsync();
        Assert.Equal(1, h.Session.CancelSetupCalls);
    }

    // @spec UI-080
    [Fact]
    public void Cancel_is_not_offered_when_setup_was_not_requested()
    {
        var h = new WindowHarness();
        h.Show(WithSetup(Views.Setup() with { CanCancel = false }));

        Assert.False(h.Window.Setup!.CanCancel);
    }
}
