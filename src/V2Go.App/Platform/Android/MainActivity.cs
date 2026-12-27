using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using Android.Runtime;
using Avalonia.Android;
using V2Go.App.Services;

namespace V2Go.App;

[Application(Name = "app.v2go.MainApplication", Label = "V2Go", Icon = "@mipmap/icon", Banner = "@drawable/banner", AllowBackup = false, UsesCleartextTraffic = true)]
public sealed class MainApplication(IntPtr handle, JniHandleOwnership ownership) : AvaloniaAndroidApplication<App>(handle, ownership);

[Activity(Name = "app.v2go.MainActivity", Label = "V2Go", MainLauncher = true, Exported = true, Theme = "@style/App", LaunchMode = LaunchMode.SingleTask, ScreenOrientation = ScreenOrientation.Portrait,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustNothing,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation | ConfigChanges.LayoutDirection | ConfigChanges.Locale)]
[IntentFilter([Intent.ActionMain], Categories = ["android.intent.category.LEANBACK_LAUNCHER"])] // the home screen of a television
public sealed class MainActivity : AvaloniaMainActivity
{
    const int AskVpn = 71, AskNotice = 72, AskCamera = 73, Scan = 74;
    static TaskCompletionSource<bool>? _answer;
    static string? _scanned;
    static MainActivity? _current;

    /// <summary>Android asks the user once whether this app may be the VPN. True if it may.</summary>
    public static async Task<bool> MayTunnelAsync()
    {
        if (VpnService.Prepare(Android.App.Application.Context) is { } question && !await AskAsync(s => s.StartActivityForResult(question, AskVpn))) return false;
        // Without this the VPN works too, but its notice with the button to disconnect stays hidden.
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && Android.App.Application.Context.CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            await AskAsync(s => s.RequestPermissions([Android.Manifest.Permission.PostNotifications], AskNotice));
        return true;
    }

    /// <summary>The text of a QR code in front of the camera, or null if there was none. False if the camera is not allowed.</summary>
    public static async Task<(bool Allowed, string? Text)> ScanAsync()
    {
        if (Android.App.Application.Context.CheckSelfPermission(Android.Manifest.Permission.Camera) != Permission.Granted
            && !await AskAsync(s => s.RequestPermissions([Android.Manifest.Permission.Camera], AskCamera))) return (false, null);
        return (true, await AskAsync(s => s.StartActivityForResult(new Intent(s, typeof(ScanActivity)), Scan)) ? _scanned : null);
    }

    static async Task<bool> AskAsync(Action<MainActivity> ask)
    {
        if (_current is not { } screen) return false;
        _answer?.TrySetResult(false);
        var answer = _answer = new();
        ask(screen);
        return await answer.Task;
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        _current = this;
        if (Look.Tv) RequestedOrientation = ScreenOrientation.Landscape;
        base.OnCreate(savedInstanceState);
        // Before version 11 Android tells the height of the keyboard only to screens that make room for it.
        if (!OperatingSystem.IsAndroidVersionAtLeast(30)) Window?.SetSoftInputMode(Android.Views.SoftInput.AdjustResize);
    }

    protected override void OnDestroy()
    {
        if (_current == this) { _current = null; _answer?.TrySetResult(false); }
        base.OnDestroy();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == Scan) _scanned = data?.GetStringExtra(ScanActivity.Text);
        if (requestCode is AskVpn or Scan) _answer?.TrySetResult(resultCode == Result.Ok);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode is AskNotice or AskCamera) _answer?.TrySetResult(grantResults is [Permission.Granted]);
    }
}
