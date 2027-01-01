using System.Diagnostics;
using System.Net;

namespace V2Go.Core;

/// <summary>Measures the real delay of an HTTP request made through each server, not just a TCP ping.</summary>
public sealed class LatencyTester(string coreDirectory, Action<Process>? onStarted = null)
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    /// <summary>A DNS tunnel needs many questions and answers before the first byte arrives.</summary>
    public static TimeSpan TimeoutFor(Server s, bool inside = false) => s.Protocol == ProxyProtocol.Dnstt ? TimeSpan.FromSeconds(25) : inside ? TimeSpan.FromSeconds(12) : Timeout;

    /// <param name="report">Called once per server with its delay in milliseconds, or null if it failed.</param>
    public async Task TestAsync(IEnumerable<Server> servers, string url, Action<Server, int?> report, TunnelBypass? bypass = null, int? inside = null, CancellationToken ct = default)
    {
        var all = servers.Where(s => s.IsSupported).ToList();
        if (inside is not null)
        {
            foreach (var s in all.Where(s => !ConfigBuilder.CanGoInside(s))) report(s, null);
            all.RemoveAll(s => !ConfigBuilder.CanGoInside(s));
        }
        // Names are looked up through the server itself, so every WireGuard needs a core of its own.
        await Parallel.ForEachAsync(all.Where(s => s.Protocol == ProxyProtocol.WireGuard), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (s, stop) => await TestChunkAsync([await Tunnel.LocateAsync(s, stop)], url, (_, ms) => report(s, ms), bypass, null, stop));
        foreach (var group in all.Where(s => s.Protocol != ProxyProtocol.WireGuard).GroupBy(s => (ConfigBuilder.EngineFor(s, inside is not null), s.Protocol == ProxyProtocol.Dnstt)))
            foreach (var chunk in group.Chunk(group.Key.Item2 ? 5 : 40)) // DNS servers take only so many questions at once
                await TestChunkAsync(chunk, url, report, bypass, inside, ct);
    }

    async Task TestChunkAsync(Server[] servers, string url, Action<Server, int?> report, TunnelBypass? bypass, int? inside, CancellationToken ct)
    {
        var ports = CoreProcess.FreePorts(servers.Length);
        CoreProcess core;
        try
        {
            core = await CoreProcess.StartAsync(coreDirectory, ConfigBuilder.BuildForLatency([.. servers.Zip(ports)], bypass, inside), ports[^1], null, onStarted, ct: ct);
        }
        catch (CoreException) when (servers.Length > 1)
        {
            // One malformed server makes the core reject the whole config; halve the list until it is isolated.
            await TestChunkAsync(servers[..(servers.Length / 2)], url, report, bypass, inside, ct);
            await TestChunkAsync(servers[(servers.Length / 2)..], url, report, bypass, inside, ct);
            return;
        }
        catch (CoreException) { report(servers[0], null); return; }

        await using (core)
            await Task.WhenAll(servers.Zip(ports, async (server, port) => report(server, await MeasureAsync(port, url, TimeoutFor(server, inside is not null), ct))));
    }

    /// <summary>
    /// Whether a server also goes on working, with the delay of its last answer. Some networks let WireGuard begin and cut it off half a second later,
    /// which one request alone would not notice.
    /// </summary>
    public async Task<int?> HoldsAsync(Server server, string url, TunnelBypass? bypass = null, CancellationToken ct = default)
    {
        server = await Tunnel.LocateAsync(server, ct);
        var port = CoreProcess.FreePorts(1)[0];
        try
        {
            await using var core = await CoreProcess.StartAsync(coreDirectory, ConfigBuilder.BuildForLatency([(server, port)], bypass), port, null, onStarted, ct: ct);
            int? delay = null;
            for (var i = 0; i < 4; i++)
            {
                if (i > 0) await Task.Delay(700, ct);
                delay = await MeasureAsync(port, url, TimeSpan.FromSeconds(i == 0 ? 5 : 3), ct);
                if (delay is null) return null;
            }
            return delay;
        }
        catch (CoreException) { return null; }
    }

    /// <summary>Milliseconds for one request through a local HTTP proxy port, or null if it failed.</summary>
    public static async Task<int?> MeasureAsync(int port, string url, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", port), AllowAutoRedirect = false }) { Timeout = timeout ?? Timeout };
        try
        {
            var clock = Stopwatch.StartNew();
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            // The core answers 502/503 itself when the server is unreachable.
            return (int)response.StatusCode < 400 ? (int)clock.ElapsedMilliseconds : null;
        }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }
}
