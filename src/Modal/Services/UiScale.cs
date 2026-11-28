using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Modal.Core.Settings;

namespace Modal.Services;

/// <summary>
/// The interface size (zoom). The window's content and every popup scale through the
/// <see cref="TransformKey"/> resource. By default the size follows the screen, so a 1440p or 4K monitor gets a
/// proportionally bigger interface; the player can override it in Settings or with Ctrl + scroll.
/// </summary>
public static class UiScale
{
    public const double Minimum = 0.7;
    public const double Maximum = 2.5;
    public const double Step = 0.1;

    /// <summary>Resource holding the current scale as a transform (used by Modal.UI's popup templates too).</summary>
    public const string TransformKey = "ModalUiScaleTransform";

    private static SettingsStore? _settings;

    /// <summary>The scale in effect now.</summary>
    public static double Current { get; private set; } = 1;

    /// <summary>The scale picked for the screen when the player hasn't chosen one.</summary>
    public static double Automatic { get; private set; } = 1;

    public static bool IsAutomatic => _settings?.Current.UiScale is null;

    public static event Action? Changed;

    /// <summary>Picks the automatic size for <paramref name="screen"/> and applies the saved setting.</summary>
    public static void Initialize(SettingsStore settings, Screen? screen)
    {
        _settings = settings;
        Automatic = ForScreen(screen);
        Apply();
    }

    /// <summary>
    /// 100% for a 1080p-sized work area, growing with it (1440p ≈ 130%, 4K ≈ 200%). Measured in Windows' own
    /// scaled pixels, so a screen already set to 150% in Windows isn't enlarged twice.
    /// </summary>
    private static double ForScreen(Screen? screen)
    {
        if (screen is null || screen.Scaling <= 0) return 1;
        var width = screen.WorkingArea.Width / screen.Scaling;
        var height = screen.WorkingArea.Height / screen.Scaling;
        var fit = Math.Min(width / 1920, height / 1032);
        return Math.Clamp(Math.Floor(fit / Step + 1e-6) * Step, 1, Maximum);
    }

    /// <summary>Sets the size (null = automatic) and saves it.</summary>
    public static void Set(double? scale)
    {
        if (_settings is null) return;
        _settings.Current.UiScale = scale is { } s ? Clamp(s) : null;
        _settings.Save();
        Apply();
    }

    /// <summary>One step bigger (+1) or smaller (−1), as with Ctrl + scroll.</summary>
    public static void StepBy(int steps) => Set(Current + steps * Step);

    public static double Clamp(double scale) => Math.Round(Math.Clamp(scale, Minimum, Maximum), 2);

    private static void Apply()
    {
        var scale = Clamp(_settings?.Current.UiScale ?? Automatic);
        if (Application.Current is { } app)
        {
            app.Resources[TransformKey] = new ScaleTransform(scale, scale);
            // A popup's size limits are on its outside, before its content is scaled: they grow with it, or a zoomed
            // menu would squeeze its content and cut both sides off (the version picker at 130%).
            app.Resources["FlyoutThemeMaxWidth"] = 456 * scale;
            app.Resources["FlyoutThemeMaxHeight"] = 758 * scale;
            app.Resources["ModalMenuMaxWidth"] = 420 * scale;
            app.Resources["ModalMenuMaxHeight"] = 560 * scale;
        }
        Current = scale;
        Changed?.Invoke();
    }
}
