using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Transformation;
using Modal.UI.Controls;

namespace Modal.Views.Dialogs;

public partial class NewInstanceView : UserControl
{
    /// <summary>Moving on screen: an ease-in-out, quick, since it follows a click.</summary>
    private static readonly TimeSpan GlideTime = TimeSpan.FromMilliseconds(240);

    private readonly ListBox _loaders;
    private readonly SquircleBorder _thumb;
    private readonly TransitioningContentControl _about;

    /// <summary>The last pick came from the keyboard (arrow keys): then the highlight is simply there, as keys want.</summary>
    private bool _byKey;

    /// <summary>Where the highlight was last put (its tile's place and size), so layout passes that move nothing leave it be.</summary>
    private Rect? _placed;

    public NewInstanceView()
    {
        AvaloniaXamlLoader.Load(this);
        _loaders = this.FindControl<ListBox>("LoaderList")!;
        _thumb = this.FindControl<SquircleBorder>("LoaderThumb")!;
        _about = this.FindControl<TransitioningContentControl>("LoaderAbout")!;

        // A new pick glides the highlight over; anything else that moves the tiles (the first layout, a font change)
        // puts it straight in place.
        _loaders.AddHandler(KeyDownEvent, (_, _) => _byKey = true, RoutingStrategies.Tunnel);
        _loaders.AddHandler(PointerPressedEvent, (_, _) => _byKey = false, RoutingStrategies.Tunnel);
        _loaders.SelectionChanged += (_, _) => Place(glide: !_byKey);
        _loaders.LayoutUpdated += (_, _) => Place(glide: false);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Reduce motion: the line under the tiles just changes
        _about.PageTransition = Motion.IsEnabled ? _about.PageTransition ?? new Controls.FadeSlideTransition { Duration = TimeSpan.FromMilliseconds(180), Offset = 4 } : null;
        _placed = null;
        Place(glide: false);
    }

    /// <summary>Puts the highlight under the picked tile, gliding there from where it was or simply appearing.</summary>
    private void Place(bool glide)
    {
        if (_loaders.SelectedItem is not { } item || _loaders.ContainerFromItem(item) is not Control tile
            || _thumb.Parent is not Visual layer || tile.TranslatePoint(default, layer) is not { } at
            || tile.Bounds.Width <= 0)
        {
            _thumb.IsVisible = false;
            _placed = null;
            return;
        }

        var target = new Rect(at, tile.Bounds.Size);
        if (!glide && _placed == target) return;

        var animate = glide && _placed is not null && Motion.IsEnabled;
        _thumb.Transitions = animate
            ? new Transitions
            {
                new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = GlideTime, Easing = EaseInOut() },
            }
            : null;
        _thumb.Width = target.Width;
        _thumb.Height = target.Height;
        _thumb.RenderTransform = Translate(target.X, target.Y);
        _thumb.IsVisible = true;
        _placed = target;
    }

    private static Easing EaseInOut() =>
        Application.Current?.TryGetResource("ModalEaseInOut", null, out var found) == true && found is Easing easing
            ? easing
            : new SplineEasing(0.77, 0, 0.175, 1);

    private static TransformOperations Translate(double x, double y)
    {
        var builder = new TransformOperations.Builder(1);
        builder.AppendTranslate(x, y);
        return builder.Build();
    }
}
