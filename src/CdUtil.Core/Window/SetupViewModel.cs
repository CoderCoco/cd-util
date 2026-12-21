using System.Collections.ObjectModel;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>One optical drive as listed in setup.</summary>
// @spec UI-010
public sealed class DriveChoiceViewModel
{
    private readonly OpticalDriveInfo _drive;

    public DriveChoiceViewModel(OpticalDriveInfo drive)
    {
        _drive = drive;
    }

    public DriveKey Key => _drive.Details.DriveKey;
    public char Letter => _drive.Details.Letter;

    /// <summary>The drive's model, in words.</summary>
    public string Model => $"{_drive.Details.Vendor.Trim()} {_drive.Details.Product.Trim()}".Trim();

    /// <summary>Whether a disc is loaded.</summary>
    public bool MediaPresent => _drive.MediaPresent;

    /// <summary>What is loaded, in words.</summary>
    public string LoadedText => MediaPresent ? "Disc loaded" : "No disc";

    internal bool Shows(OpticalDriveInfo drive) => _drive == drive;
}

/// <summary>The setup view: which drive, where to save, Start.</summary>
// @spec UI-001, UI-002
public sealed class SetupViewModel : ViewModelBase
{
    private readonly ISession _session;
    private readonly ObservableCollection<DriveChoiceViewModel> _drives = new();

    private DriveKey? _selectedDrive;
    private string? _saveFolderPath;
    private string? _driveInvalidReason;
    private string? _saveFolderInvalidReason;
    private string? _volumeLabel;
    private long? _freeBytes;
    private int? _estimatedDiscsRemaining;
    private bool _canStart;
    private bool _canCancel;

    public SetupViewModel(ISession session)
    {
        _session = session;
    }

    // @spec UI-010
    public IReadOnlyList<DriveChoiceViewModel> Drives => _drives;
    public DriveKey? SelectedDrive => _selectedDrive;
    public string? SaveFolderPath => _saveFolderPath;

    /// <summary>Why the drive choice is invalid, shown beneath it; null when valid.</summary>
    // @spec UI-012
    public string? DriveInvalidReason => _driveInvalidReason;

    /// <summary>Why the save folder choice is invalid, shown beneath it; null when valid.</summary>
    public string? SaveFolderInvalidReason => _saveFolderInvalidReason;

    // @spec UI-013
    public string? VolumeLabel => _volumeLabel;
    public long? FreeBytes => _freeBytes;
    public int? EstimatedDiscsRemaining => _estimatedDiscsRemaining;

    // @spec UI-012
    public bool CanStart => _canStart;

    /// <summary>The person picked a drive from the list.</summary>
    public Task SelectDriveAsync(DriveKey drive) =>
        _session.ChooseSetupAsync(drive, _saveFolderPath, CancellationToken.None);

    /// <summary>The person typed a save folder path, or picked one by browsing.</summary>
    // @spec UI-011
    public Task SetSaveFolderPathAsync(string path) =>
        _session.ChooseSetupAsync(_selectedDrive, path, CancellationToken.None);

    /// <summary>Start pressed.</summary>
    public Task StartAsync() =>
        _canStart ? _session.ConfirmSetupAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>True when setup was opened at the person's request, so Cancel is offered.</summary>
    // @spec UI-080
    public bool CanCancel => _canCancel;

    /// <summary>Cancel pressed.</summary>
    public Task CancelAsync() =>
        _canCancel ? _session.CancelSetupAsync(CancellationToken.None) : Task.CompletedTask;

    /// <summary>Shows what Session gives.</summary>
    internal void Update(SetupView view)
    {
        for (var i = 0; i < view.Drives.Count; i++)
        {
            if (i >= _drives.Count)
            {
                _drives.Add(new DriveChoiceViewModel(view.Drives[i]));
            }
            else if (!_drives[i].Shows(view.Drives[i]))
            {
                _drives[i] = new DriveChoiceViewModel(view.Drives[i]);
                // A replaced row loses the list's selection; say it again.
                Raise(nameof(SelectedDrive));
            }
        }

        while (_drives.Count > view.Drives.Count)
        {
            _drives.RemoveAt(_drives.Count - 1);
        }

        var space = view.SaveFolderInvalidReason is null && view.SaveFolderSpace is { Reachable: true } valid
            ? valid
            : null;

        Set(ref _selectedDrive, view.SelectedDrive, nameof(SelectedDrive));
        Set(ref _saveFolderPath, view.SaveFolderPath, nameof(SaveFolderPath));
        Set(ref _driveInvalidReason, view.DriveInvalidReason, nameof(DriveInvalidReason));
        Set(ref _saveFolderInvalidReason, view.SaveFolderInvalidReason, nameof(SaveFolderInvalidReason));
        Set(ref _volumeLabel, space?.VolumeLabel, nameof(VolumeLabel));
        Set(ref _freeBytes, space?.FreeBytes, nameof(FreeBytes));
        Set(ref _estimatedDiscsRemaining, space?.EstimatedDiscsRemaining, nameof(EstimatedDiscsRemaining));
        Set(ref _canStart, view.CanStart, nameof(CanStart));
        Set(ref _canCancel, view.CanCancel, nameof(CanCancel));
    }
}
