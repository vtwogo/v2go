using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace V2Go.Core;

/// <summary>
/// A free account of Cloudflare's WARP for this device: a key pair made here, of which only the public half is sent, and no name or email.
/// Cloudflare has not documented this way in for other programs, so it may change; configs that exist go on working without it.
/// </summary>
public static class Warp
{
    public const string Terms = "https://www.cloudflare.com/application/terms/";
    public static string Address { get; set; } = "https://api.cloudflareclient.com/v0a2158";

    // WARP answers in all of these networks and on many ports. Which of them get through differs from network to network, and from day to day.
    static readonly string[] Networks = ["162.159.192", "162.159.193", "162.159.195", "188.114.96", "188.114.97", "188.114.98", "188.114.99"];
    const string Usual = "engage.cloudflareclient.com";
    static readonly int[] Ports = [2408, 500, 1701, 4500, 854, 859, 864, 878, 880, 890, 894, 903, 908, 928, 934, 939, 942, 945, 955, 968, 987, 1002, 1010, 1070, 1180, 1843, 2371, 2506, 3138, 3581, 4177, 5279, 7103, 7559, 8319, 8854, 8886];

    /// <summary>Makes the account. The user has to have agreed to <see cref="Terms"/> before.</summary>
    /// <exception cref="HttpRequestException">Cloudflare can't be reached or answers with something else.</exception>
    public static async Task<Server> CreateAsync(string coreDirectory, int? httpProxyPort, CancellationToken ct = default)
    {
        var (own, open) = await KeysAsync(coreDirectory, ct);
        var ask = new JsonObject
        {
            ["key"] = open, ["tos"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), ["type"] = "Android", ["model"] = "PC", ["locale"] = "en_US", ["install_id"] = "", ["fcm_token"] = "",
        };
        var handler = new SocketsHttpHandler();
        if (httpProxyPort is { } port) handler.Proxy = new WebProxy("127.0.0.1", port);
        using var http = new HttpClient(handler.WithExtraRoots()) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 256 * 1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("V2Go");
        try
        {
            using var reply = await http.PostAsync($"{Address}/reg", new StringContent(ask.ToJsonString(), Encoding.UTF8, "application/json"), ct);
            reply.EnsureSuccessStatusCode();
            var config = JsonNode.Parse(await reply.Content.ReadAsStringAsync(ct))!["config"]!;
            var (peer, addresses) = (config["peers"]![0]!, config["interface"]!["addresses"]!);
            var end = peer["endpoint"]!["host"]!.ToString().Split(':');
            return ShareLink.WireGuard(new()
            {
                Name = "WARP", Secret = own, PublicKey = peer["public_key"]!.ToString(), Address = end[0], Port = end.Length > 1 ? int.Parse(end[1], CultureInfo.InvariantCulture) : 2408,
                LocalAddress = string.Join(',', new[] { addresses["v4"], addresses["v6"] }.Select(a => a?.ToString()).Where(a => !string.IsNullOrEmpty(a))), Reserved = config["client_id"]?.ToString() ?? "",
            });
        }
        catch (Exception e) when (e is JsonException or FormatException or NullReferenceException or InvalidOperationException or ArgumentOutOfRangeException) { throw new HttpRequestException("Unknown answer", e); }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new HttpRequestException(e.Message, e); }
    }

    /// <summary>The core makes key pairs for WireGuard; .NET can't.</summary>
    static async Task<(string Own, string Open)> KeysAsync(string coreDirectory, CancellationToken ct)
    {
        var info = new ProcessStartInfo(Path.Combine(coreDirectory, new CoreConfig("", Engine.Xray).Executable), "wg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using var process = Process.Start(info) ?? throw new CoreException("xray did not start.");
        var lines = (await process.StandardOutput.ReadToEndAsync(ct)).Split('\n').Where(l => l.Contains(':')).ToDictionary(l => l[..l.IndexOf(':')], l => l[(l.IndexOf(':') + 1)..].Trim());
        var open = lines.FirstOrDefault(l => l.Key.Contains("PublicKey", StringComparison.Ordinal)).Value;
        return lines.TryGetValue("PrivateKey", out var own) && open is not null ? (own, open) : throw new CoreException("xray made no keys.");
    }

    /// <summary>The usual address first, then others at random.</summary>
    internal static List<Server> Places(Server s, int count = 16)
    {
        List<Server> all = [s with { Address = "162.159.192.1", Port = 2408 }];
        for (var i = 0; all.Count < count; i++)
            all.Add(s with { Address = $"{Networks[i % Networks.Length]}.{Random.Shared.Next(1, 255)}", Port = i < Networks.Length ? Ports[i % 4] : Ports[Random.Shared.Next(Ports.Length)] });
        return all;
    }

    /// <summary>Tries addresses one after another, as an account has only one connection at a time, and returns the first that holds, with its delay, or null.</summary>
    /// <param name="places">Instead of the usual ones.</param>
    public static async Task<(Server Server, int Delay)?> FindAsync(LatencyTester tester, Server server, string url, TunnelBypass? bypass, IEnumerable<Server>? places = null, CancellationToken ct = default)
    {
        // The address in use may be the best one still.
        foreach (var place in places ?? (server.Address == Usual ? Places(server, 7) : Places(server, 6).Prepend(server)))
            if (await tester.HoldsAsync(place, url, bypass, ct) is { } delay) return (place, delay);
        return null;
    }
}
