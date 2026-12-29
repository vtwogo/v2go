using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace V2Go.Core;

public static class SubscriptionService
{
    const int MaxBytes = 16 * 1024 * 1024;

    public static bool IsSubscriptionUrl(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    /// <summary>How long the running connection gets before the direct way is tried as well.</summary>
    static readonly TimeSpan HeadStart = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Downloads a subscription, through the running connection if there is one. Many panels live on the proxy server itself or refuse
    /// foreign addresses, so without a good answer it is also fetched directly: with a full tunnel, that is past the tunnel through <paramref name="card"/>.
    /// Throws if it holds no servers, so a broken reply never wipes an existing list.
    /// </summary>
    public static async Task<(Subscription Subscription, List<Server> Servers)> FetchAsync(Subscription sub, int? httpProxyPort, string? card = null, CancellationToken ct = default)
    {
        if (httpProxyPort is not { } port) return await FetchAsync(sub, new SocketsHttpHandler(), ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var proxied = FetchAsync(sub, new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", port) }, stop.Token);
        await Task.WhenAny(proxied, Task.Delay(HeadStart, ct));
        if (proxied.IsCompletedSuccessfully) return await proxied;
        ct.ThrowIfCancellationRequested();
        // The system proxy is this app while connected, so it has to be bypassed explicitly.
        var direct = FetchAsync(sub, new SocketsHttpHandler { UseProxy = false, ConnectCallback = card is null ? null : (c, t) => ConnectAsync(c.DnsEndPoint, card, t) }, stop.Token);
        var first = await Task.WhenAny(proxied, direct);
        var other = first == proxied ? direct : proxied;
        try
        {
            if (first.IsCompletedSuccessfully) return await first;
            try { return await other; } catch (Exception) when (other == proxied) { return await direct; } // the direct error says more
        }
        finally
        {
            stop.Cancel();
            _ = other.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    /// <summary>Connects through one network card, whatever the routes say.</summary>
    static async ValueTask<Stream> ConnectAsync(DnsEndPoint to, string card, CancellationToken ct)
    {
        var ip = await Tunnel.ResolveAsync(to.Host, ct) ?? throw new SocketException((int)SocketError.HostNotFound);
        var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            Tunnel.Bind(socket, card);
            await socket.ConnectAsync(new IPEndPoint(ip, to.Port), ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    static async Task<(Subscription Subscription, List<Server> Servers)> FetchAsync(Subscription sub, SocketsHttpHandler handler, CancellationToken ct)
    {
        using var http = new HttpClient(handler.WithExtraRoots()) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = MaxBytes };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("v2go/1.0");
        using var response = await http.GetAsync(sub.Url.Trim(), ct);
        response.EnsureSuccessStatusCode();
        var servers = ShareLink.ParseMany(await response.Content.ReadAsStringAsync(ct)).Select(s => s with { SubscriptionId = sub.Id }).ToList();
        if (servers.Count == 0) throw new InvalidDataException("The subscription contains no recognisable servers.");

        string Header(string name) => response.Headers.TryGetValues(name, out var v) ? v.First() : "";
        var info = ParseUserInfo(Header("subscription-userinfo"));
        var updated = sub with
        {
            Name = sub.Name != "" ? sub.Name : Title(Header("profile-title")) is { Length: > 0 } t ? t : new Uri(sub.Url.Trim()).Host,
            UpdatedAt = DateTimeOffset.Now, UsedBytes = info.Used, TotalBytes = info.Total, ExpiresAt = info.Expires,
        };
        return (updated, servers);
    }

    static string Title(string raw)
    {
        if (!raw.StartsWith("base64:", StringComparison.Ordinal)) return raw;
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(raw[7..])); } catch (FormatException) { return ""; }
    }

    internal static (long? Used, long? Total, DateTimeOffset? Expires) ParseUserInfo(string header)
    {
        var values = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in header.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2, StringSplitOptions.TrimEntries);
            if (kv.Length == 2 && long.TryParse(kv[1], CultureInfo.InvariantCulture, out var n)) values[kv[0]] = n;
        }
        if (values.Count == 0) return default;
        // Zero means "unlimited" for both total and expire.
        long? total = values.GetValueOrDefault("total") is > 0 and var t ? t : null;
        DateTimeOffset? expires = values.GetValueOrDefault("expire") is > 0 and < 253402300800 and var e ? DateTimeOffset.FromUnixTimeSeconds(e) : null;
        return (values.GetValueOrDefault("upload") + values.GetValueOrDefault("download"), total, expires);
    }

    /// <summary>Swaps in a subscription's new servers. Ids of unchanged servers are kept so the current selection survives an update.</summary>
    public static void Merge(AppData data, Subscription sub, List<Server> fresh)
    {
        var old = data.Servers.Where(s => s.SubscriptionId == sub.Id).ToList();
        var selected = old.Find(s => s.Id == data.SelectedServerId);
        var ids = old.Where(s => s.SourceLink is not null).DistinctBy(s => s.SourceLink).ToDictionary(s => s.SourceLink!, s => s.Id);
        var merged = fresh.Select(s => s.SourceLink is { } link && ids.Remove(link, out var id) ? s with { Id = id } : s).ToList();
        var place = Math.Max(0, data.Servers.FindIndex(s => s.SubscriptionId == sub.Id)); // a new one goes first, an update stays where it was
        data.Servers.RemoveAll(s => s.SubscriptionId == sub.Id);
        data.Servers.InsertRange(place, merged);
        if (selected is not null && merged.All(s => s.Id != selected.Id))
            data.SelectedServerId = merged.Find(s => s.Name == selected.Name)?.Id;
        var i = data.Subscriptions.FindIndex(s => s.Id == sub.Id);
        if (i >= 0) data.Subscriptions[i] = sub; else data.Subscriptions.Add(sub);
    }
}
