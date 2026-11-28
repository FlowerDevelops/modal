using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace Modal.UI.Controls;

/// <summary>
/// A panel that comes in piece by piece: <c>Reveal.IsShown</c> shows or hides it, and each time it's shown, the
/// controls inside marked with a <c>Reveal.Order</c> rise into place and fade in one after another (in that order),
/// like a page being laid out in front of you. Hiding is immediate. With motion off they're simply there.
/// </summary>
public static class Reveal
{
    /// <summary>Shows (with its pieces coming in) or hides the panel. It also sets IsVisible.</summary>
    /// <remarks>Unset at first (null), so a first false hides the panel too.</remarks>
    public static readonly AttachedProperty<bool?> IsShownProperty =
        AvaloniaProperty.RegisterAttached<Control, bool?>("IsShown", typeof(Reveal));

    /// <summary>When this piece comes in, counted from 0 (unmarked controls are just there).</summary>
    public static readonly AttachedProperty<int> OrderProperty =
        AvaloniaProperty.RegisterAttached<Control, int>("Order", typeof(Reveal), -1);

    /// <summary>How far the pieces rise (set on the panel), and from where: positive comes up from below.</summary>
    public static readonly AttachedProperty<double> DistanceProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("Distance", typeof(Reveal), 16);

    public static bool GetIsShown(Control c) => c.GetValue(IsShownProperty) == true;
    public static void SetIsShown(Control c, bool value) => c.SetValue(IsShownProperty, value);
    public static int GetOrder(Control c) => c.GetValue(OrderProperty);
    public static void SetOrder(Control c, int value) => c.SetValue(OrderProperty, value);
    public static double GetDistance(Control c) => c.GetValue(DistanceProperty);
    public static void SetDistance(Control c, double value) => c.SetValue(DistanceProperty, value);

    // Each piece takes this long, the next one starting a little after the one before: quick, so stepping through
    // never waits on it.
    private const double Duration = 0.38, Stagger = 0.06;

    /// <summary>Which showing is current, per panel (a newer one stops an older one still running).</summary>
    private static readonly ConditionalWeakTable<Control, Run> Runs = new();

    private sealed class Run
    {
        public int Generation;
    }

    static Reveal()
    {
        IsShownProperty.Changed.AddClassHandler<Control>((panel, e) =>
        {
            var shown = e.NewValue is true;
            panel.IsVisible = shown;
            var run = Runs.GetValue(panel, _ => new Run());
            run.Generation++;
            if (!shown) return;
            var generation = run.Generation;
            // Kept out of sight until its pieces are set to come in: templated content (a ContentControl's) only
            // exists after a layout pass, so they're gathered then, and nothing flashes up finished first.
            if (Motion.IsEnabled) panel.Opacity = 0;
            if (IsOnScreen(panel)) Later(panel, generation);
            else
            {
                // Shown before it's on screen (the first page): it comes in once it is.
                void Attached(object? s, VisualTreeAttachmentEventArgs a)
                {
                    panel.AttachedToVisualTree -= Attached;
                    if (run.Generation == generation) Later(panel, generation);
                }
                panel.AttachedToVisualTree += Attached;
            }
        });
    }

    private static void Later(Control panel, int generation) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Runs.TryGetValue(panel, out var run) && run.Generation == generation) Start(panel, generation);
        }, Avalonia.Threading.DispatcherPriority.Loaded);

    private static bool IsOnScreen(Visual visual) => TopLevel.GetTopLevel(visual) is not null;

    private static void Start(Control panel, int generation)
    {
        var pieces = panel.GetLogicalDescendants().OfType<Control>().Where(c => GetOrder(c) >= 0)
            .Select(c => (Control: c, Order: GetOrder(c), Shift: new TranslateTransform())).ToList();
        panel.Opacity = 1;
        if (pieces.Count == 0) return;
        var distance = GetDistance(panel);
        if (!Motion.IsEnabled)
        {
            foreach (var p in pieces)
            {
                p.Control.Opacity = 1;
                p.Control.RenderTransform = null;
            }
            return;
        }

        foreach (var p in pieces)
        {
            p.Control.Opacity = 0;
            p.Shift.Y = distance;
            p.Control.RenderTransform = p.Shift;
        }
        var start = Motion.Now;
        var run = Runs.GetValue(panel, _ => new Run());
        var last = pieces.Max(p => p.Order);

        void Frame()
        {
            if (run.Generation != generation) return;
            var now = Motion.Now;
            foreach (var (control, order, shift) in pieces)
            {
                var t = Math.Clamp((now - start - order * Stagger) / Duration, 0, 1);
                var eased = Ease.OutCubic(t);
                // Fully there a little before it stops moving: the motion settles, the piece is already readable.
                control.Opacity = Math.Clamp(t * 1.8, 0, 1);
                shift.Y = distance * (1 - eased);
            }
            if (now - start < last * Stagger + Duration && TopLevel.GetTopLevel(panel) is { } top)
                top.RequestAnimationFrame(_ => Frame());
            else
                foreach (var p in pieces) p.Control.RenderTransform = null;
        }

        Frame();
    }
}
