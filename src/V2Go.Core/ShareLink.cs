using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace V2Go.Core;

/// <summary>Reads and writes share links.</summary>
public static partial class ShareLink
{
    public static readonly string[] SsMethods =
    [
        "aes-128-gcm", "aes-256-gcm", "chacha20-poly1305", "none",
        "2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm",
        ConfigBuilder.XChaCha, ConfigBuilder.ChaCha2022, .. StreamCipher.Methods,
    ];

    /// <summary>Finds every server in a text: links, also in the middle of a message, or JSON. The text may itself be base64 (subscription format).</summary>
    public static List<Server> ParseMany(string text)
    {
        var found = Find(text);
        if (found.Count == 0 && TryBase64(text, out var decoded)) found = Find(decoded);
        return found;
    }

    static List<Server> Find(string text)
    {
        text = ShareCode.Expand(Invisible().Replace(text, ""));
        // JSON first: it may hold links in its remarks.
        if (JsonConfig.Parse(text) is { Count: > 0 } servers) return servers;
        if (ParseWireGuardFiles(text) is { Count: > 0 } files) return files;
        return Links().Matches(text).Select(m => TryParse(m.Value.TrimEnd(' ', '\t', '"', '\'', '`', '<', '>'), out var s) ? s : null).OfType<Server>().ToList();
    }

    /// <summary>A config of NapsternetV / NPV Tunnel. Those are encrypted so that only that app opens them; there is nothing to read.</summary>
    public static bool IsNpv(string? text) => text is not null && NpvLink().IsMatch(text);
    [GeneratedRegex(@"(?<![a-z0-9])npv[a-z0-9]{0,3}(-[a-z0-9]+)?://", RegexOptions.IgnoreCase)]
    private static partial Regex NpvLink();

    // A link reaches to the end of its line, because names have spaces, or to the next link.
    [GeneratedRegex(@"(?<![a-z0-9])(vmess|vless|trojan|trojan-go|ss|hysteria2|hy2|wireguard|wg|dnst|dnstt|slipnet|masque)://.+?(?=$|\s+(vmess|vless|trojan|trojan-go|ss|hysteria2|hy2|wireguard|wg|dnst|dnstt|slipnet|masque)://)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Links();

    // Marks for the writing direction and such, which come along when text is copied from messengers. Those that emoji need stay.
    [GeneratedRegex("[\\r\\u200B\\u200E\\u200F\\u202A-\\u202E\\u2060\\u2066-\\u2069\\uFEFF]")]
    private static partial Regex Invisible();

    public static bool TryParse(string link, out Server server)
    {
        server = null!;
        link = link.Trim();
        var sep = link.IndexOf("://", StringComparison.Ordinal);
        if (sep <= 0) return false;
        try
        {
            var body = link[(sep + 3)..];
            var parsed = link[..sep].ToLowerInvariant() switch
            {
                "vmess" => ParseVmess(body),
                "vless" => ParseStandard(body, ProxyProtocol.Vless),
                "trojan" => ParseStandard(body, ProxyProtocol.Trojan),
                "trojan-go" => ParseTrojanGo(body),
                "ss" => ParseShadowsocks(body),
                "hysteria2" or "hy2" => ParseHysteria2(body),
                "wireguard" or "wg" => ParseWireGuard(body),
                "dnst" => ParseDnst(body),
                "dnstt" => ParseDnstt(body),
                "slipnet" => ParseSlipNet(body),
                "masque" => ParseMasque(body),
                _ => null,
            };
            if (parsed is null || Checked(parsed) is not { } good) return false;
            server = good with { SourceLink = link };
            return true;
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>Null if the server can't be one.</summary>
    internal static Server? Checked(Server s)
    {
        if (s.Address == "" || s.Port is < 1 or > 65535) return null;
        if (s.Protocol is ProxyProtocol.Vmess or ProxyProtocol.Vless && !Guid.TryParse(s.Secret, out _))
        {
            // Both cores also take any short text and turn it into a UUID in this way.
            var text = Encoding.UTF8.GetBytes(s.Secret);
            if (text.Length is 0 or > 30) return null;
            var id = SHA1.HashData([.. new byte[16], .. text])[..16];
            id[6] = (byte)(id[6] & 0x0f | 0x50);
            id[8] = (byte)(id[8] & 0x3f | 0x80);
            s = s with { Secret = new Guid(id, bigEndian: true).ToString() };
        }
        return s with { Name = s.Name.Trim() is { Length: > 0 } n ? n : $"{s.Address}:{s.Port}" };
    }

    sealed record Parts(string User, string Host, int Port, Dictionary<string, string> Query, string Name)
    {
        public string Q(string key, string fallback = "") => Query.TryGetValue(key, out var v) && v != "" ? v : fallback;
        public bool Flag(params string[] keys) => keys.Any(k => Q(k) is "1" or "true");
    }

    // System.Uri rejects or rewrites many links seen in the wild (raw '#', '@' or non-ASCII in the user part), so split by hand.
    static Parts Split(string body)
    {
        var name = "";
        var hash = body.IndexOf('#');
        if (hash >= 0) { name = Uri.UnescapeDataString(body[(hash + 1)..]); body = body[..hash]; }
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var q = body.IndexOf('?');
        if (q >= 0)
        {
            foreach (var pair in body[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                query[kv[0]] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
            }
            body = body[..q];
        }
        var at = body.LastIndexOf('@');
        var user = at >= 0 ? Uri.UnescapeDataString(body[..at]) : "";
        var (host, port) = HostPort(body[(at + 1)..].TrimEnd('/'));
        return new(user, host, port, query, name);
    }

    static (string, int) HostPort(string s)
    {
        var colon = s.LastIndexOf(':');
        if (colon < 0 || s.EndsWith(']')) return (s.Trim('[', ']'), 443);
        // Hysteria2 links may list several ports ("443,5000-6000"); the core uses one, so take the first.
        var port = s[(colon + 1)..].Split(',', '-')[0];
        return (s[..colon].Trim('[', ']'), int.Parse(port, CultureInfo.InvariantCulture));
    }

    static Server ParseStandard(string body, ProxyProtocol protocol)
    {
        var p = Split(body);
        var security = p.Q("security", protocol == ProxyProtocol.Trojan ? "tls" : "none").ToLowerInvariant();
        // Older Trojan links say it in another way: ws=1&wspath=/path
        var oldWs = protocol == ProxyProtocol.Trojan && p.Flag("ws");
        var network = NormalizeNetwork(p.Q("type", oldWs ? "ws" : "tcp"));
        var reality = security == "reality";
        return Standard(new Server
        {
            Protocol = protocol, Name = p.Name, Address = p.Host, Port = p.Port, Secret = p.User,
            Network = network,
            HeaderType = p.Q("headerType", "none"),
            Host = network switch { "quic" => p.Q("quicSecurity", "none"), "grpc" => p.Q("authority"), _ => p.Q("host") },
            Path = network switch { "grpc" => p.Q("serviceName"), "kcp" => p.Q("seed"), "quic" => p.Q("key"), _ => p.Q("path", oldWs ? p.Q("wspath") : "") },
            Tls = security is "tls" or "xtls",
            Sni = p.Q("sni", p.Q("peer")), Alpn = p.Q("alpn"), Fingerprint = p.Q("fp"),
            AllowInsecure = p.Flag("allowInsecure", "insecure"),
            RealityShortId = p.Q("sid"), RealitySpider = p.Q("spx"), RealityVerify = p.Q("pqv"),
            Flow = p.Q("flow"), Encryption = p.Q("encryption"), Mode = p.Q("mode"), Extra = p.Q("extra"),
        }, reality, p.Q("pbk"));
    }

    /// <summary>Links of Trojan-Go: always TLS, and "original" for plain TCP. Its extra Shadowsocks layer exists in no other core.</summary>
    static Server ParseTrojanGo(string body)
    {
        var s = ParseStandard(body.Replace("type=original", "type=tcp", StringComparison.OrdinalIgnoreCase), ProxyProtocol.Trojan) with { Tls = true };
        return Split(body).Q("encryption", "none").StartsWith("none", StringComparison.OrdinalIgnoreCase) ? s : s with { Unsupported = UnsupportedFeature.Transport };
    }

    /// <summary>Drops what doesn't belong to the server's protocol and network, and says whether a core can run it.</summary>
    internal static Server Standard(Server s, bool reality, string key)
    {
        if (reality && !IsRealityKey(key)) throw new FormatException();
        var vless = s.Protocol == ProxyProtocol.Vless;
        s = s with
        {
            RealityKey = reality ? key : "", RealityShortId = reality ? s.RealityShortId : "", RealitySpider = reality ? s.RealitySpider : "", RealityVerify = reality ? s.RealityVerify : "",
            Flow = vless ? s.Flow : "", Encryption = vless && s.Encryption != "none" ? s.Encryption : "",
            Mode = s.Network is "xhttp" or "grpc" ? s.Mode : "", Extra = s.Network == "xhttp" ? s.Extra : "",
        };
        return s with { Unsupported = Support(s.Network, reality, s.Flow, s.Encryption) };
    }

    static Server ParseVmess(string body)
    {
        if (!TryBase64(body, out var json))
            return body.Contains('@') ? ParseStandard(body, ProxyProtocol.Vmess) : throw new FormatException();
        return ParseVmess(JsonNode.Parse(json) as JsonObject ?? throw new FormatException());
    }

    internal static Server ParseVmess(JsonObject o)
    {
        string S(string key) => o[key]?.ToString() ?? "";
        var network = NormalizeNetwork(S("net") is { Length: > 0 } n ? n : "tcp");
        return new Server
        {
            Protocol = ProxyProtocol.Vmess, Name = S("ps"), Address = S("add").Trim('[', ']'),
            Port = int.Parse(S("port"), CultureInfo.InvariantCulture), Secret = S("id"),
            Network = network,
            // For gRPC "type" holds gun/multi, which is not a header disguise.
            HeaderType = network is not ("grpc" or "xhttp") && S("type") is { Length: > 0 } t ? t : "none",
            Host = S("host"), Path = S("path"),
            Tls = S("tls").ToLowerInvariant() is "tls" or "xtls",
            Sni = S("sni"), Alpn = S("alpn"), Fingerprint = S("fp"),
            AllowInsecure = S("allowInsecure") is "1" or "true" || S("insecure") is "1" or "true",
            Mode = network == "xhttp" ? S("type") is "auto" or "packet-up" or "stream-up" or "stream-one" ? S("type") : S("mode") : "",
            Unsupported = S("tls") == "reality" ? UnsupportedFeature.Reality : Support(network, false, "", ""),
        };
    }

    static Server ParseShadowsocks(string body)
    {
        // Legacy form: the whole "method:password@host:port" is base64.
        var main = body.Split('#', '?')[0];
        if (!main.Contains('@'))
        {
            if (!TryBase64(main, out var plain)) throw new FormatException();
            var at = plain.LastIndexOf('@');
            body = Uri.EscapeDataString(plain[..at]) + plain[at..] + body[main.Length..];
        }
        var p = Split(body);
        var user = p.User.Contains(':') ? p.User : TryBase64(p.User, out var d) ? d : throw new FormatException();
        var colon = user.IndexOf(':');
        if (colon < 0) throw new FormatException();
        return Shadowsocks(new() { Name = p.Name, Address = p.Host, Port = p.Port, Secret = user[(colon + 1)..] }, user[..colon], p.Q("plugin"));
    }

    internal static Server Shadowsocks(Server s, string method, string plugin)
    {
        method = method.ToLowerInvariant() switch
        {
            "chacha20-ietf-poly1305" => "chacha20-poly1305",
            "xchacha20-ietf-poly1305" => ConfigBuilder.XChaCha,
            "plain" => "none",
            var m => m,
        };
        return s with
        {
            Protocol = ProxyProtocol.Shadowsocks, Method = method,
            Unsupported = plugin != "" ? UnsupportedFeature.ShadowsocksPlugin
                : SsMethods.Contains(method) ? UnsupportedFeature.None : UnsupportedFeature.ShadowsocksMethod,
        };
    }

    static Server ParseHysteria2(string body)
    {
        var p = Split(body);
        return Hysteria2(new() { Name = p.Name, Address = p.Host, Port = p.Port, Secret = p.User, Sni = p.Q("sni"), Alpn = p.Q("alpn"), AllowInsecure = p.Flag("insecure", "allowInsecure") },
            p.Q("obfs", "none").ToLowerInvariant(), p.Q("obfs-password"), p.Q("pinSHA256"));
    }

    internal static Server Hysteria2(Server s, string obfs, string password, string pin)
    {
        if (obfs != "salamander") password = "";
        pin = pin.Replace(":", "").Replace("-", "").ToLowerInvariant();
        return s with
        {
            Protocol = ProxyProtocol.Hysteria2, Network = "hysteria2", Tls = true,
            ObfsPassword = password, PinSha256 = pin.Length == 64 && pin.All(char.IsAsciiHexDigit) ? pin : "",
            // Hysteria2 itself refuses obfuscation passwords shorter than 4 bytes.
            Unsupported = obfs != "none" && Encoding.UTF8.GetByteCount(password) < 4 ? UnsupportedFeature.HysteriaObfs : UnsupportedFeature.None,
        };
    }

    internal static string NormalizeNetwork(string n) => n.ToLowerInvariant() switch
    {
        "" or "raw" => "tcp", "websocket" => "ws", "http" => "h2", "mkcp" => "kcp", "splithttp" => "xhttp", "gun" => "grpc", var x => x,
    };

    static UnsupportedFeature Support(string network, bool reality, string flow, string encryption) =>
        flow is not ("" or "xtls-rprx-vision" or "xtls-rprx-vision-udp443") ? UnsupportedFeature.XtlsFlow :
        // REALITY is defined for these three only; Xray, which the other options need, has dropped HTTP/2 and QUIC.
        reality ? network is "tcp" or "grpc" or "xhttp" ? UnsupportedFeature.None : UnsupportedFeature.Transport :
        (flow != "" || encryption != "") && network is "h2" or "quic" ? UnsupportedFeature.Transport :
        network is "tcp" or "ws" or "httpupgrade" or "grpc" or "h2" or "kcp" or "quic" or "xhttp" ? UnsupportedFeature.None : UnsupportedFeature.Transport;

    /// <summary>An X25519 public key: 32 bytes in URL-safe base64.</summary>
    public static bool IsRealityKey(string key)
    {
        var buffer = new byte[48];
        return key.Length == 43 && Convert.TryFromBase64String(key.Replace('-', '+').Replace('_', '/') + "=", buffer, out var n) && n == 32;
    }

    public static string ToLink(Server s)
    {
        if (s.SourceLink is not null) return s.SourceLink;
        var host = s.Address.Contains(':') ? $"[{s.Address}]" : s.Address;
        var name = "#" + Uri.EscapeDataString(s.Name);
        switch (s.Protocol)
        {
            case ProxyProtocol.WireGuard: return WireGuardLink(s, host, name);
            case ProxyProtocol.Dnstt: return DnstLink(s, name);
            case ProxyProtocol.Masque: return MasqueLink(s, host, name);
            case ProxyProtocol.Vmess:
                var json = new JsonObject
                {
                    ["v"] = "2", ["ps"] = s.Name, ["add"] = s.Address, ["port"] = s.Port.ToString(CultureInfo.InvariantCulture),
                    ["id"] = s.Secret, ["aid"] = "0", ["scy"] = "auto", ["net"] = s.Network, ["type"] = s.HeaderType,
                    ["host"] = s.Host, ["path"] = s.Path, ["mode"] = s.Mode, ["tls"] = s.Tls ? "tls" : "", ["sni"] = s.Sni,
                    ["alpn"] = s.Alpn, ["fp"] = s.Fingerprint, ["allowInsecure"] = s.AllowInsecure ? "1" : "",
                };
                return "vmess://" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json.ToJsonString()));
            case ProxyProtocol.Shadowsocks:
                var user = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.Method}:{s.Secret}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                return $"ss://{user}@{host}:{s.Port}{name}";
        }
        var q = new List<string>();
        void Add(string k, string v) { if (v != "") q.Add($"{k}={Uri.EscapeDataString(v)}"); }
        Add("sni", s.Sni);
        Add("alpn", s.Alpn);
        if (s.AllowInsecure) Add(s.Protocol == ProxyProtocol.Hysteria2 ? "insecure" : "allowInsecure", "1");
        if (s.Protocol == ProxyProtocol.Hysteria2)
        {
            if (s.ObfsPassword != "") { Add("obfs", "salamander"); Add("obfs-password", s.ObfsPassword); }
            Add("pinSHA256", s.PinSha256);
        }
        else
        {
            if (s.Protocol == ProxyProtocol.Vless) Add("encryption", s.Encryption != "" ? s.Encryption : "none");
            Add("security", s.Reality ? "reality" : s.Tls ? "tls" : "none");
            Add("pbk", s.RealityKey);
            Add("sid", s.RealityShortId);
            Add("spx", s.RealitySpider);
            Add("pqv", s.RealityVerify);
            Add("flow", s.Flow);
            Add("mode", s.Mode);
            Add("extra", s.Extra);
            Add("type", s.Network);
            Add("fp", s.Fingerprint);
            if (s.HeaderType != "none") Add("headerType", s.HeaderType);
            Add(s.Network switch { "quic" => "quicSecurity", "grpc" => "authority", _ => "host" }, s.Host);
            Add(s.Network switch { "grpc" => "serviceName", "kcp" => "seed", "quic" => "key", _ => "path" }, s.Path);
        }
        var scheme = s.Protocol.ToString().ToLowerInvariant();
        return $"{scheme}://{Uri.EscapeDataString(s.Secret)}@{host}:{s.Port}?{string.Join('&', q)}{name}";
    }

    static bool TryBase64(string text, out string decoded)
    {
        decoded = "";
        var s = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()).Replace('-', '+').Replace('_', '/').TrimEnd('=');
        if (s.Length == 0) return false;
        s = s.PadRight((s.Length + 3) / 4 * 4, '=');
        var buffer = new byte[s.Length];
        if (!Convert.TryFromBase64String(s, buffer, out var n)) return false;
        try { decoded = new UTF8Encoding(false, true).GetString(buffer, 0, n); return true; }
        catch (DecoderFallbackException) { return false; }
    }
}
