using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace V2Go.App.Services;

/// <summary>
/// The opening, once per start: dots fly in and become the turning globe, a line of light draws the logo and sends a wave over the globe,
/// and the globe then moves to its place on the home page, where the real one takes over without a jump.
/// </summary>
public sealed class Splash : Control
{
    // In seconds
    const double Gather = 0.95, Spread = 0.4, Draw = 0.6, Drawn = 1.2, Leave = 1.95, Landed = 2.6, Gone = 2.85;
    static readonly (float Angle, float Far, float Delay)[] Starts = Scatter();

    readonly Globe? _home;
    readonly Action _done;
    TopLevel? _window;
    TimeSpan _last;
    double _time;
    bool _over;

    /// <param name="home">The globe of the page behind, if it has one.</param>
    public Splash(Globe? home, Action done)
    {
        (_home, _done) = (home, done);
        ClipToBounds = true;
        FlowDirection = FlowDirection.LeftToRight;
        if (_home is not null) _home.Covered = true;
        PointerPressed += (_, e) => { Skip(); e.Handled = true; };
    }

    /// <summary>The user is in a hurry.</summary>
    public void Skip() => _time = Math.Max(_time, Leave);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this);
        _window?.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel); // at first nothing has the keyboard, so keys go to the window
        _window?.RequestAnimationFrame(Frame);
    }

    void OnKey(object? sender, KeyEventArgs e) { Skip(); e.Handled = true; }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _window?.RemoveHandler(KeyDownEvent, OnKey);
        _window = null;
        Finish();
    }

    void Finish()
    {
        if (_over) return;
        _over = true;
        if (_home is not null) _home.Covered = false;
        _done();
    }

    void Frame(TimeSpan now)
    {
        if (_window is null || _over) return;
        // While the page behind is still being made frames are late; the opening then waits instead of jumping ahead.
        if (_last != default) _time += Math.Min((now - _last).TotalSeconds, 0.05);
        _last = now;
        if (_home is not null && _time >= Landed) _home.Covered = false;
        if (_time >= Gone) { Finish(); return; }
        InvalidateVisual();
        _window.RequestAnimationFrame(Frame);
    }

    /// <summary>How far something is that runs from one moment to another, from 0 to 1.</summary>
    double Part(double from, double to) => Math.Clamp((_time - from) / (to - from), 0, 1);
    static double Out(double x) => 1 - Math.Pow(1 - x, 3);
    static double InOut(double x) => x * x * x * (x * (6 * x - 15) + 10);
    static double Mix(double a, double b, double t) => a + (b - a) * t;

    public override void Render(DrawingContext context)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        if (w == 0 || h == 0) return;
        var leave = InOut(Part(Leave, Landed));
        var radius = Math.Min(Math.Min(w, h) * 0.36, 230) * Mix(0.86, 1, Out(Part(0, 1.6)));
        var (cx, cy, lat, lon, power) = (w / 2, h * 0.45, 18.0, 0.0, Out(Part(0.35, 1.3)) * 0.95);
        if (_home?.Seen is { } to && _home.TranslatePoint(to.Center, this) is { } at)
        {
            (cx, cy, radius) = (Mix(cx, at.X, leave), Mix(cy, at.Y, leave), Mix(radius, to.Radius, leave));
            (lat, lon, power) = (Mix(lat, to.Lat, leave), to.Lon, Mix(power, to.Power, leave));
        }
        else (radius, cy) = (radius * (1 + leave * 0.5), cy - leave * 30); // to the choice of a language it flies past the viewer
        lon -= 230 * Math.Pow(1 - Part(0, Landed), 2.4); // slower and slower, until the user's country is in front
        var gone = _home is null ? 1 - leave : 1 - Part(Landed, Gone);

        var (sinLat, cosLat) = Math.SinCos(lat * Math.PI / 180);
        var (sinLon, cosLon) = Math.SinCos(lon * Math.PI / 180);
        var wave = Part(Drawn - 0.05, Drawn + 0.65) * 1.5;
        var strength = 1 - Part(Drawn + 0.25, Drawn + 0.65);
        var land = Globe.Land;
        var places = new List<SKRotationScaleMatrix>(land.Length);
        var looks = new List<SKRect>(land.Length);
        for (var i = 0; i < land.Length; i++)
        {
            var v = land[i];
            var (angle, far, delay) = Starts[i];
            var came = Out(Part(delay * Spread, delay * Spread + Gather));
            var z = v.X * sinLon + v.Z * cosLon;
            var (x, y, depth) = (v.X * cosLon - v.Z * sinLon, v.Y * cosLat - z * sinLat, v.Y * sinLat + z * cosLat);
            if (depth < 0.015 && came > 0.97) continue;
            var light = Globe.Light(y, Math.Max(depth, 0)) * power;
            if (came < 1)
            {
                // On a spiral out of the dark
                var (sin, cos) = Math.SinCos(angle + (1 - came) * 2.6);
                (x, y) = (Mix(cos * far, x, came), Mix(sin * far, y, came));
                light = Mix(0.62 * Part(0, 0.18) * (0.55 + 0.45 * Math.Sin(angle * 9)), depth < 0.015 ? 0 : light, came * came * came);
            }
            if (wave is > 0 and < 1.5) light += Math.Max(0, 1 - Math.Abs(Math.Sqrt(x * x + y * y) - wave) * 7) * 0.8 * strength;
            var px = (float)(cx + x * radius);
            var py = (float)(cy - y * radius);
            if (px < -4 || px > w + 4 || py < -4 || py > h + 4) continue;
            looks.Add(Globe.Shade(light));
            places.Add(Globe.Put(px, py));
        }

        var logo = new Logo(
            (float)Mix(radius * 1.02, 90, _home is null ? 0 : leave) / 259, // its height, in the units of the path
            (float)InOut(Part(Draw, Drawn)), (float)Out(Part(Drawn - 0.12, Drawn + 0.2)),
            (float)(1 + 0.09 * Math.Sin(Math.PI * Part(Drawn - 0.12, Drawn + 0.3))),
            (float)(_home is null ? 1 : 1 - Part(Leave + 0.25, Landed)));
        context.Custom(new Drawing(new(Bounds.Size), [.. looks], [.. places], new((float)cx, (float)cy), (float)radius, (float)Math.Min(1, power + 0.35 * Math.Sin(Math.PI * Part(Drawn - 0.05, Drawn + 0.6))),
            (float)Part(0.3, 0.9), logo, (float)(wave * radius), (float)(wave > 0 ? strength : 0), (float)(1 - leave), (float)gone));

        // The name rises letter by letter.
        var type = new Typeface(Avalonia.Controls.Documents.TextElement.GetFontFamily(this), FontStyle.Normal, FontWeight.Bold);
        var size = Math.Clamp(radius * 0.2, 26, 44);
        var letters = "V2Go".Select((c, i) => (Text: new FormattedText(c == ' ' ? "\u00a0" : c.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, type, size, Brushes.White), In: Out(Part(Drawn + 0.05 + i * 0.06, Drawn + 0.45 + i * 0.06)))).ToList();
        var left = cx - (letters.Sum(l => l.Text.WidthIncludingTrailingWhitespace) + (letters.Count - 1) * 1.5) / 2;
        foreach (var (text, shown) in letters)
        {
            using (context.PushOpacity(shown * (1 - Part(Leave, Leave + 0.25)))) context.DrawText(text, new(left, cy + radius * 1.0 + size * 1.1 + (1 - shown) * 16));
            left += text.WidthIncludingTrailingWhitespace + 1.5;
        }
    }

    /// <summary>Where each dot comes from: an angle, a distance in radii of the globe, and how late it leaves. The same at every start.</summary>
    static (float, float, float)[] Scatter()
    {
        var random = new Random(7);
        return Globe.Land.Select(_ => ((float)(random.NextDouble() * Math.Tau), 1.5f + (float)random.NextDouble() * 2.4f, (float)random.NextDouble())).ToArray();
    }

    /// <param name="Line">How much of the outline is drawn.</param>
    readonly record struct Logo(float Scale, float Line, float Fill, float Pop, float Opacity);

    sealed class Drawing(Rect bounds, SKRect[] looks, SKRotationScaleMatrix[] places, SKPoint center, float radius, float power, float ball, Logo logo, float wave, float strength, float backdrop, float opacity) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => true;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            var before = canvas.Save();
            if (opacity < 1) { using var all = new SKPaint { Color = SKColors.White.WithAlpha((byte)(opacity * 255)) }; canvas.SaveLayer(all); }
            using (var dark = new SKPaint { Color = new SKColor(6, 8, 7).WithAlpha((byte)(backdrop * 255)) }) canvas.DrawRect(0, 0, (float)bounds.Width, (float)bounds.Height, dark);
            Globe.DrawBall(canvas, center, radius, power, ball);
            Globe.DrawDots(canvas, looks, places);

            if (strength > 0 && wave > 0)
            {
                using var ring = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = 1.5f, Color = Globe.Bright.WithAlpha((byte)(130 * strength)) };
                canvas.DrawCircle(center, wave, ring);
                (ring.StrokeWidth, ring.Color) = (12, Globe.Bright.WithAlpha((byte)(26 * strength)));
                canvas.DrawCircle(center, wave, ring);
            }
            DrawLogo(canvas);
            canvas.RestoreToCount(before);
        }

        void DrawLogo(SKCanvas canvas)
        {
            if (logo.Line == 0 || logo.Opacity == 0) return;
            var size = logo.Scale * logo.Pop;
            byte Alpha(double a) => (byte)Math.Clamp(a * logo.Opacity * 255, 0, 255);
            // Dark behind it, so that the dots don't disturb it
            using (var paint = new SKPaint { IsAntialias = true })
            using (var shade = SKShader.CreateRadialGradient(center, 250 * size, [new(6, 8, 7, Alpha(0.88 * logo.Line)), new(6, 8, 7, Alpha(0.72 * logo.Line)), new(6, 8, 7, 0)], [0, 0.55f, 1], SKShaderTileMode.Clamp))
            {
                paint.Shader = shade;
                canvas.DrawCircle(center, 250 * size, paint);
            }
            canvas.Save();
            canvas.Translate(center.X, center.Y);
            canvas.Scale(size);
            canvas.Translate(-216, -216.5f);
            // The V of the app's icon
            using var path = SKPath.ParseSvgPathData("M217,269 L277,87 L357,87 L262,346 L170,346 L75,87 L158,87 Z");
            using (var fill = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(Alpha(logo.Fill)) }) canvas.DrawPath(path, fill);
            var line = 1 - logo.Fill;
            if (line > 0)
            {
                using var measure = new SKPathMeasure(path);
                using var drawn = new SKPath();
                // From the notch in the middle both ways at once, meeting at the foot
                var half = measure.Length / 2 * logo.Line;
                measure.GetSegment(0, half, drawn, true);
                measure.GetSegment(measure.Length - half, measure.Length, drawn, true);
                using var pen = new SKPaint { IsAntialias = true, IsStroke = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
                foreach (var (width, color, strong) in new[] { (26f, Globe.Bright, 0.1), (14f, Globe.Bright, 0.2), (5f, Globe.Hot, 1.0) })
                {
                    (pen.StrokeWidth, pen.Color) = (width, color.WithAlpha(Alpha(strong * line)));
                    canvas.DrawPath(drawn, pen);
                }
                foreach (var end in (float[])[half, measure.Length - half])
                    if (measure.GetPosition(end, out var tip))
                        foreach (var (r, a) in new[] { (22f, 0.18), (12f, 0.4), (6f, 1.0) }) { using var spark = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(Alpha(a * line)) }; canvas.DrawCircle(tip, r, spark); }
            }
            canvas.Restore();
        }
    }
}
