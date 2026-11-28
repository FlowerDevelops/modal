using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Skins;
using Modal.Services;

namespace Modal.ViewModels.Dialogs;

/// <summary>Asks for a player name and fetches that player's current skin.</summary>
public sealed partial class ImportSkinViewModel : DialogViewModel
{
    private CancellationTokenSource? _cts;

    public static async Task<PlayerSkin?> ShowAsync(AppServices services)
        => await services.Dialogs.ShowAsync(new ImportSkinViewModel()) as PlayerSkin;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private string _username = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private bool _isBusy;

    [ObservableProperty] private string? _error;

    public override bool CanDismiss => !IsBusy;

    public override void OnClosed() => _cts?.Cancel();

    private bool CanImport() => !IsBusy && Username.Trim().Length >= 3;

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task ImportAsync()
    {
        IsBusy = true;
        Error = null;
        _cts = new CancellationTokenSource();
        try
        {
            Close(await SkinService.GetPlayerSkinAsync(Username, _cts.Token));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Error = ex is HttpRequestException ? "Couldn't reach Mojang. Check your internet connection." : ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => Dismiss();
}
