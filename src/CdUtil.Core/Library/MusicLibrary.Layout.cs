using System.Collections.Concurrent;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Library;

// Where a file goes: its names, the folder a disc owns for it, and moving what is already there.
public sealed partial class MusicLibrary
{
    private const string DiscsTree = "Discs";

    /// <summary>The trees that share album folder names.</summary>
    private static readonly string[] FormatTrees = { "MP3", "FLAC", "Other" };

    /// <summary>What a rename request gave for each file of a disc, for files placed afterwards.</summary>
    private readonly ConcurrentDictionary<DiscIdentity, Dictionary<string, RenamedFile>> _renamed = new();

    /// <summary>The folder name in use for each album of each disc.</summary>
    private readonly ConcurrentDictionary<(DiscIdentity Disc, string Parent, string Album), string> _albumFolders = new();

    /// <summary>One track or copied file of a disc.</summary>
    private sealed record ItemKey(PartKind Part, int? TrackNumber, string? DiscPath)
    {
        public bool Is(PartKind part, DiscItem item) =>
            part == Part && item.TrackNumber == TrackNumber && Same(item.DiscPath, DiscPath);
    }

    /// <summary>
    /// A destination in safe names, before collisions and path length:
    /// <c>Parent\Album\Below\Prefix Title Extension</c>. <see cref="Album"/> is the folder that
    /// is judged for ownership and suffixed: the album folder, or the disc label under Discs.
    /// </summary>
    private sealed record Target(
        LibraryTree Tree,
        string Parent,
        string Album,
        IReadOnlyList<string> Below,
        string Stem,
        int PrefixLength,
        string Extension,
        string Suffix = "")
    {
        public bool IsDiscs => Tree == LibraryTree.Discs;

        /// <summary>The fewest characters the file name keeps: its number and 10 of its title.</summary>
        public int MinStem => Math.Min(Stem.Length, PrefixLength + SafeNames.MinShortened) + Suffix.Length;

        /// <summary>The longest album folder name with which this file's path can fit.</summary>
        public int AlbumRoom(string root) =>
            SafeNames.MaxPath - (root.Length + 1 + Parent.Length + 1 + Below.Sum(f => f.Length + 1) + 1 + MinStem + Extension.Length);
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Join(params string[] names) => string.Join('\\', names);

    private static string TreeName(LibraryTree tree) => tree switch
    {
        LibraryTree.Mp3 => "MP3",
        LibraryTree.Flac => "FLAC",
        LibraryTree.Other => "Other",
        _ => DiscsTree,
    };

    private static LibraryTree TreeFor(string extension) =>
        Same(extension, ".mp3") ? LibraryTree.Mp3 : Same(extension, ".flac") ? LibraryTree.Flac : LibraryTree.Other;

    /// <summary>The folder a disc must own to touch a file at this path.</summary>
    // @spec LIB-044
    private static string OwnedUnit(string relativePath)
    {
        var names = relativePath.Split('\\');
        return Same(names[0], DiscsTree)
            ? string.Join('\\', names.Take(2))
            : string.Join('\\', names.Take(names.Length - 1));
    }

    private static bool Owns(DiscRecordEntry entry, string folder) =>
        entry.OwnedLeafFolders.Any(f => Same(f, folder));

    // @spec LIB-002, LIB-004, LIB-005, LIB-009
    private static Target FormatTarget(string artist, string album, int? discNumber, int? trackNumber, string title, string extension)
    {
        var tree = TreeFor(extension);
        var prefix = trackNumber is { } number ? $"{number:00} - " : "";
        var stem = SafeNames.Make(prefix + title);
        return new Target(
            tree,
            Join(TreeName(tree), SafeNames.Make(artist)),
            SafeNames.Make(album),
            discNumber is { } disc ? new[] { $"Disc {disc}" } : Array.Empty<string>(),
            stem,
            Math.Min(prefix.Length, stem.Length),
            SafeNames.Extension(extension));
    }

    // @spec LIB-006
    private static Target TrackTarget(DiscRecordEntry entry, NamingResult? naming, int trackNumber, AudioFormat format)
    {
        var extension = format == AudioFormat.Mp3 ? ".mp3" : ".flac";
        var title = naming?.Tracks.FirstOrDefault(t => t.Number == trackNumber)?.Title ?? $"Track {trackNumber:00}";
        var target = naming is null
            ? FormatTarget("Unknown Artist", $"Unknown Album ({Timestamp(entry)})", null, trackNumber, title, extension)
            : FormatTarget(naming.AlbumArtist, naming.AlbumTitle, naming.FolderNumber(), trackNumber, title, extension);

        // @spec LIB-083
        return target with { Suffix = Damage.SuffixOf(Item(entry, trackNumber)?.Mark) };
    }

    private static DiscItem? Item(DiscRecordEntry entry, int trackNumber) => entry.Parts
        .Where(p => p.Kind == PartKind.AudioTracks)
        .SelectMany(p => p.Items)
        .FirstOrDefault(i => i.TrackNumber == trackNumber);

    // @spec LIB-003, LIB-004, LIB-007, LIB-008, LIB-053
    private Target CopiedTarget(DiscRecordEntry entry, PlaceCopiedFileRequest request)
    {
        var extension = Path.GetExtension(request.DiscPath);
        if (request.Names is { } names)
        {
            return FormatTarget(names.AlbumArtistFolder, names.Album, names.DiscFolderNumber, names.TrackNumber, names.Title, extension.ToLowerInvariant());
        }

        if (AppliedResult(entry, PartKind.AudioFiles) is { } naming)
        {
            return RenamedTarget(entry, naming, request.DiscPath);
        }

        var label = entry.Description.Volume.Value?.Label;
        if (string.IsNullOrWhiteSpace(label))
        {
            label = $"Disc ({Timestamp(entry)})";
        }

        var folders = request.DiscPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var name = folders[^1];
        extension = Path.GetExtension(name);
        if (extension.Length == name.Length)
        {
            extension = "";
        }

        return new Target(
            LibraryTree.Discs,
            DiscsTree,
            SafeNames.Make(label),
            folders[..^1].Select(SafeNames.Make).ToArray(),
            SafeNames.Make(name[..^extension.Length]),
            0,
            SafeNames.Extension(extension));
    }

    /// <summary>Where a file of the audio-file part that lacked names goes once the part is named.</summary>
    // @spec LIB-053, LIB-054
    private Target RenamedTarget(DiscRecordEntry entry, NamingResult naming, string discPath)
    {
        RenamedFile? given = null;
        if (_renamed.TryGetValue(entry.Identity, out var names))
        {
            names.TryGetValue(discPath, out given);
        }

        // With nothing given for the file: its own name, numbered by its place in file order.
        if (given is null)
        {
            var paths = entry.Parts.Where(p => p.Kind == PartKind.AudioFiles)
                .SelectMany(p => p.Items)
                .Select(i => i.DiscPath!)
                .Order(Comparer<string>.Create(CompareFileOrder))
                .ToList();
            var position = paths.FindIndex(p => Same(p, discPath)) + 1;
            given = new RenamedFile(discPath, position > 0 ? position : null, Path.GetFileNameWithoutExtension(discPath));
        }

        return FormatTarget(naming.AlbumArtist, naming.AlbumTitle, naming.FolderNumber(), given.TrackNumber, given.Title, Path.GetExtension(discPath).ToLowerInvariant());
    }

    private void RememberNames(DiscIdentity disc, IReadOnlyList<RenamedFile> files)
    {
        var names = new Dictionary<string, RenamedFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            names[file.DiscPath] = file;
        }

        _renamed[disc] = names;
    }

    /// <summary>Full relative path, ignoring case, with numbers compared by value.</summary>
    private static int CompareFileOrder(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                var endA = i;
                var endB = j;
                while (endA < a.Length && char.IsAsciiDigit(a[endA]))
                {
                    endA++;
                }

                while (endB < b.Length && char.IsAsciiDigit(b[endB]))
                {
                    endB++;
                }

                var numberA = a[i..endA].TrimStart('0');
                var numberB = b[j..endB].TrimStart('0');
                var byValue = numberA.Length != numberB.Length
                    ? numberA.Length - numberB.Length
                    : string.CompareOrdinal(numberA, numberB);
                if (byValue != 0)
                {
                    return byValue;
                }

                i = endA;
                j = endB;
                continue;
            }

            var byChar = char.ToUpperInvariant(a[i]) - char.ToUpperInvariant(b[j]);
            if (byChar != 0)
            {
                return byChar;
            }

            i++;
            j++;
        }

        return (a.Length - i) - (b.Length - j);
    }

    /// <summary>
    /// Settles the relative path an item is written to: chooses and takes the folder, shortens
    /// to fit, and keeps clear of the disc's other items.
    /// </summary>
    // @spec LIB-025, LIB-029, LIB-038
    private async Task<string> ResolveAsync(
        string root,
        DiscIdentity disc,
        ItemKey item,
        Target target,
        string sourcePath,
        List<Action> events,
        CancellationToken cancellationToken,
        int albumLimit = SafeNames.MaxName,
        string? movingFrom = null,
        bool renaming = false)
    {
        await _allocating.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var album = await ChooseAlbumFolderAsync(root, disc, target, albumLimit, renaming, events, cancellationToken).ConfigureAwait(false);
            var folder = Join(new[] { target.Parent, album }.Concat(target.Below).ToArray());

            var room = Math.Min(SafeNames.MaxName, SafeNames.MaxPath - (root.Length + 1 + folder.Length + 1 + target.Extension.Length));
            if (room < target.MinStem)
            {
                throw new PathTooLongForLibraryException(target.Stem + target.Extension);
            }

            room -= target.Suffix.Length;
            var stem = SafeNames.Cut(target.Stem, room);
            var entry = _discRecord.Get(disc)!;
            var path = folder + "\\" + stem + target.Suffix + target.Extension;
            for (var number = 2; Taken(root, entry, item, path, sourcePath, movingFrom); number++)
            {
                path = folder + "\\" + SafeNames.Numbered(stem, number, room) + target.Suffix + target.Extension;
            }

            // The path is checked first, so that a refused placement leaves nothing behind.
            await TakeFolderAsync(root, disc, target.IsDiscs ? Join(target.Parent, album) : folder, cancellationToken).ConfigureAwait(false);
            _fileSystem.CreateFolder(root + "\\" + folder);
            return path;
        }
        finally
        {
            _allocating.Release();
        }
    }

    // @spec LIB-035, LIB-038
    private bool Taken(string root, DiscRecordEntry entry, ItemKey item, string path, string sourcePath, string? movingFrom)
    {
        var recordedHere = false;
        foreach (var part in entry.Parts)
        {
            foreach (var other in part.Items)
            {
                if (!other.LibraryFiles.Any(f => Same(f.RelativePath, path)))
                {
                    continue;
                }

                if (!item.Is(part.Kind, other))
                {
                    return true;
                }

                recordedHere = true;
            }
        }

        var full = root + "\\" + path;
        if (recordedHere || Same(path, movingFrom) || !_fileSystem.FileExists(full))
        {
            return false;
        }

        // A file nothing records is replaced only when it is this very content: a placement
        // that was interrupted before it was recorded.
        return !SameContent(sourcePath, full);
    }

    private bool SameContent(string first, string second)
    {
        if (_fileSystem.GetFileSize(first) != _fileSystem.GetFileSize(second))
        {
            return false;
        }

        using var a = _fileSystem.OpenRead(first);
        using var b = _fileSystem.OpenRead(second);
        var bufferA = new byte[CopyBufferBytes];
        var bufferB = new byte[CopyBufferBytes];
        while (true)
        {
            var count = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            var other = b.ReadAtLeast(bufferB, bufferB.Length, throwOnEndOfStream: false);
            if (!bufferA.AsSpan(0, count).SequenceEqual(bufferB.AsSpan(0, other)))
            {
                return false;
            }

            if (count == 0)
            {
                return true;
            }
        }
    }

    /// <summary>The name of the album folder (or disc label folder) a file of the disc goes in.</summary>
    // @spec LIB-027, LIB-028, LIB-030, LIB-031, LIB-032, LIB-033, LIB-034, LIB-039, LIB-044
    private async Task<string> ChooseAlbumFolderAsync(
        string root,
        DiscIdentity disc,
        Target target,
        int albumLimit,
        bool renaming,
        List<Action> events,
        CancellationToken cancellationToken)
    {
        var entry = _discRecord.Get(disc)!;
        var limit = Math.Min(albumLimit, target.AlbumRoom(root));
        if (limit < Math.Min(target.Album.Length, SafeNames.MinShortened))
        {
            throw new PathTooLongForLibraryException(target.Stem + target.Extension);
        }

        var key = (disc, target.Parent[(target.Parent.IndexOf('\\') + 1)..].ToUpperInvariant(), target.Album.ToUpperInvariant());
        if (!_albumFolders.TryGetValue(key, out var current) || !entry.OwnedLeafFolders.Any(f => IsAlbumFolder(f, target, current)))
        {
            current = OwnedAlbumFolder(entry, target, limit);
        }

        // A rename chooses afresh: a suffix the disc needed before may not be needed now.
        // @spec LIB-081
        if (renaming && Usable(root, entry, target, SafeNames.Numbered(target.Album, 1, limit), allTrees: true))
        {
            current = null;
        }

        if (current is not null && current.Length <= limit && Usable(root, entry, target, current, allTrees: false))
        {
            _albumFolders[key] = current;
            return current;
        }

        var number = 1;
        var name = SafeNames.Numbered(target.Album, number, limit);
        while (!Usable(root, entry, target, name, allTrees: true))
        {
            name = SafeNames.Numbered(target.Album, ++number, limit);
        }

        // A file that needs a shorter album name takes the disc's earlier files with it.
        if (current is not null && current.Length > limit)
        {
            await ShortenAlbumFolderAsync(root, disc, target, current, name, cancellationToken).ConfigureAwait(false);
        }

        _albumFolders[key] = name;
        if (number > 1)
        {
            var used = target.IsDiscs ? Join(target.Parent, name) : Join(target.Parent[(target.Parent.IndexOf('\\') + 1)..], name);
            events.Add(() => AlbumFolderSuffixed?.Invoke(this, new AlbumFolderSuffixedEvent(disc, used)));
        }

        return name;
    }

    /// <summary>Whether an owned folder lies in the given album folder, in any tree that shares it.</summary>
    private static bool IsAlbumFolder(string owned, Target target, string album) => AlbumFolderOf(owned, target) is { } name && Same(name, album);

    /// <summary>The album folder name in an owned folder of the same artist, or null.</summary>
    private static string? AlbumFolderOf(string owned, Target target)
    {
        var names = owned.Split('\\');
        if (target.IsDiscs)
        {
            return names.Length >= 2 && Same(names[0], DiscsTree) ? names[1] : null;
        }

        var artist = target.Parent[(target.Parent.IndexOf('\\') + 1)..];
        return names.Length >= 3 && FormatTrees.Any(t => Same(t, names[0])) && Same(names[1], artist) ? names[2] : null;
    }

    /// <summary>The folder the disc already owns for this album: its name, shortened or suffixed.</summary>
    private static string? OwnedAlbumFolder(DiscRecordEntry entry, Target target, int limit)
    {
        var names = entry.OwnedLeafFolders.Select(f => AlbumFolderOf(f, target)).OfType<string>().ToList();
        return names.FirstOrDefault(n => Same(n, target.Album))
            ?? names.FirstOrDefault(n =>
            {
                var stem = n;
                var suffix = 0;
                var open = n.LastIndexOf(" (", StringComparison.Ordinal);
                if (open > 0 && n.EndsWith(')') && int.TryParse(n.AsSpan(open + 2, n.Length - open - 3), out var number) && number > 1)
                {
                    stem = n[..open];
                    suffix = n.Length - open;
                }

                return Same(stem, SafeNames.Cut(target.Album, stem.Length))
                    && (stem.Length == target.Album.Length
                        || stem.Length == SafeNames.MaxName - suffix
                        || limit < target.Album.Length);
            });
    }

    // @spec LIB-031, LIB-032, LIB-036
    private bool Usable(string root, DiscRecordEntry entry, Target target, string album, bool allTrees)
    {
        IEnumerable<string> folders;
        if (target.IsDiscs)
        {
            folders = new[] { Join(DiscsTree, album) };
        }
        else
        {
            var artist = target.Parent[(target.Parent.IndexOf('\\') + 1)..];
            var trees = allTrees ? FormatTrees : new[] { TreeName(target.Tree) };
            folders = trees.Select(t => Join(new[] { t, artist, album }.Concat(target.Below).ToArray()));
        }

        return folders.All(f => !_fileSystem.DirectoryExists(root + "\\" + f)
            || Owns(entry, f)
            || (!target.IsDiscs && HoldsOnlyOwnFolders(root, entry, f)));
    }

    /// <summary>An album folder with no files of its own, holding nothing but this disc's folders.</summary>
    private bool HoldsOnlyOwnFolders(string root, DiscRecordEntry entry, string folder)
    {
        var path = root + "\\" + folder;
        var below = _fileSystem.ListFolders(path);
        return below.Count > 0
            && _fileSystem.ListFiles(path, recursive: false).Count == 0
            && below.All(f => Owns(entry, folder + f[f.LastIndexOf('\\')..]));
    }

    // @spec LIB-030
    private async Task TakeFolderAsync(string root, DiscIdentity disc, string folder, CancellationToken cancellationToken)
    {
        var entry = _discRecord.Get(disc)!;
        var missing = !_fileSystem.DirectoryExists(root + "\\" + folder);
        if (missing)
        {
            _fileSystem.CreateFolder(root + "\\" + folder);

            // Another disc's claim on a folder that is gone lapses, or it would later
            // treat this disc's files as its own.
            if (_discRecord.GetOwnerOfLeafFolder(entry.SaveFolder, folder) is { } owner && owner != disc
                && _discRecord.Get(owner) is { } other && SamePlace(other.SaveFolder, entry.SaveFolder))
            {
                await _discRecord.UpdateAsync(
                    owner,
                    e => e with { OwnedLeafFolders = e.OwnedLeafFolders.Where(f => !Same(f, folder)).ToList() },
                    cancellationToken).ConfigureAwait(false);
            }
        }

        if (!Owns(entry, folder))
        {
            await _discRecord.UpdateAsync(
                disc,
                e => Owns(e, folder) ? e : e with { OwnedLeafFolders = e.OwnedLeafFolders.Append(folder).ToList() },
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether two remembered save folders are the same folder of the same volume, whatever
    /// letter each was remembered under. The record matches owners by volume and folder name.
    /// </summary>
    private static bool SamePlace(SaveFolder a, SaveFolder b) =>
        a.VolumeSerialNumber == b.VolumeSerialNumber && Same(a.Path[1..].TrimEnd('\\'), b.Path[1..].TrimEnd('\\'));

    /// <summary>Moves what the disc already has in an album folder to its shorter name.</summary>
    // @spec LIB-028
    private async Task ShortenAlbumFolderAsync(string root, DiscIdentity disc, Target target, string from, string to, CancellationToken cancellationToken)
    {
        var entry = _discRecord.Get(disc)!;
        var at = target.IsDiscs ? 1 : 2;

        string Renamed(string path)
        {
            var names = path.Split('\\');
            names[at] = to;
            return string.Join('\\', names);
        }

        var emptied = new List<string>();
        foreach (var file in entry.Parts.SelectMany(p => p.Items).SelectMany(i => i.LibraryFiles).ToList())
        {
            if (!IsAlbumFolder(file.RelativePath, target, from) || !Owns(entry, OwnedUnit(file.RelativePath)))
            {
                continue;
            }

            var destination = Renamed(file.RelativePath);
            await TakeFolderAsync(root, disc, OwnedUnit(destination), cancellationToken).ConfigureAwait(false);
            await MoveAsync(root, disc, file, file with { RelativePath = destination }, cancellationToken).ConfigureAwait(false);
            emptied.Add(file.RelativePath[..file.RelativePath.LastIndexOf('\\')]);
        }

        await RemoveEmptyFoldersAsync(root, disc, emptied, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A file of a track under its name with the given label, in its folder. A name with no room for
    /// the label and some of the title goes without it.
    /// </summary>
    private static string MarkedPath(string root, string relativePath, string suffix, string title)
    {
        var slash = relativePath.LastIndexOf('\\');
        var folder = relativePath[..slash];
        var extension = Path.GetExtension(relativePath);
        var stem = Damage.Marked(relativePath[(slash + 1)..^extension.Length], "", title);
        var room = Math.Min(SafeNames.MaxName, SafeNames.MaxPath - (root.Length + 1 + folder.Length + 1 + extension.Length));
        if (room - suffix.Length < Math.Min(stem.Length, SafeNames.MinShortened))
        {
            suffix = "";
        }

        return folder + "\\" + SafeNames.Cut(stem, Math.Max(room - suffix.Length, 0)) + suffix + extension;
    }

    // A stop between renaming a file and recording it leaves it under another label's name.
    private void PutBackStray(string root, string relativePath, string title)
    {
        var recorded = root + "\\" + relativePath;
        if (_fileSystem.FileExists(recorded))
        {
            return;
        }

        var stray = Damage.Suffixes.Append("")
            .Select(s => root + "\\" + MarkedPath(root, relativePath, s, title))
            .FirstOrDefault(p => !Same(p, recorded) && _fileSystem.FileExists(p));
        if (stray is not null)
        {
            _fileSystem.MoveFile(stray, recorded, replace: false);
        }
    }

    /// <summary>Moves one library file and records where it now is.</summary>
    private async Task MoveAsync(string root, DiscIdentity disc, LibraryFile from, LibraryFile to, CancellationToken cancellationToken)
    {
        var source = root + "\\" + from.RelativePath;
        var destination = root + "\\" + to.RelativePath;
        _fileSystem.CreateFolder(destination[..destination.LastIndexOf('\\')]);

        // A source that is gone with its destination present was moved before being recorded.
        if (_fileSystem.FileExists(source))
        {
            _fileSystem.MoveFile(source, destination, replace: true);
        }
        else if (!_fileSystem.FileExists(destination))
        {
            _diagnostics.Log(LogLevel.Warning, Component, disc, $"{from.RelativePath} is no longer in the save folder.");
            return;
        }

        await _discRecord.UpdateAsync(
            disc,
            e => e with
            {
                Parts = e.Parts.Select(p => p with
                {
                    Items = p.Items.Select(i => i.LibraryFiles.Contains(from)
                        ? i with { LibraryFiles = i.LibraryFiles.Select(f => f == from ? to : f).ToList() }
                        : i).ToList(),
                }).ToList(),
            },
            cancellationToken).ConfigureAwait(false);
    }

    // @spec LIB-052
    private async Task RemoveEmptyFoldersAsync(string root, DiscIdentity disc, IEnumerable<string> folders, CancellationToken cancellationToken)
    {
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // The first name is the tree root, which stays.
            for (var folder = start; folder.Contains('\\'); folder = folder[..folder.LastIndexOf('\\')])
            {
                var path = root + "\\" + folder;
                if (!_fileSystem.DirectoryExists(path))
                {
                    continue;
                }

                if (_fileSystem.ListFiles(path, recursive: false).Count > 0 || _fileSystem.ListFolders(path).Count > 0)
                {
                    break;
                }

                _fileSystem.DeleteFolder(path, recursive: false);
                removed.Add(folder);
            }
        }

        if (removed.Count > 0)
        {
            await _discRecord.UpdateAsync(
                disc,
                e => e with { OwnedLeafFolders = e.OwnedLeafFolders.Where(f => !removed.Contains(f)).ToList() },
                cancellationToken).ConfigureAwait(false);
        }
    }

    // @spec LIB-036, LIB-050, LIB-051, LIB-052, LIB-054
    private async Task<LibraryError?> RenameAsync(
        string root,
        DiscRecordEntry entry,
        PartKind kind,
        NamingResult result,
        List<Action> events,
        CancellationToken cancellationToken)
    {
        var disc = entry.Identity;
        var part = entry.Parts.FirstOrDefault(p => p.Kind == kind);
        if (part is null)
        {
            return null;
        }

        var moves = new List<(ItemKey Item, LibraryFile File, Target Target)>();
        foreach (var item in part.Items)
        {
            foreach (var file in item.LibraryFiles)
            {
                // Of the audio-file part, only files still under Discs lacked names.
                if ((kind == PartKind.AudioFiles && file.Tree != LibraryTree.Discs) || !Owns(entry, OwnedUnit(file.RelativePath)))
                {
                    continue;
                }

                var target = kind == PartKind.AudioTracks
                    ? TrackTarget(entry, result, item.TrackNumber!.Value, file.Tree == LibraryTree.Mp3 ? AudioFormat.Mp3 : AudioFormat.Flac)
                    : RenamedTarget(entry, result, item.DiscPath!);
                moves.Add((new ItemKey(kind, item.TrackNumber, item.DiscPath), file, target));
            }
        }

        // One album name length for the whole part, so that its files stay in one folder.
        var limit = moves
            .Select(m => m.Target.AlbumRoom(root))
            .Where(room => room >= SafeNames.MinShortened)
            .DefaultIfEmpty(SafeNames.MaxName)
            .Min();

        LibraryError? refused = null;
        var emptied = new List<string>();
        foreach (var (item, file, target) in moves)
        {
            string path;
            try
            {
                path = await ResolveAsync(root, disc, item, target, root + "\\" + file.RelativePath, events, cancellationToken, limit, file.RelativePath, renaming: true)
                    .ConfigureAwait(false);
            }
            catch (PathTooLongForLibraryException error)
            {
                _diagnostics.Log(LogLevel.Warning, Component, disc, error.Message);
                refused = new LibraryError(LibraryErrorKind.PathTooLong, error.Message);
                continue;
            }

            // Choosing the folder may have moved the file to a shorter one already.
            var current = _discRecord.Get(disc)!.Parts.First(p => p.Kind == kind).Items
                .First(i => i.TrackNumber == item.TrackNumber && Same(i.DiscPath, item.DiscPath))
                .LibraryFiles.FirstOrDefault(f => f.Tree == file.Tree) ?? file;
            var moved = new LibraryFile(target.Tree, path);
            if (current != moved)
            {
                await MoveAsync(root, disc, current, moved, cancellationToken).ConfigureAwait(false);
                emptied.Add(current.RelativePath[..current.RelativePath.LastIndexOf('\\')]);
            }
        }

        await RemoveEmptyFoldersAsync(root, disc, emptied, cancellationToken).ConfigureAwait(false);
        return refused;
    }

    private static DiscRecordEntry ChangeItem(DiscRecordEntry entry, ItemKey key, Func<IReadOnlyList<LibraryFile>, IReadOnlyList<LibraryFile>> change) =>
        entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => key.Is(p.Kind, i) ? i with { LibraryFiles = change(i.LibraryFiles) } : i).ToList(),
            }).ToList(),
        };
}
