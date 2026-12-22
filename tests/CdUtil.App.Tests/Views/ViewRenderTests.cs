using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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
                ? answer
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
            i == 3 ? new[] { new RingMark(0.4, 0.1, RingMarkKind.ToCheck) }
                : i == 1 ? new[] { new RingMark(0.5, 0.1, RingMarkKind.Recovered) }
                : i == 2 ? new[] { new RingMark(0.2, 0.4, RingMarkKind.HardToRead) } : Array.Empty<RingMark>(),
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
                    OutputFormats.Both, 58L << 20, 214L << 20, 4, 1, 1, 150_000, 2),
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
