using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CdUtil.Core.Window;

namespace CdUtil.App.Views;

/// <summary>
/// A card's cover: the picture in the saved file <see cref="File"/>, asked for only once the card
/// is shown, and a plain disc until it arrives or where there is none.
/// </summary>
// @spec UI-289, UI-290, UI-291, UI-587
public sealed class CoverView : Border
{
    public static readonly DependencyProperty FileProperty = DependencyProperty.Register(
        nameof(File), typeof(string), typeof(CoverView), new PropertyMetadata(null, (d, _) => ((CoverView)d).Load()));

    /// <summary>Where covers come from; set once on the view and inherited by its cards.</summary>
    public static readonly DependencyProperty StoreProperty = DependencyProperty.RegisterAttached(
        "Store", typeof(CoverStore), typeof(CoverView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, (d, _) => (d as CoverView)?.Load()));

    /// <summary>A picture already at hand, shown instead of one from <see cref="File"/>.</summary>
    // @spec UI-408
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(
        nameof(Picture), typeof(object), typeof(CoverView),
        new PropertyMetadata(null, (d, e) => ((CoverView)d).Take(e.NewValue as byte[])));

    private readonly Grid _disc = new();
    private readonly Ellipse _ring = new() { StrokeThickness = 1.5 };
    private readonly Ellipse _hub = new();

    /// <summary>The file whose picture is shown or being asked for.</summary>
    private string? _asked;

    // As defaults, so that a style or a template can still give another size.
    static CoverView()
    {
        WidthProperty.OverrideMetadata(typeof(CoverView), new FrameworkPropertyMetadata(64d, FrameworkPropertyMetadataOptions.AffectsMeasure));
        HeightProperty.OverrideMetadata(typeof(CoverView), new FrameworkPropertyMetadata(64d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    }

    public CoverView()
    {
        CornerRadius = new CornerRadius(6);
        VerticalAlignment = VerticalAlignment.Top;
        Focusable = false;
        _ring.SetResourceReference(Shape.StrokeProperty, "MutedBrush");
        _hub.SetResourceReference(Shape.FillProperty, "MutedBrush");
        _disc.Children.Add(_ring);
        _disc.Children.Add(_hub);
        Child = _disc;
        SetResourceReference(BackgroundProperty, "RaisedBrush");
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && !HasPicture)
            {
                // A file that could not be read is tried again when its card is shown again.
                _asked = null;
                Load();
            }
        };
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        FitDisc(ActualWidth, ActualHeight);
    }

    private void FitDisc(double width, double height)
    {
        var across = Math.Min(width, height);
        _ring.Width = _ring.Height = across * 0.54;
        _hub.Width = _hub.Height = across * 0.13;
    }

    // A card that is folded away or in a closed list is never measured, so only shown cards ask.
    protected override Size MeasureOverride(Size constraint)
    {
        Load();
        if (!double.IsInfinity(constraint.Width) && !double.IsInfinity(constraint.Height))
        {
            FitDisc(constraint.Width, constraint.Height);
        }

        return base.MeasureOverride(constraint);
    }

    public string? File
    {
        get => (string?)GetValue(FileProperty);
        set => SetValue(FileProperty, value);
    }

    /// <summary>The bytes of a picture file. Untyped, since a template cannot set an array.</summary>
    public object? Picture
    {
        get => GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    public bool HasPicture { get; private set; }

    public static CoverStore? GetStore(DependencyObject element) => (CoverStore?)element.GetValue(StoreProperty);

    public static void SetStore(DependencyObject element, CoverStore? value) => element.SetValue(StoreProperty, value);

    // Without a picture at hand, the file's is shown again.
    private void Take(byte[]? picture)
    {
        Show(picture is null ? null : Decode(picture));
        if (picture is null)
        {
            _asked = null;
            Load();
        }
    }

    private async void Load()
    {
        if (Picture is not null)
        {
            return;
        }

        var file = File;
        if (file != _asked)
        {
            // A recycled card must not keep the picture of the disc it showed before.
            Show(null);
            _asked = null;
        }

        if (file is null || HasPicture || _asked == file || GetStore(this) is not { } store)
        {
            return;
        }

        _asked = file;
        var reading = store.GetAsync(file);
        if (reading is { IsCompletedSuccessfully: true, Result: { } known } && InUse(known) is { } ready)
        {
            Show(ready);
            return;
        }

        var picture = await reading.ConfigureAwait(false);
        if (picture is null)
        {
            return;
        }

        // A large picture takes some milliseconds, and a window just maximized asks for many at once.
        var image = InUse(picture) ?? await Task.Run(() => Decode(picture)).ConfigureAwait(false);
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_asked == file && image is not null)
            {
                Show(image);
            }
        });
    }

    /// <summary>The covers decoded, by the bytes they were read as, each for as long as a card shows it.</summary>
    private static readonly ConditionalWeakTable<byte[], WeakReference<ImageSource>> Decoded = new();

    private static ImageSource? InUse(byte[] picture) =>
        Decoded.TryGetValue(picture, out var held) && held.TryGetTarget(out var image) ? image : null;

    private static ImageSource? Decode(byte[] picture)
    {
        try
        {
            using var stream = new MemoryStream(picture);
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
            Decoded.AddOrUpdate(picture, new WeakReference<ImageSource>(image));
            return image;
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException)
        {
            return null;
        }
    }

    private void Show(ImageSource? image)
    {
        HasPicture = image is not null;
        _disc.Visibility = HasPicture ? Visibility.Hidden : Visibility.Visible;
        if (image is null)
        {
            SetResourceReference(BackgroundProperty, "RaisedBrush");
        }
        else
        {
            Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
    }
}
