using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Modal.Controls;

/// <summary>
/// Shows one region of a pixel-art texture with sharp pixels, e.g. the outside of a cape
/// (region 1,1,10,16 of a 64-wide texture). Coordinates are in 64-wide texture units.
/// </summary>
public class TextureRegion : Control
{
    public static readonly StyledProperty<Bitmap?> TextureProperty =
        AvaloniaProperty.Register<TextureRegion, Bitmap?>(nameof(Texture));

    public static readonly StyledProperty<Rect> RegionProperty =
        AvaloniaProperty.Register<TextureRegion, Rect>(nameof(Region), new Rect(1, 1, 10, 16));

    static TextureRegion()
    {
        AffectsRender<TextureRegion>(TextureProperty, RegionProperty);
    }

    public Bitmap? Texture { get => GetValue(TextureProperty); set => SetValue(TextureProperty, value); }
    public Rect Region { get => GetValue(RegionProperty); set => SetValue(RegionProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Texture is not { } texture || texture.PixelSize.Width < 16) return;
        var s = texture.PixelSize.Width / 64.0;
        var src = new Rect(Region.X * s, Region.Y * s, Region.Width * s, Region.Height * s);
        var scale = Math.Min(Bounds.Width / Region.Width, Bounds.Height / Region.Height);
        var w = Region.Width * scale;
        var h = Region.Height * scale;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            context.DrawImage(texture, src, new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h));
    }
}
