using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>Where the disc map marks the drive as reading or checking.</summary>
public class DiscMapMarkTests
{
    private const int Total = 300_000;
    private static readonly DiscSpiral Spiral = DiscSpiral.Of(0, Total);

    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static readonly DiscMap Clean = new(
        new[] { new DiscMapTrack(1, 0), new DiscMapTrack(2, 100_000) },
        new[] { new DiscMapRun(0, DiscMapStatus.Agreed) },
        Total);

    private static SessionView Reading(int? position, CurrentStep? step = null) => Views.MainView() with
    {
        DiscBeingRead = true,
        Now = Views.Now("Album", Views.Track(1, "First", ItemDisplayState.Reading, 10)) with
        {
            Map = Clean,
            Step = step,
            Figures = new DiscFigures(TimeSpan.Zero, null, 0, 0, 0, TimeSpan.Zero, OutputFormats.Both, 0, 0, 0, 0, 0, position),
        },
    };

    private static CurrentStep Step(StepKind kind, int? inTrack) => new(kind, 2, inTrack, 1, 3, Now, Now);

    private static (WindowHarness, DiscMapViewModel) Opened(SessionView view)
    {
        var h = new WindowHarness();
        h.Show(view);
        DiscMapViewModel? asked = null;
        h.Window.DiscMapRequested += m => asked = m;
        h.Window.Main.OpenDiscMap(Views.Disc);
        asked!.Resize(600, 600);
        return (h, asked);
    }

    private static void AssertMarks(DiscMapViewModel model, int sector)
    {
        Assert.NotNull(model.Mark);
        var expected = model.View.ToScreen(DiscMapGeometry.PointAt(Spiral, (sector + 0.5) / Total));
        Assert.Equal(expected.X, model.Mark!.Value.X, 0);
        Assert.Equal(expected.Y, model.Mark!.Value.Y, 0);
    }

    // @spec UI-224
    [Fact]
    public void The_position_being_read_is_marked()
    {
        var (_, model) = Opened(Reading(150_000));

        AssertMarks(model, 150_000);
    }

    // @spec UI-223
    [Theory]
    [InlineData(StepKind.ReReading)]
    [InlineData(StepKind.Retrying)]
    [InlineData(StepKind.ReadingBySector)]
    public void The_spot_of_the_current_step_is_marked_over_the_position_of_the_pass(StepKind kind)
    {
        var (_, model) = Opened(Reading(150_000, Step(kind, 5_000)));

        AssertMarks(model, 105_000);
    }

    // @spec UI-224
    [Fact]
    public void A_step_without_a_position_leaves_the_position_of_the_pass()
    {
        var (_, model) = Opened(Reading(150_000, Step(StepKind.Checking, null)));

        AssertMarks(model, 150_000);
    }

    // @spec UI-223, UI-224
    [Fact]
    public void The_mark_moves_with_the_drive_and_with_the_view_and_goes_when_reading_stops()
    {
        var (h, model) = Opened(Reading(150_000));
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        h.Show(Reading(160_000));

        Assert.Contains(nameof(model.Mark), changed);
        Assert.DoesNotContain(nameof(model.Map), changed);
        AssertMarks(model, 160_000);

        model.Wheel(new MapPoint(450, 200), 5);
        AssertMarks(model, 160_000);

        h.Show(Reading(null));
        Assert.Null(model.Mark);
    }

    // @spec UI-224
    [Fact]
    public void A_finished_disc_has_no_mark()
    {
        var (h, model) = Opened(Reading(150_000));

        h.Show(Views.MainView() with
        {
            Finished = new[] { new FinishedEntry(Views.Disc, "Album", Now, Array.Empty<ItemView>(), Map: Clean) },
        });

        Assert.Null(model.Mark);
    }
}
