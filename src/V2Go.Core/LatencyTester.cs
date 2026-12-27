using System.Diagnostics;
using System.Net;

namespace V2Go.Core;

/// <summary>Measures the real delay of an HTTP request made through each server, not just a TCP ping.</summary>
public sealed class LatencyTester(string coreDirectory, Action<Process>? onStarted = null)
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    /// <param name="report">Called once per server with its delay in milliseconds, or null if it failed.</param>
    public async Task TestAsync(IEnumerable<Server> servers, string url, Action<Server, int?> report, TunnelBypass? bypass = null, CancellationToken ct = default)
    {
        foreach (var group in servers.Where(s => s.IsSupported).GroupBy(ConfigBuilder.EngineFor))
            foreach (var chunk in group.Chunk(40))
                await TestChunkAsync(chunk, url, report, bypass, ct);
    }

    async Task TestChunkAsync(Server[] servers, string url, Action<Server, int?> report, TunnelBypass? bypass, CancellationToken ct)
    {
        var ports = CoreProcess.FreePorts(servers.Length);
        CoreProcess core;
        try
        {
            core = await CoreProcess.StartAsync(coreDirectory, ConfigBuilder.BuildForLatency([.. servers.Zip(ports)], bypass), ports[^1], null, onStarted, ct: ct);
        }
        catch (CoreException) when (servers.Length > 1)
        {
            // One malformed server makes the core reject the whole config; halve the list until it is isolated.
            await TestChunkAsync(servers[..(servers.Length / 2)], url, report, bypass, ct);
            await TestChunkAsync(servers[(servers.Length / 2)..], url, report, bypass, ct);
            return;
        }
        catch (CoreException) { report(servers[0], null); return; }

        await using (core)
            await Task.WhenAll(servers.Zip(ports, async (server, port) => report(server, await MeasureAsync(port, url, ct))));
    }

    /// <summary>Milliseconds for one request through a local HTTP proxy port, or null if it failed.</summary>
    public static async Task<int?> MeasureAsync(int port, string url, CancellationToken ct = default)
    {
        using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", port), AllowAutoRedirect = false }) { Timeout = Timeout };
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
