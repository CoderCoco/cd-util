using CdUtil.Core.Contracts;

namespace CdUtil.Core.Window;

/// <summary>
/// The covers of the cards, each read once. One file is read at a time, so that saving a rip to
/// the same drive is not crowded out. Used on the window's thread.
/// </summary>
public sealed class CoverStore
{
    private readonly ICoverReader? _reader;
    private readonly Dictionary<string, Task<byte[]?>> _covers = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _one = new(1);

    public CoverStore(ICoverReader? reader) => _reader = reader;

    /// <summary>The picture in a saved file; null where it has none or it cannot be read.</summary>
    // @spec UI-290, UI-291, UI-292
    public Task<byte[]?> GetAsync(string path)
    {
        if (_covers.TryGetValue(path, out var known) && !known.IsFaulted)
        {
            return OrNone(known);
        }

        return OrNone(_covers[path] = ReadAsync(path));
    }

    /// <summary>Has the files found without a picture read again, for one may since have been written into them.</summary>
    public void ForgetMissing()
    {
        foreach (var path in _covers.Where(c => c.Value is { IsCompletedSuccessfully: true, Result: null }).Select(c => c.Key).ToList())
        {
            _covers.Remove(path);
        }
    }

    private async Task<byte[]?> ReadAsync(string path)
    {
        await _one.WaitAsync();
        try
        {
            // Off the window's thread from the start: opening a file on a sleeping drive can block.
            return _reader is null ? null : await Task.Run(() => _reader.ReadAsync(path, CancellationToken.None));
        }
        finally
        {
            _one.Release();
        }
    }

    // A file that cannot be read shows the plain disc; the failed read stays unkept, to be tried again.
    private static async Task<byte[]?> OrNone(Task<byte[]?> read)
    {
        try
        {
            return await read;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The file of these items a cover is taken from: a lossless one where there is one.</summary>
    // @spec UI-289, UI-290
    public static string? FileOf(IEnumerable<ItemView> items)
    {
        var files = items
            .Where(i => i.Audio is { SaveFolderPath: not null })
            .SelectMany(i => i.Audio!.Files.Select(f => (Folder: i.Audio.SaveFolderPath!, File: f)))
            .ToList();
        var chosen = files.FirstOrDefault(f => f.File.Tree == LibraryTree.Flac);
        if (chosen.File is null)
        {
            chosen = files.FirstOrDefault();
        }

        return chosen.File is null ? null : chosen.Folder.TrimEnd('\\') + "\\" + chosen.File.RelativePath;
    }
}
