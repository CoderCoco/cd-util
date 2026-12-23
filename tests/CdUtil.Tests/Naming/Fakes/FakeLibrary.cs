using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming.Fakes;

/// <summary>
/// A library that knows which files each disc has, moves them when a part is renamed (keeping
/// the record's paths in step, as Library does), and hands out <c>.part</c> copies for tag
/// rewrites. It notes what was pending in the disc record at the moment of each call.
/// </summary>
internal sealed class FakeLibrary : ILibrary
{
    private readonly FakeRecords records;
    private readonly SaveFolder saveFolder;
    private readonly object gate = new();

    // current relative path -> the path the file had when the test set it up
    private readonly Dictionary<string, string> originalOf = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> originalOfCopy = new(StringComparer.OrdinalIgnoreCase);
    private int rewritesDone;

    public FakeLibrary(FakeRecords records, SaveFolder saveFolder)
    {
        this.records = records;
        this.saveFolder = saveFolder;
    }

    public sealed record RenameCall(DiscIdentity Disc, PartKind Part, NamingResult Result, PendingOperation? PendingAtCall, LibraryError? Returned, IReadOnlyList<RenamedFile>? Files);

    public sealed record RewriteCall(DiscIdentity Disc, string RelativePath, string? OriginalPath, PendingOperation? PendingAtCall, LibraryError? Returned);

    public List<RenameCall> Renames { get; } = new();
    public List<RewriteCall> Rewrites { get; } = new();

    /// <summary>False: every rename and rewrite answers "save folder gone".</summary>
    public bool Reachable { get; set; } = true;

    /// <summary>When set, the save folder goes after this many rewrites have succeeded.</summary>
    public int? SaveGoesAfterRewrites { get; set; }

    public void AddFile(string relativePath)
    {
        lock (gate)
        {
            originalOf[relativePath] = relativePath;
        }
    }

    /// <summary>The set-up path of the file now at a current path (or a path ending in it), if known.</summary>
    public string? OriginalOfCurrent(string path)
    {
        lock (gate)
        {
            foreach (var pair in originalOf)
            {
                if (path.EndsWith(pair.Key, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value;
                }
            }

            return null;
        }
    }

    /// <summary>The set-up path of the file a <c>.part</c> copy was made from, if this library handed it out.</summary>
    public string? OriginalOfCopy(string copyPath)
    {
        lock (gate)
        {
            return originalOfCopy.TryGetValue(copyPath, out var original) ? original : null;
        }
    }

    /// <summary>When set, a rename does not finish until this is completed.</summary>
    public TaskCompletionSource? HoldRename { get; set; }

    public async Task<LibraryError?> RenamePartAsync(DiscIdentity disc, PartKind part, NamingResult result, IReadOnlyList<RenamedFile>? files, CancellationToken cancellationToken)
    {
        if (HoldRename is { } hold)
        {
            await hold.Task;
        }

        return await RenameAsync(disc, part, result, files);
    }

    private Task<LibraryError?> RenameAsync(DiscIdentity disc, PartKind part, NamingResult result, IReadOnlyList<RenamedFile>? files)
    {
        var pending = records.Part(disc, part).PendingOperation;
        LibraryError? error = Reachable ? null : new LibraryError(LibraryErrorKind.SaveGone, "save folder gone");
        lock (gate)
        {
            Renames.Add(new RenameCall(disc, part, result, pending, error, files?.ToList()));
        }

        if (error is not null)
        {
            return Task.FromResult<LibraryError?>(error);
        }

        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in records.Part(disc, part).Items.SelectMany(i => i.LibraryFiles))
        {
            moved[file.RelativePath] = NewPath(part, file.RelativePath, result);
        }

        lock (gate)
        {
            foreach (var move in moved.Where(m => !string.Equals(m.Key, m.Value, StringComparison.OrdinalIgnoreCase)))
            {
                if (originalOf.Remove(move.Key, out var original))
                {
                    originalOf[move.Value] = original;
                }
            }
        }

        records.Poke(disc, entry => entry with
        {
            Parts = entry.Parts.Select(p => p.Kind != part
                ? p
                : p with
                {
                    Items = p.Items.Select(i => i with
                    {
                        LibraryFiles = i.LibraryFiles.Select(f => f with { RelativePath = moved[f.RelativePath] }).ToList(),
                    }).ToList(),
                }).ToList(),
        });
        return Task.FromResult<LibraryError?>(null);
    }

    public async Task<LibraryError?> RewriteFileAsync(DiscIdentity disc, string relativePath, Func<string, CancellationToken, Task> changeCopy, CancellationToken cancellationToken)
    {
        var entry = records.Entry(disc);
        var pending = entry.Parts
            .FirstOrDefault(p => p.Items.Any(i => i.LibraryFiles.Any(f => string.Equals(f.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase))))
            ?.PendingOperation;

        string? original;
        LibraryError? error = null;
        string copyPath = saveFolder.Path + "\\" + relativePath + ".part";
        lock (gate)
        {
            originalOf.TryGetValue(relativePath, out original);
            if (!Reachable || (SaveGoesAfterRewrites is int limit && rewritesDone >= limit))
            {
                error = new LibraryError(LibraryErrorKind.SaveGone, "save folder gone");
            }
            else if (Removed.Contains(relativePath))
            {
                error = new LibraryError(LibraryErrorKind.Missing, "not in the save folder: " + relativePath);
            }
            else if (original is null)
            {
                error = new LibraryError(LibraryErrorKind.Other, "no such file: " + relativePath);
            }
            else
            {
                rewritesDone++;
                originalOfCopy[copyPath] = original;
            }

            Rewrites.Add(new RewriteCall(disc, relativePath, original, pending, error));
        }

        if (error is not null)
        {
            return error;
        }

        await changeCopy(copyPath, cancellationToken);
        return null;
    }

    /// <summary>Recorded files the person has removed from the save folder.</summary>
    public HashSet<string> Removed { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<(int Track, string Suffix)> Marks { get; } = new();

    public Task<LibraryError?> MarkTrackAsync(
        DiscIdentity disc, int trackNumber, string suffix, string title, CancellationToken cancellationToken)
    {
        Marks.Add((trackNumber, suffix));
        var moved = records.Part(disc, PartKind.AudioTracks).Items.Single(i => i.TrackNumber == trackNumber).LibraryFiles
            .ToDictionary(f => f.RelativePath, f => Path.ChangeExtension(f.RelativePath, null) is var stem
                ? Damage.Marked(stem, suffix, title) + Path.GetExtension(f.RelativePath)
                : f.RelativePath);
        lock (gate)
        {
            foreach (var move in moved.Where(m => m.Key != m.Value))
            {
                if (originalOf.Remove(move.Key, out var original))
                {
                    originalOf[move.Value] = original;
                }
            }
        }

        records.Poke(disc, entry => entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber != trackNumber ? i : i with
                {
                    LibraryFiles = i.LibraryFiles.Select(f => f with { RelativePath = moved[f.RelativePath] }).ToList(),
                }).ToList(),
            }).ToList(),
        });
        return Task.FromResult<LibraryError?>(null);
    }

    public Task<bool> IsReachableAsync(SaveFolder saveFolder, CancellationToken cancellationToken) => Task.FromResult(Reachable);

    public Task<SaveFolderSpace> GetSpaceAsync(SaveFolder saveFolder, OutputFormats formats, CancellationToken cancellationToken)
        => Task.FromResult(new SaveFolderSpace(Reachable, "MUSIC", 100_000_000_000, 100));

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<PlacementResult> PlaceRippedTrackAsync(PlaceRippedTrackRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("Naming does not place files.");

    public Task<PlacementResult> PlaceCopiedFileAsync(PlaceCopiedFileRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("Naming does not place files.");

    public Task<RoomCheck> CheckRoomAsync(SaveFolder saveFolder, DiscDescription description, IReadOnlyList<PartKind> claimedParts, OutputFormats formats, CancellationToken cancellationToken)
        => throw new NotSupportedException("Naming does not check room.");

    public void Reserve(DiscIdentity disc, SaveFolder saveFolder, long estimateBytes)
        => throw new NotSupportedException("Naming does not reserve space.");

    public void ReleaseReservation(DiscIdentity disc)
        => throw new NotSupportedException("Naming does not reserve space.");

#pragma warning disable CS0067 // the fake never raises these
    public event EventHandler<SaveFolder>? SaveFolderReachable;
    public event EventHandler<SaveFolder>? FreeSpaceIncreased;
    public event EventHandler<AlbumFolderSuffixedEvent>? AlbumFolderSuffixed;
#pragma warning restore CS0067

    // Ripped files all move to the album's folder; copied files move only out of Discs\.
    private static string NewPath(PartKind part, string path, NamingResult result)
    {
        var segments = path.Split('\\');
        var tree = segments[0];
        var file = segments[^1];
        if (part == PartKind.AudioFiles)
        {
            if (tree != "Discs")
            {
                return path;
            }

            tree = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".mp3" => "MP3",
                ".flac" => "FLAC",
                _ => "Other",
            };
        }

        return $@"{tree}\{result.AlbumArtist}\{result.AlbumTitle}\{file}";
    }
}
