using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.UI.Icons;

namespace Modal.Services;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

public sealed partial class ToastViewModel : ObservableObject
{
    private readonly Action<ToastViewModel> _dismiss;
    private readonly Action? _action;

    public ToastViewModel(ToastKind kind, string title, string? message, string? actionText, Action? action,
        Action<ToastViewModel> dismiss)
    {
        Kind = kind;
        Title = title;
        Message = message;
        ActionText = actionText;
        _action = action;
        _dismiss = dismiss;
    }

    public ToastKind Kind { get; }
    public string Title { get; }
    public string? Message { get; }
    public string? ActionText { get; }
    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);
    public bool HasAction => ActionText is not null;

    public LucideIconKind Icon => Kind switch
    {
        ToastKind.Success => LucideIconKind.CircleCheck,
        ToastKind.Warning => LucideIconKind.TriangleAlert,
        ToastKind.Error => LucideIconKind.CircleAlert,
        _ => LucideIconKind.Info,
    };

    public bool IsSuccess => Kind == ToastKind.Success;
    public bool IsWarning => Kind == ToastKind.Warning;
    public bool IsError => Kind == ToastKind.Error;
    public bool IsInfo => Kind == ToastKind.Info;

    /// <summary>Set a moment after it's added, which slides it in.</summary>
    [ObservableProperty] private bool _isShown;

    /// <summary>Set when it goes away, which slides it out before it's removed.</summary>
    [ObservableProperty] private bool _isLeaving;

    [RelayCommand]
    private void Act()
    {
        _action?.Invoke();
        _dismiss(this);
    }

    [RelayCommand]
    private void Dismiss() => _dismiss(this);
}

/// <summary>Small, self-dismissing notifications in the bottom-right corner.</summary>
public sealed class ToastService
{
    public ObservableCollection<ToastViewModel> Items { get; } = new();

    public void Show(ToastKind kind, string title, string? message = null, string? actionText = null, Action? action = null)
    {
        UsageLog.Note("message", $"{kind}: {title}{(message is null ? "" : " — " + message)}");
        Dispatcher.UIThread.Post(() =>
        {
            var toast = new ToastViewModel(kind, title, message, actionText, action, Remove);
            Items.Add(toast);
            foreach (var old in Items.Where(t => !t.IsLeaving).SkipLast(4).ToList()) Remove(old);
            // Shown after it has been drawn once in its starting place, so it slides in rather than popping up.
            DispatcherTimer.RunOnce(() => toast.IsShown = true, TimeSpan.FromMilliseconds(30));

            var lifetime = kind == ToastKind.Error || actionText is not null ? TimeSpan.FromSeconds(9) : TimeSpan.FromSeconds(5);
            DispatcherTimer.RunOnce(() => Remove(toast), lifetime);
        });
    }

    private static readonly TimeSpan LeaveDuration = TimeSpan.FromMilliseconds(340);

    public void Success(string title, string? message = null) => Show(ToastKind.Success, title, message);
    public void Info(string title, string? message = null) => Show(ToastKind.Info, title, message);
    public void Warning(string title, string? message = null) => Show(ToastKind.Warning, title, message);
    public void Error(string title, string? message = null, string? actionText = null, Action? action = null)
        => Show(ToastKind.Error, title, message, actionText, action);

    /// <summary>Slides the toast out, then takes it away.</summary>
    private void Remove(ToastViewModel toast)
    {
        if (toast.IsLeaving || !Items.Contains(toast)) return;
        toast.IsLeaving = true;
        DispatcherTimer.RunOnce(() => Items.Remove(toast), LeaveDuration);
    }
}
