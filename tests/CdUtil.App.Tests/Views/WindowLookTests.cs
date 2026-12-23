using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using CdUtil.App.Shell;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>Settings, setup, the small windows, the disc map window and the list cards.</summary>
public partial class ViewRenderTests
{
    private static List<string> Words(FrameworkElement view) =>
        Tree(view).OfType<TextBlock>().Where(Shows).Select(t => t.Text).ToList();

    private static Button Press(FrameworkElement view, string content)
    {
        var button = Tree(view).OfType<Button>().Single(b => Shows(b) && Equals(b.Content, content));
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return button;
    }

    private static void InBothLooks(Action<string> act) => OnSta(() =>
    {
        foreach (var dark in new[] { false, true })
        {
            AppTheme.Dark = dark;
            act(dark ? "dark" : "light");
        }
    });

    // @spec UI-490, UI-491
    [Fact]
    public void Settings_are_grouped_and_setup_lists_each_drive_as_a_row()
    {
        InBothLooks(look =>
        {
            var settings = Main(settings: true);
            Paint($"look-settings-{look}", settings, 1280, 860);
            var words = Words(settings);
            foreach (var expected in new[] { "Settings", "Reading", "Save as", "Other people's rips" })
            {
                Assert.Contains(expected, words);
            }

            var buttons = Tree(settings).OfType<Button>().Where(Shows).Select(b => b.Content as string).ToList();
            Assert.Contains("Change drive and save folder…", buttons);
            Assert.Contains("Open reports folder", buttons);
            Assert.Contains("Open log folder", buttons);

            var setup = Setup();
            Paint($"look-setup-{look}", setup, 760, 560);
            var rows = Words(setup);
            Assert.Contains("E:  HL-DT-ST BD-RE BU40N", rows);
            Assert.Contains("Disc loaded", rows);
            Assert.Contains("No disc", rows);
        });
    }

    // @spec UI-492, UI-493
    [Fact]
    public void Matches_are_rows_and_none_of_these_clears_the_pick()
    {
        InBothLooks(look =>
        {
            var view = Naming();
            Paint($"look-naming-{look}", view, 560, 720);
            var model = (NamingQuestionViewModel)view.DataContext;
            var words = Words(view);
            Assert.Contains("The Dark Side of the Moon", words);
            Assert.Contains("Pink Floyd", words);
            Assert.Contains(" · 1973", words);
            var none = Tree(view).OfType<RadioButton>().Single(r => Shows(r) && Equals(r.Content, "None of these"));
            Assert.False(none.IsChecked);
            Assert.NotNull(model.SelectedMatch);

            none.IsChecked = true;
            none.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Paint($"look-naming-none-{look}", view, 560, 720);

            Assert.Null(model.SelectedMatch);
            Assert.True(none.IsChecked);

            model.SelectedMatch = model.Matches[1];
            Paint($"look-naming-{look}", view, 560, 720);
            Assert.False(none.IsChecked);
        });
    }

    // @spec UI-494, UI-495, UI-496
    [Fact]
    public void The_small_windows_and_confirmations_say_what_they_are_about()
    {
        InBothLooks(look =>
        {
            var problem = Unwindowed(new ProblemDetailsWindow(
                new ProblemDetailsViewModel(
                    Make<ISession>(), Make<IWindowShell>(),
                    new ProblemView(Disc, Now, "Could not write to the save folder", "r.txt", true, Name: "Glass Orchard")),
                () => { }));
            Paint($"look-problem-{look}", problem, 464, 221);
            Assert.Contains("Glass Orchard", Words(problem));

            var asking = Main(asking: true);
            Paint($"look-start-over-{look}", asking, 760, 820);
            var danger = ((SolidColorBrush)AppTheme.Brush("ProblemBrush")).Color;
            Assert.Contains(
                Tree(asking).OfType<Button>().Where(b => Shows(b) && Equals(b.Content, "Start over")),
                b => b.BorderBrush is SolidColorBrush brush && brush.Color == danger);

            foreach (var (kind, about) in new[]
                     {
                         (NotificationKind.DiscRead, "Finished"), (NotificationKind.NeedsName, "Needs a name"),
                         (NotificationKind.Problem, "Problem"), (NotificationKind.UnfinishedAtClose, "Not finished"),
                     })
            {
                var toast = Unwindowed(new ToastWindow("Unknown disc: 14 tracks. Name it when you have a moment.", () => { }, kind));
                Paint($"look-toast-{kind}-{look}", toast, 380, 96);
                Assert.Contains($"CD Ripper · {about}", Words(toast));
            }
        });
    }

    // @spec UI-471, UI-474, UI-475, UI-497
    [Fact]
    public void The_disc_maps_panel_stands_beside_a_wide_map_and_under_a_narrow_one()
    {
        InBothLooks(look =>
        {
            foreach (var (width, height, beside) in new[] { (1500, 1000, true), (744, 801, false) })
            {
                var (view, model) = DiscMapOf(new DiscIdentity("done"));
                Paint($"look-discmap-{width}-{look}", view, width, height);
                var map = Tree(view).OfType<DiscMapElement>().Single();
                var panel = Tree(view).OfType<FrameworkElement>().Single(e => e.Name == "SidePanel");
                var at = panel.TranslatePoint(new Point(), view);
                var mapAt = map.TranslatePoint(new Point(), view);
                if (beside)
                {
                    Assert.Equal(440, panel.ActualWidth);
                    Assert.True(at.X >= mapAt.X + map.ActualWidth);
                }
                else
                {
                    Assert.True(at.Y >= mapAt.Y + map.ActualHeight);
                }

                var words = Words(view);
                Assert.Contains("Under the pointer", words);
                Assert.Contains("Colors", words);
                Assert.Contains(model.TracksText, words);
                Assert.Contains(model.EndText, words);
                Assert.Contains("100%", words);

                Press(view, "+");
                Assert.Equal("125%", model.ZoomText);
                Press(view, "Whole disc");
                Assert.Equal("100%", model.ZoomText);
            }
        });
    }

    private static DiscRecordEntry Unnamed(DiscIdentity disc)
    {
        var tracks = new[] { new TocTrack(1, 1, TrackType.Audio, 0, 15000), new TocTrack(2, 1, TrackType.Audio, 15000, 18000) };
        var description = new DiscDescription(
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Gathered, new TableOfContents(new[] { new TocSession(1, 1, 2, 33000) }, tracks, Array.Empty<byte>()), null),
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Absent, null, null));
        var naming = new PartNaming(NamingStatus.NeedsName, null, Array.Empty<NamingCandidate>(), false, null);
        return new DiscRecordEntry(
            disc, DateTimeOffset.UnixEpoch, description, DiscState.Read, false, false,
            new[] { new DiscPart(PartKind.AudioTracks, Array.Empty<DiscItem>(), naming, null) },
            new SaveFolder(@"D:\Music", 1), Array.Empty<string>(), null);
    }

    // @spec UI-500, UI-501, UI-502
    [Fact]
    public void A_card_of_audio_tracks_opens_to_its_disc_details()
    {
        InBothLooks(look =>
        {
            var view = Listed() with
            {
                NeedsName = new[]
                {
                    new NeedsNameEntry(Disc, PartKind.AudioTracks, 2, TimeSpan.FromSeconds(440), Now, new SuggestedText(null, null)),
                    new NeedsNameEntry(new DiscIdentity("files"), PartKind.AudioFiles, 9, TimeSpan.FromMinutes(30), Now, new SuggestedText(null, null)),
                },
            };
            var session = Make<ISession>(
                ("get_View", view),
                ("GetDiscRecordAsync", Task.FromResult<DiscRecordEntry?>(Unnamed(Disc))),
                ("LookAgainAsync", new TaskCompletionSource().Task));
            var root = new WindowViewModel(
                session, Make<ISpeechToText>(), Make<IDiagnostics>(), Make<IWindowShell>(), Make<IAudioPlayer>());
            root.ViewChanged();
            root.Main.OpenList(MainList.NeedsName);
            var panel = new MainPanel { DataContext = root.Main };
            Paint($"look-needs-name-{look}", panel, 1260, 860);
            Button[] Chevrons() => Tree(panel).OfType<Button>()
                .Where(b => Shows(b) && System.Windows.Automation.AutomationProperties.GetName(b) is "Show disc details" or "Hide disc details")
                .ToArray();
            var chevron = Assert.Single(Chevrons());
            Assert.DoesNotContain("Disc IDs", Words(panel));

            chevron.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Paint($"look-needs-name-open-{look}", panel, 1260, 860);

            var words = Words(panel);
            foreach (var expected in new[] { "Disc IDs", "On the disc itself", "Track lengths", "Where it looked", "MusicBrainz disc ID", "3:20" })
            {
                Assert.Contains(expected, words);
            }

            var buttons = Tree(panel).OfType<Button>().Where(Shows).Select(b => b.Content as string).ToList();
            Assert.Contains("Copy", buttons);
            Assert.Contains("Open MusicBrainz search", buttons);
            Assert.Contains("Copy all details", buttons);
            Assert.Equal("Hide disc details", System.Windows.Automation.AutomationProperties.GetName(Assert.Single(Chevrons())));

            var again = Press(panel, "Look again");
            Paint($"look-needs-name-looking-{look}", panel, 1260, 860);
            Assert.Equal("Looking…", again.Content);
            Assert.False(again.IsEnabled);

            Assert.Single(Chevrons()).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Paint($"look-needs-name-{look}", panel, 1260, 860);
            Assert.DoesNotContain("Disc IDs", Words(panel));
        });
    }

    // @spec UI-503
    [Fact]
    public void A_finishing_card_says_how_many_are_saved()
    {
        InBothLooks(look =>
        {
            foreach (var list in new[] { MainList.Finishing, MainList.Unfinished })
            {
                var root = Model(Listed());
                root.Main.OpenList(list);
                var panel = new MainPanel { DataContext = root.Main };
                Paint($"look-{list}-{look}", panel, 1260, 620);
                if (list == MainList.Finishing)
                {
                    Assert.Contains("9 of 12 saved", Words(panel));
                }
            }
        });
    }
}
