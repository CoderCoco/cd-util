using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>A divider of the split editor's bar, dragged by the pointer or moved with the arrow keys.</summary>
// @spec UI-455, UI-462
public sealed class DividerThumb : Thumb
{
    public static readonly DependencyProperty SectionProperty = DependencyProperty.Register(
        nameof(Section), typeof(SectionViewModel), typeof(DividerThumb));

    public static readonly DependencyProperty BarWidthProperty = DependencyProperty.Register(
        nameof(BarWidth), typeof(double), typeof(DividerThumb), new PropertyMetadata(1d));

    public DividerThumb()
    {
        DragDelta += (_, e) =>
        {
            if (Section is { } section && DataContext is DividerViewModel divider)
            {
                section.DragDivider(divider, divider.Position + e.HorizontalChange / Math.Max(1, BarWidth));
            }
        };
        DragCompleted += async (_, _) => await DropAsync();
    }

    public SectionViewModel? Section
    {
        get => (SectionViewModel?)GetValue(SectionProperty);
        set => SetValue(SectionProperty, value);
    }

    /// <summary>How wide the bar is on which it is.</summary>
    public double BarWidth
    {
        get => (double)GetValue(BarWidthProperty);
        set => SetValue(BarWidthProperty, value);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
        {
            if (Section is { } section && DataContext is DividerViewModel divider)
            {
                section.StepDivider(divider, e.Key == Key.Left ? -1 : 1);
            }

            e.Handled = true;
        }
    }

    protected override async void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            await DropAsync();
        }
    }

    protected override async void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        await DropAsync();
    }

    private Task DropAsync() => Section?.DropDividerAsync() ?? Task.CompletedTask;
}
