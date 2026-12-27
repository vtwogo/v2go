using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace V2Go.App.Services;

/// <summary>The time connected. A digit that changes rolls up and the next one follows from below; the seconds are paler.</summary>
public sealed class Clock : StackPanel
{
    static readonly IBrush Pale = new SolidColorBrush(Color.Parse("#73FFFFFF"));
    public string Text { get; private set; } = "";

    public Clock() => (Orientation, FlowDirection) = (Orientation.Horizontal, FlowDirection.LeftToRight);

    /// <param name="roll">False to show the time at once, as when the page opens.</param>
    public void Show(string text, bool roll)
    {
        if (text == Text) return;
        AutomationProperties.SetName(this, text);
        var seconds = text.LastIndexOf(':') + 1;
        if (text.Length != Text.Length) { Children.Clear(); roll = false; for (var i = 0; i < text.Length; i++) Children.Add(new Panel()); }
        for (var i = 0; i < text.Length; i++)
        {
            var place = (Panel)Children[i];
            if (place.Children.Count > 0 && text[i] == Text[i]) continue;
            var next = new TextBlock { Text = text[i].ToString(), FontSize = 48, FontWeight = FontWeight.Bold, LineHeight = 56, Foreground = i < seconds ? Brushes.White : Pale, FontFeatures = [FontFeature.Parse("tnum")], HorizontalAlignment = HorizontalAlignment.Center };
            var last = place.Children.LastOrDefault();
            place.Children.Clear();
            if (roll && Look.Motion && last is not null) { place.Children.Add(last); _ = LeaveAsync(place, last); _ = Roll(22, 0, 0, 1).RunAsync(next); }
            place.Children.Add(next);
        }
        Text = text;
    }

    static async Task LeaveAsync(Panel place, Control old)
    {
        var moving = Roll(0, -22, 1, 0).RunAsync(old);
        old.Opacity = 0; // counts once the animation has ended
        await moving;
        place.Children.Remove(old);
    }

    static Animation Roll(double from, double to, double before, double after) => new()
    {
        Duration = TimeSpan.FromSeconds(0.38), Easing = new SplineEasing(0.22, 1, 0.36, 1),
        Children =
        {
            new KeyFrame { Cue = new(0), Setters = { new Setter(TranslateTransform.YProperty, from), new Setter(OpacityProperty, before) } },
            new KeyFrame { Cue = new(1), Setters = { new Setter(TranslateTransform.YProperty, to), new Setter(OpacityProperty, after) } },
        },
    };
}
