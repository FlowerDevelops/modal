using System.Runtime.Versioning;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Modal.Core.Auth;

namespace Modal.Services;

/// <summary>
/// The Microsoft sign-in window. It watches every navigation: when Microsoft sends the page to the
/// redirect address it hands that URL back, and when Microsoft shows one of its error pages (for
/// example "redirect_uri is not valid") it reports that instead, so the sign-in can adapt rather than
/// leaving the player stuck on an error. One window is reused across retries.
/// </summary>
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("linux")]
public sealed class SignInWindow : IAuthWindow, IDisposable
{
    private readonly TopLevel _owner;
    private readonly string _dataFolder;
    private NativeWebDialog? _dialog;
    private TaskCompletionSource<AuthWindowResult>? _pending;
    private Uri? _redirect;
    private bool _closed;

    /// <param name="owner">The window the sign-in window belongs to.</param>
    /// <param name="dataFolder">Where the browser engine may keep its working files.</param>
    public SignInWindow(TopLevel owner, string dataFolder)
    {
        _owner = owner;
        _dataFolder = dataFolder;
    }

    public Task<AuthWindowResult> NavigateAsync(Uri requestUri, Uri redirectUri, CancellationToken ct)
    {
        if (_closed) return Task.FromResult(new AuthWindowResult(AuthWindowOutcome.Closed));

        _redirect = redirectUri;
        _pending = new TaskCompletionSource<AuthWindowResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = _pending;
        ct.Register(() => Dispatcher.UIThread.Post(Dispose));

        try
        {
            EnsureDialog();
            _dialog!.Navigate(requestUri);
        }
        catch (Exception ex) when (ex is not AuthException)
        {
            throw new AuthException("Couldn't open the sign-in window. Try \"Sign in on another device\" instead.", ex);
        }
        return pending.Task;
    }

    private void EnsureDialog()
    {
        if (_dialog is not null) return;

        var dialog = new NativeWebDialog { Title = "Sign in to Modal" };
        dialog.EnvironmentRequested += (_, e) =>
        {
            if (e is WindowsWebView2EnvironmentRequestedEventArgs webView2)
            {
                // Keep WebView2's files with Modal's cache, and keep nothing from the sign-in.
                webView2.UserDataFolder = _dataFolder;
                webView2.IsInPrivateModeEnabled = true;
            }
        };
        dialog.NavigationStarted += OnNavigationStarted;
        dialog.NavigationCompleted += OnNavigationCompleted;
        dialog.Closing += (_, _) =>
        {
            _closed = true;
            _pending?.TrySetResult(new AuthWindowResult(AuthWindowOutcome.Closed));
        };

        _dialog = dialog;
        dialog.Show(_owner);
        dialog.Resize(500, 680);
    }

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        if (e.Request is not { } uri || _redirect is null || !IsRedirect(uri, _redirect)) return;

        // Don't actually load the redirect page (localhost has nothing listening): just take the URL.
        e.Cancel = true;
        _pending?.TrySetResult(new AuthWindowResult(AuthWindowOutcome.Callback, uri));
    }

    private async void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (_dialog is null || _pending is not { Task.IsCompleted: false } pending) return;

        string text;
        try
        {
            var raw = await _dialog.InvokeScript("document.body ? document.body.innerText : ''") ?? "";
            text = raw.StartsWith('"') ? JsonSerializer.Deserialize<string>(raw) ?? "" : raw;
        }
        catch
        {
            return; // the page navigated away while we were reading it
        }

        if (MicrosoftAuthService.IsRedirectRejectedPage(text))
            pending.TrySetResult(new AuthWindowResult(AuthWindowOutcome.RedirectRejected, PageText: text));
        else if (MicrosoftAuthService.IsErrorPage(text))
            pending.TrySetResult(new AuthWindowResult(AuthWindowOutcome.PageError, PageText: text));
    }

    /// <summary>
    /// Whether the sign-in window can run. On Windows it needs the Microsoft Edge WebView2 runtime,
    /// which ships with Windows 11 and almost every Windows 10 PC; without it Modal uses the browser.
    /// </summary>
    public static bool IsAvailable()
    {
        if (!OperatingSystem.IsWindows()) return true;
        const string key = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        foreach (var path in new[] { @"SOFTWARE\WOW6432Node\" + key, @"SOFTWARE\" + key })
        {
            foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
            {
                using var k = hive.OpenSubKey(path);
                if (k?.GetValue("pv") is string version && version.Length > 0 && version != "0.0.0.0") return true;
            }
        }
        return false;
    }

    /// <summary>Same scheme, host and path; the port is ignored for localhost, as Microsoft does.</summary>
    private static bool IsRedirect(Uri candidate, Uri redirect)
    {
        if (!string.Equals(candidate.Scheme, redirect.Scheme, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(candidate.Host, redirect.Host, StringComparison.OrdinalIgnoreCase)) return false;
        if (!redirect.IsLoopback && candidate.Port != redirect.Port) return false;
        return string.Equals(candidate.AbsolutePath.TrimEnd('/'), redirect.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_dialog is null) return;
        var dialog = _dialog;
        _dialog = null;
        _closed = true;
        try { dialog.Close(); } catch { /* already closed */ }
        try { dialog.Dispose(); } catch { /* ignore */ }
    }
}
