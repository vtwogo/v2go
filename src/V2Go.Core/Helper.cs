using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace V2Go.Core;

/// <summary>A program for a kind of server that no core knows, from the folders dnstt and masque. It runs next to the core, which reaches it on a local port.</summary>
public sealed class Helper : IDisposable
{
    readonly Process _process;
    volatile bool _stopping;

    /// <summary>It has ended without having been asked to.</summary>
    public event Action<string>? Ended;

    Helper(Process process) => _process = process;

    public static async Task<Helper> StartAsync(string coreDirectory, RelayTarget target, Action<string>? onLog, Action<Process>? onStarted, CancellationToken ct = default)
    {
        var masque = target.Config!.Protocol == ProxyProtocol.Masque;
        var name = masque ? "masque" : "dnstt";
        var path = Path.Combine(coreDirectory, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        if (!File.Exists(path)) throw new CoreException($"{name} not found: {path}");
        var settings = masque ? Masque(target) : await DnsttAsync(target, ct);
        var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true, WorkingDirectory = coreDirectory };
        // Go looks for the certificates of Linux, and televisions run the Linux build.
        if (OperatingSystem.IsAndroid() && Environment.GetEnvironmentVariable("SSL_CERT_DIR") is null) info.Environment["SSL_CERT_DIR"] = "/system/etc/security/cacerts";
        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        var tunnel = new Helper(process);
        var last = "";
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) { last = e.Data; onLog?.Invoke(e.Data); } };
        try
        {
            process.Start();
            onStarted?.Invoke(process);
            process.BeginErrorReadLine();
            await process.StandardInput.WriteLineAsync(settings.ToJsonString().AsMemory(), ct); // not as an argument, where others could see the password
            await process.StandardInput.FlushAsync(ct);
            for (var clock = Stopwatch.StartNew(); ; await Task.Delay(30, ct))
            {
                if (process.HasExited) { await process.WaitForExitAsync(ct); throw new CoreException(last != "" ? last : $"{name} has ended."); }
                if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new CoreException($"{name} did not become ready in time.");
                // Asking by connecting would already open the tunnel.
                if (IsTaken(target.LocalPort)) break;
            }
        }
        catch (Exception e)
        {
            tunnel.Dispose();
            if (e is IOException) throw new CoreException(last != "" ? last : e.Message);
            throw;
        }
        process.Exited += (_, _) => { if (!tunnel._stopping) tunnel.Ended?.Invoke(last); };
        if (process.HasExited) { tunnel.Dispose(); throw new CoreException(last); }
        return tunnel;
    }

    static bool IsTaken(int port)
    {
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        try { s.Bind(new IPEndPoint(IPAddress.Loopback, port)); return false; } catch (SocketException) { return true; }
    }

    static JsonObject Masque(RelayTarget target)
    {
        var s = target.Config!;
        return new()
        {
            ["listen"] = $"127.0.0.1:{target.LocalPort}", ["server"] = new IPEndPoint(IPAddress.TryParse(s.Address, out var ip) ? ip : throw new CoreException($"{s.Address}: not found"), s.Port).ToString(), ["name"] = s.Sni,
            ["key"] = s.Secret, ["serverKey"] = s.PublicKey, ["addresses"] = new JsonArray(s.LocalAddress.Split(',').Select(a => (JsonNode)a.Trim().Split('/')[0]).ToArray()),
            ["dns"] = new JsonArray("1.1.1.1", "1.0.0.1"), ["mtu"] = 1280, ["interface"] = target.Interface ?? "",
        };
    }

    static async Task<JsonObject> DnsttAsync(RelayTarget target, CancellationToken ct)
    {
        var s = target.Config!;
        var resolvers = Resolvers(s);
        // Once the full tunnel is on, names are looked up through it, so this has to happen before.
        var hosts = new JsonObject();
        await Task.WhenAll(resolvers.Select(r => r.DnsSafeHost).Distinct().Where(h => !IPAddress.TryParse(h, out _)).Select(async h =>
        {
            if (await Tunnel.ResolveAsync(h, ct) is { } ip) lock (hosts) hosts[h] = ip.ToString();
        }));
        var usable = resolvers.Where(r => IPAddress.TryParse(r.DnsSafeHost, out _) || hosts.ContainsKey(r.DnsSafeHost)).ToList();
        if (usable.Count == 0) throw new CoreException($"{resolvers[0].Host}: not found");
        var o = new JsonObject
        {
            ["listen"] = $"127.0.0.1:{target.LocalPort}", ["domain"] = s.Address, ["pubkey"] = s.PublicKey, ["interface"] = target.Interface ?? "",
            ["resolvers"] = new JsonArray(usable.Select(r => (JsonNode)r.AbsoluteUri).ToArray()), ["hosts"] = hosts,
        };
        if (s.Mode == "ssh") o["ssh"] = new JsonObject { ["user"] = s.User, ["password"] = s.Secret, ["key"] = s.PrivateKey, ["passphrase"] = s.Passphrase };
        return o;
    }

    internal static List<Uri> Resolvers(Server s) =>
        (s.Resolvers.Trim() != "" ? s.Resolvers : ShareLink.UsualResolvers).Split([',', ' ', ';', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(ShareLink.ResolverUrl).OfType<Uri>().ToList();

    public void Dispose()
    {
        _stopping = true;
        try
        {
            try { _process.StandardInput.Close(); } catch (IOException) { }
            if (!_process.WaitForExit(500)) _process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } // never started, or already gone
        _process.Dispose();
    }
}
