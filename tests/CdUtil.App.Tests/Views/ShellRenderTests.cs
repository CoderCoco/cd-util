using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>The main window's areas in each of its states, at the two sizes it is drawn for.</summary>
public partial class ViewRenderTests
{
    private const string Album = "The Low Lanterns – Salt & Timber";

    private static readonly string[] Songs =
    {
        "Lanternlight", "Cedar & Smoke", "Low Tide Letters", "The Ferry Home", "Marrow Road", "Long Way Round",
        "Saltwater Hymn", "Paper Boats", "Timberline", "Slow Train North", "Harbor Lights Out", "Last of the Summer Wire",
    };

    private static byte[] Jpeg(byte tint)
    {
        var pixels = Enumerable.Range(0, 96 * 96)
            .SelectMany(i => i / 96 > 60 ? new byte[] { 220, 235, 240, 255 } : new byte[] { (byte)(110 - tint), 60, tint, 255 }).ToArray();
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(96, 96, 96, 96, PixelFormats.Bgra32, null, pixels, 96 * 4)));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static DiscMap Read(int upTo, params (int From, int Length, DiscMapStatus Status)[] spots)
    {
        const int Track = 18_000;
        var runs = new List<DiscMapRun> { new(0, DiscMapStatus.Agreed) };
        foreach (var (from, length, status) in spots)
        {
            runs.Add(new DiscMapRun(from, status));
            runs.Add(new DiscMapRun(from + length, DiscMapStatus.Agreed));
        }

        if (upTo < 12 * Track)
        {
            runs.Add(new DiscMapRun(upTo, DiscMapStatus.NotRead));
        }

        return new DiscMap(Enumerable.Range(0, 12).Select(i => new DiscMapTrack(i + 1, i * Track)).ToArray(), runs, 12 * Track);
    }

    /// <summary>A disc with four of its twelve tracks saved, the fifth being read.</summary>
    private static SessionView Ripping()
    {
        var full = Full();
        var items = Songs.Select((title, i) => new ItemView(
            PartKind.AudioTracks, i + 1, title,
            i < 4 ? ItemDisplayState.PlacedChecked : i == 4 ? ItemDisplayState.Reading : ItemDisplayState.NotStarted,
            i == 4 ? 43 : null, Array.Empty<FlaggedRegion>(),
            Verdict: i < 4 ? new TrackVerdict(TrackVerdictKind.Matches, 109) : null)).ToArray();
        var ring = new DiscRing(
            Enumerable.Range(0, 12).Select(i => new RingSegment(100, i < 4 ? 1 : i == 4 ? 0.43 : 0, Array.Empty<RingMark>(), false)).ToArray(),
            34, 4, 12);
        return Listed() with
        {
            Status = new StatusLine("Reading audio CD · E:", StatusTone.Working, null),
            Now = full.Now! with
            {
                Name = Album,
                Items = items,
                Messages = Array.Empty<string>(),
                Ring = ring,
                Speed = new ReadSpeed(18, 29, SlowReadReason.DriveChoosing, 40),
                Step = new CurrentStep(StepKind.FirstRead, 5, null, null, null, Now, Now),
                Map = Read(77_000),
                Cover = new DiscCover(CoverState.Found, null, Jpeg(40), "Salt & Timber", "The Low Lanterns"),
                Stage = new StageProgress(ReadStage.FirstRead, 0, 4, 12, 0, 0, RepairStatus.NotNeeded, 4, 8, false),
            },
            Activities = new[]
            {
                new TimedActivity(Now, new Activity(ActivityKind.TrackSaved, 4)),
                new TimedActivity(Now.AddSeconds(-1), new Activity(ActivityKind.MatchedOtherRips, 4, Rips: 109)),
                new TimedActivity(Now.AddSeconds(-1), new Activity(ActivityKind.PassStarted, 5, Pass: ReadPass.First)),
            },
            Run = new RunTotals(2, TimeSpan.FromMinutes(14)),
        };
    }

    /// <summary>All saved, one track still being checked.</summary>
    private static SessionView Checking(bool repairing)
    {
        var view = Ripping();
        var items = view.Now!.Items.Select((item, i) => item with
        {
            State = i == 5 ? ItemDisplayState.Flagged : ItemDisplayState.PlacedChecked,
            Percent = null,
            Verdict = i == 5 ? new TrackVerdict(TrackVerdictKind.Differs) : new TrackVerdict(TrackVerdictKind.Matches, 109),
            StillChecking = i == 5,
        }).ToArray();
        var stage = new StageProgress(ReadStage.Rounds, 3, 12, 12, 1, 14, RepairStatus.NotYetPossible, 30, 60, repairing)
        {
            Trying = repairing ? new RepairProgress(1, 2, 0.6) : null,
        };
        var marks = new[] { new RingMark(0.8, 0.08, RingMarkKind.MatchedOnReread) };
        return view with
        {
            Status = new StatusLine(repairing ? "Repairing · E:" : "Checking · re-reading a damaged spot · E:", StatusTone.WaitingOnPerson, null),
            Now = view.Now with
            {
                Items = items,
                Stage = stage,
                CanStopHere = !repairing,
                Ring = new DiscRing(
                    Enumerable.Range(0, 12).Select(i => new RingSegment(100, 1, i == 5 ? marks : Array.Empty<RingMark>(), false) { Again = i == 5 ? 0.4 : null }).ToArray(), 100, 12, 12),
                Speed = repairing ? null : new ReadSpeed(4, 29, SlowReadReason.RereadingDamagedSpot, 40),
                Step = repairing ? null : new CurrentStep(StepKind.ReReading, 6, 75 * 174, 7, 16, Now.AddSeconds(-12), Now),
                Map = Read(216_000, (92_000, 9_000, DiscMapStatus.Unsettled), (101_500, 400, DiscMapStatus.MatchedOnReread)),
            },
        };
    }

    /// <summary>The disc that came out with hard spots on two tracks, the drive empty.</summary>
    private static SessionView Ejected()
    {
        var files = new[] { new LibraryFile(LibraryTree.Flac, "01.flac") };
        var items = Songs.Select((title, i) =>
        {
            var spots = i == 5 ? new[] { 11_775, 11_900, 12_850 } : i == 6 ? new[] { 3_075, 3_500 } : Array.Empty<int>();
            return new ItemView(
                PartKind.AudioTracks, i + 1, title, spots.Length > 0 ? ItemDisplayState.Flagged : ItemDisplayState.PlacedChecked, null,
                spots.Select(s => new FlaggedRegion(FlaggedRegionKind.Disagreement, s, 60, false)).ToArray(),
                Audio: new TrackAudio(18_000, files, @"I:\"),
                Verdict: new TrackVerdict(spots.Length > 0 ? TrackVerdictKind.Differs : TrackVerdictKind.Matches, 109));
        }).ToArray();
        var ring = new DiscRing(
            Enumerable.Range(0, 12).Select(i => new RingSegment(
                100, 1, i is 5 or 6 ? new[] { new RingMark(0.3, 0.4, RingMarkKind.Voted) } : Array.Empty<RingMark>(), false)).ToArray(),
            100, 12, 12);
        var entry = new FinishedEntry(
            new DiscIdentity("last"), "Corwin Addy – Half Past Harvest", Now, items, ring,
            new FinishedFigures(TimeSpan.FromSeconds(552), TimeSpan.FromMinutes(5), 640, 0, 6.2),
            OutputFormats.Both, 104L << 20, 371L << 20) { Map = Read(216_000, (97_000, 4_000, DiscMapStatus.Voted)) };
        var figures = new DiscFigures(
            TimeSpan.FromSeconds(552), null, 0, 5, 640, TimeSpan.FromMinutes(5), OutputFormats.Both, 104L << 20, 371L << 20,
            12, 0, 0, null, Spots: new SpotCounts(30, 4, 80, 5, 2), AudioBytesRead: 371L << 20, AudioBytesTotal: 371L << 20);
        return Listed() with
        {
            Status = new StatusLine("Waiting for a disc in drive E:", StatusTone.Working, null),
            LastDisc = new LastDiscView(entry, Now, figures, Full().Now!.Speeds!),
            Activities = new[] { new TimedActivity(Now, new Activity(ActivityKind.TrackSaved, 12)) },
        };
    }

    private static SessionView AskingForAName()
    {
        var view = Ripping();
        return view with
        {
            Status = new StatusLine("Reading audio CD · which album is this? · E:", StatusTone.WaitingOnPerson, null),
            Now = view.Now! with
            {
                Name = "Audio CD",
                Items = view.Now.Items.Select(i => i with { Title = $"Track {i.TrackNumber}" }).ToArray(),
                Cover = null,
                NameChoices = new[]
                {
                    new NamingCandidate("a", "The Low Lanterns", "Salt & Timber", 2011, 12),
                    new NamingCandidate("b", "Ada Whitlock", "Tin Roof Sermons", 2011, 12),
                    new NamingCandidate("c", "Odette Farrow", "Quiet Machinery", 2014, 12),
                },
            },
        };
    }

    private static SessionView CoverIs(CoverState state, int? percent = null)
    {
        var view = Ripping();
        return view with { Now = view.Now! with { Cover = new DiscCover(state, percent, null, "Salt & Timber", "The Low Lanterns") } };
    }

    private static SessionView State(string state)
    {
        switch (state)
        {
            case "ripping":
                return Ripping();
            case "rereading":
                return Checking(false);
            case "repairing":
                return Checking(true);
            case "naming":
                return AskingForAName();
            case "cover-loading":
                return CoverIs(CoverState.Downloading, 60);
            case "cover-missing" or "cover-search":
                return CoverIs(CoverState.NotFound);
            case "cleaning-offered":
                var view = Checking(false);
                return view with { Now = view.Now! with { CleaningOffered = true } };
            case "cleaning":
                return Listed() with
                {
                    Status = new StatusLine("Waiting for the cleaned disc in drive E:", StatusTone.WaitingOnPerson, null),
                    ToClean = new CleanRequest(Album, 12, 12, new[] { 12 }, new[] { 7, 8, 10, 11 }),
                };
            case "ejected":
                return Ejected();
            default:
                return Listed() with { Status = new StatusLine("Waiting for a disc in drive E:", StatusTone.Working, null) };
        }
    }

    /// <summary>A session that finds four covers.</summary>
    private static WindowViewModel Root(SessionView view)
    {
        var session = DispatchProxy.Create<ISessionWithCovers, Fake>();
        var answers = ((Fake)(object)session).Answers;
        answers["get_View"] = view;
        answers["SearchCoversAsync"] = (Func<object?[], object?>)(args =>
        {
            foreach (var tint in new byte[] { 30, 60, 90, 110 })
            {
                ((IProgress<CoverChoice>)args[2]!).Report(new CoverChoice(Jpeg(tint), 600, 600));
            }

            return Task.FromResult(new CoverSearchResult(true, 4));
        });
        var root = new WindowViewModel(
            session, Make<ISpeechToText>(("get_IsAvailable", true)), Make<IDiagnostics>(), Make<IWindowShell>(), Make<IAudioPlayer>(),
            new Art(), Make<IPictureChooser>());
        root.ViewChanged();
        return root;
    }

    public interface ISessionWithCovers : ISession, ICoverRequests
    {
    }

    private static MainPanel Panel(string state, int width, int height, MainList? open = null, string? name = null)
    {
        var root = Root(State(state));
        if (open is { } list)
        {
            root.Main.OpenList(list);
        }

        var panel = new MainPanel { DataContext = root.Main, Root = root };
        name ??= $"shell-{state}";
        Paint(name, panel, width, height);
        if (state == "cover-search")
        {
            _ = root.Main.DiscCover.OpenSearchAsync();
            Paint(name, panel, width, height);
            if (root.Main.DiscCover.Choices.Count > 0)
            {
                root.Main.DiscCover.Choose(root.Main.DiscCover.Choices[0]);
            }
        }

        // Finished covers are read off the thread.
        for (var i = 0; i < 100 && Tree(panel).OfType<CoverView>().Any(c => Shows(c) && c.File is not null && !c.HasPicture); i++)
        {
            Thread.Sleep(10);
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        Paint(name, panel, width, height);
        return panel;
    }

    private static List<string> Words(DependencyObject from) =>
        Tree(from).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();

    private static T Part<T>(FrameworkElement panel, string name) where T : FrameworkElement => (T)panel.FindName(name);

    private static double Left(FrameworkElement element, FrameworkElement panel) => element.TranslatePoint(new Point(), panel).X;

    public static TheoryData<string, string> States => new()
    {
        { "ripping", "Reading for the first time" },
        { "rereading", "Re-read the bad spots" },
        { "repairing", "Salt & Timber" },
        { "naming", "Which album is this?" },
        { "cover-loading", "Cover: downloading from MusicBrainz · 60%" },
        { "cover-missing", "No cover found online" },
        { "cover-search", "Find a cover" },
        { "cleaning-offered", "Salt & Timber" },
        { "cleaning", "Please clean this disc and put it back in" },
        { "ejected", "Put the next CD in drive E:" },
        { "idle", "CD Ripper" },
    };

    // @spec UI-400, UI-408, UI-409, UI-410, UI-412, UI-413
    [Theory]
    [MemberData(nameof(States))]
    public void Each_state_is_laid_out_at_both_sizes_in_both_looks(string state, string expected)
    {
        var shown = new List<List<string>>();
        OnSta(() =>
        {
            foreach (var dark in new[] { true, false })
            {
                AppTheme.Dark = dark;
                foreach (var (size, width, height) in new[] { ("wide", 2560, 1300), ("normal", 1280, 860) })
                {
                    shown.Add(Words(Panel(state, width, height, name: $"shell-{state}-{size}-{(dark ? "dark" : "light")}")));
                }
            }
        });

        Assert.All(shown, words => Assert.Contains(words, w => w.Contains(expected, StringComparison.Ordinal)));
        Assert.All(shown, words => Assert.Contains("250 GB", words));
    }

    private static bool IsUp(FrameworkElement panel, string name) => Shows(Part<FrameworkElement>(panel, name));

    private static ToggleButton Tab(FrameworkElement panel, string tag) =>
        Tree(panel).OfType<ToggleButton>().Single(b => Equals(b.Tag, tag));

    private static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static Color Of(Brush? brush) => ((SolidColorBrush)brush!).Color;

    // @spec UI-118, UI-401, UI-402, UI-403
    [Theory]
    [InlineData("ripping")]
    [InlineData("ejected")]
    [InlineData("idle")]
    public void The_areas_stand_where_the_width_puts_them(string state)
    {
        OnSta(() =>
        {
            var wide = Panel(state, 2560, 1300);
            Assert.True(IsUp(wide, "Disc") && IsUp(wide, "Lists") && IsUp(wide, "Dashboard"));
            Assert.Equal(600, Part<FrameworkElement>(wide, "DiscSide").ActualWidth);
            Assert.Equal(700, Part<FrameworkElement>(wide, "FiguresSide").ActualWidth);
            Assert.Equal(1860, Left(Part<FrameworkElement>(wide, "FiguresSide"), wide));

            var figures = Panel(state, 1280, 860);
            Assert.Equal(420, Part<FrameworkElement>(figures, "DiscSide").ActualWidth);
            Assert.True(IsUp(figures, "Disc") && IsUp(figures, "Dashboard") && !IsUp(figures, "Lists"));
            var list = Panel(state, 1280, 860, MainList.Finished);
            Assert.True(IsUp(list, "Disc") && IsUp(list, "Lists") && !IsUp(list, "Dashboard"));

            var disc = Panel(state, 760, 860, name: $"shell-{state}-narrow");
            Assert.True(IsUp(disc, "Disc") && !IsUp(disc, "Lists") && !IsUp(disc, "Dashboard"));
            var narrow = Panel(state, 760, 860, MainList.Finished, $"shell-{state}-narrow-list");
            Assert.True(!IsUp(narrow, "Disc") && IsUp(narrow, "Lists") && !IsUp(narrow, "Dashboard"));
        });
    }

    // @spec UI-404, UI-405, UI-406
    [Fact]
    public void The_tabs_open_the_lists_and_the_disc()
    {
        OnSta(() =>
        {
            var panel = Panel("ripping", 1280, 860);
            var main = (MainViewModel)panel.DataContext;
            var disc = Part<ToggleButton>(panel, "ThisDisc");
            Assert.True(Shows(disc) && disc.IsChecked == true);
            Assert.Null(main.OpenedList);

            Press(Tab(panel, "Problems"));
            Assert.Equal(MainList.Problems, main.OpenedList);
            Assert.False(disc.IsChecked);

            Press(Tab(panel, "Problems"));
            Assert.Equal(MainList.Problems, main.OpenedList);
            Assert.True(Tab(panel, "Problems").IsChecked);

            Press(disc);
            Assert.Null(main.OpenedList);
            Assert.True(disc.IsChecked);

            Paint("shell-tabs", panel, 2560, 1300);
            Assert.Equal(MainList.Finished, main.OpenedList);
            Assert.False(Shows(disc));
        });
    }

    // @spec UI-407
    [Theory]
    [InlineData("naming", 760, true, true)]
    [InlineData("cleaning", 760, true, true)]
    [InlineData("cleaning-offered", 760, true, true)]
    [InlineData("naming", 760, false, false)]
    [InlineData("naming", 1280, true, false)]
    [InlineData("ripping", 760, true, false)]
    public void The_disc_tab_calls_for_the_person_while_a_question_is_out_of_sight(string state, int width, bool list, bool calls)
    {
        OnSta(() =>
        {
            var panel = Panel(state, width, 860, list ? MainList.Finished : null, $"shell-{state}-calls-{width}-{list}");
            var tab = Part<ToggleButton>(panel, "ThisDisc");
            Assert.Equal(calls, Of(tab.Background) == Of(AppTheme.Brush("AttentionTintBrush")));
        });
    }

    // @spec UI-400
    [Fact]
    public void The_top_bar_names_the_app_the_status_and_the_places()
    {
        OnSta(() =>
        {
            var panel = Panel("ripping", 1280, 860);
            var bar = Words(Part<FrameworkElement>(panel, "TopBar"));
            Assert.Contains("CD Ripper", bar);
            Assert.Contains("Reading audio CD · E:", bar);
            Assert.Contains("E:", bar);
            Assert.Contains(@"D:\Music\Ripped", bar);
            Assert.Contains("250 GB", bar);
            Assert.Contains(" · ~410 discs", bar);
            Assert.True(IsUp(panel, "SettingsButton"));

            // Where the bar has no room for them the places stand beneath it.
            var narrow = Words(Panel("ripping", 460, 720, name: "shell-ripping-least"));
            Assert.Contains(@"D:\Music\Ripped", narrow);
            Assert.Contains(" · ~410 discs", narrow);
        });
    }

    // @spec UI-408, UI-409
    [Fact]
    public void The_heading_shows_how_the_cover_stands()
    {
        OnSta(() =>
        {
            FrameworkElement Header(string state) => Tree(Panel(state, 2560, 1300)).OfType<DiscHeader>().Single();

            var found = Header("ripping");
            Assert.Contains(Tree(found).OfType<CoverView>(), c => Shows(c) && c.HasPicture);
            Assert.DoesNotContain("Search for a cover…", Words(found));

            var none = Header("naming");
            Assert.Contains(Tree(none).OfType<CoverView>(), c => Shows(c) && !c.HasPicture);

            var loading = Header("cover-loading");
            Assert.Contains("60%", Words(loading));
            Assert.Equal(60, Tree(loading).OfType<ProgressBar>().Single(Shows).Value);
            Assert.Contains("Cover: downloading from MusicBrainz · 60%", Words(loading));

            var missing = Header("cover-missing");
            Assert.Contains("No cover found", Words(missing));
            Assert.Contains("No cover found online", Words(missing));
            Press(Tree(missing).OfType<Button>().Single(b => Equals(b.Content, "Search for a cover…")));
            Assert.True(((MainViewModel)missing.DataContext).DiscCover.IsSearchOpen);
        });
    }

    // @spec UI-410
    [Fact]
    public void The_cover_search_marks_the_picture_picked_and_then_can_use_it()
    {
        OnSta(() =>
        {
            var panel = Panel("cover-search", 1280, 860);
            var card = Tree(panel).OfType<CoverSearchCard>().Single(Shows);
            var words = Words(card);
            Assert.Contains("Find a cover", words);
            Assert.Contains("4 pictures found · 600 × 600 or larger", words);
            Assert.Equal("Salt & Timber The Low Lanterns", Tree(card).OfType<TextBox>().Single().Text);
            var covers = Tree(card).OfType<CoverView>().ToList();
            Assert.Equal(4, covers.Count(c => c.HasPicture && c.ActualWidth == 104));
            var marked = Tree(card).OfType<Button>().Where(b => AutomationProperties.GetItemStatus(b) == "Selected");
            Assert.Single(marked);

            Button Named(string name) => Tree(card).OfType<Button>().Single(b => Equals(b.Content, name));
            Assert.True(Shows(Named("Choose a picture file…")) && Shows(Named("Search")));
            Assert.True(Named("Use this cover").IsEnabled);
            Press(Named("Later"));
            Paint("shell-cover-later", panel, 1280, 860);
            Assert.False(Shows(card));
        });
    }

    // @spec UI-411
    [Theory]
    [InlineData("ripping", 2560, 1300, 38, 38)]
    [InlineData("rereading", 2560, 1200, 25, 37)]
    [InlineData("naming", 1280, 860, 24, 24)]
    public void Track_rows_share_the_height_there_is(string state, int width, int height, double least, double most)
    {
        OnSta(() =>
        {
            var panel = Panel(state, width, height);
            var area = Part<DiscArea>(panel, "Disc");
            Assert.InRange(area.RowHeight, least, most);
            var scroller = (ScrollViewer)area.FindName("Scroller");
            Assert.Equal(area.RowHeight > DiscArea.LeastRow, scroller.ScrollableHeight == 0);
        });
    }

    // Row heights that layout rounds either way would keep the window laying itself out for ever.
    // @spec UI-411
    [Theory]
    [InlineData("ripping")]
    [InlineData("ejected")]
    public void Track_rows_settle_at_any_height(string state)
    {
        OnSta(() =>
        {
            var panel = Panel(state, 1280, 860);
            var area = Part<DiscArea>(panel, "Disc");
            for (var height = 700; height <= 1400; height += 7)
            {
                var size = new Size(1280, height);
                var passes = 0;
                void Count(object? sender, EventArgs e) => Assert.True(++passes < 50, $"still laying out at {size}");
                area.LayoutUpdated += Count;
                panel.Measure(size);
                panel.Arrange(new Rect(size));
                panel.UpdateLayout();
                area.LayoutUpdated -= Count;
                Assert.InRange(area.RowHeight, DiscArea.LeastRow - 1, DiscArea.MostRow);
            }
        });
    }

    // @spec UI-412, UI-578, UI-582, UI-583
    [Fact]
    public void The_right_now_card_gives_the_step_in_pieces_or_else_the_status()
    {
        OnSta(() =>
        {
            List<string> Card(string state) => Words((FrameworkElement)Part<DiscArea>(Panel(state, 1280, 860), "Disc").FindName("RightNowCard"));

            var reading = Card("ripping");
            Assert.Contains("RIGHT NOW", reading);
            Assert.Single(reading, "Reading for the first time");
            Assert.DoesNotContain("Where", reading);
            Assert.DoesNotContain("Speed", reading);
            Assert.Contains("Copying the audio from the disc", reading);
            Assert.DoesNotContain("Next", reading);
            Assert.DoesNotContain(reading, w => w.StartsWith("Reading at", StringComparison.Ordinal));
            Assert.Contains("Waiting for a disc in drive E:", Card("ejected"));

            var area = Part<DiscArea>(Panel("ripping", 1280, 860), "Disc");
            Assert.Single(Tree(area).OfType<Button>(), b => Equals(b.Content, "Open log") && Shows(b));
        });
    }

    // @spec UI-584
    [Fact]
    public void The_right_now_card_stands_on_top_while_there_is_a_step_and_at_the_foot_otherwise()
    {
        OnSta(() =>
        {
            (double Card, double Tracks, double Headline) Places(string state, string headline)
            {
                var area = Part<DiscArea>(Panel(state, 1280, 860), "Disc");
                double Top(string name) => ((FrameworkElement)area.FindName(name)).TranslatePoint(default, area).Y;
                var line = (TextBlock)area.FindName(headline);
                return (Top("RightNow"), Top("Scroller"), line.FontSize);
            }

            var working = Places("ripping", "Headline");
            Assert.True(working.Card < working.Tracks);
            Assert.True(working.Headline >= 22);
            var idle = Places("ejected", "Headline");
            Assert.True(idle.Card > idle.Tracks);
            Assert.True(idle.Headline < 18);
        });
    }

    // @spec UI-585, UI-586
    [Theory]
    [InlineData(2560, false, false)]
    [InlineData(1280, false, false)]
    [InlineData(1280, true, true)]
    [InlineData(760, false, true)]
    public void The_right_now_card_states_the_speed_only_where_no_speedometer_does(int width, bool list, bool stated)
    {
        OnSta(() =>
        {
            var panel = Panel("ripping", width, 1100, list ? MainList.Finished : null);
            var card = (FrameworkElement)Part<DiscArea>(panel, "Disc").FindName("RightNowCard");

            Assert.Equal(stated, Words(card).Contains("3.0 MB/s · 18x"));
            Assert.Equal(stated, Words(card).Contains("Read from this disc"));
            Assert.Equal(stated, Words(card).Contains("412 of 702 MB"));
        });
    }

    // @spec UI-586
    [Fact]
    public void The_right_now_card_words_audio_read_again_as_the_dashboard_does()
    {
        OnSta(() =>
        {
            var view = Ripping();
            var figures = view.Now!.Figures! with { AudioBytesReadAgain = 125_900_000 };
            var root = Root(view with { Now = view.Now with { Figures = figures } });
            var panel = new MainPanel { DataContext = root.Main, Root = root };
            Paint("shell-ripping-read-again", panel, 760, 1100);
            var card = Words((FrameworkElement)Part<DiscArea>(panel, "Disc").FindName("RightNowCard"));

            Assert.Contains("Read again to check", card);
            Assert.Contains("120 MB", card);
            Assert.DoesNotContain("Read from this disc", card);
        });
    }

    // @spec UI-413, UI-414, UI-416, UI-252
    [Fact]
    public void The_last_disc_stays_with_what_can_be_asked_of_it()
    {
        OnSta(() =>
        {
            foreach (var width in new[] { 2560, 1280 })
            {
                var panel = Panel("ejected", width, 1300, name: $"shell-ejected-tall-{width}");
                foreach (var track in ((MainViewModel)panel.DataContext).LastDisc!.HardSpots) track.Fold.Toggle();
                Paint($"shell-ejected-open-{width}", panel, width, 1300);
                var area = Part<DiscArea>(panel, "Disc");
                var words = Words(area);
                Assert.Contains("Put the next CD in drive E:", words);
                Assert.Contains("Half Past Harvest", words);
                Assert.Contains("Corwin Addy", words);
                Assert.Contains(words, w => w.StartsWith("Came out at", StringComparison.Ordinal));
                // @spec UI-372
                Assert.Contains("Scratched", words);
                Assert.Contains("100%", words);
                Assert.Contains(words, w => w.Contains("0:09:12", StringComparison.Ordinal));
                Assert.Contains(words, w => w.Contains("640", StringComparison.Ordinal));

                Assert.Single(words, w => w.Equals("Listen to the hard spots", StringComparison.OrdinalIgnoreCase));
                // @spec UI-374, UI-416
                Assert.True(Tree(area).OfType<SectionPlayer>().Count(Shows) > 1);
                Assert.DoesNotContain(Tree(area).OfType<ClipControl>(), Shows);

                Button Named(string name) => Tree(area).OfType<Button>().Single(b => Equals(b.Content, name) && Shows(b));
                Assert.True(Named("Wrong album?").IsEnabled && Named("Make report").IsEnabled);
                Assert.False(Named("Rip again").IsEnabled);
                Assert.Contains("Put it back in to rip it again", words);
                DiscMapViewModel? map = null;
                panel.Root!.DiscMapRequested += m => map = m;
                Press(Named("Open disc map"));
                Assert.Equal(new DiscIdentity("last"), map!.Disc);
            }
        });
    }

    // @spec UI-415
    [Fact]
    public void The_last_discs_tracks_can_be_said_to_sound_fine()
    {
        OnSta(() =>
        {
            var root = Root(Ejected());
            var tracks = root.Main.LastDisc!.Disc;
            var panel = new MainPanel { DataContext = root.Main, Root = root };
            Paint("shell-ejected-selected", panel, 2560, 1300);
            var area = Part<DiscArea>(panel, "Disc");
            Assert.Contains("Lanternlight", Words(area));
            bool Offers(string name) => Tree(area).OfType<Button>().Any(b => Equals(b.Content, name) && Shows(b));
            Assert.False(Offers("Sounds fine"));

            tracks.SelectedTrack = tracks.Tracks[5];
            Paint("shell-ejected-selected", panel, 2560, 1300);
            Assert.Equal(tracks.Tracks[5].ShowSoundsFine, Offers("Sounds fine"));
            // It has sections to rate, which settle it. @spec UI-537
            Assert.False(Offers("Sounds fine"));
        });
    }

    // @spec UI-417, UI-418, UI-419
    [Fact]
    public void The_figures_name_whose_they_are_and_what_the_colours_mean()
    {
        OnSta(() =>
        {
            List<string> Figures(string state) => Words(Part<FrameworkElement>(Panel(state, 2560, 1300), "Dashboard"));

            var reading = Figures("ripping");
            Assert.Contains("This disc", reading);
            Assert.Contains("Salt & Timber · The Low Lanterns", reading);
            Assert.Contains("read", reading);
            Assert.Contains("still to read", reading);
            Assert.Contains("not read", reading);
            Assert.Contains("both reads agreed", reading);
            Assert.Contains("No audio", reading);

            var last = Figures("ejected");
            Assert.Contains("Last disc", last);
            Assert.Contains("12 of 12 tracks", last);
            Assert.DoesNotContain("still to read", last);

            var none = Figures("idle");
            Assert.Contains(none, w => w.StartsWith("The figures of a disc appear here", StringComparison.Ordinal));
            Assert.DoesNotContain("Read speed", none);
        });
    }

    // @spec UI-293, UI-294, UI-420, UI-421
    [Fact]
    public void The_repair_lights_turn_only_in_sight_and_where_windows_animates()
    {
        OnSta(() =>
        {
            var ring = new DiscRingElement { Width = 96, Height = 96 };
            var map = new MiniDiscMapElement { Width = 96, Height = 96 };
            var both = new StackPanel { Children = { ring, map } };
            // A window that is never shown, since only what is in one counts as visible.
            using var unseen = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("unseen", 200, 200) { WindowStyle = 0 })
            {
                RootVisual = both,
            };
            foreach (var (light, repair) in new (RepairLight, Action<double?>)[] { (ring.Light, s => ring.RepairShare = s), (map.Light, s => map.RepairShare = s) })
            {
                light.Animated = true;
                Assert.False(light.IsOn || light.IsTurning);
                repair(0.5);
                Assert.True(light.IsOn && light.IsTurning);
                both.Visibility = Visibility.Collapsed;
                Assert.True(light.IsOn && !light.IsTurning);
                both.Visibility = Visibility.Visible;
                Assert.True(light.IsTurning);
                repair(null);
                Assert.False(light.IsOn || light.IsTurning);

                light.Animated = false;
                repair(0.5);
                Assert.True(light.IsOn && !light.IsTurning);
            }
        });
    }

    // @spec UI-423
    [Fact]
    public void The_disc_map_shows_a_repair_spreading_out_to_the_edge_of_the_audio()
    {
        OnSta(() =>
        {
            double? Radius(double? share)
            {
                var view = Checking(repairing: share is not null);
                if (share is { } done)
                {
                    var stage = view.Now!.Stage!;
                    view = view with { Now = view.Now with { Stage = stage with { Trying = stage.Trying! with { Share = done } } } };
                }

                var root = Root(view);
                DiscMapViewModel? map = null;
                root.DiscMapRequested += m => map = m;
                root.Main.OpenDiscMap(view.Now!.Disc!.Value);
                Paint($"shell-map-repair-{share}", new DiscMapElement { DataContext = map }, 600, 600);
                return map!.RepairCircle()?.Radius;
            }

            Assert.Null(Radius(null));
            var (little, more, all) = (Radius(0.2), Radius(0.6), Radius(1));
            Assert.True(0 < little && little < more && more < all);
            Assert.InRange(all!.Value, 200, 300);
        });
    }

    // @spec UI-422
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_text_colour_can_be_read_on_every_background(bool dark)
    {
        static double Light(Color colour)
        {
            static double Part(byte value) => value / 255d is var v && v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return 0.2126 * Part(colour.R) + 0.7152 * Part(colour.G) + 0.0722 * Part(colour.B);
        }

        var faint = new List<string>();
        OnSta(() =>
        {
            AppTheme.Dark = dark;
            var texts = new[]
            {
                "Text", "Secondary", "Muted", "GoodText", "AttentionText", "ProblemText", "UnsettledText",
                "SpotMatched", "SpotThreeReads", "SpotVoted", "SpotNotChecked", "SpotRebuilt", "SpotSilence",
            };
            foreach (var text in texts)
            {
                foreach (var behind in new[] { "Window", "Side", "Surface" })
                {
                    var (a, b) = (Light(Of(AppTheme.Brush(text + "Brush"))), Light(Of(AppTheme.Brush(behind + "Brush"))));
                    if ((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05) < 4.5)
                    {
                        faint.Add($"{text} on {behind}");
                    }
                }
            }
        });

        Assert.Empty(faint);
    }
}
