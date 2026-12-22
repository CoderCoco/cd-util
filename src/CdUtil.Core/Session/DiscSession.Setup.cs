using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    private const string TestFileName = ".cdutil-write-test";

    private SetupState? _setup;

    private sealed class SetupState
    {
        public DriveKey? Drive;
        public string? Path;
        public string? DriveReason;
        public string? FolderReason;
        public SaveFolderSpace? Space;
        public uint Serial;
        public bool CanCancel;

        public bool CanStart => Drive is not null && Path is not null && DriveReason is null && FolderReason is null;
    }

    // @spec SES-004, SES-007, SES-014
    public void RequestSetup()
    {
        if (!_started || _setup is not null)
        {
            return;
        }

        Fire(OpenSetupAsync(canCancel: true));
    }

    // @spec SES-005, SES-006, SES-008, SES-010
    public async Task ChooseSetupAsync(DriveKey? drive, string? saveFolderPath, CancellationToken cancellationToken)
    {
        if (_setup is not { } setup || DiscBeingRead)
        {
            return;
        }

        setup.Drive = drive;
        setup.Path = string.IsNullOrWhiteSpace(saveFolderPath) ? null : saveFolderPath;
        await EvaluateAsync(setup, cancellationToken);
        Changed();
    }

    // @spec SES-001, SES-005, SES-006, SES-010, SES-011, SES-012, SES-015
    public async Task ConfirmSetupAsync(CancellationToken cancellationToken)
    {
        if (_setup is not { } setup)
        {
            return;
        }

        if (DiscBeingRead)
        {
            // The drive and folder are locked, so there is nothing to change.
            if (setup.CanCancel)
            {
                CloseSetup();
            }

            return;
        }

        await EvaluateAsync(setup, cancellationToken);
        if (!setup.CanStart || !ReferenceEquals(_setup, setup) || DiscBeingRead)
        {
            Changed();
            return;
        }

        var info = _driveList.First(d => d.Details.DriveKey == setup.Drive);
        if (_settings.Drive != setup.Drive)
        {
            _current = null;
            _held = null;
        }

        _settings = _settings with
        {
            Drive = setup.Drive,
            DriveLetter = info.Details.Letter,
            SaveFolder = new SaveFolder(setup.Path!, setup.Serial),
        };
        await _settingsStore.SaveAsync(_settings, cancellationToken);
        Log(null, $"Setup confirmed: drive {info.Details.Letter}:, save folder {setup.Path}");
        _driveAttached = true;
        _mediaPresent = info.MediaPresent;
        await RefreshSpaceAsync();
        CloseSetup();
    }

    // @spec SES-014, SES-015
    public Task CancelSetupAsync(CancellationToken cancellationToken)
    {
        if (_setup is { CanCancel: true })
        {
            CloseSetup();
        }

        return Task.CompletedTask;
    }

    // @spec SES-012, SES-016
    public async Task SetVerifyAsync(bool verify, CancellationToken cancellationToken)
    {
        _settings = _settings with { Verify = verify };
        await _settingsStore.SaveAsync(_settings, cancellationToken);
        Changed();
    }

    // @spec SES-012, SES-142, SES-143, SES-145, SES-147
    public async Task SetOutputFormatsAsync(OutputFormats formats, CancellationToken cancellationToken)
    {
        if ((formats & OutputFormats.Both) == 0)
        {
            return;
        }

        _settings = _settings with { OutputFormats = formats & OutputFormats.Both };
        await _settingsStore.SaveAsync(_settings, cancellationToken);
        await RefreshSpaceAsync();
        // @spec SES-148
        await RecheckHeldAsync();
        Changed();
    }

    // @spec SES-012
    public async Task SetEjectWhenReadAsync(bool ejectWhenRead, CancellationToken cancellationToken)
    {
        _settings = _settings with { EjectWhenRead = ejectWhenRead };
        await _settingsStore.SaveAsync(_settings, cancellationToken);
        Changed();
    }

    private void CloseSetup()
    {
        _setup = null;
        Changed();
        ArriveIfPresent();
    }

    private async Task OpenSetupAsync(bool canCancel)
    {
        var drive = _settings.Drive;
        if (_driveList.All(d => d.Details.DriveKey != drive))
        {
            drive = _driveList.Count == 1 ? _driveList[0].Details.DriveKey : null;
        }

        var setup = new SetupState { Drive = drive, Path = _settings.SaveFolder?.Path, CanCancel = canCancel };
        _setup = setup;
        Changed();
        await EvaluateAsync(setup, _closing.Token);
        Changed();
    }

    private async Task EvaluateAsync(SetupState setup, CancellationToken cancellationToken)
    {
        _driveList = await _opticalDrives.ListDrivesAsync(cancellationToken);
        var info = _driveList.FirstOrDefault(d => d.Details.DriveKey == setup.Drive);
        setup.DriveReason = setup.Drive is null ? "Choose a CD drive"
            : info is null ? "That CD drive is not attached"
            : null;

        setup.Space = null;
        if (setup.Path is not { } path)
        {
            setup.FolderReason = "Choose a folder to save into";
            return;
        }

        setup.FolderReason = CheckSaveFolder(path, info?.Details.Letter);
        if (_files.GetVolume(path) is { } volume)
        {
            setup.Serial = volume.SerialNumber;
            setup.Space = await _library.GetSpaceAsync(new SaveFolder(path, volume.SerialNumber), _settings.OutputFormats, cancellationToken);
        }
    }

    /// <summary>Null when the folder is valid, else why it is not.</summary>
    // @spec SES-006
    private string? CheckSaveFolder(string path, char? opticalLetter)
    {
        if (opticalLetter is { } letter && path.Length >= 2 && path[1] == ':' && char.ToUpperInvariant(path[0]) == char.ToUpperInvariant(letter))
        {
            return "The save folder cannot be on the CD drive";
        }

        if (_files.GetVolume(path) is null)
        {
            return "That folder cannot be reached";
        }

        try
        {
            if (!_files.DirectoryExists(path))
            {
                _files.CreateFolder(path);
            }

            var testFile = path.TrimEnd('\\') + "\\" + TestFileName;
            using (var stream = _files.OpenWrite(testFile, WriteMode.Create))
            {
                stream.WriteByte(0);
            }

            _files.DeleteFile(testFile);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "Files cannot be written in that folder: " + error.Message;
        }
    }

    // @spec SES-003, SES-005, SES-006
    private async Task<bool> RememberedSettingsAreValidAsync(CancellationToken cancellationToken)
    {
        if (_settings.Drive is not { } key || _settings.SaveFolder is not { } folder)
        {
            return false;
        }

        var drive = await _opticalDrives.FindAsync(key, _settings.DriveLetter, cancellationToken);
        if (drive is null || !await _library.IsReachableAsync(folder, cancellationToken))
        {
            return false;
        }

        return CheckSaveFolder(CurrentPath(folder), drive.Details.Letter) is null;
    }

    /// <summary>The folder's path with the letter its volume has now.</summary>
    private string CurrentPath(SaveFolder folder) => CurrentPath(folder, _files.ListVolumes());

    private static string CurrentPath(SaveFolder folder, IReadOnlyList<AttachedVolume> volumes) =>
        volumes.FirstOrDefault(v => v.SerialNumber == folder.VolumeSerialNumber) is { } volume && folder.Path.Length >= 2
            ? volume.Letter + folder.Path[1..]
            : folder.Path;

    // @spec SES-147
    private async Task RefreshSpaceAsync()
    {
        _space = _settings.SaveFolder is { } folder ? await _library.GetSpaceAsync(folder, _settings.OutputFormats, _closing.Token) : null;
    }

    private OpticalDriveInfo? SelectedDriveInfo() => _driveList.FirstOrDefault(d => d.Details.DriveKey == _settings.Drive);
}
