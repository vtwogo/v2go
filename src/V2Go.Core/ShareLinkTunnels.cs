using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace V2Go.Core;

/// <summary>WireGuard, which WARP uses as well, and DNS tunnels.</summary>
public static partial class ShareLink
{
    /// <summary>The key of Cloudflare's WARP, the same for everyone.</summary>
    public const string WarpKey = "bmXOC+F1FxEMF9dyiK2H5/1SUtzH0JuVo51h2wPfgyo=";
    /// <summary>For links that name no DNS servers.</summary>
    public const string UsualResolvers = "1.1.1.1, 8.8.8.8, 9.9.9.9";

    // ---- WireGuard ----

    static Server ParseWireGuard(string body)
    {
        var p = Split(body);
        var at = body.Split('?', '#')[0];
        return WireGuard(new()
        {
            Name = p.Name, Address = p.Host, Port = PortPart().IsMatch(at.TrimEnd('/')) ? p.Port : 2408,
            Secret = p.User != "" ? p.User : First(p, "privatekey", "secretkey", "pk"), PublicKey = First(p, "publickey", "public_key", "peer_public_key", "peer_pub"), PreSharedKey = First(p, "presharedkey", "pre_shared_key", "psk"),
            LocalAddress = First(p, "address", "local_address", "ip"), Reserved = p.Q("reserved"), Mtu = int.TryParse(p.Q("mtu"), out var mtu) ? mtu : 0,
            Noise = First(p, "fm", "finalmask") is { Length: > 0 } mask ? mask : Junk(First(p, "wnoisecount", "ifp"), First(p, "wpayloadsize", "ifps"), First(p, "wnoisedelay", "ifpd")),
        });
    }

    [GeneratedRegex(@":\d+$")]
    private static partial Regex PortPart();

    static string First(Parts p, params string[] keys) => keys.Select(k => p.Q(k)).FirstOrDefault(v => v != "") ?? "";

    /// <summary>Brings the parts to one form and refuses what can't be a WireGuard server.</summary>
    internal static Server WireGuard(Server s) => s with
    {
        Protocol = ProxyProtocol.WireGuard, Network = "wireguard",
        Secret = Key(s.Secret), PublicKey = Key(s.PublicKey), PreSharedKey = s.PreSharedKey == "" ? "" : Key(s.PreSharedKey),
        LocalAddress = Addresses(s.LocalAddress), Reserved = ReservedBytes(s.Reserved), Mtu = s.Mtu is >= 576 and <= 1500 ? s.Mtu : 1280,
        Noise = IsObject(s.Noise) ? s.Noise : "",
    };

    static bool IsObject(string json)
    {
        try { return json != "" && JsonNode.Parse(json) is JsonObject; } catch (JsonException) { return false; }
    }

    /// <summary>A key of 32 bytes, in any base64 or hex, as WireGuard writes it.</summary>
    static string Key(string text)
    {
        text = text.Trim().Replace(' ', '+'); // a "+" that went through a web form
        var bytes = text.Length == 64 && text.All(char.IsAsciiHexDigit) ? Convert.FromHexString(text)
            : Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').TrimEnd('=') is var t ? t.PadRight((t.Length + 3) / 4 * 4, '=') : "");
        return bytes.Length == 32 ? Convert.ToBase64String(bytes) : throw new FormatException();
    }

    static string Addresses(string text)
    {
        var all = text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim('[', ']')).ToList();
        foreach (var a in all) if (!IPAddress.TryParse(a.Split('/')[0], out _)) throw new FormatException();
        return all.Count > 0 ? string.Join(", ", all) : "172.16.0.2/32";
    }

    /// <summary>The three bytes that WARP calls the client id: "1,2,3", "[1,2,3]" or base64. Empty for none.</summary>
    static string ReservedBytes(string text)
    {
        text = text.Trim(' ', '[', ']');
        if (text == "") return "";
        var parts = text.Split([',', ' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        var bytes = parts.Length == 3 && parts.All(x => byte.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out _)) ? parts.Select(x => byte.Parse(x, CultureInfo.InvariantCulture)).ToArray() : Convert.FromBase64String(text);
        return bytes.Length != 3 ? throw new FormatException() : bytes.All(b => b == 0) ? "" : string.Join(',', bytes);
    }

    /// <summary>Random packets before the handshake, which keep some networks from recognising it, in the form Xray wants. Each value may be a range such as "40-70".</summary>
    internal static string Junk(string count, string size, string delay, IEnumerable<string>? first = null)
    {
        static (int Min, int Max)? Range(string t) => t.Split('-') is { Length: 1 or 2 } r && int.TryParse(r[0], out var a) && int.TryParse(r[^1], out var b) && a >= 0 ? (Math.Min(a, b), Math.Max(a, b)) : null;
        var items = new JsonArray((first ?? []).Select(h => (JsonNode)new JsonObject { ["type"] = "hex", ["packet"] = h }).ToArray());
        if (Range(count) is { Max: > 0 } n)
        {
            var (min, max) = Range(size) is { Max: > 0 } r ? r : (40, 70);
            var wait = Range(delay) ?? (1, 5);
            for (var i = 0; i < Math.Min(n.Max, 50); i++) items.Add(new JsonObject { ["rand"] = $"{Math.Clamp(min, 1, 1280)}-{Math.Clamp(max, 1, 1280)}", ["delay"] = $"{wait.Item1}-{Math.Min(wait.Item2, 1000)}" });
        }
        return items.Count == 0 ? "" : new JsonObject { ["udp"] = new JsonArray(new JsonObject { ["type"] = "noise", ["settings"] = new JsonObject { ["reset"] = "90-120", ["noise"] = items } }) }.ToJsonString();
    }

    /// <summary>The files of WireGuard, one or several in a text. Those of AmneziaWG say with more lines how to disguise the handshake.</summary>
    static List<Server> ParseWireGuardFiles(string text)
    {
        List<Server> found = [];
        if (!text.Contains("[Interface]", StringComparison.OrdinalIgnoreCase)) return found;
        var (section, own, peer, name) = ("", new Dictionary<string, string>(), new Dictionary<string, string>(), "");
        void Take()
        {
            string O(string k) => own.GetValueOrDefault(k, "");
            string P(string k) => peer.GetValueOrDefault(k, "");
            if (peer.Count > 0)
                try
                {
                    var (host, port) = HostPort(P("endpoint"));
                    // Plain junk is harmless to any server, but the other values change the packets themselves, and only AmneziaWG knows that.
                    var changed = ((string[])["s1", "s2", "s3", "s4"]).Any(k => O(k) is not ("" or "0")) || Enumerable.Range(1, 4).Any(i => O("h" + i) is { Length: > 0 } h && h != i.ToString(CultureInfo.InvariantCulture));
                    var first = Enumerable.Range(1, 5).Select(i => HexPacket().Match(O("i" + i))).Where(m => m.Success && m.Groups[1].Length % 2 == 0).Select(m => m.Groups[1].Value);
                    var s = WireGuard(new()
                    {
                        Name = name, Address = host, Port = PortPart().IsMatch(P("endpoint")) ? port : 2408, Secret = O("privatekey"), PublicKey = P("publickey"), PreSharedKey = P("presharedkey"),
                        LocalAddress = O("address"), Mtu = int.TryParse(O("mtu"), out var mtu) ? mtu : 0, Reserved = P("reserved") is { Length: > 0 } r ? r : O("reserved"),
                        Noise = Junk(O("jc"), $"{O("jmin")}-{O("jmax")}", "", first),
                    });
                    if (Checked(s with { Unsupported = changed ? UnsupportedFeature.WireGuardObfs : UnsupportedFeature.None }) is { } good) found.Add(good);
                }
                catch (Exception e) when (e is FormatException or OverflowException) { }
            peer = [];
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('#') && Named().Match(line) is { Success: true } n) name = n.Groups[1].Value.Trim();
            if (line.StartsWith('[')) { Take(); section = line[..(line.IndexOf(']') + 1)].ToLowerInvariant(); if (section == "[interface]") own = []; continue; }
            var kv = line.Split('#')[0].Split('=', 2, StringSplitOptions.TrimEntries);
            if (kv.Length != 2) continue;
            var (into, key) = (section == "[interface]" ? own : section == "[peer]" ? peer : [], kv[0].ToLowerInvariant());
            into[key] = key == "address" && into.TryGetValue(key, out var before) ? before + "," + kv[1] : kv[1];
        }
        Take();
        return found;
    }

    [GeneratedRegex(@"^<b 0x([0-9a-fA-F]+)>$")]
    private static partial Regex HexPacket();
    [GeneratedRegex(@"^#\s*name\s*[=:]\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Named();

    static string WireGuardLink(Server s, string host, string name)
    {
        var q = new List<string> { "publickey=" + Uri.EscapeDataString(s.PublicKey), "address=" + Uri.EscapeDataString(s.LocalAddress.Replace(" ", "")) };
        if (s.Reserved != "") q.Add("reserved=" + Uri.EscapeDataString(s.Reserved));
        q.Add("mtu=" + s.Mtu.ToString(CultureInfo.InvariantCulture));
        if (s.PreSharedKey != "") q.Add("presharedkey=" + Uri.EscapeDataString(s.PreSharedKey));
        if (s.Noise != "") q.Add("fm=" + Uri.EscapeDataString(s.Noise));
        return $"wireguard://{Uri.EscapeDataString(s.Secret)}@{host}:{s.Port}?{string.Join('&', q)}{name}";
    }

    // ---- WARP over HTTP/2 ----

    /// <summary>A link of this app only: masque://key@address:port?publickey=…&amp;address=…&amp;sni=…</summary>
    static Server ParseMasque(string body)
    {
        var p = Split(body);
        return Masque(new() { Name = p.Name, Address = p.Host, Port = p.Port, Secret = p.User, PublicKey = p.Q("publickey"), LocalAddress = p.Q("address"), Sni = p.Q("sni") });
    }

    internal static Server Masque(Server s)
    {
        try
        {
            using var own = ECDsa.Create();
            own.ImportECPrivateKey(Convert.FromBase64String(s.Secret), out _);
            using var server = ECDsa.Create();
            server.ImportSubjectPublicKeyInfo(Convert.FromBase64String(s.PublicKey), out _);
        }
        catch (CryptographicException e) { throw new FormatException(e.Message, e); }
        return s with { Protocol = ProxyProtocol.Masque, Network = "masque", LocalAddress = Addresses(s.LocalAddress), Sni = s.Sni != "" ? s.Sni : Warp.Names[0] };
    }

    static string MasqueLink(Server s, string host, string name) =>
        $"masque://{Uri.EscapeDataString(s.Secret)}@{host}:{s.Port}?publickey={Uri.EscapeDataString(s.PublicKey)}&address={Uri.EscapeDataString(s.LocalAddress.Replace(" ", ""))}&sni={Uri.EscapeDataString(s.Sni)}{name}";

    // ---- DNS tunnels ----

    /// <summary>Links of https://github.com/net2share/dnst-url-spec: dnst://domain/dnstt/socks?pubkey=… or base64 of JSON. The DNS servers are not part of it, so this app adds them as "resolver".</summary>
    static Server ParseDnst(string body)
    {
        var main = body.Split('#', '?')[0];
        if (!main.Contains('/'))
        {
            var o = TryBase64(main, out var json) ? JsonNode.Parse(json) as JsonObject ?? throw new FormatException() : throw new FormatException();
            var (t, b) = (o["transport"] as JsonObject ?? [], o["backend"] as JsonObject ?? []);
            string S(JsonObject x, string k) => x[k]?.ToString() ?? "";
            return DnsTunnel(new() { Name = S(o, "tag"), Address = S(t, "domain"), PublicKey = S(t, "pubkey"), User = S(b, "user"), Secret = S(b, "password"), PrivateKey = S(b, "pk"), Method = S(b, "method") },
                S(t, "type"), S(b, "type"), S(t, "dnstt_compat") == "true");
        }
        var (q, tag) = QueryAndName(body);
        string Q(string k) => q.GetValueOrDefault(k, "");
        var path = main.Split('/');
        return DnsTunnel(new()
        {
            Name = tag, Address = path[0], PublicKey = Q("pubkey"), User = Q("user"), Secret = Q("password"), PrivateKey = Q("pk") is { Length: > 0 } pk ? Pem(pk) : "", Passphrase = Q("passphrase"), Method = Q("method"),
            Resolvers = Q("resolver"),
        }, path.ElementAtOrDefault(1) ?? "", path.ElementAtOrDefault(2) ?? "", Q("dnstt-compat") is "true" or "1");
    }

    /// <summary>A looser form some people write by hand: dnstt://user:password@domain?pubkey=…&amp;resolver=…</summary>
    static Server ParseDnstt(string body)
    {
        var p = Split(body);
        var user = p.User.Split(':', 2);
        return DnsTunnel(new()
        {
            Name = p.Name, Address = First(p, "domain", "ns") is { Length: > 0 } d ? d : p.Host, PublicKey = First(p, "pubkey", "publickey", "key", "pbk"), Resolvers = First(p, "resolver", "resolvers", "dns", "doh", "dot", "udp"),
            User = user[0] != "" ? user[0] : p.Q("user"), Secret = user.Length > 1 ? user[1] : p.Q("password"),
        }, "dnstt", First(p, "mode", "type", "backend") is { Length: > 0 } mode ? mode : "socks", false);
    }

    /// <summary>Links of SlipNet: fields between bars, in base64. Later versions only add fields at the end.</summary>
    static Server ParseSlipNet(string body)
    {
        if (!TryBase64(body.Split('#')[0], out var text)) throw new FormatException();
        var f = text.Split('|');
        string F(int i) => i < f.Length ? f[i] : "";
        string B(int i) => TryBase64(F(i), out var d) ? d : "";
        if (!int.TryParse(f[0], out _) || f.Length < 12) throw new FormatException();
        var servers = F(4).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(r => string.Join(':', r.Split(':') is { Length: > 2 } p ? p[..^1] : r.Split(':'))).ToList(); // without the last field, a flag
        var resolvers = F(22).ToLowerInvariant() switch
        {
            "doh" when F(21) != "" => F(21),
            "dot" => string.Join(", ", servers.Select(s => "tls://" + (s.EndsWith(":53", StringComparison.Ordinal) ? s[..^3] + ":853" : s))),
            _ => string.Join(", ", servers),
        };
        var ssh = F(1).EndsWith("_ssh", StringComparison.Ordinal);
        var key = ssh && F(23) == "key";
        var server = DnsTunnel(new()
        {
            Name = F(2), Address = F(3), PublicKey = F(11), Resolvers = resolvers,
            User = F(ssh ? 15 : 12), Secret = key ? "" : F(ssh ? 16 : 13), PrivateKey = key ? B(24) : "", Passphrase = key ? B(25) : "",
        }, F(1).Replace("_ssh", ""), ssh ? "ssh" : "socks", F(41) == "1");
        return F(31) == "1" ? server with { Unsupported = UnsupportedFeature.Locked, Secret = "", PrivateKey = "", Resolvers = "" } : server;
    }

    /// <summary>Links that SlipNet has encrypted for itself.</summary>
    public static bool IsLockedSlipNet(string? text) => text is not null && text.Contains("slipnet-", StringComparison.OrdinalIgnoreCase) && text.Contains("enc://", StringComparison.OrdinalIgnoreCase);

    /// <param name="compatible">Another kind of tunnel that has been told to speak like dnstt.</param>
    internal static Server DnsTunnel(Server s, string transport, string behind, bool compatible)
    {
        (transport, behind) = (transport.ToLowerInvariant(), behind.ToLowerInvariant());
        var domain = s.Address.Trim().TrimEnd('.', '/');
        if (!Domain().IsMatch(domain)) throw new FormatException();
        var known = transport == "dnstt" || transport == "vaydns" && compatible;
        var key = s.PublicKey.Trim().ToLowerInvariant();
        if (known && !(key.Length == 64 && key.All(char.IsAsciiHexDigit))) throw new FormatException();
        var mode = behind switch { "" or "socks" or "socks5" => "socks", "ssh" => "ssh", "shadowsocks" or "ss" => "shadowsocks", _ => "" };
        var method = mode == "shadowsocks" ? Shadowsocks(new(), s.Method, "") : null;
        var resolvers = s.Resolvers.Split([',', ' ', ';', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (resolvers.Any(r => ResolverUrl(r) is null)) throw new FormatException();
        return s with
        {
            Protocol = ProxyProtocol.Dnstt, Network = "dnstt", Resolvers = string.Join(", ", resolvers), Address = domain, Port = 53, PublicKey = key, Mode = mode, Method = method?.Method ?? "", Name = s.Name.Trim() is { Length: > 0 } n ? n : domain,
            User = mode == "shadowsocks" ? "" : s.User, PrivateKey = mode == "ssh" ? s.PrivateKey : "", Passphrase = mode == "ssh" ? s.Passphrase : "",
            Unsupported = !known || mode == "" ? UnsupportedFeature.DnsTunnel : method?.Unsupported ?? UnsupportedFeature.None,
        };
    }

    [GeneratedRegex(@"^[a-z0-9_]([a-z0-9_-]*[a-z0-9_])?(\.[a-z0-9_]([a-z0-9_-]*[a-z0-9_])?)+$", RegexOptions.IgnoreCase)]
    private static partial Regex Domain();

    /// <summary>"8.8.8.8", "8.8.8.8:53", "tls://dns.google" or "https://dns.google/dns-query" as a full address; null if it is none of these.</summary>
    internal static Uri? ResolverUrl(string text)
    {
        if (!text.Contains("://")) text = "udp://" + (IPAddress.TryParse(text, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && !text.StartsWith('[') ? $"[{text}]" : text);
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.Host == "" || u.Scheme is not ("udp" or "tls" or "dot" or "https")) return null;
        return u.Scheme == "https" ? u : new UriBuilder(u.Scheme == "udp" ? "udp" : "tls", u.Host, u.Port > 0 ? u.Port : u.Scheme == "udp" ? 53 : 853).Uri;
    }

    static (Dictionary<string, string> Query, string Name) QueryAndName(string body)
    {
        var p = Split("x:1" + (body.IndexOfAny(['?', '#']) is >= 0 and var i ? body[i..] : ""));
        return (p.Query, p.Name);
    }

    /// <summary>The key of an SSH user, from the inside of its file. The first bytes tell which of the three kinds it is.</summary>
    static string Pem(string inside)
    {
        var bytes = Convert.FromBase64String(inside.Replace('-', '+').Replace('_', '/').TrimEnd('=') is var t ? t.PadRight((t.Length + 3) / 4 * 4, '=') : "");
        var kind = "";
        if (bytes.AsSpan().StartsWith("openssh-key-v1"u8)) kind = "OPENSSH ";
        else
            try
            {
                var o = new System.Formats.Asn1.AsnReader(bytes, System.Formats.Asn1.AsnEncodingRules.BER).ReadSequence();
                kind = o.ReadInteger() == 1 ? "EC " : o.PeekTag().TagValue == (int)System.Formats.Asn1.UniversalTagNumber.Integer ? "RSA " : "";
            }
            catch (System.Formats.Asn1.AsnContentException) { throw new FormatException(); }
        return $"-----BEGIN {kind}PRIVATE KEY-----\n{Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks).Replace("\r", "")}\n-----END {kind}PRIVATE KEY-----\n";
    }

    static string DnstLink(Server s, string name)
    {
        var q = new List<string>();
        void Add(string k, string v) { if (v != "") q.Add($"{k}={Uri.EscapeDataString(v)}"); }
        Add("pubkey", s.PublicKey); Add("user", s.User); Add("password", s.Secret); Add("method", s.Method);
        Add("pk", string.Concat(s.PrivateKey.Split('\n').Select(l => l.Trim()).Where(l => !l.StartsWith("-----", StringComparison.Ordinal))).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
        Add("passphrase", s.Passphrase);
        Add("resolver", s.Resolvers.Replace(" ", ""));
        return $"dnst://{s.Address}/dnstt/{(s.Mode == "" ? "custom" : s.Mode)}?{string.Join('&', q)}{name}";
    }
}
