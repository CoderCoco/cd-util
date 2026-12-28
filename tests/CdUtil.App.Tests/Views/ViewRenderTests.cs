using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CdUtil.App.Shell;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>
/// Every view loads and paints something, light and dark, over a hand-built view. Set
/// CDUTIL_RENDER_DIR to also write what was painted as PNG files.
/// </summary>
// The appearance is one setting for the whole process, and these classes set it or check colours that follow it.
[Collection("Appearance")]
public partial class ViewRenderTests
{
    /// <summary>Answers View and Question as told; everything else does nothing.</summary>
    public class Fake : DispatchProxy
    {
        public Dictionary<string, object?> Answers { get; } = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            Answers.TryGetValue(method!.Name, out var answer)
                ? answer is Func<object?[], object?> answering ? answering(args!) : answer
                : method.ReturnType.IsValueType && method.ReturnType != typeof(void)
                    ? Activator.CreateInstance(method.ReturnType)
                    : null;
    }

    private static T Make<T>(params (string Method, object? Answer)[] answers) where T : class
    {
        var fake = DispatchProxy.Create<T, Fake>();
        foreach (var (method, answer) in answers)
        {
            ((Fake)(object)fake).Answers[method] = answer;
        }

        return fake;
    }

    private static readonly DiscIdentity Disc = new("disc");
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 14, 30, 5, TimeSpan.Zero);

    private static SessionView MidRead(bool finished = false)
    {
        string[] titles =
        {
            "Speak to Me", "Breathe (In the Air)", "On the Run", "Time", "The Great Gig in the Sky", "Money",
            "Us and Them", "Any Colour You Like", "Brain Damage", "Eclipse", "A track with a title long enough to wrap onto a second line of the list", "Hidden track",
        };
        var states = new[]
        {
            ItemDisplayState.PlacedChecked, ItemDisplayState.PlacedChecked, ItemDisplayState.PlacedNotChecked,
            ItemDisplayState.Flagged, ItemDisplayState.Unreadable, ItemDisplayState.Encoding, ItemDisplayState.Reading,
        };
        var items = titles.Select((title, i) => new ItemView(
            PartKind.AudioTracks, i + 1, title,
            i < states.Length ? states[i] : ItemDisplayState.NotStarted,
            i == 6 ? 60 : null,
            i == 3 ? new[] { new FlaggedRegion(FlaggedRegionKind.Disagreement, 75 * 151, 75, false) } : Array.Empty<FlaggedRegion>()))
            .ToArray();
        var segments = Enumerable.Range(0, 12).Select(i => new RingSegment(
            100, i < 6 ? 1 : i == 6 ? 0.6 : 0,
            i == 3 ? new[] { new RingMark(0.4, 0.1, RingMarkKind.Voted) }
                : i == 1 ? new[] { new RingMark(0.5, 0.1, RingMarkKind.MatchedOnReread) }
                : i == 2 ? new[] { new RingMark(0.2, 0.4, RingMarkKind.ThreeReads) }
                : i == 0 ? new[] { new RingMark(0.3, 0.2, RingMarkKind.HardToReadPending) } : Array.Empty<RingMark>(),
            i == 4)).ToArray();
        var now = new NowView(
            Disc, "Pink Floyd – The Dark Side of the Moon", items,
            new[] { "Already ripped on 3 December 2026." },
            finished ? new[] { DiscAction.TryThoseAgain, DiscAction.StartOver } : new[] { DiscAction.StartOver },
            new ReadSpeed(8.2, 24, SlowReadReason.SlowedAfterReadProblem, 40),
            new DiscRing(segments, 52, 5, 12),
            Step: new CurrentStep(StepKind.Retrying, 7, 75 * 151 + 26, 4, 9, Now.AddSeconds(-23), Now));
        var activities = new[]
        {
            new TimedActivity(Now, new Activity(ActivityKind.PassStarted, 7, Pass: ReadPass.First)),
            new TimedActivity(Now.AddSeconds(-20), new Activity(ActivityKind.TrackRead, 6, Formats: OutputFormats.Both)),
            new TimedActivity(Now.AddSeconds(-70), new Activity(ActivityKind.DisagreementRecorded, 4, PositionSectors: 75 * 151, VotedReads: 10)),
        };
        return new SessionView(
            null,
            new StatusLine("Reading track 7 of 12", StatusTone.Working, null),
            new SaveDriveMessage(SaveDriveCondition.Disconnected, "The save drive is not connected. Reading carries on."),
            new OpticalDriveInfo(new DriveDetails(new DriveKey("k"), 'E', "HL-DT-ST", "BD-RE BU40N", "1.0"), true),
            new SaveFolder(@"D:\Music\Ripped", 1),
            new SaveFolderSpace(true, "Data", 250L << 30, 410),
            now,
            Array.Empty<FinishingEntry>(),
            new[] { new NeedsNameEntry(Disc, PartKind.AudioTracks, 11, TimeSpan.FromMinutes(47), Now, new SuggestedText(null, null)) },
            Array.Empty<UnfinishedEntry>(),
            new[] { new ProblemView(Disc, Now, "Track 5 could not be read.", "r.txt", true) },
            new[] { new FinishedEntry(Disc, "Miles Davis – Kind of Blue", Now, items.Take(3).ToArray()) },
            null, true, true, true, OutputFormats.Both, activities);
    }

    /// <summary>A badly damaged disc and one ripped before rip figures were kept.</summary>
    private static SessionView DamagedFinished()
    {
        var view = MidRead();
        // The counted kinds: a spot awaiting its check is in no count, and nor is a rebuilt place.
        var kinds = Enum.GetValues<RingMarkKind>()
            .Where(k => k is not (RingMarkKind.HardToReadPending or RingMarkKind.Rebuilt) && k < RingMarkKind.Rated2).ToArray();
        var spots = Enumerable.Range(0, 30)
            .Select(i => new TrackSpot(kinds[i % kinds.Length], 75 * (151 + 7 * i), 75)).ToArray();
        var items = view.Now!.Items.Take(5)
            .Select((item, i) => item with
            {
                State = ItemDisplayState.PlacedChecked,
                FlaggedRegions = Array.Empty<FlaggedRegion>(),
                Spots = i == 1 ? spots : i == 3 ? spots.Take(2).ToArray() : Array.Empty<TrackSpot>(),
            })
            .ToArray();
        var ring = new DiscRing(
            Enumerable.Range(0, 5).Select(i => new RingSegment(
                100, 1,
                i == 1 ? kinds.Select((k, n) => new RingMark(0.05 + 0.18 * n, 0.1, k)).ToArray()
                    : i == 3 ? new[] { new RingMark(0.3, 0.2, RingMarkKind.Voted) } : Array.Empty<RingMark>(),
                false)).ToArray(),
            100, 5, 5);
        var damaged = new FinishedEntry(
            Disc, "Pink Floyd – The Dark Side of the Moon", Now, items, ring,
            new FinishedFigures(new TimeSpan(1, 2, 3), TimeSpan.FromSeconds(1500), 412, 2, 7.42),
            OutputFormats.Both, 58L << 20, 214L << 20);
        var old = new FinishedEntry(
            new DiscIdentity("older"), "Miles Davis – Kind of Blue", Now, items.Take(1).ToArray(),
            ring with { Segments = ring.Segments.Take(1).ToArray() });
        return view with { Finished = new[] { damaged, old } };
    }

    private static WindowViewModel Model(SessionView view, ISpeechToText? speech = null)
    {
        var model = new WindowViewModel(
            Make<ISession>(("get_View", view)), speech ?? Make<ISpeechToText>(("get_IsAvailable", true)),
            Make<IDiagnostics>(), Make<IWindowShell>(), Make<IAudioPlayer>());
        model.ViewChanged();
        return model;
    }

    private static FrameworkElement Main(MainList? open = null, bool settings = false, bool buttons = false, bool asking = false)
    {
        var root = Model(MidRead(buttons));
        if (open is { } list)
        {
            root.Main.OpenList(list);
        }

        if (asking)
        {
            root.Main.AskStartOver();
        }

        var panel = new MainPanel { DataContext = root.Main };
        if (settings)
        {
            ((System.Windows.Controls.Primitives.ToggleButton)panel.FindName("SettingsButton")).IsChecked = true;
        }

        return panel;
    }

    private static SessionView Full()
    {
        var view = MidRead();
        var regions = Enumerable.Range(1, 7)
            .Select(i => new FlaggedRegion(FlaggedRegionKind.Disagreement, 75 * 31 * i, 75, false)).ToArray();
        var items = view.Now!.Items.ToArray();
        items[3] = items[3] with { FlaggedRegions = regions, CanReadAgain = true };
        // The chart is drawn against the present moment.
        var present = DateTimeOffset.Now;
        var samples = Enumerable.Range(0, 280).Where(i => i is < 180 or > 200).Select(i => new SpeedSample(
            present.AddSeconds(-280 + i),
            i > 256 ? 0 : i is > 90 and < 130 or > 230 and < 245 ? 3 + i % 4 : 17 + 5 * Math.Sin(i / 17.0) + i % 3 * 0.6,
            i is > 90 and < 130 or > 230 and < 245)).ToArray();
        return view with
        {
            SaveDriveMessage = null,
            Now = view.Now with
            {
                Items = items,
                Figures = new DiscFigures(
                    TimeSpan.FromSeconds(754), TimeSpan.FromSeconds(530), 3, 7, 24, TimeSpan.FromSeconds(190),
                    OutputFormats.Both, 58L << 20, 214L << 20, 4, 1, 1, 150_000, 2, new SpotCounts(3, 2, 1, 1, 0), 412L << 20, 702L << 20),
                Speeds = new SpeedHistory(samples, 24, present),
            },
            Run = new RunTotals(3, TimeSpan.FromMinutes(83)),
        };
    }

    private static FrameworkElement Wide(bool selected = false)
    {
        var root = Model(Full());
        if (selected)
        {
            root.Main.SelectedItem = root.Main.Items[3];
        }

        return new MainPanel { DataContext = root.Main };
    }

    // @spec UI-262
    [Fact]
    public void The_close_matches_are_asked_about_above_the_tracks()
    {
        Exception? failure = null;
        var shown = new List<string>();
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                foreach (var dark in new[] { false, true })
                {
                    AppTheme.Dark = dark;
                    var view = MidRead();
                    var offering = view with
                    {
                        SaveDriveMessage = null,
                        Now = view.Now! with
                        {
                            Name = "Disc not named yet",
                            Messages = Array.Empty<string>(),
                            Items = view.Now.Items.Select(i => i with { Title = $"Track {i.TrackNumber}" }).ToArray(),
                            NameChoices = new[]
                            {
                                new NamingCandidate("a", "The Oak Ridge Boys", "American Dreams", 1989, 10),
                                new NamingCandidate("b", "The Oak Ridge Boys", "American Made", 1983, 10),
                                new NamingCandidate("c", "Various Artists", "Country Gold, Volume 2", null, 10),
                            },
                        },
                    };
                    var panel = new MainPanel { DataContext = Model(offering).Main };
                    Assert.True(Paint($"pick-a-name-{(dark ? "dark" : "light")}", panel, 604, 681));
                    shown = Tree(panel).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Contains("Which album is this?", shown);
        Assert.Contains("The Oak Ridge Boys – American Dreams (1989)", shown);
    }

    private static FrameworkElement Setup()
    {
        var drive = new OpticalDriveInfo(new DriveDetails(new DriveKey("k"), 'E', "HL-DT-ST", "BD-RE BU40N", "1.0"), true);
        var other = new OpticalDriveInfo(new DriveDetails(new DriveKey("j"), 'F', "ASUS", "DRW-24B1ST", "1.0"), false);
        var view = MidRead() with
        {
            Setup = new SetupView(
                new[] { drive, other }, drive.Details.DriveKey, @"D:\Music\Ripped", null, null,
                new SaveFolderSpace(true, "Data", 250L << 30, 410), true, true),
        };
        return new SetupPanel { DataContext = Model(view).Setup };
    }

    /// <summary>A window's content with the window's look, without putting a window on screen.</summary>
    private static FrameworkElement Unwindowed(Window window)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        var host = new Border
        {
            Resources = window.Resources,
            Background = window.Background,
            DataContext = window.DataContext,
            Child = content,
        };
        TextElement.SetForeground(host, window.Foreground);
        TextElement.SetFontFamily(host, window.FontFamily);
        TextElement.SetFontSize(host, window.FontSize);
        return host;
    }

    private static FrameworkElement Naming()
    {
        var root = Model(MidRead());
        root.OpenNamingQuestion(new NamingQuestion(
            Disc, PartKind.AudioTracks, true, NamingQuestionOrigin.DiscJustCameOut, Now, 11, TimeSpan.FromMinutes(47),
            false,
            new[]
            {
                new NamingCandidate("1", "Pink Floyd", "The Dark Side of the Moon", 1973, 10),
                new NamingCandidate("2", "Pink Floyd", "The Dark Side of the Moon (Remastered)", 2011, 10),
            },
            "The Dark Side", "Pink Floyd"));
        var model = root.NamingQuestion!;
        model.SelectedMatch = model.Matches[0];
        return Unwindowed(new NamingQuestionWindow(model));
    }

    /// <summary>The naming question in one of the states a search or a listen puts it in.</summary>
    private static FrameworkElement NamingWhile(string state)
    {
        var candidates = new[] { new NamingCandidate("1", "Massive Attack", "Mezzanine", 1998, 11) };
        Func<object?[], object?> search = args =>
        {
            switch (state)
            {
                case "searching":
                    return new TaskCompletionSource<TextSearchResult>().Task;
                case "trying-again":
                    ((IProgress<LookupAttempt>)args[3]!).Report(new LookupAttempt(2, 4));
                    return new TaskCompletionSource<TextSearchResult>().Task;
                case "search-failed":
                    return Task.FromResult(new TextSearchResult(
                        false, Array.Empty<NamingCandidate>(), new LookupFailure(LookupFailureCause.SiteError, 503)));
                default:
                    return Task.FromResult(new TextSearchResult(true, candidates, Exchanged: true));
            }
        };
        Func<object?[], object?> listen = args =>
        {
            ((IProgress<ListenStage>)args[1]!).Report(ListenStage.Recording);
            return new TaskCompletionSource<ListenResult>().Task;
        };
        var speech = state == "no-microphone"
            ? Make<ISpeechToText>(("get_IsMicrophoneMissing", true))
            : Make<ISpeechToText>(("get_IsAvailable", true), ("ListenAsync", listen));
        var root = new WindowViewModel(
            Make<ISession>(("get_View", MidRead()), ("SearchAsync", search)), speech,
            Make<IDiagnostics>(), Make<IWindowShell>(), Make<IAudioPlayer>());
        root.ViewChanged();
        root.OpenNamingQuestion(new NamingQuestion(
            Disc, PartKind.AudioTracks, false, NamingQuestionOrigin.DiscJustCameOut, Now, 11, TimeSpan.FromMinutes(63),
            state == "search-failed", Array.Empty<NamingCandidate>(), "Massive Attack", "Mezzanine",
            state == "search-failed" ? new LookupFailure(LookupFailureCause.SiteError, 503) : null));
        var model = root.NamingQuestion!;
        if (state == "listening")
        {
            _ = model.AlbumSpeak.ClickAsync();
        }
        else if (state != "no-microphone")
        {
            _ = model.SearchAsync();
        }

        if (state == "exchanged")
        {
            model.SelectedMatch = model.Matches[0];
        }

        return Unwindowed(new NamingQuestionWindow(model));
    }

    // @spec UI-159, UI-160, UI-161, UI-162, UI-163, UI-164
    [Theory]
    [InlineData("searching", "Searching…")]
    [InlineData("trying-again", "Searching… trying again (2 of 4)")]
    [InlineData("search-failed", "The lookup site is not answering (error 503).")]
    [InlineData("exchanged", "1 match with album and artist the other way round")]
    [InlineData("listening", "Listening…")]
    [InlineData("no-microphone", "No microphone found")]
    public void The_naming_window_shows_what_a_search_or_a_listen_is_doing(string state, string expected)
    {
        Exception? failure = null;
        var shown = new List<string>();
        var fields = new List<string>();
        var search = true;
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                foreach (var dark in new[] { false, true })
                {
                    AppTheme.Dark = dark;
                    var view = NamingWhile(state);
                    Assert.True(Paint($"naming-{state}-{(dark ? "dark" : "light")}", view, 504, 601));
                    shown = Tree(view).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();
                    fields = Tree(view).OfType<TextBox>().Select(t => t.Text).ToList();
                    search = Tree(view).OfType<Button>().Single(b => Equals(b.Content, "_Search")).IsEnabled;
                }

                // At the window's smallest, too.
                Assert.True(Paint($"naming-{state}-least", NamingWhile(state), 404, 521));
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Contains(expected, shown);
        Assert.Contains("Or type it:", shown);
        Assert.Equal(state is not ("searching" or "trying-again"), search);
        Assert.Equal(
            state == "exchanged" ? new[] { "Mezzanine", "Massive Attack", "" } : new[] { "Massive Attack", "Mezzanine", "" },
            fields);
    }

    private static FrameworkElement Problem() => Unwindowed(new ProblemDetailsWindow(
        new ProblemDetailsViewModel(
            Make<ISession>(), Make<IWindowShell>(),
            new ProblemView(Disc, Now, "Track 5 could not be read. The disc may be scratched.", "r.txt", true)),
        () => { }));

    private static FrameworkElement Toast() =>
        Unwindowed(new ToastWindow("Pink Floyd – The Dark Side of the Moon needs a name.", () => { }));

    private static bool Paint(string name, FrameworkElement view, int width, int height)
    {
        var size = new Size(width, height);
        // Twice, with the dispatcher run between, so bindings and triggers have settled.
        for (var i = 0; i < 2; i++)
        {
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        if (Environment.GetEnvironmentVariable("CDUTIL_RENDER_DIR") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(file);
        }

        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels.Any(b => b != 0);
    }

    /// <summary>A disc of twelve tracks: damaged in places, and read up to the given track and pass.</summary>
    private static DiscMap Map(bool finished)
    {
        const int Track = 18_000;
        var tracks = Enumerable.Range(0, 12).Select(i => new DiscMapTrack(i + 1, i * Track)).ToArray();
        var runs = new List<DiscMapRun> { new(0, DiscMapStatus.Agreed) };
        void Spot(int track, int at, int length, DiscMapStatus status)
        {
            runs.Add(new DiscMapRun((track - 1) * Track + at, status));
            runs.Add(new DiscMapRun((track - 1) * Track + at + length, DiscMapStatus.Agreed));
        }

        Spot(2, 4_000, 20, DiscMapStatus.MatchedOnReread);
        Spot(3, 9_000, 1, DiscMapStatus.MatchedOnReread);
        Spot(4, 2_000, 150, DiscMapStatus.ThreeReads);
        Spot(4, 11_000, 75, DiscMapStatus.Voted);
        Spot(5, 0, Track - 1, DiscMapStatus.Silence);
        Spot(6, 7_000, 3, DiscMapStatus.Voted);
        Spot(6, 12_000, 600, DiscMapStatus.HardToReadPending);
        Spot(7, 300, 900, DiscMapStatus.NotChecked);
        if (finished)
        {
            Spot(9, 5_000, 2_500, DiscMapStatus.Voted);
            Spot(11, 12_000, 40, DiscMapStatus.Silence);
        }
        else
        {
            runs.Add(new DiscMapRun(7 * Track + 2_000, DiscMapStatus.ReadOnce));
            runs.Add(new DiscMapRun(7 * Track + 12_000, DiscMapStatus.NotRead));
        }

        return new DiscMap(tracks, runs, 12 * Track);
    }

    private static SessionView Mapped()
    {
        var view = DamagedFinished();
        var finished = view.Finished.Select((e, i) => i == 0 ? e with { Disc = new DiscIdentity("done"), Map = Map(true) } : e);
        return view with { Now = view.Now! with { Map = Map(false) }, Finished = finished.ToArray() };
    }

    private static (FrameworkElement View, DiscMapViewModel Model) DiscMapOf(DiscIdentity disc)
    {
        var root = Model(Mapped());
        DiscMapViewModel? asked = null;
        root.DiscMapRequested += m => asked = m;
        root.Main.OpenDiscMap(disc);
        return (Unwindowed(new DiscMapWindow(asked!, () => { })), asked!);
    }

    // @spec UI-166, UI-167, UI-168, UI-169, UI-170, UI-172
    [Fact]
    public void The_disc_map_paints_the_disc_whole_and_zoomed_in()
    {
        var voted = new List<bool>();
        var legends = new List<List<string>>();
        OnSta(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                AppTheme.Dark = dark;
                var look = dark ? "dark" : "light";
                var (reading, _) = DiscMapOf(Disc);
                Assert.True(Paint($"discmap-reading-{look}", reading, 1500, 1000));
                voted.Add(Painted(reading, 1500, 1000, Color.FromRgb(0xF5, 0xD2, 0x1F)));
                legends.Add(Tree(reading).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList());

                var (done, _) = DiscMapOf(new DiscIdentity("done"));
                Assert.True(Paint($"discmap-finished-{look}", done, 1500, 1000));

                var (zoomed, model) = DiscMapOf(Disc);
                Assert.True(Paint($"discmap-zoomed-{look}", zoomed, 1500, 1000));
                var spot = model.View.ToScreen(DiscMapGeometry.PointAt(Spiral, (3 * 18_000 + 11_030) / 216_000d));
                model.Wheel(spot, 12);
                model.Hover(model.View.ToScreen(DiscMapGeometry.PointAt(Spiral, (3 * 18_000 + 11_030) / 216_000d)));
                Assert.True(Paint($"discmap-zoomed-{look}", zoomed, 1500, 1000));
                Assert.Contains("pieced together by vote", model.HoverText);
                voted.Add(Painted(zoomed, 1500, 1000, Color.FromRgb(0xF5, 0xD2, 0x1F)));
            }

            // At the window's smallest, too.
            Assert.True(Paint("discmap-least", DiscMapOf(Disc).View, 744, 441));
        });

        Assert.All(voted, Assert.True);
        Assert.All(legends, l => Assert.Contains("read once", l));
        Assert.All(legends, l => Assert.Contains("not read", l));
    }

    // @spec UI-165, UI-142
    [Fact]
    public void The_header_dashboard_and_finished_rings_each_open_the_disc_map()
    {
        var asked = new List<DiscIdentity>();
        var rings = 0;
        OnSta(() =>
        {
            var root = Model(Mapped() with { Now = Full().Now! with { Map = Map(false) } });
            root.Main.OpenList(MainList.Finished);
            root.DiscMapRequested += m => asked.Add(m.Disc);
            var panel = new MainPanel { DataContext = root.Main };
            Paint("discmap-rings", panel, 2560, 1300);
            foreach (var button in Tree(panel).OfType<Button>()
                         .Where(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Open the disc map" && Shows(b)))
            {
                Assert.Equal(Cursors.Hand, button.Cursor);
                if (button.IsEnabled)
                {
                    rings++;
                    button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
            }
        });

        Assert.Equal(3, rings);
        Assert.Equal(new[] { Disc, new DiscIdentity("done"), Disc }, asked);
    }

    /// <summary>A player that makes no sound.</summary>
    private static readonly DiscSpiral Spiral = DiscSpiral.Of(0, 216_000);

    private sealed class SilentPlayer : IAudioPlayer
    {
        public List<string> Played { get; } = new();
        public TimeSpan Position { get; private set; }
        public event EventHandler? Moved;
        public event EventHandler? Ended
        {
            add { }
            remove { }
        }

        public event EventHandler<string>? Failed;

        public void Play(string path, TimeSpan from, TimeSpan to) => Played.Add(path);

        public void Stop()
        {
        }

        public void MoveTo(double seconds)
        {
            Position = TimeSpan.FromSeconds(seconds);
            Moved?.Invoke(this, EventArgs.Empty);
        }

        public void Fail(string reason) => Failed?.Invoke(this, reason);
    }

    private static readonly DiscIdentity Away = new("away");

    /// <summary>A disc in the drive with one track saved and one not, and finished discs, one on a drive that is away.</summary>
    private static SessionView Hearing()
    {
        var view = Mapped();
        const int Length = 18_000;
        var files = new[] { new LibraryFile(LibraryTree.Flac, @"FLAC\Album\01.flac") };
        TrackSpot Spot(int seconds, int length, RingMarkKind kind) => new(kind, seconds * 75, length);
        var spots = new[]
        {
            Spot(60, 300, RingMarkKind.Voted), Spot(66, 75, RingMarkKind.MatchedOnReread),
            Spot(70, 150, RingMarkKind.Silence), Spot(150, 75, RingMarkKind.ThreeReads),
        };
        var region = new[] { new FlaggedRegion(FlaggedRegionKind.Disagreement, 75 * 151, 75, false) };
        var now = view.Now!.Items.Take(5)
            .Select((item, i) => item with
            {
                FlaggedRegions = i is 3 or 4 ? region : Array.Empty<FlaggedRegion>(),
                Audio = new TrackAudio(Length, i == 3 ? files : Array.Empty<LibraryFile>(), @"D:\Music"),
            })
            .ToArray();
        var finished = view.Finished[0];
        var done = finished with
        {
            Items = finished.Items.Select((item, i) => item with
            {
                Spots = i == 3 ? spots : item.Spots,
                Audio = new TrackAudio(Length, files, @"D:\Music"),
            }).ToArray(),
        };
        var away = done with
        {
            Disc = Away,
            Name = "Miles Davis – Kind of Blue",
            Items = done.Items.Select(item => item with { Audio = new TrackAudio(Length, files, null) }).ToArray(),
        };
        return view with { Now = view.Now with { Items = now }, Finished = new[] { done, away } };
    }

    // @spec UI-178, UI-180, UI-181, UI-182, UI-183
    [Fact]
    public void Play_buttons_show_their_clips_progress_and_reasons()
    {
        var shown = new List<string>();
        var onMap = new List<string>();
        var bars = 0;
        OnSta(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                AppTheme.Dark = dark;
                var look = dark ? "dark" : "light";
                var player = new SilentPlayer();
                var root = new WindowViewModel(
                    Make<ISession>(("get_View", Hearing())), Make<ISpeechToText>(),
                    Make<IDiagnostics>(), Make<IWindowShell>(), player);
                root.ViewChanged();
                root.Main.OpenList(MainList.Finished);
                var done = root.Main.FinishedDiscs[0];
                var away = root.Main.FinishedDiscs[1];
                away.ToggleOpen();
                foreach (var row in new[] { done.Tracks[3], away.Tracks[3] })
                {
                    if (!row.IsOpen)
                    {
                        row.ToggleOpen();
                    }

                    row.ToggleSpots();
                }

                var panel = new MainPanel { DataContext = root.Main };
                Paint($"hearing-{look}", panel, 1280, 2600);
                done.Tracks[3].OtherClips[1].Toggle();
                player.Fail("the file is not there");
                done.Tracks[3].OtherClips[0].Toggle();
                player.MoveTo(68);
                Assert.True(Paint($"hearing-{look}", panel, 1280, 2600));
                shown = Tree(panel).OfType<Button>().Where(Shows).Select(b => b.Content as string ?? "")
                    .Concat(Tree(panel).OfType<TextBlock>().Where(Shows).Select(t => t.Text)).ToList();
                bars = Tree(panel).OfType<ClipProgressElement>().Count(Shows);

                DiscMapViewModel? map = null;
                root.DiscMapRequested += m => map = m;
                root.Main.OpenDiscMap(new DiscIdentity("done"));
                var window = Unwindowed(new DiscMapWindow(map!, () => { }));
                Paint($"hearing-map-{look}", window, 1500, 1000);
                map!.Click(map.View.ToScreen(DiscMapGeometry.PointAt(Spiral, (3 * 18_000 + 11_030) / 216_000d)));
                player.MoveTo(map.Clip!.From.TotalSeconds + 4);
                Assert.True(Paint($"hearing-map-{look}", window, 1500, 1000));
                onMap = Tree(window).OfType<Button>().Where(Shows)
                    .Select(System.Windows.Automation.AutomationProperties.GetName).ToList();
            }
        });

        // A chip draws its own mark beside the times.
        Assert.Contains("0:58 – 1:14 · 3 spots", shown);
        Assert.Contains("2:28 – 2:33", shown);
        Assert.Contains("2:29 – 2:34", shown);
        Assert.Contains("the save drive is not connected", shown);
        Assert.Contains("not saved yet", shown);
        Assert.Contains("Couldn\u0027t play this: the file is not there", shown);
        Assert.Equal(1, bars);
        Assert.Single(onMap, t => t.StartsWith("■", StringComparison.Ordinal));
    }

    // @spec UI-200, UI-201, UI-202, UI-205
    [Fact]
    public void Each_ring_has_a_link_and_the_dashboard_has_a_small_map_that_opens_it()
    {
        var asked = new List<DiscIdentity>();
        var links = 0;
        var small = new List<bool>();
        var headings = new List<bool>();
        OnSta(() =>
        {
            foreach (var mapped in new[] { true, false })
            {
                var view = Mapped() with { Now = Full().Now! with { Map = mapped ? Map(false) : null } };
                if (!mapped)
                {
                    view = view with { Finished = view.Finished.Select(e => e with { Map = null }).ToArray() };
                }

                var root = Model(view);
                root.Main.OpenList(MainList.Finished);
                root.DiscMapRequested += m => asked.Add(m.Disc);
                var panel = new MainPanel { DataContext = root.Main };
                Paint($"discmap-links-{mapped}", panel, 2560, 1300);

                var buttons = Tree(panel).OfType<Button>().Where(Shows).ToList();
                var link = buttons.Where(b => Equals(b.Content, "Open disc map")).ToList();
                var mini = buttons.SingleOrDefault(b => b.Content is MiniDiscMapElement);
                small.Add(mini is not null);
                headings.Add(Tree(panel).OfType<TextBlock>().Any(t => t.Text == "Disc map" && Shows(t)));
                if (mapped)
                {
                    links = link.Count;
                    Assert.True(mini!.ActualWidth >= 160);
                    foreach (var button in link.Append(mini))
                    {
                        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    }
                }
                else
                {
                    Assert.Empty(link);
                }
            }
        });

        Assert.Equal(3, links);
        Assert.Equal(new[] { true, false }, small);
        Assert.Equal(new[] { true, false }, headings);
        Assert.Equal(new[] { Disc, new DiscIdentity("done"), Disc, Disc }, asked);
    }

    private static void OnSta(Action act)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                act();
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    private static bool Painted(FrameworkElement view, int width, int height, Color colour)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        // Leaving out the legend, which shows every colour in a swatch.
        for (var i = 0; i < width * (height - 120) * 4; i += 4)
        {
            if (Math.Abs(pixels[i] - colour.B) < 30 && Math.Abs(pixels[i + 1] - colour.G) < 30 && Math.Abs(pixels[i + 2] - colour.R) < 30)
            {
                return true;
            }
        }

        return false;
    }

    [Fact]
    public void Every_view_loads_and_paints_in_both_looks()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                foreach (var dark in new[] { false, true })
                {
                    AppTheme.Dark = dark;
                    var look = dark ? "dark" : "light";
                    Assert.True(Paint($"main-{look}", Main(), 760, 820));
                    Assert.True(Paint($"main-settings-{look}", Main(settings: true, buttons: true), 760, 820));
                    Assert.True(Paint($"main-list-{look}", Main(MainList.Finished), 620, 720));
                    Assert.True(Paint($"main-narrow-{look}", Main(buttons: true), 460, 720));
                    Assert.True(Paint($"main-finished-{look}", DamagedList(), 760, 2400));
                    Assert.True(Paint($"main-asking-{look}", Main(MainList.Problems, asking: true), 620, 720));
                    Assert.True(Paint($"main-needs-name-{look}", Main(MainList.NeedsName), 620, 720));
                    Assert.True(Paint($"main-wide-{look}", Wide(), 1600, 900));
                    Assert.True(Paint($"main-wide-selected-{look}", Wide(selected: true), 1600, 900));
                    Assert.True(Paint($"main-wide-least-{look}", Wide(), 1100, 720));
                    Assert.True(Paint($"setup-{look}", Setup(), 760, 820));
                    Assert.True(Paint($"naming-{look}", Naming(), 504, 601));
                    Assert.True(Paint($"problem-{look}", Problem(), 444, 221));
                    Assert.True(Paint($"toast-{look}", Toast(), 360, 90));
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    // @spec UI-229, UI-231, UI-232, UI-234, UI-235, UI-236, UI-297
    [Fact]
    public void The_stage_the_rebuilt_track_and_the_repair_setting_are_laid_out()
    {
        var shown = new List<string>();
        var boxes = new List<string?>();
        OnSta(() =>
        {
            var rebuilt = new RebuiltInfo(7, 1234, new[] { new RecoveredRegion(75 * 60, 75) }, 0.999);
            var view = MidRead();
            var items = view.Now!.Items.Take(3).Select((item, i) => i != 0 ? item with { StillChecking = i == 1, State = ItemDisplayState.PlacedNotChecked } : item with
            {
                State = ItemDisplayState.PlacedChecked,
                FlaggedRegions = Array.Empty<FlaggedRegion>(),
                Rebuilt = rebuilt,
                AsReadFiles = new[] { @"C:\work\asread.wav" },
                Spots = new[] { new TrackSpot(RingMarkKind.Rebuilt, 75 * 60, 75) },
                Audio = new TrackAudio(75 * 200, new[] { new LibraryFile(LibraryTree.Flac, @"FLAC\01.flac") }, @"D:\Music"),
            }).ToArray();
            var stage = new StageProgress(
                ReadStage.Rounds, 2, 3, 3, 1, 37, RepairStatus.NotYetPossible, 1, 9, Repairing: false);
            var figures = new DiscFigures(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5), 0, 0, 0, TimeSpan.Zero,
                OutputFormats.Both, 0, 0, 0, 0, 0, null) { TimeLeftIsAtMost = true };
            var root = Model(view with { Now = view.Now with { Items = items, Stage = stage, CanStopHere = true, Figures = figures } });
            root.Main.SelectedItem = root.Main.Items[0];
            root.Main.AskStopHere();
            var panel = new MainPanel { DataContext = root.Main };
            ((ToggleButton)panel.FindName("SettingsButton")).IsChecked = true;
            Paint("repair", panel, 620, 1500);
            shown.AddRange(Tree(panel).OfType<TextBlock>().Where(Shows).Select(t => t.Text));
            boxes.AddRange(Tree(panel).OfType<CheckBox>().Where(b => Shows(b) && b.IsEnabled).Select(b => (b.Content as AccessText)?.Text));
        });

        Assert.Contains("Use the _graphics card for repairs", boxes);
        Assert.Contains("Faster, with the same results. Uses the processor when the card can't.", shown);

        foreach (var text in new[]
                 {
                     "at most 5 min left", "The repair from other copies could not fix it yet. Nothing was changed, and it will try again.", "5 of 12 tracks saved so far", "repaired: 1 spot", "will read again",
                     "1,234 samples changed in 1 place · 99.9% left as read", "As read", "Rebuilt",
                 })
        {
            Assert.Contains(text, shown);
        }
    }

    // @spec UI-230, UI-570, UI-571, UI-576, UI-577
    [Theory]
    [InlineData(ReadStage.FirstRead)]
    [InlineData(ReadStage.SecondRead)]
    public void The_rows_of_a_disc_being_read_carry_one_status_each(ReadStage at)
    {
        var shown = new List<string>();
        OnSta(() =>
        {
            AppTheme.Dark = true;
            string[] titles = { "Dangerous Man", "Ladies Love Country Boys", "I Came Here to Live", "Swing", "Ain't No Woman Like You", "Southern Hallelujah", "I Wanna Feel Something" };
            var first = at == ReadStage.FirstRead;
            var items = titles.Select((title, i) => new ItemView(
                PartKind.AudioTracks, i + 1, title,
                i == 3 ? ItemDisplayState.PlacedChecked
                    : i < 4 || (!first && i < 7) ? ItemDisplayState.PlacedNotChecked
                    : i == 4 ? ItemDisplayState.Reading : ItemDisplayState.NotStarted,
                i == 4 && first ? 74 : null,
                i == 2 ? new[] { new FlaggedRegion(FlaggedRegionKind.Disagreement, 75 * 60, 75, false) } : Array.Empty<FlaggedRegion>(),
                Verdict: i == 3 ? new TrackVerdict(TrackVerdictKind.Matches, 236)
                    : i == 1 ? new TrackVerdict(TrackVerdictKind.Matches, 1)
                    : i < 4 || !first ? new TrackVerdict(TrackVerdictKind.Differs) { Compared = 240 } : null)
            {
                StillChecking = i != 3 && (i < 3 || !first),
                Audio = new TrackAudio(1000, Array.Empty<LibraryFile>(), null),
            }).ToArray();
            var stage = new StageProgress(at, 0, first ? 4 : 7, 7, 3, 1, RepairStatus.NotNeeded, 1, 9, Repairing: false)
            {
                SecondReads = first ? null : new Dictionary<int, SecondReadSoFar>
                {
                    [1] = new(1000, Array.Empty<UnsettledRange>()),
                    [5] = new(740, Array.Empty<UnsettledRange>()),
                },
            };
            var view = MidRead();
            var root = Model(view with
            {
                Now = view.Now! with
                {
                    Items = items, Stage = stage, Messages = Array.Empty<string>(),
                    RipLookup = new RipLookupResult(RipLookupOutcome.Found),
                    Step = new CurrentStep(first ? StepKind.FirstRead : StepKind.Checking, 5, null, null, null, Now, Now),
                },
            });
            var panel = new MainPanel { DataContext = root.Main };
            var name = first ? "rows-first-read" : "rows-second-read";
            Paint(name, panel, 620, 1500);
            var card = (FrameworkElement)((DiscArea)Tree(panel).First(e => e is DiscArea)).FindName("TracksCard");
            var size = new Size(card.ActualWidth, card.ActualHeight);
            var picture = new DrawingVisual();
            using (var drawing = picture.RenderOpen())
            {
                drawing.DrawRectangle(card.TryFindResource("WindowBrush") as Brush ?? Brushes.Black, null, new Rect(size));
                drawing.DrawRectangle(new VisualBrush(card), null, new Rect(size));
            }

            var bitmap = new RenderTargetBitmap((int)(size.Width * 1.5), (int)(size.Height * 1.5), 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(picture);
            if (Environment.GetEnvironmentVariable("CDUTIL_RENDER_DIR") is { Length: > 0 } folder)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(folder, name + "-list.png"));
                encoder.Save(file);
            }

            shown.AddRange(Tree(card).OfType<TextBlock>().Where(Shows).Select(t => t.Text));
        });

        Assert.DoesNotContain("differs from other rips", shown);
        Assert.Contains("matched", shown);
        foreach (var text in at == ReadStage.FirstRead
                     ? new[] { "4 of 7 read · 1 matched · 3 to read again", "will read again", "matched 1 rip, will read again", "reading" }
                     : new[] { "7 of 7 read · 1 matched · 5 to read again", "read twice", "reading again", "74%" })
        {
            Assert.Contains(text, shown);
        }
    }

    /// <summary>The finished list with its first disc opened and that disc's damaged track selected.</summary>
    private static FrameworkElement DamagedList()
    {
        var root = Model(DamagedFinished());
        root.Main.OpenList(MainList.Finished);
        var disc = root.Main.FinishedDiscs[0];
        foreach (var track in disc.Tracks.Where(t => !t.IsOpen))
        {
            track.ToggleOpen();
        }

        disc.Tracks[1].ToggleSpots();
        disc.ShowsRipDetails = true;
        // Only the newest disc starts open.
        root.Main.FinishedDiscs[1].ToggleOpen();
        root.Main.FinishedDiscs[1].ShowsRipDetails = true;
        var panel = new MainPanel { DataContext = root.Main };
        return panel;
    }

    // @spec UI-153, UI-154, UI-155, UI-156, UI-157, UI-158
    [Fact]
    public void A_finished_disc_shows_its_summary_legend_counts_and_an_open_tracks_spots()
    {
        Exception? failure = null;
        var shown = new List<string>();
        var thread = new Thread(() =>
        {
            try
            {
                AppTheme.Dark = AppTheme.Dark;
                var view = DamagedList();
                Paint("finished", view, 760, 2400);
                shown.AddRange(Tree(view).OfType<TextBlock>().Where(Shows).Select(t => t.Text));
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Contains("32 extra checks · 7 matched · 7 triple-matched · 6 voted · 6 not checked · 6 silent", shown);
        Assert.Contains("30 extra checks · 6 matched · 6 triple-matched · 6 voted · 6 not checked · 6 silent", shown);
        foreach (var text in new[]
                 {
                     "1:02:03", "25 min re-reading", "7.4x", "412", "MP3 58 MB · FLAC 214 MB", "not recorded",
                     "both reads agreed", "matched on re-read", "three reads matched", "pieced together by vote", "not checked",
                     "silence",
                 })
        {
            Assert.Contains(text, shown);
        }
        // Spots of one kind stand together on a line.
        Assert.Contains(shown, t => t.StartsWith("6 matched on re-read · 2:31.0, ", StringComparison.Ordinal));
    }

    private static bool Shows(DependencyObject? element)
    {
        for (; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject from)
    {
        yield return from;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            foreach (var below in Tree(VisualTreeHelper.GetChild(from, i)))
            {
                yield return below;
            }
        }
    }

    // @spec UI-142
    [Fact]
    public void Everything_that_can_be_clicked_has_the_hand_cursor()
    {
        Exception? failure = null;
        var seen = new HashSet<Type>();
        var thread = new Thread(() =>
        {
            try
            {
                var views = new (FrameworkElement View, int Width, int Height)[]
                {
                    (Main(settings: true, buttons: true), 760, 820),
                    (Main(MainList.Finished), 620, 720),
                    (Main(MainList.Problems, asking: true), 620, 720),
                    (Main(MainList.NeedsName), 620, 720),
                    (Wide(selected: true), 1600, 900),
                    (Setup(), 760, 820),
                    (Naming(), 504, 601),
                    (Problem(), 444, 221),
                    (Toast(), 360, 90),
                };
                foreach (var (view, width, height) in views)
                {
                    Paint("cursor", view, width, height);
                    foreach (var expander in Tree(view).OfType<Expander>().ToList())
                    {
                        expander.IsExpanded = true;
                    }

                    Paint("cursor", view, width, height);
                    foreach (var element in Tree(view).OfType<FrameworkElement>())
                    {
                        // Buttons, toggles, checkboxes and expander headers; not the parts of a scroll bar.
                        var button = element is System.Windows.Controls.Primitives.ButtonBase
                            and not System.Windows.Controls.Primitives.RepeatButton;
                        // Rows of the track list and matches in the naming question window.
                        var row = element is ListBoxItem item
                            && ItemsControl.ItemsControlFromItemContainer(item) is ListBox list
                            && System.Windows.Automation.AutomationProperties.GetName(list) is "Tracks and files" or "Possible matches";
                        if (button || row)
                        {
                            seen.Add(element.GetType());
                            Assert.True(
                                element.Cursor == System.Windows.Input.Cursors.Hand,
                                $"{element.GetType().Name} {(element as ContentControl)?.Content} has cursor {element.Cursor}");
                        }
                    }
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Superset(
            new HashSet<Type>
            {
                typeof(Button), typeof(System.Windows.Controls.Primitives.ToggleButton), typeof(CheckBox), typeof(ListBoxItem),
            },
            seen);
    }

    /// <summary>A disc being read and a finished one, with tracks compared with other rips.</summary>
    private static SessionView Compared(RipLookupResult? lookup)
    {
        var view = MidRead();
        var verdicts = new Dictionary<int, TrackVerdict>
        {
            [1] = new(TrackVerdictKind.Matches, 23),
            [2] = new(TrackVerdictKind.Matches, 1),
            [3] = new(TrackVerdictKind.Differs),
            [4] = new(TrackVerdictKind.Matches, 4),
        };
        var found = lookup is { Outcome: RipLookupOutcome.Found };
        var items = view.Now!.Items
            .Select(i => i with { Verdict = found ? verdicts.GetValueOrDefault(i.TrackNumber!.Value) : null })
            .ToArray();
        var finished = items.Take(5).ToArray();
        finished[3] = finished[3] with { Spots = new[] { new TrackSpot(RingMarkKind.Voted, 75 * 151, 75) }, SoundsFine = true };
        return view with
        {
            SaveDriveMessage = null,
            Now = view.Now with { Items = items, RipLookup = lookup },
            Finished = new[] { new FinishedEntry(Disc, "Miles Davis – Kind of Blue", Now, finished, RipLookup: lookup) },
        };
    }

    // @spec UI-252
    [Fact]
    public void With_the_disc_out_the_window_offers_its_hard_spots()
    {
        Exception? failure = null;
        var shown = new List<string>();
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                AppTheme.Dark = false;
                var flac = new[] { new LibraryFile(LibraryTree.Flac, "track.flac") };
                ItemView Track(int number, string title, params int[] spots) =>
                    new(PartKind.AudioTracks, number, title, ItemDisplayState.Flagged, null,
                        spots.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s, 26, false)).ToArray(),
                        Audio: new TrackAudio(75 * 300, flac, @"I:\"));
                var disc = new FinishedEntry(Disc, "Lonestar – Lonely Grill", Now, new[]
                {
                    Track(10, "Smile", 3000),
                    Track(11, "Lonely Grill", 1500, 1600, 12000, 12400) with
                    {
                        Heard = new[] { new HeardSection(1500, 126, true), new HeardSection(12000, 26, false) },
                    },
                    Track(12, "Everything's Changed", 5200, 5600, 6000, 6400),
                });
                var view = MidRead() with { Now = null, Finished = new[] { disc } };
                var panel = new MainPanel { DataContext = Model(view).Main };
                Paint("after-eject", panel, 620, 720);
                shown = Tree(panel).OfType<TextBlock>().Where(Shows).Select(x => x.Text).ToList();
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Contains("Listen to the hard spots", shown);
        Assert.Contains("11", shown);
        Assert.Contains("Lonely Grill", shown);
    }

    // @spec UI-293, UI-294
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_repair_being_tried_is_drawn_on_the_rings_and_the_disc_map(bool dark)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                AppTheme.Dark = dark;
                var view = MidRead();
                var stage = new StageProgress(ReadStage.SecondRead, 0, 12, 12, 0, 1, RepairStatus.NotNeeded, 1, 0, Repairing: true)
                {
                    Trying = new RepairProgress(1, 2, 0.6),
                };
                var root = Model(view with { Now = view.Now! with { Stage = stage } });
                var suffix = dark ? "dark" : "light";
                Assert.Equal(0.6, root.Main.RepairShare);
                Paint("repairing-main-" + suffix, new MainPanel { DataContext = root.Main }, 620, 900);
                Paint("repairing-dashboard-" + suffix, new DashboardPanel { DataContext = root.Main }, 700, 900);
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.True(failure is null, failure?.ToString());
    }

    // @spec UI-257
    [Fact]
    public void A_disc_waiting_to_be_cleaned_is_asked_for()
    {
        Exception? failure = null;
        var shown = new List<string>();
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                AppTheme.Dark = false;
                var view = MidRead() with
                {
                    Now = null,
                    ToClean = new CleanRequest("Lonestar – Lonely Grill", 12, 12, new[] { 12 }, new[] { 7, 8, 10, 11 }),
                };
                var panel = new MainPanel { DataContext = Model(view).Main };
                Paint("clean-the-disc", panel, 620, 720);
                shown = Tree(panel).OfType<TextBlock>().Where(Shows).Select(x => x.Text).ToList();
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Contains("Please clean this disc and put it back in", shown);
    }

    // @spec UI-255, UI-468, UI-513
    [Fact]
    public void Damaged_discs_are_listed_under_problems_and_finished_tracks_offer_their_spots()
    {
        Exception? failure = null;
        var problems = new List<string>();
        var finished = 0;
        var sayFine = 0;
        var rated = 0;
        var undoScrolls = true;
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                AppTheme.Dark = false;
                var flac = new[] { new LibraryFile(LibraryTree.Flac, "track.flac") };
                ItemView Track(int number, string title, params int[] spots) =>
                    new(PartKind.AudioTracks, number, title, spots.Length > 0 ? ItemDisplayState.Flagged : ItemDisplayState.PlacedChecked, null,
                        spots.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s, 26, false)).ToArray(),
                        Audio: new TrackAudio(75 * 300, flac, @"I:\"),
                        Spots: spots.Select(s => new TrackSpot(RingMarkKind.Voted, s, 26)).ToArray(),
                        Verdict: new TrackVerdict(TrackVerdictKind.Differs));
                var disc = new FinishedEntry(Disc, "Lonestar – Lonely Grill", Now, new[]
                {
                    Track(7, "I've Gotta Find You"),
                    Track(11, "Lonely Grill", 1500, 1600, 12000, 12400),
                    Track(12, "Everything's Changed", 5200, 5600, 6000, 6400),
                });
                var view = MidRead() with
                {
                    Now = null, Finished = new[] { disc }, Problems = Array.Empty<ProblemView>(), SaveDriveMessage = null,
                    Activities = null, Status = MidRead().Status with { Text = "Ready for a disc" },
                };

                var listed = Model(view);
                listed.Main.OpenList(MainList.Problems);
                foreach (var track in listed.Main.DamagedDiscs.SelectMany(d => d.Tracks)) track.Fold.Toggle();
                var panel = new MainPanel { DataContext = listed.Main };
                Paint("damaged-problems", panel, 620, 760);
                sayFine = Tree(panel).OfType<Button>().Count(b => b.Content is "Sounds fine" && b.DataContext is ListenTrack && Shows(b));
                rated = Tree(panel).OfType<SectionPlayer>().Count(Shows);
                problems = Tree(panel).OfType<TextBlock>().Where(Shows).Select(x => x.Text).ToList();
                DependencyObject? above = Tree(panel).OfType<Button>().Single(b => Equals(b.Content, "Undo") && b.DataContext is MainViewModel);
                while (above is not null and not ScrollViewer)
                {
                    above = System.Windows.Media.VisualTreeHelper.GetParent(above);
                }

                undoScrolls = above is not null;

                var all = Model(view);
                all.Main.OpenList(MainList.Finished);
                foreach (var row in all.Main.FinishedDiscs.SelectMany(d => d.Tracks).Where(t => !t.IsOpen && t.Block is { RatedSections.Count: > 0 })) row.ToggleOpen();
                var open = new MainPanel { DataContext = all.Main };
                Paint("damaged-finished", open, 620, 1100);
                finished = Tree(open).OfType<SectionPlayer>().Count(Shows);
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Contains("Tracks 7, 11 and 12 do not match other rips", problems);
        Assert.Contains("Lonely Grill", problems);
        // @spec UI-469
        Assert.Contains("What to listen for", problems);
        // Each has sections, whose ratings settle it. @spec UI-537
        Assert.Equal(0, sayFine);
        Assert.True(rated >= 3);
        // @spec UI-274
        Assert.False(undoScrolls);
        Assert.Equal(rated, finished);
    }

    // @spec UI-184, UI-185, UI-186, UI-187, UI-221
    [Fact]
    public void The_window_shows_how_the_rip_compares_with_others()
    {
        Exception? failure = null;
        var shown = new Dictionary<string, List<string>>();
        var thread = new Thread(() =>
        {
            var was = AppTheme.Dark;
            try
            {
                void Show(string name, FrameworkElement view, int width, int height)
                {
                    Paint(name, view, width, height);
                    shown[name] = Tree(view).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();
                }

                foreach (var dark in new[] { false, true })
                {
                    AppTheme.Dark = dark;
                    var look = dark ? "dark" : "light";
                    var found = new RipLookupResult(RipLookupOutcome.Found);

                    Show($"rips-{look}", new MainPanel { DataContext = Model(Compared(found)).Main }, 760, 820);
                    Show($"rips-narrow-{look}", new MainPanel { DataContext = Model(Compared(found)).Main }, 460, 720);
                    Show($"rips-wide-{look}", new MainPanel { DataContext = Model(Compared(found)).Main }, 1600, 900);

                    var finished = Model(Compared(found));
                    finished.Main.OpenList(MainList.Finished);
                    var panel = new MainPanel { DataContext = finished.Main };
                    foreach (var track in finished.Main.FinishedDiscs[0].Tracks.Where(t => !t.IsOpen))
                    {
                        track.ToggleOpen();
                    }

                    foreach (var track in finished.Main.FinishedDiscs[0].Tracks)
                    {
                        track.ToggleSpots();
                    }

                    Show($"rips-finished-{look}", panel, 760, 2000);

                    var settings = new MainPanel { DataContext = Model(Compared(found)).Main };
                    ((ToggleButton)settings.FindName("SettingsButton")).IsChecked = true;
                    Show($"rips-settings-{look}", settings, 460, 820);
                }

                AppTheme.Dark = false;
                var others = new (string Name, RipLookupResult Lookup)[]
                {
                    ("none", new(RipLookupOutcome.NotInDatabase)),
                    ("site-error", new(RipLookupOutcome.NoAnswer, new LookupFailure(LookupFailureCause.SiteError, 503))),
                    ("offline", new(RipLookupOutcome.NoAnswer, new LookupFailure(LookupFailureCause.NoConnection))),
                    ("timed-out", new(RipLookupOutcome.NoAnswer, new LookupFailure(LookupFailureCause.TimedOut))),
                };
                foreach (var (name, lookup) in others)
                {
                    Show($"rip-line-{name}", new MainPanel { DataContext = Model(Compared(lookup)).Main }, 620, 420);
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                AppTheme.Dark = was;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);

        foreach (var text in new[]
                 {
                     "3 of 12 tracks match other rips", "matches 23 other rips", "matches 1 other rip", "differs from other rips",
                     "repaired",
                 })
        {
            Assert.Contains(text, shown["rips-light"]);
        }

        Assert.Contains("3 of 5 tracks match other rips", shown["rips-finished-light"]);
        Assert.Contains("verified against other rips · 1 extra check · 1 voted", shown["rips-finished-light"]);
        Assert.Contains("differs from other rips", shown["rips-finished-light"]);
        Assert.Contains("Sends the disc's track layout. No audio is sent or received.", shown["rips-settings-light"]);
        Assert.Contains("Not in the rip database", shown["rip-line-none"]);
        Assert.Contains("The rip database is not answering (error 503)", shown["rip-line-site-error"]);
        Assert.Contains("No internet connection — not compared with other rips", shown["rip-line-offline"]);
        Assert.Contains("The rip database took too long to answer", shown["rip-line-timed-out"]);
    }

    // @spec UI-146, UI-147
    [Fact]
    public void The_selected_row_alone_shows_the_button_to_read_its_track_again()
    {
        Exception? failure = null;
        var shown = new List<List<object?>>();
        var thread = new Thread(() =>
        {
            try
            {
                // The palette is cached by the thread that loaded it.
                AppTheme.Dark = AppTheme.Dark;
                foreach (var selected in new[] { false, true })
                {
                    var view = Wide(selected);
                    Paint("again", view, 1600, 900);
                    shown.Add(Tree(view).OfType<Button>()
                        .Where(b => b.Content is "Read this track again" or "Try again" && b.DataContext is ItemViewModel && Shows(b))
                        .Select(b => (object?)((ItemViewModel)b.DataContext).TrackNumber)
                        .ToList());
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Empty(shown[0]);
        Assert.Equal(new object?[] { 4 }, shown[1]);
    }

    // @spec UI-141
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(null, false)]
    [InlineData("0", false)]
    public void Dark_only_when_windows_says_apps_do_not_use_the_light_theme(object? setting, bool dark) =>
        Assert.Equal(dark, AppTheme.IsDark(setting));

    private sealed class Art : ICoverReader
    {
        public Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken)
        {
            var pixels = Enumerable.Range(0, 64 * 64)
                .SelectMany(i => new byte[] { (byte)(120 + i % 64), 60, (byte)(200 - i / 64), 255 }).ToArray();
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, pixels, 64 * 4)));
            using var output = new MemoryStream();
            encoder.Save(output);
            return Task.FromResult<byte[]?>(output.ToArray());
        }
    }

    /// <summary>Discs in every list, some with a saved file to take a cover from.</summary>
    private static SessionView Listed()
    {
        var view = MidRead();
        var files = new[] { new LibraryFile(LibraryTree.Flac, "01.flac") };
        ItemView Track(int number, string title, TrackVerdictKind verdict) =>
            new(PartKind.AudioTracks, number, title, ItemDisplayState.PlacedChecked, null, Array.Empty<FlaggedRegion>(),
                Audio: new TrackAudio(75 * 300, files, @"I:\"), Verdict: new TrackVerdict(verdict),
                Spots: new[] { new TrackSpot(RingMarkKind.Voted, 75 * 60, 75), new TrackSpot(RingMarkKind.Voted, 75 * 200, 75) });
        FinishedEntry Done(string id, string name, int day, TrackVerdictKind second = TrackVerdictKind.Matches) => new(
            new DiscIdentity(id), name, Now.AddDays(-day),
            new[] { Track(1, "Low Water", TrackVerdictKind.Matches), Track(2, "Second Tide", second) },
            new DiscRing(new[] { new RingSegment(100, 1, Array.Empty<RingMark>(), false) }, 100, 2, 2),
            new FinishedFigures(TimeSpan.FromSeconds(402), TimeSpan.Zero, 38, 0, 14.2),
            OutputFormats.Both, 64L << 20, 231L << 20);
        return view with
        {
            Now = null,
            SaveDriveMessage = null,
            Activities = null,
            Finishing = new[] { new FinishingEntry(new DiscIdentity("f"), "Ray Fontaine – Red Clay Summer", 3, 12, @"I:\01.flac") },
            NeedsName = view.NeedsName,
            Problems = new[]
            {
                new ProblemView(new DiscIdentity("p"), Now, "Could not write to the save folder", null, true, @"I:\01.flac",
                    "Juniper Vale – Paper Kites"),
            },
            Unfinished = new[] { new UnfinishedEntry(new DiscIdentity("u"), "The Sorrel Sisters – Wildflower Static", Now) },
            Finished = new[]
            {
                Done("new", "Cass Bellamy – Low Tide Radio", 0), Done("old", "Orin Avery – Glasshouse", 1),
                Done("bad", "Mabel Stroud – Porch Light Hymns", 2, TrackVerdictKind.Differs),
            },
        };
    }

    // @spec UI-280, UI-282, UI-283, UI-284, UI-285, UI-286, UI-287, UI-288, UI-290, UI-291
    [Fact]
    public void Each_list_shows_its_discs_as_cards_with_covers()
    {
        var shown = new Dictionary<MainList, List<string>>();
        var covers = new Dictionary<MainList, int>();
        var opened = new List<string>();
        OnSta(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                AppTheme.Dark = dark;
                foreach (var list in new[] { MainList.Finishing, MainList.NeedsName, MainList.Problems, MainList.Unfinished, MainList.Finished })
                {
                    var root = new WindowViewModel(
                        Make<ISession>(("get_View", Listed())), Make<ISpeechToText>(),
                        Make<IDiagnostics>(), Make<IWindowShell>(), Make<IAudioPlayer>(), new Art());
                    root.ViewChanged();
                    root.Main.OpenList(list);
                    var panel = new MainPanel { DataContext = root.Main };
                    var name = $"cards-{list}-{(dark ? "dark" : "light")}";
                    Paint(name, panel, 760, 900);
                    // The covers are read off the thread; give them time to arrive.
                    for (var i = 0; i < 100 && Tree(panel).OfType<CoverView>().Any(c => Shows(c) && c.File is not null && !c.HasPicture); i++)
                    {
                        Thread.Sleep(10);
                        panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    }

                    Paint(name, panel, 760, 900);
                    shown[list] = Tree(panel).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();
                    covers[list] = Tree(panel).OfType<CoverView>().Count(c => Shows(c) && c.HasPicture);

                    if (list == MainList.Finished)
                    {
                        root.Main.FinishedDiscs[1].ToggleOpen();
                        Paint(name + "-opened", panel, 760, 1100);
                        opened = Tree(panel).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();
                    }
                }
            }
        });

        Assert.Contains("Red Clay Summer", shown[MainList.Finishing]);
        Assert.Contains("Ray Fontaine", shown[MainList.Finishing]);
        Assert.Contains("3 still to finish", shown[MainList.Finishing]);
        Assert.Equal(1, covers[MainList.Finishing]);
        Assert.Contains("Unknown disc", shown[MainList.NeedsName]);
        Assert.Contains("Waiting for a name", shown[MainList.NeedsName]);
        Assert.Contains("Name it…", shown[MainList.NeedsName]);
        Assert.Equal(0, covers[MainList.NeedsName]);
        Assert.Contains("Paper Kites", shown[MainList.Problems]);
        Assert.Contains("Could not write to the save folder", shown[MainList.Problems]);
        Assert.Contains("Porch Light Hymns", shown[MainList.Problems]);
        Assert.Contains("Track 2 does not match other rips", shown[MainList.Problems]);
        // @spec UI-537
        Assert.DoesNotContain("✓ Sounds fine", shown[MainList.Problems]);
        Assert.Equal(2, covers[MainList.Problems]);
        Assert.Contains("Wildflower Static", shown[MainList.Unfinished]);
        Assert.Contains("Not finished", shown[MainList.Unfinished]);
        Assert.Contains("Low Tide Radio", shown[MainList.Finished]);
        Assert.Contains("Glasshouse", shown[MainList.Finished]);
        Assert.Contains("Verified", shown[MainList.Finished]);
        // The figures wait under Rip details.
        Assert.DoesNotContain("Time on disc", shown[MainList.Finished]);
        Assert.Equal(3, covers[MainList.Finished]);
        Assert.DoesNotContain("Time on disc", opened);
    }

    /// <summary>Where the titles of the finished cards sit, by disc.</summary>
    private static Dictionary<string, Point> Titles(FrameworkElement panel, params string[] names) =>
        Tree(panel).OfType<TextBlock>().Where(t => Shows(t) && names.Contains(t.Text))
            .ToDictionary(t => t.Text, t => t.TranslatePoint(new Point(), panel));

    // @spec UI-300
    [Fact]
    public void Cards_sit_side_by_side_once_the_window_is_wide_enough()
    {
        var names = new[] { "Low Tide Radio", "Glasshouse", "Porch Light Hymns" };
        Dictionary<string, Point>? normal = null, wide = null, widest = null;
        Dictionary<string, Point>? problems = null;
        var lists = new[] { MainList.Problems, MainList.Finished };
        OnSta(() =>
        {
            foreach (var list in lists)
            {
                var root = new WindowViewModel(
                    Make<ISession>(("get_View", Listed())), Make<ISpeechToText>(),
                    Make<IDiagnostics>(), Make<IWindowShell>(), Make<IAudioPlayer>(), new Art());
                root.ViewChanged();
                root.Main.OpenList(list);
                var panel = new MainPanel { DataContext = root.Main };
                Paint($"wide-{list}-normal", panel, 760, 900);
                if (list == MainList.Finished)
                {
                    normal = Titles(panel, names);
                }

                var other = new MainPanel { DataContext = root.Main };
                Paint($"wide-{list}-wide", other, 2520, 1100);
                Thread.Sleep(200);
                other.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Paint($"wide-{list}-wide", other, 2520, 1100);
                if (list == MainList.Finished)
                {
                    wide = Titles(other, names);
                    Paint("wide-Finished-widest", other, 3440, 1100);
                    widest = Titles(other, names);
                }
                else
                {
                    problems = Titles(other, "Paper Kites", "What to listen for");
                }
            }
        });

        Assert.Equal(normal!["Low Tide Radio"].X, normal["Glasshouse"].X);
        Assert.True(normal["Glasshouse"].Y > normal["Low Tide Radio"].Y);
        Assert.Equal(wide!["Low Tide Radio"].Y, wide["Glasshouse"].Y);
        Assert.True(wide["Low Tide Radio"].X < wide["Glasshouse"].X);
        Assert.True(wide["Porch Light Hymns"].Y > wide["Low Tide Radio"].Y);
        Assert.Single(widest!.Values.Select(p => p.Y).Distinct());
        Assert.Equal(3, widest.Values.Select(p => p.X).Distinct().Count());
        // @spec UI-469
        Assert.True(problems!["Paper Kites"].X < problems["What to listen for"].X);
    }

    // @spec UI-401
    [Theory]
    [InlineData(2560)]
    [InlineData(1280)]
    [InlineData(760)]
    public void The_cards_stand_where_they_are_whether_or_not_a_disc_is_being_read(int width)
    {
        var names = new[] { "Low Tide Radio", "Glasshouse", "Porch Light Hymns" };
        var titles = new List<Dictionary<string, Point>>();
        OnSta(() =>
        {
            foreach (var now in new[] { null, Full().Now })
            {
                var root = Model(Listed() with { Now = now });
                root.Main.OpenList(MainList.Finished);
                var panel = new MainPanel { DataContext = root.Main };
                Paint($"cards-stay-{width}-{now is not null}", panel, width, 1300);
                titles.Add(Titles(panel, names));
            }
        });

        Assert.Equal(titles[0], titles[1]);
    }

    // @spec UI-301
    [Fact]
    public void A_long_list_builds_only_the_cards_near_the_view()
    {
        var built = 0;
        var last = false;
        var early = true;
        OnSta(() =>
        {
            var view = Listed();
            var one = view.Finished[1];
            view = view with
            {
                Finished = Enumerable.Range(0, 300)
                    .Select(i => one with { Disc = new DiscIdentity($"d{i}"), Name = $"Band – Album {i}", Inserted = Now.AddDays(-i) })
                    .ToArray(),
            };
            var root = Model(view);
            root.Main.OpenList(MainList.Finished);
            var panel = new MainPanel { DataContext = root.Main };
            Paint("long-list", panel, 760, 900);
            built = Tree(panel).OfType<CoverView>().Count();
            var cards = Tree(panel).OfType<CardColumnsPanel>().Single(p => p.ScrollOwner is not null && p.IsMeasureValid && Shows(p));
            cards.ScrollOwner!.ScrollToEnd();
            Paint("long-list-end", panel, 760, 900);
            Paint("long-list-end", panel, 760, 900);
            var shown = Tree(panel).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();
            last = shown.Contains("Album 299");
            early = shown.Contains("Album 0");
        });

        Assert.InRange(built, 1, 40);
        Assert.True(last);
        Assert.False(early);
    }
}
