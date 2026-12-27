using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace V2Go.App.Services;

/// <summary>A number over time, such as the speed of the last seconds: one bar for each, newest on the right.</summary>
public sealed class BarChart : Control
{
    public int Bars { get; set; } = 12;
    /// <summary>The smallest number that fills the whole height. A trickle of traffic stays low.</summary>
    public double Floor { get; set; } = 10_000;
    public static readonly StyledProperty<Color> ColorProperty = AvaloniaProperty.Register<BarChart, Color>(nameof(Color), Colors.White);
    public Color Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    IReadOnlyList<long> _values = [];

    public BarChart() => FlowDirection = FlowDirection.LeftToRight;

    public void Show(IReadOnlyList<long> values) { _values = values; InvalidateVisual(); }

    public override void Render(DrawingContext d)
    {
        const double gap = 2.5, least = 2.5;
        var width = (Bounds.Width - gap * (Bars - 1)) / Bars;
        var shown = _values.TakeLast(Bars).ToList();
        double top = Math.Max(shown.DefaultIfEmpty().Max(), Floor);
        for (var i = 0; i < Bars; i++)
        {
            var n = i - (Bars - shown.Count);
            var value = n < 0 ? 0 : shown[n];
            var height = least + (Bounds.Height - least) * value / top;
            var opacity = value == 0 ? 0.16 : 0.35 + 0.65 * i / (Bars - 1); // older bars fade
            d.DrawRectangle(new ImmutableSolidColorBrush(Color, opacity), null, new Rect(i * (width + gap), Bounds.Height - height, width, height), Math.Min(width / 2, 2), Math.Min(width / 2, 2));
        }
    }
}
