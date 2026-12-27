#pragma warning disable CA1422, CS0618 // The newer camera interface needs three times the code for the same picture; this one works on every version.
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware;
using Android.OS;
using Android.Views;
using Android.Widget;
using V2Go.App.Services;
using Camera = Android.Hardware.Camera;
using Color = Android.Graphics.Color;
using Path = Android.Graphics.Path;

namespace V2Go.App;

/// <summary>Shows the camera and closes with the text of the first QR code it sees.</summary>
[Activity(Name = "app.v2go.ScanActivity", Exported = false, Theme = "@style/App", ScreenOrientation = ScreenOrientation.Portrait)]
public sealed class ScanActivity : Activity, TextureView.ISurfaceTextureListener, Camera.IPreviewCallback
{
    public const string Text = "text";
    TextureView _picture = null!;
    Camera? _camera;
    Camera.Size? _size;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var dp = Resources!.DisplayMetrics!.Density;
        var root = new FrameLayout(this);
        _picture = new(this) { SurfaceTextureListener = this };
        root.AddView(_picture);
        root.AddView(new Frame(this));

        var hint = new TextView(this) { Text = Strings.Get("scanHint"), TextSize = 16, Gravity = GravityFlags.Center };
        hint.SetTextColor(Color.White);
        root.AddView(hint, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top) { TopMargin = (int)(96 * dp), LeftMargin = (int)(32 * dp), RightMargin = (int)(32 * dp) });

        var cancel = new TextView(this) { Text = Strings.Get("cancel"), TextSize = 15, Gravity = GravityFlags.Center, Clickable = true, Focusable = true };
        cancel.SetTextColor(Color.White);
        var pill = new Android.Graphics.Drawables.GradientDrawable();
        pill.SetCornerRadius(24 * dp);
        pill.SetColor(Color.Argb(0xCC, 0x1D, 0x24, 0x20));
        cancel.Background = pill;
        cancel.SetPadding((int)(36 * dp), 0, (int)(36 * dp), 0);
        cancel.Click += (_, _) => Finish();
        root.AddView(cancel, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, (int)(48 * dp), GravityFlags.Bottom | GravityFlags.CenterHorizontal) { BottomMargin = (int)(88 * dp) });
        SetContentView(root);
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (_picture.IsAvailable) Open();
    }

    protected override void OnPause()
    {
        Release();
        base.OnPause();
    }

    void Open()
    {
        if (_camera is not null) return;
        try
        {
            var id = Enumerable.Range(0, Camera.NumberOfCameras).Select(i => (Id: i, Info: Info(i))).OrderBy(c => c.Info.Facing == CameraFacing.Back ? 0 : 1).First();
            _camera = Camera.Open(id.Id)!;
            var settings = _camera.GetParameters()!;
            // About 1280 × 720 shows the small squares of long configs, and is read quickly.
            _size = settings.SupportedPreviewSizes!.OrderBy(s => Math.Abs(s.Width * s.Height - 1280 * 720)).First();
            settings.SetPreviewSize(_size.Width, _size.Height);
            settings.PreviewFormat = ImageFormatType.Nv21;
            var focus = settings.SupportedFocusModes ?? [];
            foreach (var mode in (string[])[Camera.Parameters.FocusModeContinuousPicture, Camera.Parameters.FocusModeContinuousVideo, Camera.Parameters.FocusModeAuto])
                if (focus.Contains(mode)) { settings.FocusMode = mode; break; }
            _camera.SetParameters(settings);
            var front = id.Info.Facing != CameraFacing.Back;
            _camera.SetDisplayOrientation(front ? (360 - id.Info.Orientation) % 360 : id.Info.Orientation); // the screen is always upright
            Fill();
            _camera.SetPreviewTexture(_picture.SurfaceTexture);
            _camera.StartPreview();
            _camera.SetOneShotPreviewCallback(this);
        }
        catch (Exception e) when (e is Java.Lang.Throwable or InvalidOperationException or IOException) // none, or used by another app
        {
            Release();
            Toast.MakeText(this, Strings.Get("cameraFailed"), ToastLength.Long)!.Show();
            Finish();
        }

        static Camera.CameraInfo Info(int i) { var info = new Camera.CameraInfo(); Camera.GetCameraInfo(i, info); return info; }
    }

    void Release()
    {
        if (_camera is not { } camera) return;
        _camera = null;
        camera.SetOneShotPreviewCallback(null);
        camera.StopPreview();
        camera.Release();
    }

    /// <summary>Without this the picture is stretched to the shape of the screen.</summary>
    void Fill()
    {
        float width = _picture.Width, height = _picture.Height, wide = _size!.Height, high = _size.Width; // the sensor lies on its side
        var scale = Math.Max(width / wide, height / high);
        var matrix = new Matrix();
        matrix.SetScale(wide * scale / width, high * scale / height, width / 2, height / 2);
        _picture.SetTransform(matrix);
    }

    public async void OnPreviewFrame(byte[]? data, Camera? camera)
    {
        if (data is null || _size is not { } size) return;
        var (width, height) = (size.Width, size.Height);
        var text = await Task.Run(() => QrCode.Read(data, width, height));
        if (_camera is null) return; // closed meanwhile
        if (string.IsNullOrWhiteSpace(text)) { _camera.SetOneShotPreviewCallback(this); return; }
        _picture.PerformHapticFeedback(FeedbackConstants.LongPress);
        SetResult(Result.Ok, new Intent().PutExtra(Text, text));
        Finish();
    }

    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height) => Open();
    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface) { Release(); return true; }
    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) { if (_camera is not null) Fill(); }
    public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }

    /// <summary>Darkens everything around a square.</summary>
    sealed class Frame(Context context) : View(context)
    {
        protected override void OnDraw(Canvas canvas)
        {
            var dp = Resources!.DisplayMetrics!.Density;
            float side = Math.Min(Width * 0.72f, 320 * dp), left = (Width - side) / 2, top = (Height - side) / 2, round = 28 * dp;
            var hole = new Path();
            hole.AddRect(0, 0, Width, Height, Path.Direction.Cw!);
            hole.AddRoundRect(left, top, left + side, top + side, round, round, Path.Direction.Ccw!);
            using var paint = new Paint(PaintFlags.AntiAlias) { Color = Color.Argb(0x99, 0, 0, 0) };
            canvas.DrawPath(hole, paint);
            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = 3 * dp;
            paint.Color = Color.Rgb(0x6F, 0xDC, 0x8C);
            canvas.DrawRoundRect(left, top, left + side, top + side, round, round, paint);
        }
    }
}
