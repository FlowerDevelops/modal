using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Modal.Controls;

/// <summary>
/// The text cursor shows only where there's text under the pointer, as in a browser: over a selectable block's
/// empty space (past the end of a line, beside a short paragraph, below the last line) the pointer stays an arrow,
/// hovering or mid-drag.
/// </summary>
public static class TextCursors
{
    public static readonly Cursor Text = new(StandardCursorType.Ibeam);
    public static readonly Cursor Link = new(StandardCursorType.Hand);
    public static readonly Cursor Arrow = Cursor.Default;

    /// <summary>For every selectable text block (rich ones choose their own, for links).</summary>
    public static void Register()
    {
        InputElement.PointerMovedEvent.AddClassHandler<SelectableTextBlock>((block, e) =>
        {
            if (block is RichTextBlock) return;
            Set(block, IsOverText(block, e.GetPosition(block)) ? Text : Arrow);
        }, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Sets a cursor without making a new one on every pointer move.</summary>
    public static void Set(InputElement element, Cursor cursor)
    {
        if (!ReferenceEquals(element.Cursor, cursor)) element.Cursor = cursor;
    }

    /// <summary>Whether a point (in the block's coordinates) is on one of its drawn lines of text.</summary>
    public static bool IsOverText(TextBlock block, Point point)
    {
        if (string.IsNullOrEmpty(block.Text) && block.Inlines is not { Count: > 0 }) return false;
        var layout = block.TextLayout;
        var local = point - new Point(block.Padding.Left, block.Padding.Top);
        if (local.X < 0 || local.Y < 0) return false;
        var top = 0.0;
        foreach (var line in layout.TextLines)
        {
            if (local.Y < top + line.Height)
                return line.Width > 0 && local.X >= line.Start - 1 && local.X <= line.Start + line.Width + 1;
            top += line.Height;
        }
        return false;
    }
}
