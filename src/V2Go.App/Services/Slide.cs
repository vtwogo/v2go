using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace V2Go.App.Services;

/// <summary>Moves a box in from the bottom of the view and back. It can be pulled down by its grip, and turns around wherever it is.
/// In a wide window it is a box in the middle instead.</summary>
/// <param name="pulled">Called when it was pulled away; has to lead to <see cref="Close"/>.</param>
/// <param name="gone">Called once it is out of sight.</param>
sealed class Slide(Control view, Panel panel, Border shade, Border box, Border grip, double wideWidth, Action pulled, Action gone)
{
    readonly TranslateTransform _place = new();
    (double From, double Last, long Time, double Speed)? _pull;
    int _move;

    public bool Wide => view.Bounds.Width >= 720;
    /// <summary>How far away it is while closed.</summary>
    double Way => Wide ? 28 : box.Bounds.Height;

    public void Start()
    {
        box.RenderTransform = _place;
        view.SizeChanged += (_, _) => { if (panel.IsVisible) Shape(); };
        grip.PointerPressed += Pressed;
        grip.PointerMoved += Moved;
        grip.PointerReleased += (_, _) => LetGo();
        grip.PointerCaptureLost += (_, _) => LetGo();
    }

    /// <summary>Room for the clock above and the home bar below, on screens where the app reaches the edges.</summary>
    public Thickness Edges { get; set { field = value; if (panel.IsVisible) Shape(); } }

    void Shape()
    {
        grip.IsVisible = !Wide;
        box.VerticalAlignment = Wide ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        box.Margin = Wide ? new(0, 40 + Edges.Top, 0, 40 + Edges.Bottom) : new(0, 56 + Edges.Top, 0, 0);
        box.MaxWidth = Wide ? wideWidth : 560;
        box.CornerRadius = Wide ? new(28) : new(28, 28, 0, 0);
        box.BorderThickness = Wide ? new(1) : new(1, 1, 1, 0);
        box.Padding = Wide ? new(0, 22, 0, 0) : new(0, 0, 0, Edges.Bottom);
        box.Opacity = Wide ? shade.Opacity : 1;
    }

    public void Open()
    {
        if (!panel.IsVisible) { _place.Y = view.Bounds.Height; shade.Opacity = 0; }
        Shape();
        panel.IsVisible = panel.IsHitTestVisible = true;
        var move = ++_move;
        // Its height is known after the layout.
        Dispatcher.UIThread.Post(() => { if (move == _move) { _place.Y = Math.Min(_place.Y, Way); Move(true); } }, DispatcherPriority.Loaded);
    }

    public void Close() { panel.IsHitTestVisible = false; Move(false); }

    void Move(bool open)
    {
        var move = ++_move;
        var (from, to, dark) = (_place.Y, open ? 0 : Way, shade.Opacity);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var top = TopLevel.GetTopLevel(view);
        if (!Look.Motion || top is null) { Place(1); return; }
        top.RequestAnimationFrame(Frame);

        void Frame(TimeSpan _)
        {
            if (move != _move) return;
            var part = Math.Min(1, clock.Elapsed.TotalSeconds / (open ? 0.42 : 0.28));
            Place(1 - Math.Pow(1 - part, open ? 4 : 3));
            if (part < 1) top.RequestAnimationFrame(Frame);
        }

        void Place(double part)
        {
            _place.Y = from + (to - from) * part;
            shade.Opacity = dark + ((open ? 1 : 0) - dark) * part;
            if (Wide) box.Opacity = shade.Opacity;
            if (part >= 1 && !open) { panel.IsVisible = false; gone(); }
        }
    }

    void Pressed(object? sender, PointerPressedEventArgs e)
    {
        _move++; // it stays under the finger
        var y = e.GetPosition(view).Y;
        _pull = (y - _place.Y, y, Environment.TickCount64, 0);
        e.Pointer.Capture(grip);
    }

    void Moved(object? sender, PointerEventArgs e)
    {
        if (_pull is not { } pull) return;
        var (y, now) = (e.GetPosition(view).Y, Environment.TickCount64);
        _place.Y = Math.Max(0, y - pull.From);
        shade.Opacity = 1 - Math.Min(1, _place.Y / Math.Max(1, box.Bounds.Height));
        if (now > pull.Time) _pull = pull with { Last = y, Time = now, Speed = (y - pull.Last) / (now - pull.Time) };
    }

    void LetGo()
    {
        if (_pull is not { } pull) return;
        _pull = null;
        if (pull.Speed < 0.5 && _place.Y < box.Bounds.Height * 0.3) Move(true);
        else pulled();
    }
}
