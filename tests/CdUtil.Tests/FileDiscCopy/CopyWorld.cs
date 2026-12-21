using CdUtil.Core.Contracts;
using CdUtil.Core.FileDiscCopy;
using CdUtil.Tests.FileDiscCopy.Fakes;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>
/// Everything around one File-disc copy: a fake drive holding a file disc, the local disk, the
/// disc record, the library and the rest. <see cref="Fork"/> gives the world as an app restarted
/// at this instant would find it: the same disc, local disk and record, everything else new.
/// </summary>
public sealed class CopyWorld
{
    /// <summary>A file small enough that how it is split into read requests does not matter.</summary>
    public const int Small = 40_000;

    /// <summary>A file large enough to take several read requests (tests assume requests of at most 1 MB).</summary>
    public const int Big = 6 * 1024 * 1024;

    /// <summary>Midway-way through a <see cref="Big"/> file.</summary>
    public const long Midway = Big / 2;

    public static readonly DiscIdentity Disc = new("9f2c4e7a1b3d5f60718293a4b5c6d7e8");
    public static readonly SaveFolder Save = new(@"S:\Music", 0x5AFE0001);

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly List<FileListingEntry> _entries = new();
    private readonly List<string> _audioPaths = new();
    private readonly Dictionary<string, EmbeddedInfo> _infos = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Path, int Copies)> _corruptions = new();
    private FileDiscCopier? _copier;

    public CopyWorld()
        : this(new FakeFileSystem(), new FakeRecordStore())
    {
    }

    private CopyWorld(FakeFileSystem fileSystem, FakeRecordStore record)
    {
        Fs = fileSystem;
        Record = record;
        Clock = new FakeClock();
        Drive = new FakeDrive(Clock);
        Guard = new FakePresenceGuard();
        Library = new FakeLibrary(Fs);
        Work = new FakeWorkingFiles(Fs);
        Tags = new FakeTagReader(Fs);
        Naming = new FakeNaming();
        Events = new FakePipelineEvents();
        Diagnostics = new FakeDiagnostics();
        Fs.ReadFilter = FilterReadBack;
    }

    public FakeClock Clock { get; }
    public FakeFileSystem Fs { get; }
    public FakeDrive Drive { get; }
    public FakePresenceGuard Guard { get; }
    public FakeRecordStore Record { get; }
    public FakeLibrary Library { get; }
    public FakeWorkingFiles Work { get; }
    public FakeTagReader Tags { get; }
    public FakeNaming Naming { get; }
    public FakePipelineEvents Events { get; }
    public FakeDiagnostics Diagnostics { get; }

    /// <summary>The context of the most recent read.</summary>
    public FakeContext? Context { get; private set; }

    public FileDiscCopier Copier => _copier ??= new FileDiscCopier(
        Work, Tags, Naming, Fs, Clock, Events, Diagnostics, Record, Library);

    public string DiscFolder => Work.GetDiscFolder(Disc);

    /// <summary>Audio files on the disc, in path order.</summary>
    public IReadOnlyList<string> AudioPaths
        => _audioPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

    // ---- building the disc -------------------------------------------------------------

    public static EmbeddedInfo Tagged(
        string? title = null,
        string? album = null,
        string? artist = null,
        string? albumArtist = null,
        int? track = null,
        int? discNumber = null,
        int? discTotal = null,
        int? year = null,
        bool compilation = false,
        bool cover = false)
        => new(
            new TagFields(title, artist, albumArtist, album, track, null, discNumber, discTotal, year, compilation),
            cover,
            TimeSpan.FromMinutes(3));

    /// <summary>A file with names and nothing missing.</summary>
    public static EmbeddedInfo FullyTagged(int track = 1)
        => Tagged($"Title {track}", "The Album", "The Artist", "The Album Artist", track, year: 1999, cover: true);

    /// <summary>Adds an audio file to the disc; with no <paramref name="info"/> it carries no tags.</summary>
    public byte[] AddAudio(string path, int size = Small, EmbeddedInfo? info = null)
    {
        var content = AddFile(path, size, isStub: false);
        _audioPaths.Add(path);
        if (info != null)
        {
            _infos[path] = info;
            Tags.Register(path, content, info);
        }

        return content;
    }

    /// <summary>Adds a file that is not audio.</summary>
    public void AddOther(string path) => AddFile(path, 2_000, isStub: false);

    /// <summary>Adds a 44-byte <c>.cda</c> stub.</summary>
    public void AddStub(string path) => AddFile(path, 44, isStub: true);

    public void AddFolder(string path)
        => _entries.Add(new FileListingEntry(path, 0, string.Empty, IsFolder: true, IsStub: false));

    public byte[] Source(string path) => Drive.Files[path];

    public DiscDescription Description()
    {
        // Listed in the order added, so a test can give the listing out of path order.
        var listing = new FileListing(_entries.ToList(), 0);
        return new DiscDescription(
            new DescriptionPart<DriveDetails>(
                GatherStatus.Gathered,
                new DriveDetails(Drive.DriveKey, 'E', "ACME", "DVD-RW", "1.00"),
                null),
            new DescriptionPart<VolumeInfo>(
                GatherStatus.Gathered,
                new VolumeInfo("CDFS", "MIXDISC", 0xA1B2C3D4, 700L * 1024 * 1024),
                null),
            new DescriptionPart<TableOfContents>(GatherStatus.Absent, null, null),
            new DescriptionPart<OnDiscText>(GatherStatus.Absent, null, null),
            new DescriptionPart<FileListing>(GatherStatus.Gathered, listing, null));
    }

    // ---- the disc record ---------------------------------------------------------------

    /// <summary>
    /// Stores the disc's entry as it is when the disc is started: one audio-files part with an
    /// item per audio file, each pending unless <paramref name="stateOf"/> says otherwise.
    /// </summary>
    public void SeedRecord(Func<string, ItemState>? stateOf = null, bool verifyOn = true)
    {
        var items = AudioPaths
            .Select(path =>
            {
                var state = stateOf?.Invoke(path) ?? ItemState.Pending;
                var placed = state == ItemState.Placed;
                return new DiscItem(
                    null,
                    path,
                    state,
                    placed,
                    Array.Empty<FlaggedRegion>(),
                    placed ? new[] { OriginalLibraryFile(path) } : Array.Empty<LibraryFile>(),
                    false);
            })
            .ToList();
        var part = new DiscPart(
            PartKind.AudioFiles,
            items,
            new PartNaming(NamingStatus.LookingUp, null, Array.Empty<NamingCandidate>(), false),
            null);
        var anyOpen = items.Any(i => i.State is ItemState.Pending or ItemState.Reading);
        var anyRead = items.Any(i => i.State == ItemState.Read);
        Record.Seed(new DiscRecordEntry(
            Disc,
            Clock.Now,
            Description(),
            anyOpen ? DiscState.Reading : anyRead ? DiscState.Read : DiscState.Finished,
            verifyOn,
            false,
            new[] { part },
            Save,
            Array.Empty<string>(),
            null));
    }

    /// <summary>The library file a seeded placed item is recorded with.</summary>
    public static LibraryFile OriginalLibraryFile(string path)
        => new(LibraryTree.Discs, @"Discs\MIXDISC\" + path);

    public DiscItem Item(string path)
        => Record.Get(Disc)!.Parts
            .Single(p => p.Kind == PartKind.AudioFiles).Items
            .Single(i => string.Equals(i.DiscPath, path, StringComparison.OrdinalIgnoreCase));

    public ItemState State(string path) => Item(path).State;

    public ItemRef Ref(string path) => new(Disc, PartKind.AudioFiles, null, path);

    // ---- running -----------------------------------------------------------------------

    /// <summary>Starts a read of the files part and returns without waiting for it.</summary>
    public Task<PartReadResult> StartRead(ReadMode mode = ReadMode.Normal, CancellationToken cancellationToken = default)
    {
        Context = new FakeContext(Disc, Description(), mode, Drive, Record, Library, Guard);
        return Copier.ReadPartAsync(Context, cancellationToken);
    }

    /// <summary>Reads the files part to the end of reading. Background work is not run; see <see cref="SettleAsync"/>.</summary>
    public async Task<PartReadResult> ReadAsync(ReadMode mode = ReadMode.Normal, CancellationToken cancellationToken = default)
        => await StartRead(mode, cancellationToken).WaitAsync(Patience);

    /// <summary>Runs queued background work (placement) until nothing more happens.</summary>
    public Task SettleAsync() => Work.SettleAsync();

    public async Task<PartReadResult> ReadAndSettleAsync(ReadMode mode = ReadMode.Normal)
    {
        var result = await ReadAsync(mode);
        await SettleAsync();
        return result;
    }

    /// <summary>Runs background work, moving the clock on between rounds so that any timed retry falls due.</summary>
    public async Task DrainAsync()
    {
        for (var round = 0; round < 5; round++)
        {
            await SettleAsync();
            Clock.Advance(TimeSpan.FromMinutes(1));
            await LetRunAsync();
        }

        await SettleAsync();
    }

    /// <summary>Lets already-started asynchronous work run, without any real waiting.</summary>
    public static async Task LetRunAsync()
    {
        for (var i = 0; i < 20; i++)
        {
            await Task.Yield();
        }
    }

    /// <summary>
    /// The world an app started at this instant would find: the same disc in the drive, the local
    /// disk and the disc record exactly as they are now, and everything else new.
    /// </summary>
    public CopyWorld Fork()
    {
        var next = new CopyWorld(Fs.Snapshot(), Record.Snapshot());
        next._entries.AddRange(_entries);
        next._audioPaths.AddRange(_audioPaths);
        foreach (var (path, content) in Drive.Files)
        {
            next.Drive.Files[path] = content;
        }

        foreach (var (path, info) in _infos)
        {
            next._infos[path] = info;
            next.Tags.Register(path, Drive.Files[path], info);
        }

        return next;
    }

    // ---- looking at the local disk -----------------------------------------------------

    /// <summary>True when the disc's working folder holds a file with exactly this disc file's bytes.</summary>
    public bool WorkingFolderHoldsCopyOf(string path)
    {
        var source = Source(path);
        return Fs.FilesUnder(DiscFolder).Any(f => f.Content.AsSpan().SequenceEqual(source));
    }

    /// <summary>True when the disc's working folder holds a file that begins as this disc file does (whole or partial).</summary>
    public bool WorkingFolderHoldsAnyPartOf(string path)
    {
        var start = Source(path).AsSpan(0, 64).ToArray();
        return Fs.FilesUnder(DiscFolder)
            .Any(f => f.Content.Length >= 64 && f.Content.AsSpan(0, 64).SequenceEqual(start));
    }

    /// <summary>
    /// Makes the working file of this disc file read back wrong for its first
    /// <paramref name="copies"/> copies (a copy is counted each time the file is read from byte 0).
    /// </summary>
    public void CorruptReadBack(string path, int copies) => _corruptions.Add((path, copies));

    private byte[] FilterReadBack(string path, byte[] onDisk)
    {
        if (!FakeFileSystem.IsUnder(path, DiscFolder))
        {
            return onDisk;
        }

        foreach (var (discPath, copies) in _corruptions)
        {
            if (Drive.CopiesStarted(discPath) <= copies && onDisk.AsSpan().SequenceEqual(Source(discPath)))
            {
                var wrong = (byte[])onDisk.Clone();
                wrong[wrong.Length / 2] ^= 0xFF;
                return wrong;
            }
        }

        return onDisk;
    }

    private byte[] AddFile(string path, int size, bool isStub)
    {
        var content = new byte[size];
        new Random(1000 + _entries.Count).NextBytes(content);
        Drive.Files[path] = content;
        _entries.Add(new FileListingEntry(path, size, Path.GetExtension(path).ToLowerInvariant(), IsFolder: false, IsStub: isStub));
        return content;
    }
}
