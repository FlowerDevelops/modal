using System.Reflection;
using Avalonia;
using Avalonia.Controls;

namespace Modal.UI.Controls;

/// <summary>
/// Where tooltips appear and how they come in. Every tooltip sits just above what it's about, centred on it (rather
/// than under the pointer, wherever that happens to be), with a little pointer at its bottom towards it; the sidebar
/// puts its own beside each row (the "navtip" styles), the pointer then on its left. They come out of what they
/// belong to (the "motion", "side" and "below" classes the tooltip styles use). With motion off they only fade.
/// </summary>
public static class ToolTips
{
    /// <summary>The gap between a tooltip's pointer and what it's about.</summary>
    public const double Gap = 2;

    /// <summary>Where Avalonia keeps the tooltip control on its owner (not public).</summary>
    private static readonly AvaloniaProperty? TipControlProperty =
        typeof(ToolTip).GetField("ToolTipProperty", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as AvaloniaProperty;

    public static void Install()
    {
        // Given as a control gets its tip (Avalonia keeps the default for all controls on Control itself). The sidebar's
        // rows ("navtip") keep theirs, from their styles; so does a control that chose its own.
        ToolTip.TipProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (e.OldValue is not null || control.Classes.Contains("navtip") || control.IsSet(ToolTip.PlacementProperty)) return;
            control.SetValue(ToolTip.PlacementProperty, PlacementMode.Top);
            if (!control.IsSet(ToolTip.VerticalOffsetProperty)) control.SetValue(ToolTip.VerticalOffsetProperty, -Gap);
        });

        // As it opens, before it's drawn: which way it moves and where its pointer goes. (Set any later, the change
        // restarted its animation from invisible: a blink.)
        ToolTip.IsOpenProperty.Changed.AddClassHandler<Control>((owner, e) =>
        {
            if (e.NewValue is not true || TipControlProperty is null || owner.GetValue(TipControlProperty) is not ToolTip tip) return;
            Mark(tip, ToolTip.GetPlacement(owner));
        });
    }

    private static void Mark(ToolTip tip, PlacementMode placement)
    {
        tip.Classes.Set("motion", Motion.IsEnabled);
        tip.Classes.Set("side", placement is PlacementMode.Right or PlacementMode.RightEdgeAlignedTop or PlacementMode.RightEdgeAlignedBottom);
        tip.Classes.Set("below", placement is PlacementMode.Bottom or PlacementMode.BottomEdgeAlignedLeft or PlacementMode.BottomEdgeAlignedRight);
    }
}
