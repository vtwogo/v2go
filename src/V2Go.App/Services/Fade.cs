using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace V2Go.App.Services;

/// <summary>Lets what is scrolled away fade out at the top edge: s:Fade.Top="True" on a ScrollViewer or a list.</summary>
public sealed class Fade : AvaloniaObject
{
    const double Height = 36;
    public static readonly AttachedProperty<bool> TopProperty = AvaloniaProperty.RegisterAttached<Fade, Control, bool>("Top");
    public static void SetTop(Control o, bool value) => o.SetValue(TopProperty, value);
    public static bool GetTop(Control o) => o.GetValue(TopProperty);

    static Fade() => TopProperty.Changed.AddClassHandler<Control>((c, e) => { if (e.NewValue is true) c.AddHandler(ScrollViewer.ScrollChangedEvent, Changed, RoutingStrategies.Bubble, true); });

    static void Changed(object? sender, ScrollChangedEventArgs e)
    {
        // Text boxes inside scroll too.
        if (e.Source is not ScrollViewer v || v != sender && v.TemplatedParent != sender) return;
        var part = Math.Clamp(v.Offset.Y / Height, 0, 1); // comes slowly, so that nothing jumps when scrolling starts
        if (part == 0) { v.OpacityMask = null; return; }
        if (part == 1 && v.OpacityMask is LinearGradientBrush { GradientStops: [{ Color.A: 0 }, ..] }) return;
        v.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new(0, 0, RelativeUnit.Absolute), EndPoint = new(0, Height, RelativeUnit.Absolute),
            GradientStops = { new(Color.FromArgb((byte)(255 * (1 - part)), 255, 255, 255), 0), new(Colors.White, 1) },
        };
    }
}
