using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using V2Go.Core;

namespace V2Go.App.Services;

/// <summary>
/// Starts the full tunnel. Only an administrator may make a network interface, so this app runs a second copy of itself as one (Windows asks each time),
/// and that copy runs Xray. Deleting the config file tells it to stop; it also stops when this app is gone.
/// </summary>
sealed class SystemTunnel : ITunnel
{
    const string Argument = "--tunnel";
    readonly Process _helper;
    readonly string _config, _log;
    volatile bool _stopping;

    public event Action<string>? Crashed;

    SystemTunnel(Process helper, string config, string log) => (_helper, _config, _log) = (helper, config, log);

    /// <summary>The network card that leads to the internet. Null if there is none.</summary>
    public static string? Card()
    {
        if (GetBestInterface(BitConverter.ToUInt32(IPAddress.Parse("1.1.1.1").GetAddressBytes()), out var index) != 0) return null;
        return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name != Tunnel.Name && n.Supports(NetworkInterfaceComponent.IPv4) && n.GetIPProperties().GetIPv4Properties()?.Index == index)?.Name;
    }

    public static bool OtherVpn() => false; // Windows gives no sure sign

    /// <summary>Asked by Xray itself: while the tunnel is on, Windows lets no other program reach a name server outside it.</summary>
    static IPEndPoint? NameServer() => NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == Card())?.GetIPProperties().DnsAddresses
        .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) is { } server ? new(server, 53) : null;

    public static async Task<ITunnel> StartAsync(string coreDirectory, AppSettings settings, Action<string> log)
    {
        var ready = CoreProcess.FreePorts(1)[0];
        var config = Path.Combine(Path.GetTempPath(), $"v2go-tunnel-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(config, Tunnel.BuildConfig(settings, ready, true, NameServer()).Json);
        SystemTunnel? tunnel = null;
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            foreach (var a in (string[])[Argument, Environment.ProcessId.ToString(CultureInfo.InvariantCulture), Path.GetFullPath(coreDirectory), config]) info.ArgumentList.Add(a);
            var helper = await Task.Run(() => Process.Start(info)) ?? throw new CoreException(Strings.Get("tunnelRefused"));
            tunnel = new(helper, config, config + ".log");
            await tunnel.WaitReadyAsync(ready);
        }
        catch (Exception e)
        {
            if (tunnel is not null) await tunnel.DisposeAsync(); else File.Delete(config);
            if (e is Win32Exception { NativeErrorCode: 1223 }) throw new CoreException(Strings.Get("tunnelRefused")); // "No" in the question of Windows
            throw;
        }
        _ = tunnel.WatchAsync();
        return tunnel;
    }

    async Task WaitReadyAsync(int port)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(20); await Task.Delay(100))
        {
            if (_helper.HasExited) throw new CoreException(Tail());
            try { using var client = new TcpClient(); await client.ConnectAsync(IPAddress.Loopback, port); return; }
            catch (SocketException) { }
        }
        throw new CoreException(Tail());
    }

    async Task WatchAsync()
    {
        try { await _helper.WaitForExitAsync(); } catch (InvalidOperationException) { return; }
        if (!_stopping) Crashed?.Invoke(Tail());
    }

    string Tail()
    {
        try { return string.Join(Environment.NewLine, File.ReadLines(_log).TakeLast(6)) is { Length: > 0 } text ? text : Strings.Get("tunnelFailed"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Strings.Get("tunnelFailed"); }
    }

    public async ValueTask DisposeAsync()
    {
        _stopping = true;
        try { File.Delete(_config); } catch (IOException) { }
        try { await _helper.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8)); } catch (Exception e) when (e is TimeoutException or InvalidOperationException) { }
        try { File.Delete(_log); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _helper.Dispose();
    }

    /// <summary>What the second copy does. Null if this is the normal app.</summary>
    public static int? RunHelper(string[] args)
    {
        if (args is not [Argument, var parentId, var cores, var config]) return null;
        using var log = new StreamWriter(new FileStream(config + ".log", FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };
        void Write(string? line) { if (!string.IsNullOrEmpty(line)) lock (log) log.WriteLine(line); }
        try
        {
            using var parent = Process.GetProcessById(int.Parse(parentId, CultureInfo.InvariantCulture));
            var info = new ProcessStartInfo(Path.Combine(cores, "xray.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = cores };
            foreach (var a in (string[])["run", "-c", config, "-format", "json"]) info.ArgumentList.Add(a);
            using var core = Process.Start(info)!;
            ChildProcessJob.Add(core);
            core.OutputDataReceived += (_, e) => Write(e.Data);
            core.ErrorDataReceived += (_, e) => Write(e.Data);
            core.BeginOutputReadLine();
            core.BeginErrorReadLine();
            while (!core.WaitForExit(250))
                if (parent.HasExited || !File.Exists(config)) { core.Kill(); core.WaitForExit(5000); return 0; }
            core.WaitForExit(); // the rest of what it printed
            return 1;
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException or IOException) { Write(e.Message); return 1; }
        finally { File.Delete(config); }
    }

    [DllImport("iphlpapi.dll")]
    static extern int GetBestInterface(uint address, out int index);
}
