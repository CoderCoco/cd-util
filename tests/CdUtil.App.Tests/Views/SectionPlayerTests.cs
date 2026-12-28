using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>
/// The player of a section, the split editor and the help card, by themselves. With CDUTIL_RENDER_DIR
/// set, what was painted is written there too.
/// </summary>
[Collection("Appearance")]
public class SectionPlayerTests
{
    /// <summary>Records what Session is asked; everything else does nothing.</summary>
    public class Recorder : DispatchProxy
    {
        public Dictionary<string, object?> Answers { get; } = new();
        public List<(string Method, object?[] Args)> Calls { get; } = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Calls.Add((method!.Name, args!));
            return Answers.TryGetValue(method.Name, out var answer) ? answer
                : method.ReturnType == typeof(Task) ? Task.CompletedTask
                : method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType)
                : null;
        }
    }

    private sealed class Player : IAudioPlayer
    {
        public TimeSpan Position { get; private set; }
        public string? FailsWith { get; init; }
        public event EventHandler? Moved;
        public event EventHandler? Ended;
        public event EventHandler<string>? Failed;

        public void Play(string path, TimeSpan from, TimeSpan to)
        {
            if (FailsWith is { } reason)
            {
                Failed?.Invoke(this, reason);
            }
        }

        public void Stop()
        {
        }

        public void MoveTo(double seconds)
        {
            Position = TimeSpan.FromSeconds(seconds);
            Moved?.Invoke(this, EventArgs.Empty);
        }

        public void End() => Ended?.Invoke(this, EventArgs.Empty);
    }

    private const int Second = 75;
    private static readonly DiscIdentity Disc = new("disc");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 14, 30, 5, TimeSpan.Zero);

    private static ItemView Track(int number, string title, params (double From, double Seconds)[] spots) =>
        new(PartKind.AudioTracks, number, title, spots.Length > 0 ? ItemDisplayState.Flagged : ItemDisplayState.PlacedChecked, null,
            spots.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, (int)(s.From * Second), (int)(s.Seconds * Second), false)).ToArray())
        {
            Audio = new TrackAudio(271 * Second, new[] { new LibraryFile(LibraryTree.Flac, "a.flac") }, @"I:\"),
            Verdict = new TrackVerdict(TrackVerdictKind.Differs, 3),
        };

    /// <summary>The three tracks of the drawing: one in two sections of which one is split, one rated Bad, one rebuilt, one with no spot.</summary>
    private static ItemView[] Drawn() => new[]
    {
        Track(6, "Long Way Round",
            (159, 0.4), (160.5, 0.4), (162, 0.4), (163, 0.4), (165, 0.4), (166, 2),
            (173, 1), (176, 0.3), (180, 0.3), (184, 0.3), (187, 0.3), (190, 0.3), (193, 0.3), (196, 2.4), (200, 1), (204, 1.4), (207, 4))
            with
        {
            Splits = new[] { new SectionSplit(171 * Second, 42 * Second, new[] { 175 * Second, 195 * Second, 206 * Second }) },
            Heard = new[]
            {
                HeardSection.Rated(171 * Second, 4 * Second, 3), HeardSection.Rated(175 * Second, 20 * Second, 1),
                HeardSection.Rated(206 * Second, 7 * Second, 5),
            },
        },
        Track(7, "Saltwater Hymn", (43, 5), (51, 7))
            with
        {
            Heard = new[] { HeardSection.Rated(43 * Second, 15 * Second, 4) },
            Mark = new DamageMark(12 * Second, false),
        },
        Track(10, "Slow Train North")
            with
        {
            Verdict = new TrackVerdict(TrackVerdictKind.Matches, 42),
            Rebuilt = new RebuiltInfo(42, 10, new[] { new RecoveredRegion(70 * Second, Second) }, 0.99),
            AsReadFiles = new[] { "as-read.flac" },
        },
        Track(5, "Marrow Road, a title long enough to need more room than a card has for it, whatever its width"),
    };

    private sealed class Rig
    {
        public Rig(ItemView[] items, string? failsWith = null)
        {
            Player = new Player { FailsWith = failsWith };
            var session = DispatchProxy.Create<ISession, Recorder>();
            Session = (Recorder)(object)session;
            Session.Answers["get_View"] = new SessionView(
                null, new StatusLine("Ready", StatusTone.Working, null), null,
                null, new SaveFolder(@"I:\", 1), null, null,
                Array.Empty<FinishingEntry>(), Array.Empty<NeedsNameEntry>(), Array.Empty<UnfinishedEntry>(), Array.Empty<ProblemView>(),
                new[] { new FinishedEntry(Disc, "Corwin Addy – Half Past Harvest", Now, items) },
                null, true, true, true, OutputFormats.Both, Array.Empty<TimedActivity>());
            var window = new WindowViewModel(
                session, DispatchProxy.Create<ISpeechToText, Recorder>(),
                DispatchProxy.Create<IDiagnostics, Recorder>(), DispatchProxy.Create<IWindowShell, Recorder>(), Player);
            window.ViewChanged();
            Main = window.Main;
        }

        public Player Player { get; }
        public Recorder Session { get; }
        public MainViewModel Main { get; }

        public IReadOnlyList<ListenTrack> Tracks => Main.DamagedDiscs[0].Tracks;

        public SectionViewModel Section(int track, int section = 0) => Tracks.Single(t => t.TrackNumber == track).RatedSections[section];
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
        if (failure is not null)
        {
            throw new InvalidOperationException(failure.ToString());
        }
    }

    private static Brush Brush(string key) => (Brush)SectionLook.Current[key];

    /// <summary>A card with these views on it, painted.</summary>
    private static RenderTargetBitmap Paint(string name, FrameworkElement view, int width, int height)
    {
        var host = view.Parent as Border ?? new Border { Child = view, Padding = new Thickness(16) };
        host.Background = Brush("SurfaceBrush");
        TextElement.SetForeground(host, Brush("TextBrush"));
        TextElement.SetFontFamily(host, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        TextElement.SetFontSize(host, 14);
        // Twice, with the dispatcher run between, so bindings and triggers have settled.
        for (var i = 0; i < 2; i++)
        {
            host.Measure(new Size(width, height));
            host.Arrange(new Rect(0, 0, width, height));
            host.UpdateLayout();
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        if (Environment.GetEnvironmentVariable("CDUTIL_RENDER_DIR") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(file);
        }

        return bitmap;
    }

    private static Color At(BitmapSource picture, Point point)
    {
        var pixel = new byte[4];
        picture.CopyPixels(new Int32Rect((int)point.X, (int)point.Y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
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

    /// <summary>What can be seen: collapsed parts have no size.</summary>
    private static IEnumerable<T> Seen<T>(DependencyObject from) where T : FrameworkElement
    {
        IEnumerable<DependencyObject> Shown(DependencyObject at) =>
            at is UIElement { Visibility: not Visibility.Visible }
                ? Array.Empty<DependencyObject>()
                : Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(at)).SelectMany(i => Shown(VisualTreeHelper.GetChild(at, i))).Prepend(at);
        return Shown(from).OfType<T>();
    }

    private static string[] Words(DependencyObject from) => Seen<TextBlock>(from).Select(t => t.Text).Where(t => t.Length > 0).ToArray();

    private static void Press(ButtonBase button)
    {
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static Button Named(DependencyObject from, string words) =>
        Seen<Button>(from).First(b => Equals(b.Content, words) || AutomationProperties.GetName(b) == words);

    // @spec UI-457, UI-458, UI-461, UI-463, UI-466, UI-468
    [Fact]
    public void The_tracks_of_the_drawing_are_shown_in_both_looks()
    {
        OnSta(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                AppTheme.Dark = dark;
                var look = dark ? "dark" : "light";
                var rig = new Rig(Drawn());
                rig.Section(6).DragPlayhead(0.31);
                rig.Section(6).DropPlayhead();
                rig.Section(6, 1).OpenSplit();
                rig.Section(6, 1).Pieces[3].TogglePlay();
                rig.Player.MoveTo(208);
                var list = new StackPanel();
                foreach (var track in rig.Tracks)
                {
                    track.Fold.Toggle();
                    list.Children.Add(new ListenTrackView { DataContext = track, Margin = new Thickness(0, 0, 0, 28) });
                }

                Paint($"sections-{look}", list, 720, 1130);
                var words = Words(list);
                foreach (var expected in new[]
                {
                    "06", "Long Way Round", "2 sections to hear", "12 s of guessed audio", "Split at playhead", "Done", "Join with next", "6 spots",
                    "Saltwater Hymn (SONG DAMAGED)", "Bad", "Undo", "As read", "Rebuilt", "Hear it",
                    "repaired: 1 place · matches 42 other rips", "does not match other rips · no spot to point at", "Whole track · 0:00 – 4:31",
                })
                {
                    Assert.Contains(expected, words);
                }

                Assert.Equal(3, words.Count(w => w == "Join with next"));
                Assert.Equal(1, Seen<Button>(list).Count(b => Equals(b.Tag, true)));
                Paint($"sections-narrow-{look}", list, 430, 1500);

                var guide = new RatingGuideCard { DataContext = rig.Main.RatingGuide };
                Paint($"rating-guide-{look}", guide, 720, 290);
                Assert.Contains("Barely there", Words(guide));
                Press(Named(guide, "Fold What to listen for"));
                Paint($"rating-guide-folded-{look}", guide, 720, 90);
                // Folded, the five stay: number and name. @spec UI-466
                Assert.Equal(
                    new[] { "What to listen for", "1", "Sounds fine", "2", "Barely there", "3", "Noticeable", "4", "Bad", "5", "Ruined" },
                    Words(guide));
                Assert.NotNull(Named(guide, "Open What to listen for"));
            }
        });
    }

    // @spec UI-457
    [Fact]
    public void The_playhead_shows_over_solid_marks_and_dividers()
    {
        OnSta(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                AppTheme.Dark = dark;
                var rig = new Rig(new[]
                {
                    Track(1, "Solid", (10, 80)) with
                    {
                        Splits = new[] { new SectionSplit(8 * Second, 84 * Second, new[] { 50 * Second }) },
                    },
                });
                var section = rig.Section(1);
                section.DragPlayhead(0.5);
                section.DropPlayhead();
                foreach (var splitting in new[] { false, true })
                {
                    if (splitting)
                    {
                        section.OpenSplit();
                    }

                    var view = new SectionPlayer { DataContext = section };
                    var picture = Paint($"playhead-{splitting}-{dark}", view, 600, 300);
                    var bar = Seen<SectionBar>(view).Single();
                    var middle = bar.TranslatePoint(new Point(bar.ActualWidth / 2, bar.ActualHeight / 2), (UIElement)view.Parent);
                    Assert.Equal(((SolidColorBrush)Brush("PlayheadBrush")).Color, At(picture, middle));
                    Assert.Equal(((SolidColorBrush)Brush("AttentionBrush")).Color, At(picture, middle - new Vector(40, 0)));
                }
            }
        });
    }

    // @spec UI-453, UI-454, UI-458
    [Fact]
    public void A_section_is_raised_and_can_be_paused_while_it_plays()
    {
        OnSta(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                AppTheme.Dark = dark;
                var rig = new Rig(Drawn());
                var view = new SectionPlayer { DataContext = rig.Section(7) };
                Paint("resting", view, 600, 140);
                Press(Named(view, "Play 0:41 – 1:00 · 2 spots"));
                rig.Player.MoveTo(50);

                var picture = Paint($"playing-{(dark ? "dark" : "light")}", view, 600, 140);
                Assert.Equal(((SolidColorBrush)Brush("RaisedBrush")).Color, At(picture, new Point(24, 90)));
                Assert.Contains("0:09 / 0:19", Words(view));

                Press(Named(view, "Pause 0:41 – 1:00 · 2 spots"));
                picture = Paint("resting", view, 600, 140);
                Assert.Equal(((SolidColorBrush)Brush("SurfaceBrush")).Color, At(picture, new Point(24, 90)));
                Assert.Contains("0:09 / 0:19", Words(view));
            }
        });
    }

    // @spec UI-459, UI-460, UI-467
    [Fact]
    public void The_buttons_ask_for_a_rating_and_show_the_one_recorded()
    {
        OnSta(() =>
        {
            AppTheme.Dark = true;
            var rig = new Rig(Drawn());
            var view = new SectionPlayer { DataContext = rig.Section(7) };
            Paint("one", view, 600, 200);
            var buttons = Seen<RateButton>(view).ToArray();
            Assert.Equal(new bool?[] { false, false, false, true, false }, buttons.Select(b => b.IsChecked));
            Assert.Equal("4, Bad", AutomationProperties.GetName(buttons[3]));
            Assert.Same(Brush("Rating4TextBrush"), buttons[3].Foreground);

            Press(buttons[1]);
            Assert.Equal(new object?[] { Disc, 7, 43 * Second, 15 * Second, 2 }, rig.Session.Calls.Last(c => c.Method == "RateSectionAsync").Args[..5]);

            // Session has not recorded it, so the old one still shows.
            Assert.Equal(new bool?[] { false, false, false, true, false }, buttons.Select(b => b.IsChecked));

            Press(Named(view, "Undo"));
            Assert.Null(rig.Session.Calls.Last(c => c.Method == "RateSectionAsync").Args[4]);

            var split = new SectionPlayer { DataContext = rig.Section(6, 1) };
            Paint("split-closed", split, 600, 200);
            Assert.Empty(Seen<RateButton>(split));
            Assert.Contains("In 4 pieces · 3 rated", Words(split));

            Press(Named(split, "Split…"));
            Paint("split-open", split, 600, 400);
            var pieces = Seen<RateButton>(split).ToArray();
            Assert.Equal(20, pieces.Length);
            Press(pieces[12]);
            Assert.Equal(new object?[] { Disc, 6, 195 * Second, 11 * Second, 3 }, rig.Session.Calls.Last(c => c.Method == "RateSectionAsync").Args[..5]);
        });
    }

    // @spec UI-452, UI-461, UI-462, UI-467
    [Fact]
    public void The_bar_places_the_playhead_and_the_dividers()
    {
        OnSta(() =>
        {
            AppTheme.Dark = true;
            var rig = new Rig(Drawn());
            var section = rig.Section(6, 1);
            section.OpenSplit();
            var view = new SectionPlayer { DataContext = section };
            Paint("editor", view, 700, 420);
            var bar = Seen<SectionBar>(view).Single();

            bar.PressAsync(0.3, 1).Wait();
            section.DropPlayhead();
            Assert.Equal(0.3, section.Playhead!.Value, 2);
            Press(Named(view, "Split at playhead"));
            bar.PressAsync(0.7, 2).Wait();
            Assert.Equal(0.3, section.Playhead!.Value, 2);

            var thumbs = Seen<DividerThumb>(view).ToArray();
            Assert.Equal(new[] { "Divider at 2:55", "Divider at 3:15", "Divider at 3:26" }, thumbs.Select(AutomationProperties.GetName));
            thumbs[0].RaiseEvent(new DragDeltaEventArgs(bar.ActualWidth / 42, 0));
            thumbs[0].RaiseEvent(new DragDeltaEventArgs(bar.ActualWidth / 42, 0));
            Assert.Equal(177 * Second, section.Dividers[0].Sector);
            thumbs[0].RaiseEvent(new DragCompletedEventArgs(0, 0, false));

            var asked = rig.Session.Calls.Where(c => c.Method == "SplitSectionAsync").Select(c => (IReadOnlyList<int>)c.Args[4]!).ToArray();
            Assert.Equal(new[] { 4, 4, 3 }, asked.Select(a => a.Count));
            Assert.Equal(new[] { 177 * Second, 195 * Second, 206 * Second }, asked[2]);

            var slider = UIElementAutomationPeer.CreatePeerForElement(bar);
            var value = (IRangeValueProvider)slider.GetPattern(PatternInterface.RangeValue);
            Assert.Equal((30, "Position in this section"), ((int)value.Value, slider.GetName()));
            value.SetValue(50);
            Assert.Equal(0.5, section.Playhead!.Value, 2);

            Press(Named(view, "Done"));
            Assert.False(section.IsSplitting);
        });
    }

    // @spec UI-464
    [Fact]
    public void Why_nothing_can_be_heard_is_said()
    {
        OnSta(() =>
        {
            AppTheme.Dark = true;
            var item = Track(1, "Away", (10, 2));
            var away = new Rig(new[] { item with { Audio = item.Audio! with { SaveFolderPath = null } } });
            var view = new SectionPlayer { DataContext = away.Section(1) };
            Paint("away", view, 600, 200);
            Assert.False(Named(view, "Play 0:08 – 0:14 · 1 spot").IsEnabled);
            Assert.Contains("the save drive is not connected", Words(view));

            var failing = new Rig(new[] { item }, "the file is not there");
            view = new SectionPlayer { DataContext = failing.Section(1) };
            Paint("failed", view, 600, 200);
            Press(Named(view, "Play 0:08 – 0:14 · 1 spot"));
            Paint("failed", view, 600, 200);
            Assert.Contains("Couldn't play this: the file is not there", Words(view));
        });
    }

    // @spec UI-465
    [Fact]
    public void A_row_too_narrow_for_its_parts_wraps_them()
    {
        OnSta(() =>
        {
            var row = new RowPanel { Gap = 10, LineGap = 4 };
            foreach (var width in new[] { 50, 60, 40 })
            {
                row.Children.Add(new Border { Width = width, Height = 20 });
            }

            Rect[] Laid(double width)
            {
                row.Measure(new Size(width, double.PositiveInfinity));
                row.Arrange(new Rect(new Size(width, row.DesiredSize.Height)));
                return row.Children.Cast<UIElement>().Select(c => new Rect(c.TranslatePoint(default, row), c.RenderSize)).ToArray();
            }

            Assert.Equal(new[] { 0d, 60, 260 }, Laid(300).Select(r => r.X));
            var narrow = Laid(130);
            Assert.Equal(new[] { 0d, 60, 90 }, narrow.Select(r => r.X));
            Assert.Equal(new[] { 0d, 0, 24 }, narrow.Select(r => r.Y));
        });
    }
    // @spec UI-606, UI-607, UI-609, UI-610, UI-611, UI-612, UI-613, UI-630, UI-631
    [Fact]
    public void The_audio_of_a_part_is_chosen_and_parts_are_marked()
    {
        OnSta(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                AppTheme.Dark = dark;
                var look = dark ? "dark" : "light";
                var spots = new TrackStretch(40 * Second, 3 * Second);
                var rig = new Rig(new[]
                {
                    Track(3, "Paper Lanterns", (40, 3)) with
                    {
                        Guesses = new[] { new GuessView(spots, @"C:\guesses\track03.wav") },
                        MarkedParts = new[] { new TrackStretch(44 * Second, 3 * Second) },
                        SongsToLearnFrom = 2,
                    },
                    Track(4, "Ironweed", (60, 2)) with { Guessing = new[] { new TrackStretch(60 * Second, 2 * Second) }, Learning = 0.4, SongsToLearnFrom = 2 },
                });
                var track = rig.Tracks.Single(t => t.TrackNumber == 3);
                track.Marker!.Open();
                track.Marker.DragEnd(104.0 / 271);
                track.Marker.DragStart(100.0 / 271);
                foreach (var each in rig.Tracks) each.Fold.Toggle();
                var view = new ListenTrackView { DataContext = track };
                var learning = new ListenTrackView { DataContext = rig.Tracks.Single(t => t.TrackNumber == 4) };
                Paint($"learning-{look}", learning, 720, 330);
                Assert.Contains("Learning this CD's sound… 40%", Words(learning));
                Assert.DoesNotContain("Nothing to learn from: no song on this CD matched other rips", Words(learning));
                Press(Named(learning, "Stop learning this CD's sound"));

                Paint($"guess-and-mark-{look}", view, 720, 760);
                var words = Words(view);
                foreach (var expected in new[]
                {
                    "Use", "A guess only changes this part. The song keeps its label.", "0:43 – 0:49 · marked by you", "Mark a part", "1:40.0 – 1:44.0",
                })
                {
                    Assert.Contains(expected, words);
                }

                Assert.Equal("Best guess · in use", Named(view, "Use the best guess").Content);
                Assert.Equal("AI guess", Named(view, "Use the AI guess").Content);
                Assert.Equal("As read", Named(view, "Use the part as read").Content);
                Assert.NotNull(Named(view, "Play the part as read"));
                Press(Named(view, "Use the part as read"));
                Press(Named(view, "Remove this marked part"));
                Press(Named(view, "Mark"));
                Assert.Equal(
                    new[] { "StopLearningAsync", "TakeOutGuessAsync", "RemovePartAsync", "MarkPartAsync" },
                    rig.Session.Calls.Select(c => c.Method).Where(m => m.EndsWith("PartAsync") || m.EndsWith("GuessAsync") || m.EndsWith("LearningAsync")));
            }
        });
    }
}
