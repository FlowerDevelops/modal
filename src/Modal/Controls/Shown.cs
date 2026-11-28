using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Metadata;

namespace Modal.Controls;

/// <summary>
/// Content that only exists while it's shown: <c>&lt;controls:Shown When="{Binding IsLoading}"&gt;&lt;DataTemplate …/&gt;&lt;/controls:Shown&gt;</c>
/// in place of a control with <c>IsVisible="{Binding IsLoading}"</c>. A hidden control is still made, styled and kept
/// with everything inside it; placeholders, empty states and rarely shown layers are hidden nearly all the time. The
/// content is made from the template when <see cref="When"/> turns true and let go when it turns false again.
/// </summary>
public sealed class Shown : Decorator
{
    public static readonly StyledProperty<bool> WhenProperty = AvaloniaProperty.Register<Shown, bool>(nameof(When));

    public static readonly StyledProperty<IDataTemplate?> TemplateProperty =
        AvaloniaProperty.Register<Shown, IDataTemplate?>(nameof(Template));

    public Shown()
    {
        // Hidden while empty, so panels give it no room and no spacing, as they wouldn't a hidden control.
        IsVisible = false;
    }

    public bool When
    {
        get => GetValue(WhenProperty);
        set => SetValue(WhenProperty, value);
    }

    [Content]
    public IDataTemplate? Template
    {
        get => GetValue(TemplateProperty);
        set => SetValue(TemplateProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WhenProperty || change.Property == TemplateProperty) Update();
    }

    private void Update()
    {
        if (When && Template is { } template)
        {
            Child ??= template.Build(DataContext);
            IsVisible = true;
        }
        else
        {
            IsVisible = false;
            Child = null;
        }
    }
}
