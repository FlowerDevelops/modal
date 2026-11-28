using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Modal.Services;

/// <summary>
/// The usage log (Settings → About, off unless turned on): what the player does, screen by screen, written to a plain
/// text file per day in logs/usage, so problems can be found by reading it afterwards (clicks on things that do
/// nothing, rapid repeated clicks, dialogs closed by accident, errors and slow loads). Only on this PC; nothing is
/// sent anywhere. Never typed passwords, and no ordinary typing, only what was left in a search or text box.
/// </summary>
public static class UsageLog
{
    private static readonly ConcurrentQueue<string> Pending = new();
    private static readonly List<string> Unwritten = new();
    private static string? _folder;
    private static Func<string> _where = () => "";
    private static Timer? _flush;

    public static bool IsOn { get; private set; }

    public static string Folder => _folder ?? "";

    /// <summary>Called once at start-up: where the files go, whether it's on, and how to name the current screen.</summary>
    public static void Start(string logsFolder, bool on, Func<string> where)
    {
        _folder = Path.Combine(logsFolder, "usage");
        _where = where;
        SetEnabled(on);
    }

    public static void SetEnabled(bool on)
    {
        if (on == IsOn) return;
        if (!on) Note("log", "Usage log turned off");
        IsOn = on;
        if (on)
        {
            _flush ??= new Timer(_ => Flush(), null, 1000, 1000);
            Note("log", $"Usage log on (Modal {Core.Net.ModalHttp.LauncherVersion}, {Environment.OSVersion.VersionString})");
            _ = Task.Run(DeleteOldFiles);
        }
        else
        {
            Flush();
        }
    }

    /// <summary>One line: the time, the screen, what kind of thing happened and what exactly.</summary>
    public static void Note(string kind, string what)
    {
        if (!IsOn) return;
        string where;
        try
        {
            where = Dispatcher.UIThread.CheckAccess() ? _where() : "";
        }
        catch
        {
            where = "";
        }
        Pending.Enqueue($"{DateTime.Now:HH:mm:ss.fff}  {where,-34} {kind,-10} {what.ReplaceLineEndings(" ")}");
    }

    /// <summary>Writes what's waiting (every second, and when Modal closes).</summary>
    public static void Flush()
    {
        if (_folder is null || Pending.IsEmpty) return;
        lock (Unwritten)
        {
            while (Pending.TryDequeue(out var line)) Unwritten.Add(line);
            if (Unwritten.Count == 0) return;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(_folder);
                    File.AppendAllLines(Path.Combine(_folder, $"usage-{DateTime.Now:yyyy-MM-dd}.log"), Unwritten, Encoding.UTF8);
                    Unwritten.Clear();
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(30); // something else has the file for a moment (a virus scanner, an editor)
                }
                catch
                {
                    break; // the log must never get in the way
                }
            }
            // Kept for the next try, but not without limit.
            if (Unwritten.Count > 5000) Unwritten.RemoveRange(0, Unwritten.Count - 5000);
        }
    }

    private static void DeleteOldFiles()
    {
        try
        {
            if (_folder is null || !Directory.Exists(_folder)) return;
            foreach (var file in Directory.GetFiles(_folder, "usage-*.log"))
                if (File.GetLastWriteTime(file) < DateTime.Now.AddDays(-30)) File.Delete(file);
        }
        catch
        {
            // next time
        }
    }

    // ------------------------------------------------------------ describing what was clicked

    /// <summary>"Button "Install" (Sodium)": the control, its label, and the item it belongs to.</summary>
    public static string Describe(object? target)
    {
        if (target is not Control control) return target?.GetType().Name ?? "nothing";
        var label = Label(control);
        var item = ItemOf(control);
        var text = control.GetType().Name;
        if (label is { Length: > 0 }) text += $" \"{Shorten(label, 60)}\"";
        else if (control.Name is { Length: > 0 } name) text += $" #{name}";
        // An unnamed, wordless panel says little by itself: say which named part of the window it's in.
        else if (control.GetVisualAncestors().OfType<Control>().FirstOrDefault(a => a.Name is { Length: > 0 }) is { } area)
            text += $" in #{area.Name}";
        if (item is { Length: > 0 } && item != label) text += $" ({Shorten(item, 50)})";
        return text;
    }

    private static string? Label(Control control)
    {
        if (AutomationProperties.GetName(control) is { Length: > 0 } automation) return automation;
        if (control is TextBox box) return box.PlaceholderText ?? box.Name; // not what's typed in it
        if (control is ContentControl { Content: string content } && content.Length > 0) return content;
        // The words on it (a button's text, a card's title).
        var words = control.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(t.Text))
            .Select(t => t.Text!.Trim())
            .Take(2)
            .ToList();
        if (words.Count > 0) return string.Join(" · ", words);
        if (control is TextBlock { Text: { Length: > 0 } own }) return own;
        return ToolTip.GetTip(control) as string;
    }

    /// <summary>The name of the thing a row or card shows (a project, an instance), if it's one of a list.</summary>
    private static string? ItemOf(Control control)
    {
        var data = control.DataContext;
        if (data is null || control.FindAncestorOfType<ItemsControl>() is not { } list || ReferenceEquals(list.DataContext, data)) return null;
        foreach (var name in new[] { "Title", "Name", "Label", "DisplayName" })
            if (data.GetType().GetProperty(name)?.GetValue(data) is string value && value.Length > 0) return value;
        return null;
    }

    private static string Shorten(string text, int max)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    // ------------------------------------------------------------ watching the window

    /// <summary>Hooks the window's input: clicks, choices, keys, text left in boxes, tooltips, the window itself.</summary>
    public static void Watch(Window window)
    {
        Button.ClickEvent.AddClassHandler<Button>((button, _) =>
        {
            var state = button is ToggleButton toggle ? toggle.IsChecked switch { true => " → on", false => " → off", _ => " → mixed" } : "";
            Note("click", Describe(button) + state);
        }, handledEventsToo: true);

        // A press that nothing took (no button, list, box or handler of its own): a click on something that does
        // nothing, which often means it looks clickable but isn't.
        window.AddHandler(InputElement.PointerPressedEvent, (_, e) => NoteRapidClicks(e.GetPosition(window), e.Source),
            RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.Handled && e.GetCurrentPoint(window).Properties.IsLeftButtonPressed)
                Note("dead-click", "on " + WhatsUnder(window, e.GetPosition(window), e.Source));
        }, RoutingStrategies.Bubble, handledEventsToo: true);

        window.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            var props = e.GetCurrentPoint(window).Properties;
            if (props.IsRightButtonPressed) Note("right-click", "on " + Describe(e.Source));
            else if (props.IsXButton1Pressed) Note("mouse-back", "");
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        // Shortcuts and special keys, never ordinary typing.
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            var special = e.Key is Key.Escape or Key.Enter or Key.Tab or Key.Delete or Key.Back or (>= Key.F1 and <= Key.F24)
                          || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            if (!special || e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
            if (e.Key == Key.Back && e.Source is TextBox) return; // editing text
            Note("key", (e.KeyModifiers == KeyModifiers.None ? "" : e.KeyModifiers + "+") + e.Key + (e.Source is Control c ? " in " + Describe(c) : ""));
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        // What was typed in a text box (a search, a name), once the typing has paused; never a password.
        var typing = new ConditionalWeakTable<TextBox, IDisposable>();
        TextBox.TextChangedEvent.AddClassHandler<TextBox>((box, _) =>
        {
            if (!box.IsFocused) return; // filled in by the app, not typed
            if (typing.TryGetValue(box, out var pending)) pending.Dispose();
            typing.AddOrUpdate(box, DispatcherTimer.RunOnce(() =>
            {
                var what = box.PasswordChar != default ? "(hidden)" : $"\"{Shorten(box.Text ?? "", 80)}\"";
                Note("typed", $"{what} in {box.PlaceholderText ?? box.Name ?? "a text box"}");
            }, TimeSpan.FromSeconds(1.5)));
        }, handledEventsToo: true);

        // Picking from a dropdown or list (only when the player did it: there was input just before).
        SelectingItemsControl.SelectionChangedEvent.AddClassHandler<SelectingItemsControl>((list, e) =>
        {
            // Only when the player did it: their last click or key was in this list (or its dropdown, which belongs
            // to it as a logical child), not a page setting its own defaults as it loads.
            if (e.AddedItems.Count == 0 || DateTime.UtcNow - _lastInput > TimeSpan.FromSeconds(1)) return;
            if (_lastTarget is not { } target || !(ReferenceEquals(target, list) || list.IsVisualAncestorOf(target)
                                                   || target.GetLogicalAncestors().Contains(list))) return;
            var picked = e.AddedItems[0];
            var text = picked is Control c ? Describe(c) : ItemText(picked);
            Note("picked", $"{text} in {list.GetType().Name}{(list.Name is { Length: > 0 } n ? " #" + n : "")}");
        }, handledEventsToo: true);
        // Lists select on the press, so the press counts as input too.
        void Input(RoutedEventArgs e)
        {
            _lastInput = DateTime.UtcNow;
            _lastTarget = e.Source as Visual;
        }
        window.AddHandler(InputElement.PointerPressedEvent, (_, e) => Input(e), RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerReleasedEvent, (_, e) => Input(e), RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) => Input(e), RoutingStrategies.Tunnel, handledEventsToo: true);

        // Lingering on something long enough to bring up its tooltip.
        ToolTip.ToolTipOpeningEvent.AddClassHandler(typeof(Control), (sender, _) =>
        {
            if (sender is Control c && ToolTip.GetTip(c) is { } tip) Note("tooltip", $"\"{Shorten(tip as string ?? tip.ToString() ?? "", 60)}\" on {c.GetType().Name}");
        }, handledEventsToo: true);

        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty) Note("window", e.NewValue?.ToString() ?? "");
        };
        window.Activated += (_, _) => Note("window", "came back to Modal");
        window.Deactivated += (_, _) => Note("window", "switched away");
        IDisposable? resized = null;
        window.SizeChanged += (_, e) =>
        {
            // Once the dragging has stopped.
            resized?.Dispose();
            resized = DispatcherTimer.RunOnce(() => Note("window", $"resized to {e.NewSize.Width:0} × {e.NewSize.Height:0}"), TimeSpan.FromMilliseconds(600));
        };
    }

    private static DateTime _lastInput;
    private static Visual? _lastTarget;
    private static readonly List<(DateTime At, Point Where)> Presses = new();

    /// <summary>Three or more clicks in the same spot within a second: impatience, or something not responding.</summary>
    private static void NoteRapidClicks(Point point, object? source)
    {
        var now = DateTime.UtcNow;
        Presses.RemoveAll(p => now - p.At > TimeSpan.FromSeconds(1) || Math.Abs(p.Where.X - point.X) + Math.Abs(p.Where.Y - point.Y) > 40);
        Presses.Add((now, point));
        if (Presses.Count == 3) Note("rapid", "3 clicks within a second on " + Describe(source));
    }

    /// <summary>
    /// What the pointer was on, as the player saw it: the words or icon on top at that spot (the element that took
    /// the press is often an invisible panel), then what that is part of.
    /// </summary>
    private static string WhatsUnder(Window window, Point point, object? source)
    {
        foreach (var visual in window.GetVisualsAt(point))
        {
            if (visual is TextBlock { Text: { Length: > 0 } text } && visual.IsEffectivelyVisible)
                return $"\"{Shorten(text, 60)}\" (text, in {Describe(source)})";
            if (visual is Modal.UI.Controls.LucideIcon icon && icon.IsEffectivelyVisible)
                return $"{icon.Kind} icon (in {Describe(source)})";
            if (visual is Image && visual.IsEffectivelyVisible)
                return $"an image (in {Describe(source)})";
        }
        return Describe(source);
    }

    private static string ItemText(object? item)
    {
        if (item is null) return "nothing";
        foreach (var name in new[] { "Title", "Name", "Label", "DisplayName" })
            if (item.GetType().GetProperty(name)?.GetValue(item) is string value && value.Length > 0) return $"\"{Shorten(value, 50)}\"";
        return $"\"{Shorten(Convert.ToString(item, CultureInfo.CurrentCulture) ?? "", 50)}\"";
    }
}
