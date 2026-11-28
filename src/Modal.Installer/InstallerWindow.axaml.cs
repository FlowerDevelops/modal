using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Modal.Installer;

public partial class InstallerWindow : Window
{
    /// <summary>How long Modal's name and logo stay up when setup opens, before they fade.</summary>
    private static readonly TimeSpan SplashTime = TimeSpan.FromMilliseconds(2100);

    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(700);

    public InstallerWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Opened += (_, _) => ShowSplash();
    }

    private void ShowSplash()
    {
        if (this.FindControl<Panel>("Splash") is not { } splash) return;
        DispatcherTimer.RunOnce(() =>
        {
            splash.Opacity = 0; // the transition fades it
            splash.IsHitTestVisible = false; // the steps underneath can be used while it fades
            DispatcherTimer.RunOnce(() => splash.IsVisible = false, FadeTime);
        }, SplashTime);
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
}
