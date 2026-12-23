using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Window.Fakes;

internal sealed class FakeShell : IWindowShell
{
    public List<string> ClipboardTexts { get; } = new();
    public List<string> OpenedFolders { get; } = new();
    public int BringForwardCalls { get; private set; }

    public void SetClipboardText(string text) => ClipboardTexts.Add(text);
    public void OpenFolder(string folderPath) => OpenedFolders.Add(folderPath);
    public void BringWindowForward() => BringForwardCalls++;

    public List<NotificationRequest> Notifications { get; } = new();
    public List<SoundKind> Sounds { get; } = new();
    public List<string> OpenedFiles { get; } = new();

    public void ShowNotification(NotificationRequest request) => Notifications.Add(request);
    public void PlaySound(SoundKind sound) => Sounds.Add(sound);
    public void OpenFile(string path) => OpenedFiles.Add(path);

    public List<Uri> OpenedAddresses { get; } = new();
    public void OpenAddress(Uri address) => OpenedAddresses.Add(address);
}
