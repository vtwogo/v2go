using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace V2Go.Core;

/// <summary>
/// Reads the servers out of JSON: whole v2ray and Xray configs, lists of them, single outbounds, sing-box configs, Shadowsocks server lists (SIP008)
/// and the form inside vmess links. Everything else in a config, such as its routing and DNS, is left out: the app has its own.
/// </summary>
static class JsonConfig
{
    public static List<Server> Parse(string text)
    {
        var found = new List<Server>();
        text = text.Trim();
        if (!text.StartsWith('{') && !text.StartsWith('[')) return found;
        try { Collect(JsonNode.Parse(text, null, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }), "", found); }
        catch (Exception e) when (IsBad(e)) { }
        return found;
    }

    static bool IsBad(Exception e) => e is JsonException or FormatException or InvalidOperationException or ArgumentException or OverflowException;

    static void Collect(JsonNode? node, string name, List<Server> found)
    {
        if (node is JsonArray list) { foreach (var item in list) Collect(item, name, found); return; }
        if (node is not JsonObject o) return;
        if (First(o, "remarks", "ps", "name") is { Length: > 0 } own) name = own;
        if ((o["outbounds"] ?? o["servers"] ?? o["endpoints"]) is JsonArray inner)
        {
            var before = found.Count;
            Collect(inner, "", found);
            if (o["endpoints"] is JsonArray ends && ends != inner) Collect(ends, "", found); // where newer versions of sing-box have WireGuard
            // The name of the config is that of its server; with several servers each keeps its own as well.
            if (name != "")
                for (var i = before; i < found.Count; i++) found[i] = found[i] with { Name = found.Count - before == 1 ? name : $"{name} · {found[i].Name}" };
            return;
        }
        try
        {
            var server = S(o, "protocol") == "wireguard" ? WireGuard(o) : S(o, "protocol") != "" ? V2ray(o) : S(o, "type") == "wireguard" ? SingBoxWireGuard(o) : S(o, "tunnelDomain") != "" ? DnsTunnel(o) : S(o, "type") != "" && S(o, "server") != "" ? SingBox(o)
                : S(o, "add") != "" ? ShareLink.ParseVmess(o) : S(o, "server") != "" && S(o, "method") != "" ? Shadowsocks(o, "server_port") : null;
            if (server is null) return;
            if (name == "") name = S(o, "tag") is { Length: > 0 } tag && tag != "proxy" ? tag : server.Name;
            if (ShareLink.Checked(server with { Name = name }) is { } good) found.Add(good);
        }
        catch (Exception e) when (IsBad(e)) { } // the others may still be fine
    }

    static Server? V2ray(JsonObject o)
    {
        ProxyProtocol? known = S(o, "protocol").ToLowerInvariant() switch
        {
            "vmess" => ProxyProtocol.Vmess, "vless" => ProxyProtocol.Vless, "trojan" => ProxyProtocol.Trojan,
            "shadowsocks" => ProxyProtocol.Shadowsocks, "hysteria" or "hysteria2" => ProxyProtocol.Hysteria2, _ => null,
        };
        if (known is not { } protocol || o["settings"] is not JsonObject settings) return null;
        var target = Item(settings["vnext"]) ?? Item(settings["servers"]) ?? settings; // newer configs have no lists
        if (protocol == ProxyProtocol.Shadowsocks) return Shadowsocks(target, "port");
        var user = Item(target["users"]) ?? target;
        var stream = o["streamSettings"] as JsonObject ?? [];
        var network = ShareLink.NormalizeNetwork(S(stream, "network"));
        var security = S(stream, "security").ToLowerInvariant();
        var tls = Sub(stream, "tlsSettings", "xtlsSettings");
        var server = new Server { Protocol = protocol, Address = S(target, "address"), Port = Port(target, "port") };
        if (protocol == ProxyProtocol.Hysteria2)
        {
            var hysteria = Sub(stream, "hysteriaSettings", "hy2Settings");
            var mask = Item(Sub(stream, "finalmask")["udp"]);
            var obfs = mask is not null && S(mask, "type") == "salamander" ? S(Sub(mask, "settings"), "password") : S(Sub(hysteria, "obfs"), "password");
            return ShareLink.Hysteria2(server with { Secret = First(hysteria, "auth", "password"), Sni = S(tls, "serverName"), Alpn = Joined(tls["alpn"]), AllowInsecure = Flag(tls, "allowInsecure") },
                mask is not null || obfs != "" ? "salamander" : "none", obfs, S(tls, "pinnedPeerCertSha256"));
        }
        var reality = security == "reality";
        var real = Sub(stream, "realitySettings");
        var way = network switch
        {
            "tcp" => Sub(stream, "tcpSettings", "rawSettings"), "h2" => Sub(stream, "httpSettings"), "xhttp" => Sub(stream, "xhttpSettings", "splithttpSettings"),
            _ => Sub(stream, network + "Settings"),
        };
        var header = Sub(way, "header");
        var request = Sub(header, "request");
        return ShareLink.Standard(server with
        {
            Secret = First(user, protocol == ProxyProtocol.Trojan ? "password" : "id", "uuid"), Network = network,
            HeaderType = S(header, "type") is { Length: > 0 } type ? type : "none",
            Host = network switch
            {
                "tcp" => Joined(Sub(request, "headers")["Host"]), "quic" => S(way, "security") is { Length: > 0 } q ? q : "none", "grpc" => S(way, "authority"), "h2" => Joined(way["host"]),
                _ => S(way, "host") is { Length: > 0 } host ? host : First(Sub(way, "headers"), "Host", "host"),
            },
            Path = network switch { "tcp" => Joined(request["path"]), "grpc" => S(way, "serviceName"), "kcp" => S(way, "seed"), "quic" => S(way, "key"), _ => S(way, "path") },
            Tls = security is "tls" or "xtls", Sni = S(reality ? real : tls, "serverName"), Fingerprint = S(reality ? real : tls, "fingerprint"),
            Alpn = Joined(tls["alpn"]), AllowInsecure = Flag(tls, "allowInsecure"),
            RealityShortId = S(real, "shortId"), RealitySpider = S(real, "spiderX"), RealityVerify = S(real, "mldsa65Verify"),
            Flow = S(user, "flow"), Encryption = S(user, "encryption"),
            Mode = network == "grpc" ? Flag(way, "multiMode") ? "multi" : "" : S(way, "mode"), Extra = way["extra"] is JsonObject extra ? extra.ToJsonString() : "",
        }, reality, First(real, "publicKey", "password"));
    }

    static Server? SingBox(JsonObject o)
    {
        ProxyProtocol? known = S(o, "type").ToLowerInvariant() switch
        {
            "vmess" => ProxyProtocol.Vmess, "vless" => ProxyProtocol.Vless, "trojan" => ProxyProtocol.Trojan,
            "shadowsocks" => ProxyProtocol.Shadowsocks, "hysteria2" => ProxyProtocol.Hysteria2, _ => null,
        };
        if (known is not { } protocol) return null;
        if (protocol == ProxyProtocol.Shadowsocks) return Shadowsocks(o, "server_port");
        var tls = Sub(o, "tls");
        var on = Flag(tls, "enabled");
        var server = new Server
        {
            Protocol = protocol, Address = S(o, "server"), Port = Port(o, "server_port"), Secret = First(o, "uuid", "password"),
            Sni = S(tls, "server_name"), Alpn = Joined(tls["alpn"]), AllowInsecure = Flag(tls, "insecure"), Fingerprint = S(Sub(tls, "utls"), "fingerprint"),
        };
        if (protocol == ProxyProtocol.Hysteria2) return ShareLink.Hysteria2(server with { Fingerprint = "" }, S(Sub(o, "obfs"), "type") is { Length: > 0 } type ? type : "none", S(Sub(o, "obfs"), "password"), "");
        var real = Sub(tls, "reality");
        var reality = on && Flag(real, "enabled");
        var way = Sub(o, "transport");
        var network = ShareLink.NormalizeNetwork(S(way, "type"));
        var disguise = network == "h2" && !on; // sing-box calls both of them "http"
        var path = S(way, network == "grpc" ? "service_name" : "path");
        if (network == "ws" && S(way, "max_early_data") is { Length: > 0 } early and not "0" && !path.Contains("ed=")) path += (path.Contains('?') ? "&ed=" : "?ed=") + early;
        return ShareLink.Standard(server with
        {
            Network = disguise ? "tcp" : network, HeaderType = disguise ? "http" : "none", Path = path,
            Host = Joined(way["host"]) is { Length: > 0 } host ? host : Joined(Sub(way, "headers")["Host"]),
            Tls = on && !reality, RealityShortId = S(real, "short_id"), Flow = S(o, "flow"),
        }, reality, S(real, "public_key"));
    }

    static Server WireGuard(JsonObject o)
    {
        var settings = Sub(o, "settings");
        var peer = Item(settings["peers"]) ?? throw new FormatException();
        var end = S(peer, "endpoint");
        var colon = end.LastIndexOf(':');
        return ShareLink.WireGuard(new()
        {
            Address = end[..colon].Trim('[', ']'), Port = int.Parse(end[(colon + 1)..], CultureInfo.InvariantCulture), Secret = S(settings, "secretKey"), PublicKey = S(peer, "publicKey"), PreSharedKey = S(peer, "preSharedKey"),
            LocalAddress = Joined(settings["address"]), Reserved = Joined(settings["reserved"]), Mtu = Number(settings, "mtu"), Noise = Sub(o, "streamSettings")["finalmask"] is JsonObject mask ? mask.ToJsonString() : "",
        });
    }

    static Server SingBoxWireGuard(JsonObject o)
    {
        var peer = Item(o["peers"]) ?? o; // older versions have no peers
        return ShareLink.WireGuard(new()
        {
            Address = First(peer, "server", "address"), Port = int.Parse(First(peer, "server_port", "port"), CultureInfo.InvariantCulture), Secret = S(o, "private_key"), PublicKey = First(peer, "public_key", "peer_public_key"), PreSharedKey = S(peer, "pre_shared_key"),
            LocalAddress = Joined(peer == o ? o["local_address"] : o["address"]), Reserved = Joined(peer["reserved"]), Mtu = Number(o, "mtu"),
        });
    }

    /// <summary>The form of the app dnstt.xyz.</summary>
    static Server DnsTunnel(JsonObject o) => ShareLink.DnsTunnel(new() { Address = S(o, "tunnelDomain"), PublicKey = S(o, "publicKey"), User = S(o, "sshUsername"), Secret = S(o, "sshPassword"), PrivateKey = S(o, "sshPrivateKey") },
        S(o, "transportType") is { Length: > 0 } type ? type : "dnstt", S(o, "tunnelType"), false);

    static int Number(JsonObject o, string key) => int.TryParse(S(o, key), out var n) ? n : 0;

    static Server Shadowsocks(JsonObject o, string port) =>
        ShareLink.Shadowsocks(new() { Address = First(o, "address", "server"), Port = Port(o, port), Secret = S(o, "password") }, S(o, "method"), S(o, "plugin"));

    static string S(JsonObject o, string key) => o[key] is JsonValue v ? v.ToString() : "";
    static string First(JsonObject o, params string[] keys) => keys.Select(k => S(o, k)).FirstOrDefault(v => v != "") ?? "";
    static bool Flag(JsonObject o, string key) => S(o, key) is "true" or "True" or "1";
    static int Port(JsonObject o, string key) => int.Parse(S(o, key), CultureInfo.InvariantCulture);
    static JsonObject Sub(JsonObject o, params string[] keys) => keys.Select(k => o[k]).OfType<JsonObject>().FirstOrDefault() ?? [];
    static JsonObject? Item(JsonNode? list) => list is JsonArray { Count: > 0 } a ? a[0] as JsonObject : null;
    static string Joined(JsonNode? n) => n switch { JsonArray a => string.Join(',', a.Select(i => i?.ToString())), JsonValue v => v.ToString(), _ => "" };
}
