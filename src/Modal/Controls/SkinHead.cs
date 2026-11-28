using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Modal.Services;
using Modal.UI.Controls;

namespace Modal.Controls;

/// <summary>
/// A player's face cut from their skin texture (face plus hat layer), scaled with nearest-neighbour
/// sampling so the pixels stay sharp. Shows a neutral placeholder until the skin loads.
/// </summary>
public class SkinHead : Control
{
    public static readonly StyledProperty<string?> SkinUrlProperty =
        AvaloniaProperty.Register<SkinHead, string?>(nameof(SkinUrl));

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<SkinHead, double>(nameof(CornerRadius), 6);

    private static readonly IBrush Placeholder = new SolidColorBrush(Color.Parse("#335CC8FF"));

    private Bitmap? _skin;

    static SkinHead()
    {
        AffectsRender<SkinHead>(CornerRadiusProperty);
    }

    public string? SkinUrl
    {
        get => GetValue(SkinUrlProperty);
        set => SetValue(SkinUrlProperty, value);
    }

    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SkinUrlProperty) _ = LoadAsync(change.GetNewValue<string?>());
    }

    private async Task LoadAsync(string? url)
    {
        _skin = null;
        InvalidateVisual();
        if (string.IsNullOrWhiteSpace(url) || AppServices.Current is null) return;
        var bitmap = await AppServices.Current.Images.GetAsync(url, decodeWidth: 0);
        if (SkinUrl != url) return;
        _skin = bitmap;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        using var clip = context.PushGeometryClip(Squircle.Create(bounds, new CornerRadius(CornerRadius)));

        if (_skin is null || _skin.PixelSize.Width < 64)
        {
            context.DrawRectangle(Placeholder, null, bounds);
            return;
        }

        var scale = _skin.PixelSize.Width / 64.0; // HD skins are multiples of 64
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            context.DrawImage(_skin, new Rect(8 * scale, 8 * scale, 8 * scale, 8 * scale), bounds);   // face
            context.DrawImage(_skin, new Rect(40 * scale, 8 * scale, 8 * scale, 8 * scale), bounds);  // hat layer
        }
    }
}
