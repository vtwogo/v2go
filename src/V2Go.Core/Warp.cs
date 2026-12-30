using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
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
    /// <summary>Where WARP takes HTTP/2.</summary>
    const string HttpAddress = "162.159.198.2";
    /// <summary>For the greeting of the secure connection. WARP does not look at it, but networks do, and some block the names of WARP itself.</summary>
    public static readonly string[] Names = ["www.cloudflare.com", "cdnjs.cloudflare.com", "speed.cloudflare.com"];
    const string Usual = "engage.cloudflareclient.com";
    static readonly int[] Ports = [2408, 500, 1701, 4500, 854, 859, 864, 878, 880, 890, 894, 903, 908, 928, 934, 939, 942, 945, 955, 968, 987, 1002, 1010, 1070, 1180, 1843, 2371, 2506, 3138, 3581, 4177, 5279, 7103, 7559, 8319, 8854, 8886];

    /// <summary>Makes the account. The user has to have agreed to <see cref="Terms"/> before.</summary>
    /// <exception cref="HttpRequestException">Cloudflare can't be reached or answers with something else.</exception>
    public static async Task<Server> CreateAsync(string coreDirectory, int? httpProxyPort, CancellationToken ct = default)
    {
        var (own, open) = await KeysAsync(coreDirectory, ct);
        using var http = Client(httpProxyPort);
        return await ReadAsync(async () =>
        {
            var config = (await RegisterAsync(http, open, ct))["config"]!;
            var peer = config["peers"]![0]!;
            var end = peer["endpoint"]!["host"]!.ToString().Split(':');
            return ShareLink.WireGuard(new()
            {
                Name = "WARP", Secret = own, PublicKey = peer["public_key"]!.ToString(), Address = end[0], Port = end.Length > 1 ? int.Parse(end[1], CultureInfo.InvariantCulture) : 2408,
                LocalAddress = Own(config), Reserved = config["client_id"]?.ToString() ?? "",
            });
        }, ct);
    }

    /// <summary>
    /// Makes an account for WARP over HTTP/2, which looks like any other secure connection. Where Cloudflare's own address for this is blocked,
    /// the database of this project asks in place of the app. It sees the public key only, and keeps nothing.
    /// </summary>
    /// <param name="direct">Whether to ask Cloudflare itself first.</param>
    public static async Task<Server> CreateForHttpAsync(int? httpProxyPort, bool direct, CancellationToken ct = default)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (own, open) = (Convert.ToBase64String(key.ExportECPrivateKey()), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        Server Read(JsonNode config) => ShareLink.Masque(new()
        {
            Name = "WARP", Secret = own, Address = HttpAddress, Port = 443, LocalAddress = Own(config),
            PublicKey = string.Concat(config["peers"]![0]!["public_key"]!.ToString().Split('\n').Select(l => l.Trim()).Where(l => !l.StartsWith("-----", StringComparison.Ordinal))),
        });
        if (direct || !UsageCount.Exists)
            try
            {
                using var http = Client(httpProxyPort);
                return await ReadAsync(async () =>
                {
                    // Every account begins with a key for WireGuard, here one that nobody has the other half of.
                    var account = await RegisterAsync(http, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), ct);
                    using var change = new HttpRequestMessage(HttpMethod.Patch, $"{Address}/reg/{Uri.EscapeDataString(account["id"]!.ToString())}") { Content = Json(new() { ["key"] = open, ["key_type"] = "secp256r1", ["tunnel_type"] = "masque" }) };
                    change.Headers.Authorization = new("Bearer", account["token"]!.ToString());
                    using var reply = await http.SendAsync(change, ct);
                    reply.EnsureSuccessStatusCode();
                    return Read(JsonNode.Parse(await reply.Content.ReadAsStringAsync(ct))!["config"]!);
                }, ct);
            }
            catch (HttpRequestException) when (UsageCount.Exists) { }
        using var database = Backend.Client(httpProxyPort);
        return await ReadAsync(async () =>
        {
            var answer = await Backend.CallAsync(database, UsageCount.Address, "warp_account", new() { ["key"] = open }, ct);
            return Backend.State(answer) == "ok" ? Read(JsonNode.Parse(answer.GetProperty("config").GetRawText())!) : throw new HttpRequestException(Backend.State(answer) ?? "Unknown answer");
        }, ct);
    }

    static string Own(JsonNode config) => string.Join(',', new[] { config["interface"]!["addresses"]!["v4"], config["interface"]!["addresses"]!["v6"] }.Select(a => a?.ToString()).Where(a => !string.IsNullOrEmpty(a)));

    static StringContent Json(JsonObject o) => new(o.ToJsonString(), Encoding.UTF8, "application/json");

    static HttpClient Client(int? httpProxyPort)
    {
        var handler = new SocketsHttpHandler();
        if (httpProxyPort is { } port) handler.Proxy = new WebProxy("127.0.0.1", port);
        var http = new HttpClient(handler.WithExtraRoots()) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 256 * 1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("V2Go");
        return http;
    }

    static async Task<JsonNode> RegisterAsync(HttpClient http, string key, CancellationToken ct)
    {
        using var reply = await http.PostAsync($"{Address}/reg", Json(new()
        {
            ["key"] = key, ["tos"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), ["type"] = "Android", ["model"] = "PC", ["locale"] = "en_US", ["install_id"] = "", ["fcm_token"] = "",
        }), ct);
        reply.EnsureSuccessStatusCode();
        return JsonNode.Parse(await reply.Content.ReadAsStringAsync(ct))!;
    }

    /// <summary>Turns everything that can be wrong with an answer into one kind of failure.</summary>
    static async Task<Server> ReadAsync(Func<Task<Server>> read, CancellationToken ct)
    {
        try { return await read(); }
        catch (Exception e) when (e is JsonException or FormatException or NullReferenceException or InvalidOperationException or ArgumentOutOfRangeException or KeyNotFoundException) { throw new HttpRequestException("Unknown answer", e); }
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
        foreach (var place in places ?? (server.Protocol == ProxyProtocol.Masque ? Names.Select(n => server with { Sni = n }).OrderBy(p => p.Sni != server.Sni) : server.Address == Usual ? Places(server, 4) : Places(server, 3).Prepend(server)))
            if (await tester.HoldsAsync(place, url, bypass, ct) is { } delay) return (place, delay);
        return null;
    }
}
