using System.Runtime.InteropServices;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using V2Go.Core;

namespace V2Go.App.Services;

/// <summary>The VPN of Android: the system gives a file descriptor with the traffic of all other apps, which Xray reads.</summary>
static class SystemTunnel
{
    public static string? Card() => ""; // Android itself leaves this app out of the tunnel
    public static bool OtherVpn() => false; // Android switches it off

    public static async Task<ITunnel> StartAsync(string coreDirectory, AppSettings settings, Action<string> log)
    {
        if (!await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(MainActivity.MayTunnelAsync)) throw new CoreException(Strings.Get("tunnelRefused"));
        var service = await TunnelService.StartAsync();
        try
        {
            var fd = service.Open();
            var names = new HomeNames(question => HomeNames.AskServer(question, NameServer()));
            try
            {
                fcntl(fd, 2, 0); // F_SETFD: the core inherits it
                var ready = CoreProcess.FreePorts(1)[0];
                var core = await CoreProcess.StartAsync(coreDirectory, Tunnel.BuildConfig(settings, ready, false, new(System.Net.IPAddress.Loopback, names.Port)), ready, log, variable: ("XRAY_TUN_FD", fd.ToString()));
                return new AndroidTunnel(service, core, names);
            }
            catch { names.Dispose(); throw; }
            finally { close(fd); } // the core has its own by now
        }
        catch { service.Stop(); throw; }
    }

    /// <summary>The name server of the Wi-Fi or mobile network. This app is not in the tunnel, so that is its active one.</summary>
    static System.Net.IPEndPoint? NameServer()
    {
        var networks = (ConnectivityManager)Android.App.Application.Context.GetSystemService(Context.ConnectivityService)!;
        var all = networks.ActiveNetwork is { } now ? networks.GetLinkProperties(now)?.DnsServers : null;
        var address = (all?.FirstOrDefault(a => a is Java.Net.Inet4Address) ?? all?.FirstOrDefault())?.GetAddress();
        return address is null ? null : new(new System.Net.IPAddress(address), 53);
    }

    [DllImport("libc")] static extern int fcntl(int fd, int command, int value);
    [DllImport("libc")] static extern int close(int fd);

    sealed class AndroidTunnel : ITunnel
    {
        readonly TunnelService _service;
        readonly CoreProcess _core;
        readonly HomeNames _names;
        public event Action<string>? Crashed;

        public AndroidTunnel(TunnelService service, CoreProcess core, HomeNames names)
        {
            (_service, _core, _names) = (service, core, names);
            core.Crashed += m => Crashed?.Invoke(m);
            service.Revoked += () => Crashed?.Invoke(Strings.Get("otherVpn"));
        }

        public async ValueTask DisposeAsync() { await _core.DisposeAsync(); _names.Dispose(); _service.Stop(); }
    }
}

[Service(Name = "app.v2go.TunnelService", Permission = "android.permission.BIND_VPN_SERVICE", Exported = false, ForegroundServiceType = ForegroundService.TypeSpecialUse)]
[IntentFilter(["android.net.VpnService"])]
[MetaData("android.net.VpnService.SUPPORTS_ALWAYS_ON", Value = "false")]
[Property("android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE", Value = "vpn")]
sealed class TunnelService : VpnService
{
    const string Channel = "vpn", Disconnect = "app.v2go.DISCONNECT";
    static TaskCompletionSource<TunnelService>? _starting;

    /// <summary>Another VPN took over, or the user ended this one in the system's settings.</summary>
    public event Action? Revoked;

    public static async Task<TunnelService> StartAsync()
    {
        var starting = _starting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = Android.App.Application.Context;
        var intent = new Intent(context, typeof(TunnelService));
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) context.StartForegroundService(intent);
        else context.StartService(intent);
        try { return await starting.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException) { throw new CoreException(Strings.Get("tunnelFailed")); }
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == Disconnect) { Ui.Post(() => _ = App.Controller.DisconnectAsync()); return StartCommandResult.NotSticky; }
        var notice = Notice();
        if (OperatingSystem.IsAndroidVersionAtLeast(34)) StartForeground(1, notice, ForegroundService.TypeSpecialUse);
        else StartForeground(1, notice);
        _starting?.TrySetResult(this);
        return StartCommandResult.NotSticky;
    }

    Notification Notice()
    {
        var open = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)), PendingIntentFlags.Immutable);
        var stop = PendingIntent.GetService(this, 1, new Intent(this, typeof(TunnelService)).SetAction(Disconnect), PendingIntentFlags.Immutable);
        Notification.Builder notice;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            ((NotificationManager)GetSystemService(NotificationService)!).CreateNotificationChannel(new(Channel, "VPN", NotificationImportance.Low));
            notice = new(this, Channel);
        }
        else notice = new Notification.Builder(this).SetPriority((int)NotificationPriority.Low)!;
        return notice.SetSmallIcon(Resource.Drawable.notice)!.SetContentTitle("V2Go")!.SetContentText(App.Controller.Selected?.Name)!
            .SetContentIntent(open)!.SetOngoing(true)!.SetShowWhen(false)!.AddAction(new Notification.Action.Builder((Android.Graphics.Drawables.Icon?)null, Strings.Get("disconnect"), stop).Build())!.Build();
    }

    /// <summary>Switches the traffic of all other apps over and returns its file descriptor.</summary>
    public int Open()
    {
        var builder = new Builder(this).SetSession("V2Go").SetMtu(1500).AddAddress(Tunnel.Local, 30).AddAddress(Tunnel.Local6, 126)
            .AddRoute("0.0.0.0", 0).AddRoute("::", 0).AddDnsServer(Tunnel.DnsServer).AddDisallowedApplication(PackageName!);
        if (OperatingSystem.IsAndroidVersionAtLeast(29)) builder.SetMetered(false);
        return (builder.Establish() ?? throw new CoreException(Strings.Get("tunnelRefused"))).DetachFd();
    }

    public void Stop() { StopForeground(StopForegroundFlags.Remove); StopSelf(); }

    public override void OnRevoke() { Revoked?.Invoke(); base.OnRevoke(); }
}
