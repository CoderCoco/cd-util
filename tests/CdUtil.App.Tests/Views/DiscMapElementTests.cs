using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;
using CdUtil.Core.Window;

namespace CdUtil.App.Tests.Views;

/// <summary>What the disc map paints, looked at pixel by pixel, and how long that takes.</summary>
// The appearance is one setting for the whole process, and these classes set it or check colours that follow it.
[Collection("Appearance")]
public class DiscMapElementTests
{
    private const int Size = 800;
    private const int Total = 300_000;
    private const int Spot = 90_000;

    private static readonly DiscIdentity Disc = new("disc");

    private static readonly DiscMap Map = new(
        new[] { new DiscMapTrack(1, 0), new DiscMapTrack(2, 100_000) },
        new[]
        {
            new DiscMapRun(0, DiscMapStatus.Agreed),
            new DiscMapRun(Spot, DiscMapStatus.Voted),
            new DiscMapRun(Spot + 1, DiscMapStatus.Agreed),
            new DiscMapRun(170_000, DiscMapStatus.ReadOnce),
            new DiscMapRun(230_000, DiscMapStatus.NotRead),
        },
        Total);

    private static SessionView Showing(int? position) => new(
        Setup: null,
        Status: new StatusLine("Reading", StatusTone.Working, null),
        SaveDriveMessage: null,
        SelectedDrive: null,
        SaveFolder: null,
        SaveFolderSpace: null,
        Now: new NowView(Disc, "Album", Array.Empty<ItemView>(), Array.Empty<string>(), Array.Empty<DiscAction>()) with
        {
            Map = Map,
            Figures = new DiscFigures(TimeSpan.Zero, null, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 0, 0, 0, position),
        },
        Finishing: Array.Empty<FinishingEntry>(),
        NeedsName: Array.Empty<NeedsNameEntry>(),
        Unfinished: Array.Empty<UnfinishedEntry>(),
        Problems: Array.Empty<ProblemView>(),
        Finished: Array.Empty<FinishedEntry>(),
        OpenQuestion: null,
        Verify: true,
        EjectWhenRead: true,
        DiscBeingRead: true);

    private static readonly DiscSpiral Spiral = DiscSpiral.Of(0, Total);

    private sealed class SilentPlayer : IAudioPlayer
    {
        public event EventHandler? Moved { add { } remove { } }
        public event EventHandler? Ended { add { } remove { } }
        public event EventHandler<string>? Failed { add { } remove { } }
        public TimeSpan Position => TimeSpan.Zero;
        public void Play(string path, TimeSpan from, TimeSpan to) { }
        public void Stop() { }
    }

    private sealed class Drawn
    {
        private readonly DiscMapViewModel _model = new(Disc, new ClipPlayback(new SilentPlayer()));

        public Drawn()
        {
            Element = new DiscMapElement { Width = Size, Height = Size, DataContext = _model };
            Element.Measure(new Size(Size, Size));
            Element.Arrange(new Rect(0, 0, Size, Size));
            _model.Resize(Size, Size);
            Show(null);
        }

        public DiscMapElement Element { get; }

        public DiscMapViewModel Model => _model;

        public void Show(int? position)
        {
            _model.Update(Showing(position));
            Element.UpdateLayout();
        }

        public MapPoint At(int sector) => _model.View.ToScreen(DiscMapGeometry.PointAt(Spiral, (sector + 0.5) / Total));

        public byte[] Pixels()
        {
            var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(Element);
            var pixels = new byte[Size * Size * 4];
            bitmap.CopyPixels(pixels, Size * 4, 0);
            return pixels;
        }
    }

    private static Color PixelAt(byte[] pixels, MapPoint point)
    {
        var i = ((int)point.Y * Size + (int)point.X) * 4;
        return Color.FromArgb(pixels[i + 3], pixels[i + 2], pixels[i + 1], pixels[i]);
    }

    private static Color Of(DiscMapStatus status) => ((SolidColorBrush)DiscMapElement.BrushFor(status)).Color;

    private static void OnUiThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    // @spec UI-166, UI-167
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void Each_stretch_and_a_one_sector_spot_are_painted_in_their_colours(int notches) => OnUiThread(() =>
    {
        var drawn = new Drawn();
        drawn.Model.Wheel(drawn.At(Spot), notches);
        drawn.Element.UpdateLayout();
        var pixels = drawn.Pixels();

        Assert.Equal(Of(DiscMapStatus.Voted), PixelAt(pixels, drawn.At(Spot)));
        var expected = new[] { (40_000, DiscMapStatus.Agreed), (200_000, DiscMapStatus.ReadOnce), (270_000, DiscMapStatus.NotRead) };
        foreach (var (sector, status) in expected)
        {
            var at = drawn.At(sector);
            if (at.X is >= 0 and < Size && at.Y is >= 0 and < Size)
            {
                Assert.Equal(Of(status), PixelAt(pixels, at));
            }
        }
    });

    // @spec UI-222
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(100)]
    public void A_redraw_takes_no_more_than_33_milliseconds(int notches) => OnUiThread(() =>
    {
        var drawn = new Drawn();
        drawn.Model.Wheel(new MapPoint(Size * 0.75, Size / 2.0), notches);

        var times = new List<double>();
        for (var i = 0; i < 8; i++)
        {
            var clock = Stopwatch.StartNew();
            drawn.Element.InvalidateVisual();
            drawn.Element.UpdateLayout();
            drawn.Pixels();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        // The fastest of them: the others also pay for whatever else the machine is doing.
        var fastest = times.Min();
        Assert.True(fastest <= 33, $"A redraw took {fastest:F0} ms.");
    });

    // @spec UI-225, UI-226
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void The_mark_is_at_least_ten_pixels_across_and_moving_it_leaves_the_disc_alone(int notches) => OnUiThread(() =>
    {
        var drawn = new Drawn();
        drawn.Model.Wheel(drawn.At(200_000), notches);
        drawn.Element.UpdateLayout();
        var without = drawn.Pixels();
        var paints = drawn.Element.DiscPaints;

        foreach (var sector in new[] { 200_000, 199_996 })
        {
            drawn.Show(sector);
            var with = drawn.Pixels();
            var at = drawn.At(sector);
            var across = Enumerable.Range(-20, 41).Where(d => PixelAt(with, at with { X = at.X + d }) != PixelAt(without, at with { X = at.X + d })).ToList();
            var down = Enumerable.Range(-20, 41).Where(d => PixelAt(with, at with { Y = at.Y + d }) != PixelAt(without, at with { Y = at.Y + d })).ToList();
            Assert.True(across.Count > 0 && down.Count > 0, "No mark was painted.");
            Assert.True(across.Max() - across.Min() + 1 >= 10);
            Assert.True(down.Max() - down.Min() + 1 >= 10);
        }

        Assert.Equal(paints, drawn.Element.DiscPaints);
    });
}
