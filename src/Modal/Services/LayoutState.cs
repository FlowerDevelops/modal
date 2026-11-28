using CommunityToolkit.Mvvm.ComponentModel;

namespace Modal.Services;

/// <summary>
/// Which layout the window shows (Settings → Appearance → Layout), for a view that needs it in a binding: a separator
/// between two parts of a page shown only in Lines, and only while the part below it is shown too. (A "lines-only"
/// class can't do the second half: a bound IsVisible overrides a style.)
/// </summary>
public sealed partial class LayoutState : ObservableObject
{
    public static LayoutState Current { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCards))]
    private bool _isLines;

    public bool IsCards => !IsLines;
}
