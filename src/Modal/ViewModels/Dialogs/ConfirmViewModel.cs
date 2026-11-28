using CommunityToolkit.Mvvm.Input;
using Modal.Services;
using Modal.UI.Icons;

namespace Modal.ViewModels.Dialogs;

public sealed partial class ConfirmViewModel : DialogViewModel
{
    private ConfirmViewModel(string title, string message, string confirmText, bool danger)
    {
        Title = title;
        Message = message;
        ConfirmText = confirmText;
        IsDanger = danger;
    }

    public string Title { get; }
    public string Message { get; }
    public string ConfirmText { get; }
    public bool IsDanger { get; }
    public bool IsNotDanger => !IsDanger;
    public LucideIconKind Icon => IsDanger ? LucideIconKind.TriangleAlert : LucideIconKind.Info;

    public static async Task<bool> ShowAsync(AppServices services, string title, string message, string confirmText, bool danger = false)
        => await services.Dialogs.ShowAsync(new ConfirmViewModel(title, message, confirmText, danger)) is true;

    [RelayCommand]
    private void Confirm() => Close(true);

    [RelayCommand]
    private void Cancel() => Close(false);
}
