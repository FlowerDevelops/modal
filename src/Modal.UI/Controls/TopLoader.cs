using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Modal.UI.Controls;

/// <summary>
/// The thin progress bar along the top of the window, shown while something loads from the network. Its motion
/// follows what research on perceived waiting time recommends:
/// <list type="bullet">
/// <item>It responds at once, jumping to a small start value (an immediate acknowledgement).</item>
/// <item>It keeps creeping forward and never visibly stops, which would read as "stuck"
/// (Harrison et al., "Rethinking the Progress Bar", UIST 2007).</item>
/// <item>It finishes by accelerating to the end: bars that speed up at the end feel faster than ones that
/// slow down or pause there.</item>
/// <item>Faint stripes inside it drift backwards, against the direction of progress, which makes the same wait
/// feel shorter (Harrison, Yeo &amp; Hudson, "Faster Progress Bars", CHI 2010).</item>
/// <item>A bright leading edge draws the eye to the movement, then the bar fades out (as on YouTube and GitHub).</item>
/// </list>
/// </summary>
public sealed class TopLoader : Control
{
    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<TopLoader, bool>(nameof(IsActive));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<TopLoader, IBrush?>(nameof(Foreground));

    private enum Phase { Idle, Running, Finishing, Fading }

    private const double Start = 0.12;        // first visible step, shown immediately
    private const double Ceiling = 0.94;      // never reached while loading (100% means done)
    private const double FinishMs = 260;      // accelerating run to the end
    private const double FadeMs = 280;
    private const double StripeSpacing = 14;  // px between the backward-drifting stripes
    private const double StripeSpeed = 22;    // px per second, leftwards

    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private Phase _phase;
    private double _progress, _finishFrom, _opacity;
    private double _phaseStarted, _lastFrame;
    private bool _frameRequested;

    static TopLoader()
    {
        AffectsRender<TopLoader>(ForegroundProperty);
    }

    public TopLoader()
    {
        IsHitTestVisible = false;
    }

    public bool IsActive { get => GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    private static double Now => Clock.Elapsed.TotalMilliseconds;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsActiveProperty) return;

        if (IsActive)
        {
            // A new load while the last one is still finishing simply carries on from where the bar is.
            if (_phase is Phase.Idle or Phase.Fading) _progress = Start;
            _phase = Phase.Running;
            _opacity = 1;
        }
        else if (_phase == Phase.Running)
        {
            _phase = Phase.Finishing;
            _finishFrom = _progress;
            _phaseStarted = Now;
        }
        _lastFrame = Now;
        RequestFrame();
    }

    private void Advance()
    {
        var now = Now;
        var dt = Math.Min(0.1, (now - _lastFrame) / 1000);
        _lastFrame = now;

        switch (_phase)
        {
            case Phase.Running:
                // Fast at first, then slower, but always moving: an easing towards the ceiling plus a small
                // constant creep, so even a long load never looks frozen.
                _progress = Math.Min(Ceiling, _progress + (Ceiling - _progress) * 1.1 * dt + 0.006 * dt);
                break;
            case Phase.Finishing:
                var t = Math.Min(1, (now - _phaseStarted) / FinishMs);
                _progress = _finishFrom + (1 - _finishFrom) * t * t; // ease in: accelerates into the end
                if (t >= 1)
                {
                    _phase = Phase.Fading;
                    _phaseStarted = now;
                }
                break;
            case Phase.Fading:
                var f = Math.Min(1, (now - _phaseStarted) / FadeMs);
                _opacity = 1 - f;
                if (f >= 1)
                {
                    _phase = Phase.Idle;
                    _progress = 0;
                    _opacity = 0;
                }
                break;
        }
    }

    public override void Render(DrawingContext context)
    {
        Advance();
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (_phase == Phase.Idle || width <= 0 || height <= 0 || Foreground is not ISolidColorBrush brush) return;

        using var _ = context.PushOpacity(_opacity);
        var color = brush.Color;
        var filled = width * _progress;

        context.DrawRectangle(new SolidColorBrush(color, 0.16), null, new Rect(0, 0, width, height));
        context.DrawRectangle(brush, null, new Rect(0, 0, filled, height));

        // Faint stripes drifting backwards inside the filled part.
        var stripe = new SolidColorBrush(Colors.White, 0.22);
        var offset = StripeSpacing - Clock.Elapsed.TotalSeconds * StripeSpeed % StripeSpacing;
        using (context.PushClip(new Rect(0, 0, filled, height)))
        {
            for (var x = offset - StripeSpacing; x < filled; x += StripeSpacing)
                context.DrawRectangle(stripe, null, new Rect(x, 0, 4, height));
        }

        // A bright, softly glowing leading edge.
        var edge = Math.Min(90, filled);
        context.DrawRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Color.FromArgb(140, 255, 255, 255), 1) },
        }, null, new Rect(filled - edge, 0, edge, height));
        context.DrawRectangle(null, null, new RoundedRect(new Rect(filled - 3, 0, 3, height)),
            new BoxShadows(new BoxShadow { Blur = 8, Spread = 1, Color = Color.FromArgb(200, color.R, color.G, color.B) }));

        RequestFrame();
    }

    private void RequestFrame()
    {
        if (_frameRequested || !AnimationPause.MayContinue(this) || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            InvalidateVisual();
        });
    }
}
