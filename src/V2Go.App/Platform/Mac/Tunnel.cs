using System.Text.RegularExpressions;
using V2Go.Core;

namespace V2Go.App.Services;

/// <summary>Starts the full tunnel through tunnel-helper.c, which is installed with the user's password the first time and after it has changed.</summary>
static partial class SystemTunnel
{
    const string Installed = "/Library/PrivilegedHelperTools/app.v2go.desktop.tunnel";
    static readonly string Bundled = Path.Combine(AppContext.BaseDirectory, "tunnel-helper");

    /// <summary>The network card in use: the first connected one in the order of System Settings. Null if there is none.</summary>
    public static string? Card()
    {
        var up = SystemProxy.Devices().ToHashSet();
        return ServiceDevice().Matches(Ui.Run("/usr/sbin/networksetup", "-listnetworkserviceorder").Output).Select(m => m.Groups[1].Value).FirstOrDefault(up.Contains);
    }

    /// <summary>True while another VPN carries the Mac's traffic.</summary>
    public static bool OtherVpn() => Regex.IsMatch(Ui.Run("/sbin/route", "-n", "get", "default").Output, @"interface: (utun|ppp|ipsec|tun|tap)");

    public static async Task<ITunnel> StartAsync(string coreDirectory, AppSettings settings, Action<string> log)
    {
        if (!await Task.Run(() => IsCurrent() || ProxyHelper.Install(Bundled, Installed, Strings.Get("tunnelPermission")) && IsCurrent())) throw new CoreException(Strings.Get("tunnelRefused"));
        var ready = CoreProcess.FreePorts(1)[0];
        var names = new HomeNames(NameServer);
        try { return new MacTunnel(names, await CoreProcess.StartAsync(coreDirectory, Tunnel.BuildConfig(settings, ready, false, new(System.Net.IPAddress.Loopback, names.Port)), ready, log, wrapper: Installed)); }
        catch { names.Dispose(); throw; }
    }

    /// <summary>The name server of the network card in use, which macOS still knows while the tunnel is on.</summary>
    static (System.Net.IPAddress?, string) NameServer()
    {
        var card = Card() ?? "";
        return (NameServerOf(card, Ui.Run("/usr/sbin/scutil", "--dns").Output), card);
    }

    internal static System.Net.IPAddress? NameServerOf(string card, string scutil) =>
        scutil.Split("\n\n").FirstOrDefault(r => r.Contains($"({card})\n") && r.Contains("nameserver[0]")) is { } own && FirstServer().Match(own) is { Success: true } m && System.Net.IPAddress.TryParse(m.Groups[1].Value, out var ip) ? ip : null;

    [GeneratedRegex(@"nameserver\[0\] : (\S+)")]
    private static partial Regex FirstServer();

    sealed class MacTunnel : ITunnel
    {
        readonly HomeNames _names;
        readonly CoreProcess _core;
        public event Action<string>? Crashed;
        public MacTunnel(HomeNames names, CoreProcess core) { (_names, _core) = (names, core); core.Crashed += m => Crashed?.Invoke(m); }
        public async ValueTask DisposeAsync() { await _core.DisposeAsync(); _names.Dispose(); }
    }

    static bool IsCurrent()
    {
        try { return File.Exists(Installed) && File.ReadAllBytes(Installed).AsSpan().SequenceEqual(File.ReadAllBytes(Bundled)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    [GeneratedRegex(@"^\(Hardware Port: .*, Device: (\S+)\)", RegexOptions.Multiline)]
    private static partial Regex ServiceDevice();
}
