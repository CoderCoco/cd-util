using System.Windows;
using System.Windows.Controls.Primitives;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// One of the five rating buttons. It is pressed in while the stretch has its rating, whatever the
/// person has just clicked: what was recorded decides.
/// </summary>
// @spec UI-459, UI-467
public sealed class RateButton : ToggleButton
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(RatingLevel), typeof(RateButton), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty RatingProperty = DependencyProperty.Register(
        nameof(Rating), typeof(int?), typeof(RateButton), new PropertyMetadata(null, OnChanged));

    public RatingLevel? Level
    {
        get => (RatingLevel?)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    /// <summary>The rating the stretch has.</summary>
    public int? Rating
    {
        get => (int?)GetValue(RatingProperty);
        set => SetValue(RatingProperty, value);
    }

    protected override void OnToggle()
    {
    }

    private static void OnChanged(DependencyObject button, DependencyPropertyChangedEventArgs e)
    {
        var rate = (RateButton)button;
        rate.IsChecked = rate.Level is { } level && level.Number == rate.Rating;
    }
}
