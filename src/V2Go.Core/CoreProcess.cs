using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace V2Go.Core;

public sealed class CoreException(string message) : Exception(message);

/// <summary>Something that carries the traffic until it is disposed.</summary>
public interface ITunnel : IAsyncDisposable { event Action<string>? Crashed; }

/// <summary>A running v2ray or Xray instance. Dispose stops it and removes its config file.</summary>
public sealed class CoreProcess : ITunnel
{
    readonly Process _process;
    readonly string _configPath;
    readonly Queue<string> _tail = new();
    readonly List<IDisposable> _relays = [];
    bool _wrapped;
    volatile bool _stopping;

    /// <summary>Raised when the core stops without having been asked to.</summary>
    public event Action<string>? Crashed;

    CoreProcess(Process process, string configPath) { _process = process; _configPath = configPath; }

    /// <summary>Starts the core and returns once <paramref name="readyPort"/> accepts connections.</summary>
    /// <param name="onStarted">Runs right after launch; Windows uses it to tie the core's lifetime to the app.</param>
    /// <param name="wrapper">A program that starts the core and ends it when its stdin is closed.</param>
    public static async Task<CoreProcess> StartAsync(
        string coreDirectory, CoreConfig config, int readyPort, Action<string>? onLog = null, Action<Process>? onStarted = null, string? wrapper = null, (string Name, string Value)? variable = null, CancellationToken ct = default)
    {
        var exePath = Path.Combine(coreDirectory, config.Executable);
        if (!File.Exists(exePath)) throw new CoreException($"core not found: {exePath}");
        // The config holds credentials, so it lives in the per-user temp folder and only while the core runs.
        var configPath = Path.Combine(Path.GetTempPath(), $"v2go-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(configPath, config.Json, ct);

        var info = new ProcessStartInfo(wrapper ?? exePath)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = wrapper is not null,
            WorkingDirectory = coreDirectory,
        };
        if (wrapper is not null) info.ArgumentList.Add(exePath);
        foreach (var a in (string[])["run", "-c", configPath, "-format", config.Format]) info.ArgumentList.Add(a);
        info.Environment["V2RAY_LOCATION_ASSET"] = info.Environment["XRAY_LOCATION_ASSET"] = coreDirectory;
        if (variable is { } v) info.Environment[v.Name] = v.Value;

        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        var core = new CoreProcess(process, configPath) { _wrapped = wrapper is not null };
        void Receive(object _, DataReceivedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Data)) return;
            lock (core._tail) { core._tail.Enqueue(e.Data); if (core._tail.Count > 8) core._tail.Dequeue(); }
            onLog?.Invoke(e.Data);
        }
        process.OutputDataReceived += Receive;
        process.ErrorDataReceived += Receive;
        try
        {
            foreach (var r in config.Relays.Where(r => r.Config is not null))
            {
                var tunnel = await Helper.StartAsync(coreDirectory, r, onLog, onStarted, ct);
                core._relays.Add(tunnel);
                tunnel.Ended += message => { if (!core._stopping) core.Crashed?.Invoke(message); };
            }
            try { foreach (var r in config.Relays.Where(r => r.Config is null)) core._relays.Add(r.Method != "" ? new StreamCipherRelay(r) : new SalamanderRelay(r)); }
            catch (SocketException e) { throw new CoreException(e.Message); }
            process.Start();
            onStarted?.Invoke(process);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await core.WaitReadyAsync(readyPort, ct);
        }
        catch
        {
            await core.DisposeAsync();
            throw;
        }
        process.Exited += (_, _) => { if (!core._stopping) core.Crashed?.Invoke(core.Tail()); };
        if (process.HasExited) { var tail = core.Tail(); await core.DisposeAsync(); throw new CoreException(tail); }
        return core;
    }

    async Task WaitReadyAsync(int port, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            if (_process.HasExited)
            {
                await _process.WaitForExitAsync(ct); // flushes redirected output
                throw new CoreException(Tail());
            }
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, ct);
                return;
            }
            catch (SocketException) { await Task.Delay(50, ct); }
        }
        throw new CoreException("The core did not become ready in time.");
    }

    string Tail()
    {
        lock (_tail)
        {
            // Before the reason come the name and version of the core.
            var lines = _tail.SkipWhile(l => !l.StartsWith("Failed to start", StringComparison.Ordinal)).ToList();
            return _tail.Count == 0 ? "The core exited." : string.Join(Environment.NewLine, lines.Count > 0 ? lines : _tail);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stopping = true;
        try
        {
            if (_wrapped)
                try { _process.StandardInput.Close(); await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4)); }
                catch (Exception e) when (e is TimeoutException or IOException) { }
            if (!_process.HasExited) { _process.Kill(true); await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception) { }
        _process.Dispose();
        foreach (var r in _relays) r.Dispose();
        try { File.Delete(_configPath); } catch (IOException) { }
    }

    public static bool IsPortBusy(int port)
    {
        // Android does not show the ports of other apps.
        if (!OperatingSystem.IsAndroid() && IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port)) return true;
        // Windows sets whole ranges aside for Hyper-V, WSL and Docker. Nobody listens there, and still nobody else may.
        var listener = new TcpListener(IPAddress.Loopback, port);
        try
        {
            listener.Start();
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port)); // SOCKS needs both
            return false;
        }
        catch (SocketException) { return true; }
        finally { listener.Stop(); }
    }

    /// <summary>The wanted port, or another one if it can't be had. The ranges of Windows are 100 ports long, so the search goes in larger steps.</summary>
    public static int UsablePort(int wanted, int taken = 0)
    {
        for (var port = wanted; port <= 65535; port += 1000)
            if (port != taken && !IsPortBusy(port)) return port;
        return FreePorts(1)[0];
    }

    /// <summary>Ports that are free for TCP and for UDP: the cores listen on both, and a busy computer can have thousands taken for UDP alone.</summary>
    public static int[] FreePorts(int count)
    {
        List<int> found = [];
        List<IDisposable> held = []; // until all are found, so that none is given twice
        try
        {
            for (var tries = 0; found.Count < count; tries++)
            {
                var tcp = new TcpListener(IPAddress.Loopback, 0);
                held.Add(tcp);
                tcp.Start();
                var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
                var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                held.Add(udp);
                try { udp.Bind(new IPEndPoint(IPAddress.Loopback, port)); }
                catch (SocketException) when (tries < 1000) { continue; }
                found.Add(port);
            }
            return [.. found];
        }
        finally { foreach (var h in held) h.Dispose(); }
    }
}
