using System.Windows.Controls;
using System.Windows.Input;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

public partial class ViewRenderTests
{
    // @spec UI-661, UI-662
    [Fact]
    public void The_song_list_paints_in_both_looks()
    {
        OnSta(() =>
        {
            foreach (var dark in new[] { false, true })
            {
                AppTheme.Dark = dark;
                var tracks = Enumerable.Range(1, 11)
                    .Select(n => n == 1
                        ? new NamedTrack(n, "Opening Ceremony", "The Choir") { Genre = "Spoken" }
                        : new NamedTrack(n, $"Track {n:00}", null))
                    .ToList();
                var result = new NamingResult(
                    "Various Artists", "2006 FOCA National Basketball Tournament", null, null, null, tracks, null,
                    NamingSource.ByPerson, null);
                var view = Unwindowed(new EditSongsWindow(new EditSongsViewModel(Make<ISession>(), Disc, result)));

                Assert.True(Paint($"edit-songs-{(dark ? "dark" : "light")}", view, 760, 600));
                Assert.Contains(Tree(view).OfType<TextBox>(), b => b.Text == "Opening Ceremony");
                Assert.Contains(Tree(view).OfType<ComboBox>(), b => b.Text == "Spoken");
            }
        });
    }

    // @spec UI-680
    [Fact]
    public void Tabbing_into_a_song_box_selects_what_it_holds()
    {
        OnSta(() =>
        {
            var result = new NamingResult(
                "Various Artists", "Tournament", null, null, null,
                new[] { new NamedTrack(1, "Walk this Way", "Aerosmith") { Genre = "Rock" } }, null, NamingSource.ByPerson, null);
            var view = Unwindowed(new EditSongsWindow(new EditSongsViewModel(Make<ISession>(), Disc, result)));
            Paint("edit-songs-focus", view, 760, 600);
            var boxes = Tree(view).OfType<TextBox>().ToList();
            Assert.Equal(3, boxes.Count);

            // As Tab raises it, without a shown window, which would take the person's focus.
            foreach (var box in boxes)
            {
                box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, view, box)
                {
                    RoutedEvent = Keyboard.GotKeyboardFocusEvent,
                });
                Assert.Equal(box.Text, box.SelectedText);
            }
        });
    }
}
