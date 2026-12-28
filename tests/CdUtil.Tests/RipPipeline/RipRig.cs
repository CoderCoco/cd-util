using System.Diagnostics;
using CdUtil.Core.Contracts;
using CdUtil.Core.RipPipeline;
using CdUtil.Tests.RipPipeline.Fakes;

namespace CdUtil.Tests.RipPipeline;

/// <summary>The real rip pipeline and working files wired to fakes.</summary>
public sealed class RipRig
{
    public const int Chunk = 26;
    public const int Sector = ScriptedDrive.SectorSize;
    public static readonly DiscIdentity Disc = new("disc-abc");
    public static readonly SaveFolder Save = new(@"E:\Music", 0xABCD);
    public static readonly string DiscFolder = FakeSystemInfo.Data + @"\work\" + Disc.Value;

    public Timeline Timeline { get; } = new();
    public FakeClock Clock { get; } = new();
    public InMemoryFileSystem Fs { get; }
    public ScriptedDrive Drive { get; }
    public FakeDiscRecordStore Record { get; }
    public FakeLibrary Library { get; }
    public FakeNaming Naming { get; }
    public FakeMp3Encoder Mp3 { get; } = new();
    public FakeFlacEncoder Flac { get; } = new();
    public RecordingEvents Events { get; }
    public FakePresenceGuard Guard { get; }

    /// <summary>The output formats of the records this rig writes.</summary>
    public OutputFormats Formats { get; set; } = OutputFormats.Both;
    public FakeSystemInfo System { get; } = new();

    /// <summary>Whether the records this rig writes compare with other rips.</summary>
    public bool Compare { get; set; }

    /// <summary>What runs heavy work; null runs it as it comes.</summary>
    public IHeavyWork? Heavy { get; set; }

    public FakeRipCheck RipCheck { get; } = new();

    private FakeDiscRepair? _repair;

    public FakeDiscRepair Repair => _repair ??= new FakeDiscRepair(() => Drive.Reads.Count);

    private WorkingFiles? _working;
    private AudioRipPipeline? _pipeline;

    public RipRig() : this(null, null) { }

    private RipRig(InMemoryFileSystem? fs, FakeDiscRecordStore? record)
    {
        Fs = fs?.Clone(Timeline, Clock) ?? new InMemoryFileSystem(Timeline, Clock);
        if (fs is null) Fs.CreateFolder(FakeSystemInfo.Data);
        Drive = new ScriptedDrive(Clock, Timeline);
        Record = record?.Clone(Timeline) ?? new FakeDiscRecordStore(Timeline);
        Library = new FakeLibrary(Fs, Timeline);
        Naming = new FakeNaming(Library);
        Events = new RecordingEvents(Timeline);
        Guard = new FakePresenceGuard(Timeline);
    }

    public WorkingFiles Working => _working ??= new WorkingFiles(Fs, System, () => Record, Events, Clock, new SilentDiagnostics());

    public SilentDiagnostics Diagnostics { get; } = new();

    public AudioRipPipeline Pipeline => _pipeline ??= new AudioRipPipeline(
        Working, Record, Library, Naming, Mp3, Flac, Fs, Clock, System, Events, Diagnostics, RipCheck, Repair)
        {
            AsksToClean = AsksToClean,
            DriveRetryLimit = DriveRetries is { } retries ? _ => Task.FromResult<int?>(retries) : null,
            RepairOnCard = RepairOnCard is { } onCard ? _ => Task.FromResult(onCard()) : null,
            Guesser = Guesser ?? BestGuess.Fill,
            AiGuesser = AiGuesser ?? BestGuess.Fill,
            LearnSteps = LearnSteps,
            Heavy = Heavy,
        };

    /// <summary>What works out AI guesses; the real one where none is given.</summary>
    internal Action<short[], int, int, double, SoundModel?>? AiGuesser { get; set; }

    /// <summary>How many steps learning a disc's sound takes; few, to be quick.</summary>
    public int LearnSteps { get; set; } = 20;

    /// <summary>What works out best guesses; the real one where none is given.</summary>
    public Action<short[], int, int, double>? Guesser { get; set; }

    public bool AsksToClean { get; set; }

    /// <summary>Whether the settings allow the graphics card for repairs, asked at each try; null when nothing says.</summary>
    public Func<bool>? RepairOnCard { get; set; }

    /// <summary>The retry limit the settings name; null leaves the drive alone.</summary>
    public int? DriveRetries { get; set; }

    /// <summary>What a restarted app would find: the same files and disc record, a fresh everything else.</summary>
    public RipRig Restart()
    {
        var next = new RipRig(Fs, Record);
        next.Drive.Tracks.AddRange(Drive.Tracks);
        return next;
    }

    // ---- the disc ----

    /// <summary>Puts a disc with audio tracks of these lengths in the drive, without a record.</summary>
    public RipRig Tracks(params int[] lengths)
    {
        var start = 0;
        for (var i = 0; i < lengths.Length; i++)
        {
            Drive.Tracks.Add(new TocTrack(i + 1, 1, TrackType.Audio, start, lengths[i]));
            start += lengths[i];
        }
        return this;
    }

    /// <summary>Puts the disc in the drive and records it as just started.</summary>
    public RipRig Insert(bool verify, params int[] lengths)
    {
        Tracks(lengths);
        PutRecord(verify, Drive.Tracks.Select(t => Item(t.Number, ItemState.Pending)).ToArray());
        return this;
    }

    public static DiscItem Item(int track, ItemState state, params FlaggedRegion[] regions)
    {
        var files = state == ItemState.Placed
            ? new[]
            {
                new LibraryFile(LibraryTree.Mp3, FakeLibrary.PathFor(track, AudioFormat.Mp3)),
                new LibraryFile(LibraryTree.Flac, FakeLibrary.PathFor(track, AudioFormat.Flac)),
            }
            : Array.Empty<LibraryFile>();
        return new DiscItem(track, null, state, state == ItemState.Placed && regions.Length == 0, regions, files, false);
    }

    public void PutRecord(bool verify, params DiscItem[] items) => PutRecord(Disc, verify, items);

    public void PutRecord(DiscIdentity disc, bool verify, params DiscItem[] items)
    {
        var part = new DiscPart(PartKind.AudioTracks, items, new PartNaming(NamingStatus.LookingUp, null, Array.Empty<NamingCandidate>(), false), null);
        Record.Put(new DiscRecordEntry(disc, Clock.Now, FakeContext.Describe(Drive), DiscState.Reading, verify, false,
            new[] { part }, Save, Array.Empty<string>(), null, OutputFormats: Formats, CompareOn: Compare));
    }

    public DiscItem ItemOf(int track) => Record.Get(Disc)!.Parts[0].Items.Single(i => i.TrackNumber == track);

    public IReadOnlyList<FlaggedRegion> Regions(int track) => ItemOf(track).FlaggedRegions;

    // ---- running ----

    public FakeContext Context(ReadMode mode = ReadMode.Normal) => new(Disc, mode, Drive, Record, Library, Guard);

    public Task<PartReadResult> Read(FakeContext? context = null, CancellationToken cancellationToken = default)
        => Pipeline.ReadPartAsync(context ?? Context(), cancellationToken);

    /// <summary>Reads the disc and waits until every track is in a final state.</summary>
    public async Task<PartReadResult> ReadToEnd(FakeContext? context = null)
    {
        context ??= Context();
        var result = await Finish(Read(context));
        await Until(() => context.PartCompleteReports > 0, "part complete");
        return result;
    }

    /// <summary>Waits for a task, moving the fake clock if the task is waiting on it.</summary>
    public async Task<T> Finish<T>(Task<T> task)
    {
        await Until(() => task.IsCompleted, "the task to complete");
        return await task;
    }

    public async Task Finish(Task task)
    {
        await Until(() => task.IsCompleted, "the task to complete");
        await task;
    }

    /// <summary>The real-time limit only guards against a hang; it is never waited out by a passing test.</summary>
    public async Task Until(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        for (var i = 1; !condition(); i++)
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(20)) Assert.Fail("Timed out waiting for " + what);
            await Task.Delay(1);
            if (i % 10 == 0) Clock.Advance(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Gives background work and clock waiters a chance to run, before asserting something did not happen.</summary>
    public async Task Settle()
    {
        for (var i = 0; i < 30; i++)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1);
        }
    }

    // ---- looking ----

    public static string Pcm(int track) => $@"{DiscFolder}\track{track:00}.pcm";
    public static string State(int track) => $@"{DiscFolder}\track{track:00}.state";

    /// <summary>The audio that ended up in a track's FLAC file.</summary>
    public byte[] Audio(int track) => FakeFlacEncoder.Payload(Library.Files[(track, AudioFormat.Flac)]);

    /// <summary>The disc's true audio from a sector, with silence in place of the given sectors.</summary>
    public static byte[] Truth(int start, int length, params int[] silenced)
    {
        var all = new byte[length * Sector];
        for (var i = 0; i < length; i++)
            if (!silenced.Contains(start + i))
                ScriptedDrive.SectorBytes(start + i).CopyTo(all, i * Sector);
        return all;
    }

    public static byte[] SectorOf(byte[] audio, int index) => audio.AsSpan(index * Sector, Sector).ToArray();

    public IReadOnlyList<AudioRead> ReadsCovering(int sector) => Drive.Reads.Where(r => r.Covers(sector)).ToList();
}
