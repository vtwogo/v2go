using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;
using V2Go.Core;

namespace V2Go.App.Services;

/// <summary>
/// A globe of glowing dots, lit from above. It turns to the server's country, spins while connecting and comes closer once connected.
/// Thousands of dots move at once, so all are drawn in one step as copies of a small picture.
/// </summary>
public sealed class Globe : Control
{
    internal readonly record struct Vector3(double X, double Y, double Z);
    /// <summary>What is animated: latitude facing the viewer, radius and centre height in pixels, brightness (0 to 1).</summary>
    record struct Pose(double Lat, double Radius, double Y, double Power);

    const int Shades = 20;
    internal static readonly Vector3[] Land = LoadLand();
    static readonly SKColor Dim = new(0x3A, 0x4C, 0x40);
    internal static readonly SKColor Bright = new(0x7C, 0xCB, 0x92), Hot = new(0xF0, 0xFA, 0xF1);
    /// <summary>One dot with its glow in every brightness, side by side, larger than shown so that it is sharp on fine screens.</summary>
    static readonly SKImage Sprites = DrawSprites();
    const int Cell = 28;
    const float SpriteScale = 4;

    /// <summary>Shows all of it while connected too, instead of coming closer.</summary>
    public bool Whole { get; set; }

    /// <summary>True while the opening shows the globe in its place.</summary>
    public bool Covered { get; set { field = value; InvalidateVisual(); } }
    /// <summary>What is on the screen now, or null before the first layout.</summary>
    internal (Point Center, double Radius, double Lat, double Lon, double Power)? Seen =>
        _started && _bottom > 0 && Bounds.Width > 0 ? (new(Bounds.Width / 2, _pose.Y), _pose.Radius, _pose.Lat, _lon, _pose.Power) : null;

    /// <summary>The middle of the globe moved; the button sits there.</summary>
    public event Action<Point>? CenterMoved;

    readonly (double Lat, double Lon) _home = Country.Place(Country.Local()) ?? (35.7, 51.4);
    Pose _pose, _target;
    double _lon, _spin, _top, _bottom, _time, _woken, _below;
    (double Lat, double Lon)? _server;
    ConnectionState _state;
    bool _started, _running;
    TimeSpan _last;
    TopLevel? _window;

    public Globe()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        FlowDirection = FlowDirection.LeftToRight; // a map is never mirrored
        SizeChanged += (_, _) => Aim(true);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this);
        if (_window is Window w) w.Activated += Wake;
        Run();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window is Window w) w.Activated -= Wake;
        _window = null;
        _running = false;
    }

    /// <summary>Where the text above ends and the cards below start.</summary>
    /// <param name="below">Room to leave under the button while connected.</param>
    public void Between(double top, double bottom, double below)
    {
        if (Math.Abs(top - _top) < 0.5 && Math.Abs(bottom - _bottom) < 0.5 && below == _below) return;
        var first = _bottom == 0;
        (_top, _bottom, _below) = (top, bottom, below);
        Aim(first);
    }

    public void Show(string? country, ConnectionState state)
    {
        (_server, _state) = (Country.Place(country), state);
        if (!_started) _lon = (_server ?? _home).Lon;
        Aim(!_started);
        _started = true;
    }

    void Aim(bool now)
    {
        if (_bottom == 0 || Bounds.Width == 0) return;
        const double button = 84;
        var on = _state == ConnectionState.Connected;
        var room = _bottom - _top;
        // Connected, the globe comes closer: its edge shines below the text and the rest goes on behind the cards.
        var radius = on ? Math.Clamp(Math.Min(Bounds.Width, 620) * 0.53, button + 12, Math.Max(button + 12, room - button - 14 - _below)) : Math.Clamp(room / 2 - 12, button + 12, 172);
        var y = on ? _top + radius + 6 : (_top + _bottom) / 2;
        if (on && Whole) (radius, y) = (Math.Max(button + 12, Math.Min(Bounds.Width / 2 - 40, room / 2 - 14)), (_top + _bottom) / 2);
        // Tilted so that the server's country is seen above the button.
        var lat = Math.Clamp((_server ?? _home).Lat - Math.Asin(Math.Min(0.9, (button + 18) / radius)) * 180 / Math.PI, -35, 40);
        _woken = _time;
        _target = new(lat, radius, y, on ? 1 : _state == ConnectionState.Connecting ? 0.9 : 0.72);
        if (now || !Look.Motion) { _pose = _target; if (!Look.Motion) _lon = (_server ?? _home).Lon; }
        Redraw();
        Run();
    }

    void Wake(object? sender, EventArgs e) { _woken = _time; Run(); }

    void Run()
    {
        if (_running || _window is null || !_started) return;
        _running = true;
        _last = default;
        _window.RequestAnimationFrame(Frame);
    }

    void Frame(TimeSpan now)
    {
        if (!_running || _window is null) return;
        var step = _last == default ? 0.016 : Math.Min((now - _last).TotalSeconds, 0.1);
        _last = now;
        _time += step;
        static double Toward(double from, double to, double speed, double step) => Math.Abs(to - from) < 0.002 ? to : from + (to - from) * (1 - Math.Exp(-speed * step));

        var connecting = _state == ConnectionState.Connecting;
        _spin = Toward(_spin, connecting && Look.Motion ? 150 : 0, 2.5, step);
        // At rest it sways a little around the country.
        var rest = (_server ?? _home).Lon + (Look.Motion ? 8 * Math.Sin(_time * 0.25) : 0);
        _lon = Wrap(connecting ? _lon + _spin * step : Toward(_lon, _lon + Wrap(rest - _lon), 2.4, step) + _spin * step * 0.5);
        _pose = new(Toward(_pose.Lat, _target.Lat, 3, step), Toward(_pose.Radius, _target.Radius, 3.2, step), Toward(_pose.Y, _target.Y, 3.2, step), Toward(_pose.Power, _target.Power, 3, step));
        Redraw();

        var moving = _pose != _target || connecting || _spin > 1 || Math.Abs(Wrap(rest - _lon)) > 1.5;
        if (moving) _window.RequestAnimationFrame(Frame);
        else if (Look.Motion && _window is not Window { IsActive: false } && _time - _woken < 20) DispatcherTimer.RunOnce(() => _window?.RequestAnimationFrame(Frame), TimeSpan.FromMilliseconds(75)); // few frames, and only for a while, to save the battery
        else _running = false;
    }

    void Redraw()
    {
        InvalidateVisual();
        if (_started && _bottom > 0) CenterMoved?.Invoke(new(Bounds.Width / 2, _pose.Y));
    }

    public override void Render(DrawingContext context)
    {
        if (Covered || !_started || _bottom == 0 || Bounds.Width == 0) return;
        var (radius, cx, cy) = (_pose.Radius, Bounds.Width / 2, _pose.Y);
        var (sinLat, cosLat) = Math.SinCos(_pose.Lat * Math.PI / 180);
        var (sinLon, cosLon) = Math.SinCos(_lon * Math.PI / 180);
        (double X, double Y, double Depth) Project(Vector3 v)
        {
            var z = v.X * sinLon + v.Z * cosLon;
            return (v.X * cosLon - v.Z * sinLon, v.Y * cosLat - z * sinLat, v.Y * sinLat + z * cosLat);
        }

        var places = new List<SKRotationScaleMatrix>(Land.Length / 2);
        var looks = new List<SKRect>(Land.Length / 2);
        foreach (var point in Land)
        {
            var (x, y, depth) = Project(point);
            if (depth < 0.015) continue;
            var at = new SKPoint((float)(cx + x * radius), (float)(cy - y * radius));
            if (at.X < -4 || at.X > Bounds.Width + 4 || at.Y < -4 || at.Y > Bounds.Height + 4) continue;
            looks.Add(Shade(Light(y, depth) * _pose.Power));
            places.Add(Put(at.X, at.Y));
        }

        (SKPoint At, float Pulse)? server = null;
        if (_server is { } s && _state != ConnectionState.Connecting && Project(ToVector(s)) is { Depth: > 0.1 } p)
            server = (new((float)(cx + p.X * radius), (float)(cy - p.Y * radius)), Look.Motion ? (float)(_time / 2.2 % 1) : 0.4f);
        context.Custom(new Drawing(new Rect(Bounds.Size), [.. looks], [.. places], new((float)cx, (float)cy), (float)radius, (float)_pose.Power, server));
    }

    /// <summary>How bright a dot is at this height and depth: lit from above, and brighter towards the edge.</summary>
    internal static double Light(double y, double depth) => 0.22 + 0.26 * (y + 1) / 2 + (1 - depth) * (1 - depth) * (Math.Max(0, y + 0.25) * 0.95 + Math.Max(0, -y - 0.72) * 2.2);
    internal static SKRect Shade(double light) => SKRect.Create((int)Math.Clamp(light * Shades, 0, Shades - 1) * Cell, 0, Cell, Cell);
    internal static SKRotationScaleMatrix Put(float x, float y) => new(1 / SpriteScale, 0, x - Cell / 2 / SpriteScale, y - Cell / 2 / SpriteScale);

    /// <summary>The dark ball, and the air around it that glows where the light falls.</summary>
    internal static void DrawBall(SKCanvas canvas, SKPoint center, float radius, float power, float opacity = 1)
    {
        using (var ball = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * opacity)) })
        using (var shade = SKShader.CreateRadialGradient(center, radius, [new(6, 8, 7, 235), new(8, 11, 9, 225), new(18, 28, 21, 205)], [0, 0.8f, 1], SKShaderTileMode.Clamp))
        {
            ball.Shader = shade;
            canvas.DrawCircle(center, radius, ball);
        }
        var air = radius * 1.3f;
        using (var paint = new SKPaint { IsAntialias = true })
        using (var ring = SKShader.CreateRadialGradient(center, air, [Bright.WithAlpha(0), Bright.WithAlpha(0), Bright.WithAlpha((byte)(72 * power)), Bright.WithAlpha((byte)(20 * power)), Bright.WithAlpha(0)], [0, 0.64f, 0.768f, 0.83f, 1], SKShaderTileMode.Clamp))
        using (var mask = SKShader.CreateLinearGradient(new(center.X, center.Y - radius), new(center.X, center.Y + radius), [SKColors.White, new(255, 255, 255, 130), new(255, 255, 255, 0), new(255, 255, 255, 0), new(255, 255, 255, 90)], [0, 0.25f, 0.58f, 0.88f, 1], SKShaderTileMode.Clamp))
        using (var both = SKShader.CreateCompose(ring, mask, SKBlendMode.DstIn))
        {
            paint.Shader = both;
            canvas.DrawCircle(center, air, paint);
        }
    }

    internal static void DrawDots(SKCanvas canvas, SKRect[] looks, SKRotationScaleMatrix[] places)
    {
        using var plain = new SKPaint();
        canvas.DrawAtlas(Sprites, looks, places, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), plain);
    }

    /// <summary>One finished picture, drawn on the render thread.</summary>
    sealed class Drawing(Rect bounds, SKRect[] looks, SKRotationScaleMatrix[] places, SKPoint center, float radius, float power, (SKPoint At, float Pulse)? server) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;

            DrawBall(canvas, center, radius, power);
            DrawDots(canvas, looks, places);
            if (server is not { } dot) return;
            using var mark = new SKPaint { IsAntialias = true, Color = Hot.WithAlpha((byte)(110 * (1 - dot.Pulse))) };
            canvas.DrawCircle(dot.At, 5 + dot.Pulse * 13, mark);
            mark.Color = Bright.WithAlpha(90);
            canvas.DrawCircle(dot.At, 7.5f, mark);
            mark.Color = SKColors.White;
            canvas.DrawCircle(dot.At, 3.5f, mark);
        }
    }

    static SKImage DrawSprites()
    {
        using var surface = SKSurface.Create(new SKImageInfo(Shades * Cell, Cell, SKColorType.Rgba8888, SKAlphaType.Premul));
        for (var i = 0; i < Shades; i++)
        {
            var b = i / (Shades - 1.0);
            var middle = new SKPoint(i * Cell + Cell / 2f, Cell / 2f);
            using var glow = Paint(Bright, 0.13 * b, 6 * SpriteScale);
            using var dot = Paint(b < 0.6 ? Mix(Dim, Bright, b / 0.6) : Mix(Bright, Hot, (b - 0.6) / 0.4), 0.25 + 0.75 * b, (1.3 + b * 0.9) * SpriteScale);
            if (i >= Shades / 2) surface.Canvas.DrawPoint(middle, glow);
            surface.Canvas.DrawPoint(middle, dot);
        }
        return surface.Snapshot();
    }

    static SKPaint Paint(SKColor color, double opacity, double size) => new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeWidth = (float)size, Color = color.WithAlpha((byte)(opacity * 255)) };
    static SKColor Mix(SKColor a, SKColor b, double t) => new((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

    static Vector3 ToVector((double Lat, double Lon) p)
    {
        var (sinLat, cosLat) = Math.SinCos(p.Lat * Math.PI / 180);
        var (sinLon, cosLon) = Math.SinCos(p.Lon * Math.PI / 180);
        return new(cosLat * sinLon, sinLat, cosLat * cosLon);
    }

    static double Wrap(double degrees) => degrees - 360 * Math.Round(degrees / 360);

    /// <summary>Assets/land.bin (tools/make-land.py): latitude and longitude in tenths of a degree, as 16-bit numbers.</summary>
    static Vector3[] LoadLand()
    {
        using var reader = new BinaryReader(AssetLoader.Open(new Uri("avares://v2go/Assets/land.bin")));
        var points = new Vector3[reader.BaseStream.Length / 4];
        for (var i = 0; i < points.Length; i++) points[i] = ToVector((reader.ReadInt16() / 10.0, reader.ReadInt16() / 10.0));
        return points;
    }
}
