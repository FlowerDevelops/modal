using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Services;

namespace Modal.ViewModels;

public sealed partial class LightboxImage(string url, string thumbnailUrl, string? title, string? description, int index) : ObservableObject
{
    public string Url { get; } = url;
    public string ThumbnailUrl { get; } = thumbnailUrl;
    public string? Title { get; } = title;
    public string? Description { get; } = description;
    public int Index { get; } = index;
    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    /// <summary>Highlights its thumbnail in the filmstrip.</summary>
    [ObservableProperty] private bool _isCurrent;
}

/// <summary>
/// The full-window image viewer: it covers the whole window (sidebar included), with a filmstrip of the other
/// images. The window's Escape and arrow-key bindings go to the commands below, which only run while it's open.
/// </summary>
public sealed partial class LightboxViewModel : ObservableObject
{
    public ObservableCollection<LightboxImage> Images { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Counter), nameof(OpenTip))]
    private LightboxImage? _current;

    /// <summary>
    /// Showing. Its own state rather than "a picture is set": closing fades the viewer out exactly as it was. Clearing the
    /// picture at once collapsed its caption and filmstrip mid-fade, so the controls dropped before the viewer went.
    /// The picture is let go once the fade is over (<see cref="ClearDelay"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CloseCommand), nameof(NextCommand), nameof(PreviousCommand))]
    private bool _isOpen;

    /// <summary>A little longer than the viewer's fade (0.2 s, AppStyles).</summary>
    private static readonly TimeSpan ClearDelay = TimeSpan.FromMilliseconds(300);

    private int _closings;

    /// <summary>What the pictures belong to (shown in the top bar), e.g. the project's name.</summary>
    [ObservableProperty] private string _subject = "";

    /// <summary>Zoomed in: the picture takes the whole window and the viewer's controls step aside.</summary>
    [ObservableProperty] private bool _isZoomed;

    /// <summary>Escape: zooms out first, then closes.</summary>
    public void Dismiss()
    {
        if (IsZoomed) IsZoomed = false;
        else Close();
    }

    public bool HasMany => Images.Count > 1;
    public string Counter => Current is null ? "" : $"{Current.Index + 1} / {Images.Count}";

    partial void OnCurrentChanged(LightboxImage? oldValue, LightboxImage? newValue)
    {
        if (oldValue is not null) oldValue.IsCurrent = false;
        if (newValue is not null) newValue.IsCurrent = true;
    }

    public void Show(IEnumerable<LightboxImage> images, int index, string subject)
    {
        Images.Clear();
        foreach (var image in images) Images.Add(image);
        Subject = subject;
        OnPropertyChanged(nameof(HasMany));
        Current = Images.Count == 0 ? null : Images[Math.Clamp(index, 0, Images.Count - 1)];
        _closings++; // a close still fading must not clear what's shown now
        IsOpen = Current is not null;
    }

    [RelayCommand(CanExecute = nameof(IsOpen))]
    private void Close()
    {
        IsZoomed = false;
        IsOpen = false;
        var closing = ++_closings;
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (closing == _closings && !IsOpen) Current = null;
        }, ClearDelay);
    }

    [RelayCommand(CanExecute = nameof(IsOpen))]
    private void Next() => Step(1);

    [RelayCommand(CanExecute = nameof(IsOpen))]
    private void Previous() => Step(-1);

    [RelayCommand]
    private void Select(LightboxImage image) => Current = image;

    /// <summary>Screenshots open in the PC's picture viewer, web pictures in the browser.</summary>
    public string OpenTip => Current is { } image && ImageCache.IsLocal(image.Url)
        ? "Open the picture in your picture viewer"
        : "Open the full picture in your browser";

    [RelayCommand]
    private void OpenInBrowser()
    {
        if (Current is not { } image) return;
        if (ImageCache.IsLocal(image.Url)) Platform.OpenFile(image.Url);
        else Platform.OpenUrl(image.Url);
    }

    private void Step(int delta)
    {
        if (Current is not { } current || Images.Count == 0) return;
        Current = Images[((current.Index + delta) % Images.Count + Images.Count) % Images.Count];
    }
}
