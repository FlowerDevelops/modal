using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Auth;
using Modal.Services;

namespace Modal.ViewModels.Dialogs;

public enum LoginStep
{
    Intro,
    Browser,
    DeviceCode,
    Working,
    Success,
    Error,
}

/// <summary>
/// The Microsoft sign-in flow. The default path opens the system browser (so password managers,
/// passkeys and 2FA all work) and catches the redirect locally; a device code is offered for
/// signing in on another device.
/// </summary>
public sealed partial class LoginViewModel : DialogViewModel
{
    private readonly AppServices _services;
    private CancellationTokenSource? _cts;

    private LoginViewModel(AppServices services)
    {
        _services = services;
        _step = LoginStep.Intro;
    }

    public static async Task<MinecraftAccount?> ShowAsync(AppServices services)
        => await services.Dialogs.ShowAsync(new LoginViewModel(services)) as MinecraftAccount;

    /// <summary>
    /// The same sign-in shown inside another screen (the welcome tour), which has its own intro and its own way back:
    /// no intro or close button here, and no fixed width. <see cref="DialogViewModel.Result"/> says how it ended.
    /// </summary>
    public static LoginViewModel Inline(AppServices services) => new(services) { IsInline = true };

    public bool IsInline { get; private init; }

    /// <summary>Its width as a dialog; inside another screen it takes the room it's given.</summary>
    public double ViewWidth => IsInline ? double.NaN : 480;

    public bool ShowIntro => IsIntro && !IsInline;
    public bool ShowClose => CanDismiss && !IsInline;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIntro), nameof(IsBrowser), nameof(IsDeviceCode),
        nameof(IsWorking), nameof(IsSuccess), nameof(IsError), nameof(CanDismiss), nameof(ShowIntro), nameof(ShowClose))]
    private LoginStep _step;

    public bool IsIntro => Step == LoginStep.Intro;
    public bool IsBrowser => Step == LoginStep.Browser;
    public bool IsDeviceCode => Step == LoginStep.DeviceCode;
    public bool IsWorking => Step == LoginStep.Working;
    public bool IsSuccess => Step == LoginStep.Success;
    public bool IsError => Step == LoginStep.Error;

    public override bool CanDismiss => Step is not (LoginStep.Working or LoginStep.Success);

    [ObservableProperty] private string? _userCode;
    [ObservableProperty] private string? _verificationUri;
    [ObservableProperty] private string? _authUrl;
    [ObservableProperty] private string _workingText = "Signing in";
    [ObservableProperty] private string? _errorText;
    [ObservableProperty] private string? _accountName;
    [ObservableProperty] private string? _skinUrl;

    public override void OnClosed() => _cts?.Cancel();

    // ------------------------------------------------------------ flows

    /// <summary>True while signing in through Modal's own window (rather than the system browser).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrowserTitle), nameof(BrowserText), nameof(ShowBrowserActions))]
    private bool _isEmbeddedSignIn;

    public string BrowserTitle => IsEmbeddedSignIn ? "Finish signing in" : "Continue in your browser";

    public string BrowserText => IsEmbeddedSignIn
        ? "Sign in with Microsoft in the window that just opened. It closes by itself when you're done."
        : "We opened Microsoft's sign-in page. Finish there and you'll be brought right back.";

    public bool ShowBrowserActions => !IsEmbeddedSignIn;

    /// <summary>The system-browser route needs http://localhost registered, and only works for Azure app ids.</summary>
    public bool CanUseSystemBrowser => !_services.Auth.UsesLegacyApp;

    /// <summary>"Continue with Microsoft": a Modal sign-in window that adapts to the app's redirect address.</summary>
    [RelayCommand]
    private async Task SignInAsync()
    {
        if (!(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) || !SignInWindow.IsAvailable())
        {
            // No browser engine for an in-app window: Azure ids can use the browser, legacy ids a code.
            if (CanUseSystemBrowser) await SignInWithBrowserAsync();
            else await UseDeviceCodeAsync();
            return;
        }

        if (_services.MainWindow is not { } owner) return;
        var ct = Restart();
        IsEmbeddedSignIn = true;
        Step = LoginStep.Browser;
        using var window = new SignInWindow(owner, Path.Combine(_services.Paths.Cache, "webview2"));
        try
        {
            var settings = _services.Settings.Current;
            var (tokens, redirect) = await _services.Auth.SignInWithWindowAsync(window, settings.MicrosoftRedirectUri, ct);
            window.Dispose();
            if (settings.MicrosoftRedirectUri != redirect)
            {
                settings.MicrosoftRedirectUri = redirect;
                _services.Settings.Save();
            }
            await CompleteAsync(tokens, ct);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // The player went back or closed the dialog; nothing to report.
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>"Use my browser instead": the system browser with a temporary local listener.</summary>
    [RelayCommand]
    private async Task SignInWithBrowserAsync()
    {
        var ct = Restart();
        IsEmbeddedSignIn = false;
        Step = LoginStep.Browser;
        try
        {
            var tokens = await _services.Auth.SignInWithBrowserAsync(uri =>
            {
                AuthUrl = uri.ToString();
                Platform.OpenUrl(AuthUrl);
            }, ct);
            await CompleteAsync(tokens, ct);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // The player went back or closed the dialog; nothing to report.
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    [RelayCommand]
    private async Task UseDeviceCodeAsync()
    {
        var ct = Restart();
        Step = LoginStep.Working;
        WorkingText = "Getting a sign-in code";
        try
        {
            var info = await _services.Auth.StartDeviceCodeAsync(ct);
            UserCode = info.UserCode;
            VerificationUri = info.VerificationUri;
            Step = LoginStep.DeviceCode;
            var tokens = await _services.Auth.CompleteDeviceCodeAsync(info, ct);
            await CompleteAsync(tokens, ct);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // The player went back or closed the dialog; nothing to report.
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private async Task CompleteAsync(MicrosoftTokens tokens, CancellationToken ct)
    {
        Step = LoginStep.Working;
        WorkingText = "Signing in to Xbox Live";
        var account = await _services.Accounts.AddAsync(tokens, new Progress<string>(s => WorkingText = s), ct);
        AccountName = account.Username;
        SkinUrl = account.SkinUrl;
        Step = LoginStep.Success;
        await Task.Delay(1300, ct);
        Close(account);
    }

    private void Fail(Exception ex)
    {
        ErrorText = ex switch
        {
            AuthException => ex.Message,
            HttpRequestException => "Couldn't reach Microsoft. Check your internet connection and try again.",
            _ => "Something went wrong while signing in: " + ex.Message,
        };
        Step = LoginStep.Error;
    }

    private CancellationToken Restart()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        return _cts.Token;
    }

    // ------------------------------------------------------------ small actions

    [RelayCommand]
    private void Back()
    {
        _cts?.Cancel();
        Step = LoginStep.Intro;
    }

    [RelayCommand]
    private void ReopenBrowser()
    {
        if (AuthUrl is not null) Platform.OpenUrl(AuthUrl);
    }

    [RelayCommand]
    private async Task CopyAuthLinkAsync()
    {
        if (AuthUrl is not null && await Platform.CopyAsync(AuthUrl)) _services.Toasts.Success("Link copied");
    }

    [RelayCommand]
    private async Task CopyCodeAsync()
    {
        if (UserCode is not null && await Platform.CopyAsync(UserCode)) _services.Toasts.Success("Code copied");
    }

    [RelayCommand]
    private void OpenVerificationPage()
    {
        if (VerificationUri is not null) Platform.OpenUrl(VerificationUri);
    }

    [RelayCommand]
    private void Cancel() => Dismiss();
}
