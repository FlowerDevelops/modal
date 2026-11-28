using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Modal.UI.Controls;

/// <summary>
/// When tooltips appear. The first one waits a while, so tips don't pop up while the pointer is just passing over
/// things. Once one has shown, the next ones follow quickly, as long as the pointer moves on to them within a few
/// seconds of the last one closing (scanning a row of icons, say). Also places tips on small controls.
/// </summary>
public static class ToolTipTiming
{
    /// <summary>Hover this long before the first tip shows.</summary>
    public const int FirstDelay = 1500;

    /// <summary>Hover this long when another tip is showing, or closed less than <see cref="WarmFor"/> ago.</summary>
    public const int NextDelay = 400;

    public static readonly TimeSpan WarmFor = TimeSpan.FromSeconds(4);

    /// <summary>The same for the narrow sidebar's page names.</summary>
    public const int SidebarFirstDelay = 300, SidebarNextDelay = 60;

    private static bool _installed;
    private static bool _tipOpen;
    private static DateTime _lastClosed = DateTime.MinValue;

    /// <summary>Times every tooltip in the app; call once at startup.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        // Entering a control comes before Avalonia's tooltip service looks at it, so its delay is set in time.
        InputElement.PointerEnteredEvent.AddClassHandler<Control>(OnEntered, RoutingStrategies.Direct, handledEventsToo: true);
        ToolTip.ToolTipOpeningEvent.AddClassHandler(typeof(Control), (_, _) => _tipOpen = true, handledEventsToo: true);
        ToolTip.ToolTipClosingEvent.AddClassHandler(typeof(Control), (_, _) =>
        {
            _tipOpen = false;
            _lastClosed = DateTime.UtcNow;
        }, handledEventsToo: true);
    }

    private static bool IsWarm => _tipOpen || DateTime.UtcNow - _lastClosed < WarmFor;

    private static void OnEntered(Control control, PointerEventArgs e)
    {
        if (ToolTip.GetTip(control) is null) return;
        // The narrow sidebar's page names are the only way to tell its icons apart: quick to show, and moving down the
        // list, each next name follows almost at once.
        if (control.Classes.Contains("navtip")) ToolTip.SetShowDelay(control, IsWarm ? SidebarNextDelay : SidebarFirstDelay);
        else ToolTip.SetShowDelay(control, IsWarm ? NextDelay : FirstDelay);
        // Avalonia's own rule would show the next tip at once; the delay above takes its place.
        ToolTip.SetBetweenShowDelay(control, -1);
        // Small controls (buttons, icons) get theirs just below them rather than trailing the pointer.
        if (ToolTip.GetPlacement(control) == PlacementMode.Pointer && control.Bounds.Height <= 56)
        {
            ToolTip.SetPlacement(control, PlacementMode.Bottom);
            ToolTip.SetVerticalOffset(control, 6);
        }
    }
}
