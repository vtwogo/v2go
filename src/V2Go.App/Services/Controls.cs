using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace V2Go.App.Services;

/// <summary>Icons of a tab: outlined, and filled while it is selected.</summary>
public sealed class Tab : AvaloniaObject
{
    public static readonly AttachedProperty<Geometry?> IconProperty = AvaloniaProperty.RegisterAttached<Tab, Control, Geometry?>("Icon");
    public static readonly AttachedProperty<Geometry?> FilledProperty = AvaloniaProperty.RegisterAttached<Tab, Control, Geometry?>("Filled");
    public static void SetIcon(Control o, Geometry? value) => o.SetValue(IconProperty, value);
    public static Geometry? GetIcon(Control o) => o.GetValue(IconProperty);
    public static void SetFilled(Control o, Geometry? value) => o.SetValue(FilledProperty, value);
    public static Geometry? GetFilled(Control o) => o.GetValue(FilledProperty);
}

/// <summary>One setting: icon, title, hint and its control. The class "stacked" puts a wide control below the title.</summary>
public sealed class SettingRow : ContentControl
{
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<SettingRow, Geometry?>(nameof(Icon));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Title));
    public static readonly StyledProperty<string?> HintProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Hint));
    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Hint { get => GetValue(HintProperty); set => SetValue(HintProperty, value); }
}

/// <summary>An on/off switch.</summary>
public sealed class Switch : ToggleButton;
