using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace Modal.Controls;

/// <summary>
/// Files dropped from the PC onto part of a page (the Content tab, Files, a server's plugins): the area says whether
/// it takes them while they're dragged over, then gets their paths.
/// </summary>
public static class FileDrop
{
    /// <param name="accepts">Whether the area takes these files now (its drop zone shows while they're over it).</param>
    /// <param name="showZone">Shows or hides the area's "Drop to add" overlay.</param>
    /// <param name="drop">The files, dropped.</param>
    public static void Attach(Control area, Func<IReadOnlyList<string>, bool> accepts, Action<bool> showZone, Action<IReadOnlyList<string>> drop)
    {
        DragDrop.SetAllowDrop(area, true);

        void Over(object? sender, DragEventArgs e)
        {
            var ok = Paths(e) is { Count: > 0 } paths && accepts(paths);
            e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
            showZone(ok);
            e.Handled = true;
        }

        DragDrop.AddDragEnterHandler(area, Over);
        DragDrop.AddDragOverHandler(area, Over);
        DragDrop.AddDragLeaveHandler(area, (_, _) => showZone(false));
        DragDrop.AddDropHandler(area, (_, e) =>
        {
            showZone(false);
            var paths = Paths(e);
            if (paths.Count == 0 || !accepts(paths)) return;
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
            drop(paths);
        });
    }

    private static List<string> Paths(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? new List<string>();
}
