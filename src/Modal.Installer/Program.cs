using Modal.UI;
using System.Runtime.InteropServices;
using Avalonia;

namespace Modal.Installer;

internal static class Program
{
    /// <summary>Held while setup runs, so a second copy knows one is already open (per user session).</summary>
    private static Mutex? _single;

    [STAThread]
    public static int Main(string[] args)
    {
        _single = new Mutex(initiallyOwned: true, @"Local\ModalSetup-SingleInstance", out var first);
        if (!first)
        {
            // Setup is already open: bring that window forward instead of opening another.
            BringExistingToFront();
            return 0;
        }
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            _single.ReleaseMutex();
            _single.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithModalFont()
            .LogToTrace();

    /// <summary>The window's title (see InstallerWindow.axaml): how the open copy is found.</summary>
    private const string WindowTitle = "Modal Setup";

    private static void BringExistingToFront()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var window = FindWindowW(null, WindowTitle);
            if (window == IntPtr.Zero) return;
            if (IsIconic(window)) ShowWindow(window, 9); // SW_RESTORE
            SetForegroundWindow(window);
        }
        catch
        {
            // the open copy just stays where it is
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
}
