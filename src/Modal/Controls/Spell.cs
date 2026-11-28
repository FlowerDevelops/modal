using Avalonia;
using Avalonia.Controls;
using Modal.Services;

namespace Modal.Controls;

/// <summary>
/// Modal's own words in a view, spelt the way Settings › Languages says (see <see cref="Spelling"/>):
/// <c>controls:Spell.Text="Pick a colour"</c> on a TextBlock, <c>Spell.Tip</c> for a tooltip, <c>Spell.Content</c>
/// for a button's or a check box's words. They change at once when the language does, for as long as they're shown.
/// </summary>
public static class Spell
{
    public static readonly AttachedProperty<string?> TextProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Text", typeof(Spell));
    public static readonly AttachedProperty<string?> TipProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Tip", typeof(Spell));
    public static readonly AttachedProperty<string?> ContentProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Content", typeof(Spell));

    /// <summary>Whether the control already listens for the language (while it's shown).</summary>
    private static readonly AttachedProperty<bool> HookedProperty = AvaloniaProperty.RegisterAttached<Control, bool>("Hooked", typeof(Spell));

    public static string? GetText(Control c) => c.GetValue(TextProperty);
    public static void SetText(Control c, string? value) => c.SetValue(TextProperty, value);
    public static string? GetTip(Control c) => c.GetValue(TipProperty);
    public static void SetTip(Control c, string? value) => c.SetValue(TipProperty, value);
    public static string? GetContent(Control c) => c.GetValue(ContentProperty);
    public static void SetContent(Control c, string? value) => c.SetValue(ContentProperty, value);

    static Spell()
    {
        TextProperty.Changed.AddClassHandler<Control>((c, _) => Hook(c));
        TipProperty.Changed.AddClassHandler<Control>((c, _) => Hook(c));
        ContentProperty.Changed.AddClassHandler<Control>((c, _) => Hook(c));
    }

    private static void Hook(Control control)
    {
        Put(control);
        if (control.GetValue(HookedProperty)) return;
        control.SetValue(HookedProperty, true);
        void Changed() => Put(control);
        control.AttachedToVisualTree += (_, _) =>
        {
            Put(control); // the language may have changed while it was away
            Spelling.Changed += Changed;
        };
        control.DetachedFromVisualTree += (_, _) => Spelling.Changed -= Changed;
        if (TopLevel.GetTopLevel(control) is not null) Spelling.Changed += Changed; // already shown
    }

    private static void Put(Control control)
    {
        if (GetText(control) is { } text && control is TextBlock block) block.Text = Spelling.Apply(text);
        if (GetTip(control) is { } tip) ToolTip.SetTip(control, Spelling.Apply(tip));
        if (GetContent(control) is { } content && control is ContentControl host) host.Content = Spelling.Apply(content);
    }
}
