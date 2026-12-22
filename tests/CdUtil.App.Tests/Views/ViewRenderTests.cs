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
public class ViewRenderTests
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
                : i == 2 ? new[] { new RingMark(0.2, 0.4, RingMarkKind.ThreeReads) } : Array.Empty<RingMark>(),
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
        var kinds = Enum.GetValues<RingMarkKind>();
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
            Make<IDiagnostics>(), Make<IWindowShell>());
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
        var samples = Enumerable.Range(0, 280).Where(i => i is < 180 or > 200).Select(i => new SpeedSample(
            Now.AddSeconds(-280 + i),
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
                    OutputFormats.Both, 58L << 20, 214L << 20, 4, 1, 1, 150_000, 2, new SpotCounts(3, 2, 1, 1, 0)),
                Speeds = new SpeedHistory(samples, 24, Now),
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
            Make<IDiagnostics>(), Make<IWindowShell>());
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
                    Assert.True(Paint($"naming-{state}-{(dark ? "dark" : "light")}", view, 504, 541));
                    shown = Tree(view).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();
                    fields = Tree(view).OfType<TextBox>().Select(t => t.Text).ToList();
                    search = Tree(view).OfType<Button>().Single(b => Equals(b.Content, "_Search")).IsEnabled;
                }

                // At the window's smallest, too.
                Assert.True(Paint($"naming-{state}-least", NamingWhile(state), 404, 461));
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
            state == "exchanged" ? new[] { "Mezzanine", "Massive Attack" } : new[] { "Massive Attack", "Mezzanine" },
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
                Assert.True(Paint($"discmap-reading-{look}", reading, 744, 801));
                voted.Add(Painted(reading, 744, 801, Color.FromRgb(0xF5, 0xD2, 0x1F)));
                legends.Add(Tree(reading).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList());

                var (done, _) = DiscMapOf(new DiscIdentity("done"));
                Assert.True(Paint($"discmap-finished-{look}", done, 744, 801));

                var (zoomed, model) = DiscMapOf(Disc);
                Assert.True(Paint($"discmap-zoomed-{look}", zoomed, 744, 801));
                var spot = model.View.ToScreen(DiscMapGeometry.PointAt((3 * 18_000 + 11_030) / 216_000d));
                model.Wheel(spot, 12);
                model.Hover(model.View.ToScreen(DiscMapGeometry.PointAt((3 * 18_000 + 11_030) / 216_000d)));
                Assert.True(Paint($"discmap-zoomed-{look}", zoomed, 744, 801));
                Assert.Contains("pieced together by vote", model.HoverText);
                voted.Add(Painted(zoomed, 744, 801, Color.FromRgb(0xF5, 0xD2, 0x1F)));
            }

            // At the window's smallest, too.
            Assert.True(Paint("discmap-least", DiscMapOf(Disc).View, 404, 441));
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
            Paint("discmap-rings", panel, 1300, 900);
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
        Assert.Equal(new[] { Disc, Disc, new DiscIdentity("done") }, asked);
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
                Paint($"discmap-links-{mapped}", panel, 1300, 900);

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
        Assert.Equal(new[] { Disc, Disc, new DiscIdentity("done"), Disc }, asked);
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
                    Assert.True(Paint($"naming-{look}", Naming(), 504, 541));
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

    /// <summary>The finished list with its first disc opened and that disc's damaged track selected.</summary>
    private static FrameworkElement DamagedList()
    {
        var root = Model(DamagedFinished());
        root.Main.OpenList(MainList.Finished);
        var disc = root.Main.FinishedDiscs[0];
        disc.SelectedTrack = disc.Tracks[1];
        var panel = new MainPanel { DataContext = root.Main };
        Paint("finished-closed", panel, 760, 2400);
        Tree(panel).OfType<Expander>().First(e => e.DataContext == disc).IsExpanded = true;
        return panel;
    }

    // @spec UI-153, UI-154, UI-155, UI-156, UI-157, UI-158
    [Fact]
    public void A_finished_disc_shows_its_summary_legend_counts_and_the_selected_tracks_spots()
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
                     "silence", "2:31.0 · matched on re-read",
                 })
        {
            Assert.Contains(text, shown);
        }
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
                    (Naming(), 504, 541),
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
                        .Where(b => Equals(b.Content, "Read this track again") && Shows(b))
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
}
