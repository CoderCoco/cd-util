using System.Runtime.ExceptionServices;
using CdUtil.Core.Contracts;
using CdUtil.Core.Session;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

/// <summary>
/// Wires Session to fakes of everything it uses and lets a test script what happens: media
/// arrives, reading ends, a lookup answers, time passes. Everything Session does in response
/// has run by the time each scripting call returns; nothing waits in real time.
/// </summary>
internal sealed class SessionHarness
{
    public const char DriveLetter = 'E';
    public const string SavePath = @"D:\Music";
    public const uint SaveSerial = 0xD00D;

    public static readonly DriveKey DriveK = new("DRV-1");
    public static readonly SaveFolder Save = new(SavePath, SaveSerial);

    private readonly PumpingContext _context = new();
    private readonly List<Task> _stillRunning = new();

    /// <summary>
    /// Valid remembered settings, one attached drive with no disc in it, and a reachable save
    /// folder; nothing has been started.
    /// </summary>
    public SessionHarness()
    {
        Handlers = new FakeDiscHandlers(Log);
        Records = new FakeDiscRecordStore(Log);
        Library = new FakeLibrary(Log);
        Naming = new FakeNaming(Log);
        Rip = new FakeRipPipeline(Log);
        Copy = new FakeFileDiscCopy(Log);
        Library.WaitingFiles = disc => Records.Get(disc)?.Parts.Sum(p => p.Items.Count(i => i.State == ItemState.Read)) ?? 0;

        Drives.Drives.Add(FakeOpticalDrives.Info(DriveK, DriveLetter));
        Files.AddVolume('C', 0xC0FFEE, "Windows");
        Files.AddVolume('D', SaveSerial, "MUSIC");
        Files.AddFolder(SavePath);
        Settings.Current = new AppSettings(DriveK, DriveLetter, Save, true, true);

        Naming.OnAnswered = (disc, part, artist, album) =>
        {
            Records.Mutate(disc, e => e.Naming(part, Names.ByPerson(artist, album)));
            Naming.RaiseNamingChanged(disc, part, NamingStatus.ByPerson);
        };

        Session = NewSession();
    }

    /// <summary>Calls made to the fakes whose order matters, in the order made.</summary>
    public List<string> Log { get; } = new();

    public FakeOpticalDrives Drives { get; } = new();
    public FakeDiscHandlers Handlers { get; }
    public FakeDiscRecordStore Records { get; }
    public FakeLibrary Library { get; }
    public FakeNaming Naming { get; }
    public FakeRipPipeline Rip { get; }
    public FakeFileDiscCopy Copy { get; }
    public FakeWorkingFiles Working { get; } = new();
    public FakeDiagnostics Diagnostics { get; } = new();
    public FakeSettingsStore Settings { get; } = new();
    public FakeClock Clock { get; } = new();
    public FakeFileSystem Files { get; } = new();
    public FakeSleepBlocker Sleep { get; } = new();
    public FakeSingleInstance SingleInstance { get; } = new();
    public FakeSessionEvents Events { get; private set; } = new();

    public DiscSession Session { get; private set; }

    public FakeDataUpgrade Upgrade { get; } = new();

    /// <summary>The selected drive.</summary>
    public FakeOpticalDrive Drive => Drives.Drive(DriveK);

    public SessionView View => Session.View;

    /// <summary>
    /// Every line of words the main view shows about the current state and its discs: the status
    /// line, the save-drive message, the Now view's name and messages, and the names of the
    /// Finishing and Finished entries.
    /// </summary>
    public IReadOnlyList<string> Shown
    {
        get
        {
            var view = View;
            var lines = new List<string?> { view.Status.Text, view.SaveDriveMessage?.Text, view.Now?.Name };
            lines.AddRange(view.Now?.Messages ?? Array.Empty<string>());
            lines.AddRange(view.Finishing.Select(f => f.Name));
            lines.AddRange(view.Finished.Select(f => f.Name));
            return lines.Where(l => l is not null).Select(l => l!).ToList();
        }
    }

    public IReadOnlyList<DiscAction> OfferedActions => View.Now?.Actions ?? Array.Empty<DiscAction>();

    /// <summary>A harness whose Session has started with valid settings and an empty drive.</summary>
    public static SessionHarness Started() => new SessionHarness().Start();

    /// <summary>A harness whose Session has started and is reading <paramref name="disc"/>, newly inserted.</summary>
    public static SessionHarness Reading(TestDisc disc)
    {
        var h = Started();
        h.Insert(disc);
        return h;
    }

    // ---- arranging before start ----

    public SessionHarness FirstRun()
    {
        Settings.Current = null;
        return this;
    }

    /// <summary>The save folder's volume is not attached.</summary>
    public SessionHarness SaveFolderGone()
    {
        Library.Unreachable.Add(Save);
        Files.RemoveVolume(SavePath[0]);
        return this;
    }

    public SessionHarness Start()
    {
        Act((Func<Task>)(() => Session.StartAsync(Events, CancellationToken.None)));
        return this;
    }

    /// <summary>The app is started again over everything the earlier run left behind.</summary>
    public SessionHarness Restart()
    {
        Session = NewSession();
        Events = new FakeSessionEvents();
        return Start();
    }

    // ---- running Session's own members ----

    /// <summary>
    /// Makes a request of Session and runs everything that follows from it. The request need not
    /// have completed when this returns (it may be waiting on something the test has yet to
    /// script); an exception from it, now or later, fails the test.
    /// </summary>
    public Task Act(Func<Task> request)
    {
        Task? task = null;
        In(() => task = request());
        if (task!.IsFaulted)
        {
            ExceptionDispatchInfo.Capture(task.Exception!.InnerException!).Throw();
        }

        if (!task.IsCompleted)
        {
            _stillRunning.Add(task);
        }

        return task;
    }

    /// <summary>Makes a request of Session that must answer at once.</summary>
    public T Act<T>(Func<Task<T>> request)
    {
        var task = (Task<T>)Act((Func<Task>)(() => request()));
        if (!task.IsCompleted)
        {
            throw new InvalidOperationException("The request did not complete.");
        }

        return task.GetAwaiter().GetResult();
    }

    public void Act(Action request) => In(request);

    /// <summary>
    /// Makes a request Session is expected to turn down. Session may turn it down by ignoring it
    /// or by throwing <see cref="InvalidOperationException"/>; either is accepted here, and the
    /// test asserts on what did not happen.
    /// </summary>
    public void ActExpectingRefusal(Func<Task> request)
    {
        try
        {
            Act(request);
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>Reports a pipeline milestone to Session.</summary>
    public void Pipeline(Action<IPipelineEvents> report) => In(() => report(Session));

    // ---- scripting the world ----

    /// <summary>Time passes; every wait that falls due is completed in order.</summary>
    public void Advance(TimeSpan duration)
    {
        var target = Clock.Now + duration;
        In(() =>
        {
            while (Clock.CompleteNextDue(target))
            {
                _context.Drain();
            }

            Clock.Now = target;
        });
    }

    /// <summary>Puts a disc in the selected drive without the drive announcing it (as when it was there already).</summary>
    public void PlaceInDrive(TestDisc disc)
    {
        if (disc.Identity is { } id && disc.Parts.Count > 0)
        {
            Records.PartsWhenCreated[id] = disc.Parts;
        }

        Handlers.InDrive = disc.Arrived;
        Drives.SetMedia(DriveK, true);
    }

    /// <summary>Media arrives in the selected drive.</summary>
    public void Insert(TestDisc disc)
    {
        PlaceInDrive(disc);
        In(() => Drives.RaiseMediaArrived(DriveK, DriveLetter));
    }

    /// <summary>The disc is taken out of the selected drive.</summary>
    public void TakeOut()
    {
        Handlers.InDrive = null;
        Drives.SetMedia(DriveK, false);
        In(() => Drives.RaiseMediaRemoved(DriveK, DriveLetter));
    }

    /// <summary>The selected drive stops being attached.</summary>
    public void LoseDrive()
    {
        Drives.Remove(DriveK);
        In(() => Drives.RaiseDriveLost(DriveK, DriveLetter));
    }

    /// <summary>Another component changes a disc's entry.</summary>
    public void Change(TestDisc disc, Func<DiscRecordEntry, DiscRecordEntry> change) => Records.Mutate(disc.Id, change);

    /// <summary>Naming records a part's naming and reports the change.</summary>
    public void NamingBecomes(TestDisc disc, PartKind part, PartNaming naming)
    {
        Records.Mutate(disc.Id, e => e.Naming(part, naming));
        In(() => Naming.RaiseNamingChanged(disc.Id, part, naming.Status));
    }

    /// <summary>Naming names every part of the disc confidently.</summary>
    public void Named(TestDisc disc, string artist = "Blur", string album = "Parklife")
    {
        foreach (var part in disc.Parts)
        {
            NamingBecomes(disc, part.Kind, Names.Confident(artist, album));
        }
    }

    /// <summary>The running reading of the disc ends as the handlers report it.</summary>
    public void EndReading(TestDisc disc, DiscReadEnd end, string? problemReason = null) =>
        In(() => Handlers.End(disc.Id, end, problemReason));

    /// <summary>Every item still to be read is read, and reading completes.</summary>
    public void ReadToEnd(TestDisc disc)
    {
        Records.Mutate(disc.Id, e => e.Move(ItemState.Pending, ItemState.Read).Move(ItemState.Reading, ItemState.Read));
        EndReading(disc, DiscReadEnd.ReadingComplete);
    }

    /// <summary>Every item read is placed (the first <paramref name="failed"/> of them fail instead), and the disc completes.</summary>
    public void CompleteDisc(TestDisc disc, int failed = 0)
    {
        Records.Mutate(disc.Id, e =>
        {
            var left = failed;
            return e with
            {
                Parts = e.Parts.Select(p => p with
                {
                    Items = p.Items.Select(i =>
                    {
                        if (i.State != ItemState.Read)
                        {
                            return i;
                        }

                        if (left > 0)
                        {
                            left--;
                            return i with { State = ItemState.Failed };
                        }

                        return i;
                    }).ToList(),
                }).ToList(),
            };
        });
        Records.Mutate(disc.Id, e => e.Move(ItemState.Read, ItemState.Placed));
        In(() => Handlers.RaiseDiscComplete(disc.Id));
    }

    /// <summary>Raises an event of one of the fakes and runs everything that follows from it.</summary>
    public void Raise(Action raise) => In(raise);

    public CdUtil.Tests.HeavyWork.Fakes.FakeHeavyWork Heavy { get; } = new();

    private DiscSession NewSession() =>
        new(Drives, Handlers, Records, Library, Naming, Rip, Copy, Working, Diagnostics, Settings, Clock, Files, Sleep, SingleInstance, Upgrade) { Heavy = Heavy };

    private void In(Action action)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_context);
        try
        {
            action();
            _context.Drain();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        foreach (var task in _stillRunning.ToList())
        {
            if (task.IsCompleted)
            {
                _stillRunning.Remove(task);
            }

            if (task.IsFaulted)
            {
                ExceptionDispatchInfo.Capture(task.Exception!.InnerException!).Throw();
            }
        }
    }
}
