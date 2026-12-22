using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class ReadTrackAgainTests
{
    private static ItemView Offered(int number, bool offered = true) =>
        Views.Track(number, "Song " + number, ItemDisplayState.PlacedChecked) with { CanReadAgain = offered };

    private static WindowHarness Showing(params ItemView[] items)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = Views.Now("Album", items) });
        return h;
    }

    // @spec UI-146, UI-147
    [Fact]
    public void The_button_shows_on_the_selected_row_only()
    {
        var h = Showing(Offered(1), Offered(2));
        var (first, second) = (h.Window.Main.Items[0], h.Window.Main.Items[1]);
        Assert.False(first.ShowReadAgain);
        var changed = new List<string?>();
        first.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        h.Window.Main.SelectedItem = first;

        Assert.True(first.ShowReadAgain);
        Assert.False(second.ShowReadAgain);
        Assert.Contains(nameof(first.ShowReadAgain), changed);

        h.Window.Main.SelectedItem = second;

        Assert.False(first.ShowReadAgain);
        Assert.True(second.ShowReadAgain);
    }

    // @spec UI-147
    [Fact]
    public void The_button_goes_when_session_stops_offering()
    {
        var h = Showing(Offered(1));
        var row = h.Window.Main.Items[0];
        h.Window.Main.SelectedItem = row;
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        h.Show(Views.MainView() with { Now = Views.Now("Album", Offered(1, false)) });

        Assert.False(row.ShowReadAgain);
        Assert.Contains(nameof(row.ShowReadAgain), changed);
    }

    // @spec UI-146
    [Fact]
    public async Task Clicking_asks_session_to_read_that_track_again()
    {
        var h = Showing(Offered(1), Offered(2));
        var row = h.Window.Main.Items[1];
        h.Window.Main.SelectedItem = row;

        await h.Window.Main.ReadTrackAgainAsync(row);

        Assert.Equal(new[] { 2 }, h.Session.TracksReadAgain);
    }
}
