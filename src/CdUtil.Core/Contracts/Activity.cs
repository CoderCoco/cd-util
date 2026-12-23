namespace CdUtil.Core.Contracts;

/// <summary>
/// Running totals of what this app itself has downloaded and written into the music folder,
/// counted where it happens. Read from another thread than the one adding.
/// </summary>
public sealed class ActivityCounters
{
    private long _downloaded;
    private long _libraryWritten;

    public long Downloaded => Interlocked.Read(ref _downloaded);

    public long LibraryWritten => Interlocked.Read(ref _libraryWritten);

    public void AddDownloaded(long bytes) => Interlocked.Add(ref _downloaded, bytes);

    public void AddLibraryWritten(long bytes) => Interlocked.Add(ref _libraryWritten, bytes);
}
