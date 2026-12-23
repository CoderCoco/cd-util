using System.IO;
using CdUtil.Core.Contracts;
using Microsoft.Win32;

namespace CdUtil.App.Platform;

/// <summary>Windows' own file dialog for a picture. Used on the window's thread.</summary>
// @spec UI-355
public sealed class FilePictureChooser : IPictureChooser
{
    public async Task<byte[]?> ChooseAsync(CancellationToken cancellationToken)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a picture for the cover",
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif|All files|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        // Off the window's thread: the file may be on a slow drive.
        var path = dialog.FileName;
        return await Task.Run(() => File.ReadAllBytesAsync(path, cancellationToken), cancellationToken);
    }
}
