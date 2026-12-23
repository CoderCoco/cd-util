using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>What the disc map window's panel and zoom buttons are given.</summary>
public class DiscMapPanelTests
{
    private static readonly DateTimeOffset Inserted = new(2026, 12, 1, 12, 31, 0, TimeSpan.Zero);

    // Ten minutes of audio on two tracks.
    private static readonly DiscMap Map = new(
        new[] { new DiscMapTrack(1, 0), new DiscMapTrack(2, 20_000) },
        new[] { new DiscMapRun(0, DiscMapStatus.Agreed) },
        45_000);

    private static DiscMapViewModel Opened(bool finished)
    {
        var h = new WindowHarness();
        var item = Views.Track(1, "First", ItemDisplayState.PlacedChecked);
        h.Show(finished
            ? Views.MainView() with
            {
                Finished = new[] { new FinishedEntry(Views.Disc, "Artist – Album", Inserted, new[] { item }, Map: Map) },
            }
            : Views.MainView() with { Now = Views.Now("Artist – Album", item) with { Map = Map } });
        DiscMapViewModel? asked = null;
        h.Window.DiscMapRequested += m => asked = m;
        h.Window.Main.OpenDiscMap(Views.Disc);
        asked!.Resize(600, 600);
        Assert.Same(h.Window.Main.Covers, asked.Covers);
        return asked;
    }

    // @spec UI-499
    [Fact]
    public void The_panel_is_given_the_tracks_their_length_and_when_a_finished_disc_was_inserted()
    {
        var finished = Opened(finished: true);
        Assert.Equal("2 tracks · 10:00", finished.Summary);
        Assert.Equal(Inserted, finished.Inserted);

        Assert.Null(Opened(finished: false).Inserted);
    }

    // @spec UI-497
    [Fact]
    public void The_panel_says_how_far_from_the_centre_the_audio_ends()
    {
        // 25 mm out, and 45,000 sectors of 0.00883 square mm beyond that.
        Assert.Contains("ends 32 mm from the centre", Opened(finished: true).ScaleNote);
    }

    // @spec UI-498
    [Fact]
    public void The_buttons_zoom_by_one_notch_about_the_middle_and_show_the_percentage()
    {
        var model = Opened(finished: true);
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal("100%", model.ZoomText);

        model.ZoomIn();

        Assert.Equal("125%", model.ZoomText);
        Assert.Contains(nameof(model.ZoomText), changed);
        Assert.Equal((0d, 0d), (model.View.FocusX, model.View.FocusY));

        model.ZoomOut();
        model.ZoomOut();
        Assert.Equal("100%", model.ZoomText);
    }
}
