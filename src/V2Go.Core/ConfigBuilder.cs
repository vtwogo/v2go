using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace V2Go.Core;

/// <summary>Which core runs a server, and in which config format. V4 and Xray share the overall layout.</summary>
public enum Engine { V2rayV5, V2rayV4, Xray }

public sealed record CoreConfig(string Json, Engine Engine)
{
    /// <summary>Relays that must run next to the core.</summary>
    public IReadOnlyList<RelayTarget> Relays { get; init; } = [];
    public string Executable => (Engine == Engine.Xray ? "xray" : "v2ray") + (OperatingSystem.IsWindows() ? ".exe" : "");
    /// <summary>Value for the core's -format option.</summary>
    public string Format => Engine == Engine.V2rayV5 ? "jsonv5" : "json";
}

public static class ConfigBuilder
{
    /// <summary>Shadowsocks ciphers that only Xray has.</summary>
    internal const string XChaCha = "xchacha20-poly1305", ChaCha2022 = "2022-blake3-chacha20-poly1305";
    const string AnyPrefix = "types.v2fly.org/v2ray.core.transport.internet.headers.";

    /// <summary>
    /// v2ray (v2fly) is the default core, with its v5 format because v4 lacks uTLS and HTTPUpgrade. There are two exceptions:
    /// REALITY, XTLS Vision, VLESS encryption and XHTTP exist only in Xray; and "allowInsecure" is forbidden in v5 configs but honoured in v4,
    /// where those servers lose uTLS. HTTPUpgrade with allowInsecure stays on v5, and Xray has dropped allowInsecure, so both verify the certificate.
    /// Hysteria2 obfuscation and pinned certificates need Xray too, but obfuscation with allowInsecure runs on v4 through <see cref="SalamanderRelay"/>.
    /// The old Shadowsocks ciphers, which neither core has, go through <see cref="StreamCipherRelay"/>.
    /// WireGuard is in Xray only, and so is the way DNS tunnels, which carry no UDP, answer questions for names.
    /// On phones with memory pages of 16 KB the published v2ray does not start, and Xray, which does, takes every server.
    /// </summary>
    public static Engine EngineFor(Server s) => NoV2ray || s.Protocol is ProxyProtocol.WireGuard or ProxyProtocol.Dnstt or ProxyProtocol.Masque ||
        s.PinSha256 != "" || s.Method is XChaCha or ChaCha2022 || s is { ObfsPassword: not "", AllowInsecure: false } ? Engine.Xray :
        s.Reality || s.Flow != "" || s.Encryption != "" || s.Network == "xhttp" ? Engine.Xray
        : s is { Tls: true, AllowInsecure: true } && s.Network != "httpupgrade" ? Engine.V2rayV4 : Engine.V2rayV5;

    /// <summary>The same for a server that is reached through WARP. v2ray's Hysteria2 always goes its own way, past any other outbound.</summary>
    public static Engine EngineFor(Server s, bool inside) => inside && s.Protocol == ProxyProtocol.Hysteria2 ? Engine.Xray : EngineFor(s);

    /// <summary>Whether a server can be reached through WARP. The others would go past it without a word, or not work at all.</summary>
    public static bool CanGoInside(Server s) => s.IsSupported && !IsRelayed(s) && !s.IsAlone && s.Network is not ("kcp" or "quic")
        && !(s.Protocol == ProxyProtocol.Hysteria2 && s.AllowInsecure && s.PinSha256 == "");

    static readonly bool NoV2ray = OperatingSystem.IsAndroid() && Environment.SystemPageSize > 4096;

    /// <param name="bypass">Set while the full tunnel is on.</param>
    /// <param name="shared">Local ports for what comes from other devices, see <see cref="LanShare"/>.</param>
    /// <param name="inside">Local SOCKS port of WARP, if the server is to be reached through it, see <see cref="BuildCarrier"/>.</param>
    public static CoreConfig Build(Server server, AppSettings settings, int apiPort, TunnelBypass? bypass = null, (int Http, int Socks)? shared = null, int? inside = null)
    {
        if (inside is not null && !CanGoInside(server)) throw new NotSupportedException("This server can't be reached through WARP.");
        var engine = EngineFor(server, inside is not null);
        List<RelayTarget> relays = [];
        if (inside is null)
        {
            if (bypass?.Server is { } ip) server = At(server, ip); // otherwise WARP finds the address, out of reach of the own network
            server = ThroughRelay(server, relays, bypass);
        }
        var v4 = engine != Engine.V2rayV5;
        const string listen = "127.0.0.1";
        JsonObject Sniffing() => new() { ["enabled"] = true, ["destOverride"] = new JsonArray("http", "tls") };
        JsonArray inbounds =
        [
            Inbound("socks", "socks-in", listen, settings.SocksPort, v4 ? new() { ["udp"] = true, ["ip"] = "127.0.0.1" } : new() { ["udpEnabled"] = true, ["address"] = "127.0.0.1" }, Sniffing()),
            Inbound("http", "http-in", listen, settings.HttpPort, [], Sniffing()),
            Inbound("dokodemo-door", "api-in", "127.0.0.1", apiPort, new() { ["address"] = "127.0.0.1", [v4 ? "network" : "networks"] = "tcp" }),
        ];
        if (shared is { } guests)
        {
            inbounds.Add(Inbound("socks", "lan-socks", listen, guests.Socks, [], Sniffing()));
            inbounds.Add(Inbound("http", "lan-http", listen, guests.Http, [], Sniffing()));
        }
        JsonArray outbounds =
        [
            Outbound(server, "proxy", settings.Mux, inside is not null),
            new JsonObject { ["protocol"] = "freedom", ["tag"] = "direct" },
            new JsonObject { ["protocol"] = "blackhole", ["tag"] = "block" },
        ];
        var local = IsRelayed(server) || inside is not null;
        if (inside is { } warp) GoInside(outbounds, 1, engine, warp);
        if (bypass is { Interface: not "" }) foreach (var o in outbounds.Skip(local ? 1 : 0).Take(local ? 1 : 2)) GoPast(o!.AsObject(), engine, bypass); // a relay on this computer goes past by itself
        var resolveIps = DirectSites.IsKnown(settings.DirectCountry);
        var dns = settings.Dns.Trim() is { Length: > 0 } d ? d : "1.1.1.1"; // an IP, or a URL such as https://1.1.1.1/dns-query
        var root = Root(v4, "warning", inbounds, outbounds, Rules(settings, server.Protocol == ProxyProtocol.Dnstt), resolveIps);
        if (server.Protocol == ProxyProtocol.Dnstt)
        {
            outbounds.Add(new JsonObject { ["protocol"] = "dns", ["tag"] = "dns" });
            if (IPAddress.TryParse(dns, out _)) dns = $"tcp://{dns}";
        }
        if (v4)
        {
            root["dns"] = new JsonObject { ["servers"] = new JsonArray(dns) };
            root["stats"] = new JsonObject();
            root["policy"] = new JsonObject { ["system"] = new JsonObject { ["statsOutboundUplink"] = true, ["statsOutboundDownlink"] = true } };
            root["api"] = new JsonObject { ["tag"] = "api", ["services"] = new JsonArray("StatsService") };
        }
        else
        {
            root["dns"] = new JsonObject { ["nameServer"] = new JsonArray(new JsonObject { ["address"] = new JsonObject { ["network"] = "UDP", ["address"] = dns, ["port"] = 53 } }) };
            root["services"] = new JsonObject
            {
                ["stats"] = new JsonObject(),
                ["policy"] = new JsonObject { ["system"] = new JsonObject { ["stats"] = new JsonObject { ["outboundUplink"] = true, ["outboundDownlink"] = true } } },
                ["commander"] = new JsonObject { ["tag"] = "api", ["name"] = new JsonArray("stats") },
            };
        }
        return Finish(root, engine, relays);
    }

    /// <summary>One HTTP inbound per server, each wired to its own outbound, so a single core process can test a whole list.</summary>
    /// <remarks>All servers must agree on <see cref="EngineFor"/>.</remarks>
    public static CoreConfig BuildForLatency(IReadOnlyList<(Server Server, int Port)> targets, TunnelBypass? bypass = null, int? inside = null)
    {
        var engine = EngineFor(targets[0].Server, inside is not null);
        var v4 = engine != Engine.V2rayV5;
        JsonArray inbounds = [], outbounds = [];
        List<Rule> rules = [];
        List<RelayTarget> relays = [];
        for (var i = 0; i < targets.Count; i++)
        {
            inbounds.Add(Inbound("http", $"in-{i}", "127.0.0.1", targets[i].Port, []));
            var outbound = Outbound(inside is null ? ThroughRelay(targets[i].Server, relays, bypass) : targets[i].Server, $"out-{i}", false, inside is not null);
            if (inside is null && bypass is { Interface: not "" } && !IsRelayed(targets[i].Server)) GoPast(outbound, engine, bypass);
            outbounds.Add(outbound);
            rules.Add(new($"out-{i}") { Inbound = $"in-{i}" });
        }
        if (inside is { } warp) GoInside(outbounds, targets.Count, engine, warp);
        var root = Root(v4, "error", inbounds, outbounds, rules, false);
        // The other end of WireGuard takes addresses only, so names are looked up here, through the first server: the only one, see LatencyTester.
        if (targets[0].Server.Protocol == ProxyProtocol.WireGuard) root["dns"] = new JsonObject { ["servers"] = new JsonArray("1.1.1.1", "8.8.8.8") };
        return Finish(root, engine, relays);
    }

    static CoreConfig Finish(JsonObject root, Engine engine, List<RelayTarget> relays) => new(root.ToJsonString(new() { WriteIndented = true }), engine) { Relays = relays };

    static bool IsStream(Server s) => s.Protocol == ProxyProtocol.Shadowsocks && StreamCipher.Methods.Contains(s.Method);

    /// <summary>The core reaches it on this computer.</summary>
    static bool IsRelayed(Server s) => IsStream(s) || s.Protocol is ProxyProtocol.Dnstt or ProxyProtocol.Masque;

    /// <summary>Points a server that needs a relay at a local port, and notes the relay. Others are returned unchanged.</summary>
    static Server ThroughRelay(Server s, List<RelayTarget> relays, TunnelBypass? bypass)
    {
        if (s.Protocol is ProxyProtocol.Dnstt or ProxyProtocol.Masque && s.IsSupported)
        {
            var helper = new RelayTarget(CoreProcess.FreePorts(1)[0], "", 0, "", bypass is { Interface: not "" } i ? i.Interface : null) { Config = s };
            relays.Add(helper);
            return s with { Address = "127.0.0.1", Port = helper.LocalPort };
        }
        if (IsStream(s) && s.IsSupported)
        {
            var old = new RelayTarget(CoreProcess.FreePorts(1)[0], s.Address, s.Port, s.Secret, bypass is { Interface: not "" } t ? t.Interface : null, s.Method);
            relays.Add(old);
            return s with { Address = "127.0.0.1", Port = old.LocalPort };
        }
        // v2ray's Hysteria2 ignores the choice of network card, so past the tunnel it always needs the relay.
        if (s.ObfsPassword == "" && (bypass is not { Interface: not "" } || s.Protocol != ProxyProtocol.Hysteria2) || !s.IsSupported || EngineFor(s) == Engine.Xray) return s;
        var relay = new RelayTarget(CoreProcess.FreePorts(1)[0], s.Address, s.Port, s.ObfsPassword, bypass is { Interface: not "" } b ? b.Interface : null);
        relays.Add(relay);
        return s with { Address = "127.0.0.1", Port = relay.LocalPort, Sni = ServerName(s) };
    }

    /// <summary>The same server by its IP address, still asking for it by name.</summary>
    static Server At(Server s, IPAddress ip)
    {
        if (IPAddress.TryParse(s.Address.Trim('[', ']'), out _)) return s;
        var asksHost = s.Network is "ws" or "httpupgrade" or "h2" or "xhttp" or "grpc" || s is { Network: "tcp", HeaderType: "http" };
        return s with
        {
            Address = ip.ToString(), Sni = s.Reality || !s.Tls && s.Protocol != ProxyProtocol.Hysteria2 ? s.Sni : ServerName(s),
            Host = s.Host != "" || !asksHost ? s.Host : s.Sni != "" ? s.Sni : s.Address,
        };
    }

    /// <summary>WARP by itself, as local ports that a second core uses to reach its server.</summary>
    public static CoreConfig BuildCarrier(Server warp, int socksPort, int httpPort, TunnelBypass? bypass)
    {
        List<RelayTarget> relays = [];
        if (bypass?.Server is { } ip) warp = At(warp, ip);
        var outbound = Outbound(ThroughRelay(warp, relays, bypass), "proxy", false);
        if (bypass is { Interface: not "" } && !IsRelayed(warp)) GoPast(outbound, Engine.Xray, bypass);
        JsonArray inbounds = [Inbound("socks", "socks-in", "127.0.0.1", socksPort, new() { ["udp"] = true, ["ip"] = "127.0.0.1" }), Inbound("http", "http-in", "127.0.0.1", httpPort, [])];
        var root = Root(true, "warning", inbounds, [outbound], [], false);
        root["dns"] = new JsonObject { ["servers"] = new JsonArray("1.1.1.1", "8.8.8.8") };
        return Finish(root, Engine.Xray, relays);
    }

    /// <summary>Leads the first outbounds through WARP on a local port. Without it they fail; nothing goes out another way.</summary>
    static void GoInside(JsonArray outbounds, int count, Engine engine, int port)
    {
        foreach (var o in outbounds.Take(count).Select(o => o!.AsObject()))
            if (engine == Engine.Xray)
            {
                if (o["streamSettings"] is not JsonObject stream) o["streamSettings"] = stream = [];
                stream["sockopt"] = new JsonObject { ["dialerProxy"] = "inside" };
            }
            else o["proxySettings"] = new JsonObject { ["tag"] = "inside", ["transportLayer"] = true };
        var target = new JsonObject { ["address"] = "127.0.0.1", ["port"] = port };
        outbounds.Add(new JsonObject { ["protocol"] = "socks", ["tag"] = "inside", ["settings"] = engine == Engine.V2rayV4 ? new JsonObject { ["servers"] = new JsonArray(target) } : target });
    }

    /// <summary>Makes an outbound use the real network card instead of the tunnel.</summary>
    static void GoPast(JsonObject outbound, Engine engine, TunnelBypass bypass)
    {
        if (engine != Engine.Xray && OperatingSystem.IsWindows()) return; // see Tunnel.BuildConfig
        if (outbound["streamSettings"] is not JsonObject stream) outbound["streamSettings"] = stream = [];
        stream[engine == Engine.V2rayV5 ? "socketSettings" : "sockopt"] = new JsonObject { [engine == Engine.Xray ? "interface" : "bindToDevice"] = bypass.Interface };
    }

    static JsonObject Root(bool v4, string logLevel, JsonArray inbounds, JsonArray outbounds, IEnumerable<Rule> rules, bool resolveIps)
    {
        var quiet = logLevel == "error";
        var root = new JsonObject { ["inbounds"] = inbounds, ["outbounds"] = outbounds };
        var ruleArray = new JsonArray(rules.Select(r => (JsonNode)(v4 ? r.ToV4() : r.ToV5())).ToArray());
        if (v4)
        {
            root["log"] = new JsonObject { ["loglevel"] = logLevel, ["access"] = quiet ? "none" : "" };
            root["routing"] = new JsonObject { ["domainStrategy"] = resolveIps ? "IPIfNonMatch" : "AsIs", ["rules"] = ruleArray };
        }
        else
        {
            root["log"] = new JsonObject
            {
                ["error"] = new JsonObject { ["type"] = "Console", ["level"] = quiet ? "Error" : "Warning" },
                ["access"] = new JsonObject { ["type"] = quiet ? "None" : "Console" },
            };
            root["router"] = new JsonObject { ["domainStrategy"] = resolveIps ? "IpIfNonMatch" : "AsIs", ["rule"] = ruleArray };
        }
        return root;
    }

    static JsonObject Inbound(string protocol, string tag, string listen, int port, JsonObject settings, JsonNode? sniffing = null)
    {
        var o = new JsonObject { ["protocol"] = protocol, ["tag"] = tag, ["listen"] = listen, ["port"] = port, ["settings"] = settings };
        if (sniffing is not null) o["sniffing"] = sniffing;
        return o;
    }

    static JsonObject OutboundXray(Server s, string tag)
    {
        var settings = new JsonObject { ["address"] = s.Address, ["port"] = s.Port };
        if (s.Protocol == ProxyProtocol.Trojan) settings["password"] = s.Secret;
        else if (s.Protocol == ProxyProtocol.Hysteria2) settings["version"] = 2;
        else if (s.Protocol == ProxyProtocol.Shadowsocks) { settings["method"] = s.Method; settings["password"] = s.Secret; }
        else
        {
            settings["id"] = s.Secret;
            if (s.Protocol == ProxyProtocol.Vmess) settings["security"] = "auto";
            else settings["encryption"] = s.Encryption != "" ? s.Encryption : "none";
            if (s.Flow != "") settings["flow"] = s.Flow;
        }
        var hysteria = s.Protocol == ProxyProtocol.Hysteria2;
        var stream = new JsonObject { ["network"] = hysteria ? "hysteria" : s.Network, ["security"] = s.Reality ? "reality" : s.Tls ? "tls" : "none" };
        if (s.Reality)
        {
            var reality = new JsonObject
            {
                ["serverName"] = s.Sni, ["publicKey"] = s.RealityKey, ["shortId"] = s.RealityShortId, ["spiderX"] = s.RealitySpider,
                ["fingerprint"] = s.Fingerprint != "" ? s.Fingerprint : "chrome",
            };
            if (s.RealityVerify != "") reality["mldsa65Verify"] = s.RealityVerify;
            stream["realitySettings"] = reality;
        }
        else if (s.Tls)
        {
            var tls = new JsonObject { ["serverName"] = ServerName(s) };
            if (s.Alpn != "") tls["alpn"] = List(s.Alpn);
            if (s.Fingerprint != "") tls["fingerprint"] = s.Fingerprint;
            if (s.PinSha256 != "") tls["pinnedPeerCertSha256"] = s.PinSha256;
            stream["tlsSettings"] = tls;
        }
        switch (s.Network)
        {
            case "tcp" when s.HeaderType == "http":
                stream["tcpSettings"] = new JsonObject { ["header"] = HttpHeaderV4(s) };
                break;
            case "ws":
                stream["wsSettings"] = new JsonObject { ["path"] = s.Path == "" ? "/" : s.Path, ["host"] = s.Host }; // reads ?ed= itself
                break;
            case "httpupgrade":
                stream["httpupgradeSettings"] = new JsonObject { ["path"] = s.Path == "" ? "/" : s.Path, ["host"] = s.Host };
                break;
            case "grpc":
                stream["grpcSettings"] = new JsonObject { ["serviceName"] = s.Path, ["authority"] = s.Host, ["multiMode"] = s.Mode == "multi" };
                break;
            case "xhttp":
                var xhttp = new JsonObject { ["path"] = s.Path == "" ? "/" : s.Path, ["host"] = s.Host, ["mode"] = s.Mode == "" ? "auto" : s.Mode };
                if (s.Extra != "") try { xhttp["extra"] = JsonNode.Parse(s.Extra) as JsonObject; } catch (JsonException) { }
                stream["xhttpSettings"] = xhttp;
                break;
            case "kcp":
                stream["kcpSettings"] = s.Path != "" ? new JsonObject { ["seed"] = s.Path } : new JsonObject();
                break;
        }
        if (hysteria)
        {
            stream["hysteriaSettings"] = new JsonObject { ["version"] = 2, ["auth"] = s.Secret };
            if (s.ObfsPassword != "")
                stream["finalmask"] = new JsonObject { ["udp"] = new JsonArray(new JsonObject { ["type"] = "salamander", ["settings"] = new JsonObject { ["password"] = s.ObfsPassword } }) };
        }
        return new() { ["protocol"] = hysteria ? "hysteria" : s.Protocol.ToString().ToLowerInvariant(), ["tag"] = tag, ["settings"] = settings, ["streamSettings"] = stream };
    }

    static JsonObject HttpHeaderV4(Server s) => new()
    {
        ["type"] = "http",
        ["request"] = new JsonObject
        {
            ["path"] = s.Path == "" ? new JsonArray("/") : List(s.Path),
            ["headers"] = new JsonObject { ["Host"] = List(s.Host != "" ? s.Host : s.Address) },
        },
    };

    static JsonObject OutboundV4(Server s, string tag)
    {
        var target = new JsonObject { ["address"] = s.Address, ["port"] = s.Port };
        string list = "servers";
        switch (s.Protocol)
        {
            case ProxyProtocol.Vmess or ProxyProtocol.Vless:
                list = "vnext";
                var user = new JsonObject { ["id"] = s.Secret };
                if (s.Protocol == ProxyProtocol.Vless) user["encryption"] = "none"; else user["security"] = "auto";
                target["users"] = new JsonArray(user);
                break;
            case ProxyProtocol.Trojan:
                target["password"] = s.Secret;
                break;
        }
        var tls = new JsonObject { ["serverName"] = ServerName(s), ["allowInsecure"] = true };
        if (s.Alpn != "") tls["alpn"] = List(s.Alpn);
        var stream = new JsonObject { ["network"] = s.Network, ["security"] = "tls", ["tlsSettings"] = tls };
        var header = new JsonObject { ["type"] = s.HeaderType };
        switch (s.Network)
        {
            case "tcp" when s.HeaderType == "http":
                stream["tcpSettings"] = new JsonObject { ["header"] = HttpHeaderV4(s) };
                break;
            case "ws":
                var (path, earlyData) = SplitEarlyData(s.Path);
                var ws = new JsonObject { ["path"] = path };
                if (s.Host != "") ws["headers"] = new JsonObject { ["Host"] = s.Host };
                if (earlyData > 0) { ws["maxEarlyData"] = earlyData; ws["earlyDataHeaderName"] = "Sec-WebSocket-Protocol"; }
                stream["wsSettings"] = ws;
                break;
            case "grpc":
                stream["grpcSettings"] = new JsonObject { ["serviceName"] = s.Path };
                break;
            case "h2":
                var h2 = new JsonObject { ["path"] = s.Path == "" ? "/" : s.Path };
                if (s.Host != "") h2["host"] = List(s.Host);
                stream["httpSettings"] = h2;
                break;
            case "kcp":
                var kcp = new JsonObject { ["header"] = header };
                if (s.Path != "") kcp["seed"] = s.Path;
                stream["kcpSettings"] = kcp;
                break;
            case "quic":
                stream["quicSettings"] = new JsonObject { ["security"] = s.Host == "" ? "none" : s.Host, ["key"] = s.Path, ["header"] = header };
                break;
            case "hysteria2":
                stream["hy2Settings"] = new JsonObject { ["password"] = s.Secret };
                break;
        }
        return new()
        {
            ["protocol"] = s.Protocol.ToString().ToLowerInvariant(), ["tag"] = tag,
            ["settings"] = new JsonObject { [list] = new JsonArray(target) }, ["streamSettings"] = stream,
        };
    }

    static JsonObject Outbound(Server s, string tag, bool mux, bool inside = false)
    {
        if (!s.IsSupported) throw new NotSupportedException(s.Unsupported.ToString());
        if (IsStream(s)) return new() { ["protocol"] = "socks", ["tag"] = tag, ["settings"] = new JsonObject { ["address"] = s.Address, ["port"] = s.Port } };
        if (s is { Protocol: ProxyProtocol.Dnstt, Mode: "shadowsocks" }) return OutboundXray(new() { Protocol = ProxyProtocol.Shadowsocks, Address = s.Address, Port = s.Port, Method = s.Method, Secret = s.Secret }, tag);
        if (s.Protocol is ProxyProtocol.Dnstt or ProxyProtocol.Masque)
        {
            var local = new JsonObject { ["address"] = s.Address, ["port"] = s.Port };
            if (s is { Mode: "socks", User: not "" }) { local["user"] = s.User; local["pass"] = s.Secret; }
            return new() { ["protocol"] = "socks", ["tag"] = tag, ["settings"] = local };
        }
        if (s.Protocol == ProxyProtocol.WireGuard) return WireGuard(s, tag);
        var outbound = EngineFor(s, inside) switch { Engine.Xray => OutboundXray(s, tag), Engine.V2rayV4 => OutboundV4(s, tag), _ => OutboundV5(s, tag) };
        // Multiplexing on top of QUIC-based or already multiplexed transports only adds overhead, and Vision rules it out.
        if (mux && s.Flow == "" && s.Network is "tcp" or "ws" or "httpupgrade" && !s.Method.StartsWith("2022-", StringComparison.Ordinal))
            outbound["mux"] = new JsonObject { ["enabled"] = true, ["concurrency"] = 8 };
        return outbound;
    }

    static JsonObject WireGuard(Server s, string tag)
    {
        var peer = new JsonObject { ["publicKey"] = s.PublicKey, ["endpoint"] = (s.Address.Contains(':') ? $"[{s.Address}]" : s.Address) + $":{s.Port}", ["keepAlive"] = 25 };
        if (s.PreSharedKey != "") peer["preSharedKey"] = s.PreSharedKey;
        var settings = new JsonObject { ["secretKey"] = s.Secret, ["address"] = List(s.LocalAddress), ["peers"] = new JsonArray(peer), ["mtu"] = s.Mtu, ["noKernelTun"] = true };
        if (s.Reserved != "") settings["reserved"] = new JsonArray(s.Reserved.Split(',').Select(b => (JsonNode)int.Parse(b, System.Globalization.CultureInfo.InvariantCulture)).ToArray());
        var outbound = new JsonObject { ["protocol"] = "wireguard", ["tag"] = tag, ["settings"] = settings, ["streamSettings"] = new JsonObject() };
        // Many networks drop the handshake of WARP. Random packets before it help, and WARP itself ignores them.
        if ((s.Noise != "" ? s.Noise : s.IsWarp ? ShareLink.Junk("5", "40-70", "2-8") : "") is { Length: > 0 } noise)
            try { outbound["streamSettings"]!["finalmask"] = JsonNode.Parse(noise); } catch (JsonException) { }
        return outbound;
    }

    static JsonObject OutboundV5(Server s, string tag)
    {
        var ss2022 = s.Protocol == ProxyProtocol.Shadowsocks && s.Method.StartsWith("2022-", StringComparison.Ordinal);
        var settings = new JsonObject { ["address"] = s.Address, ["port"] = s.Port };
        switch (s.Protocol)
        {
            case ProxyProtocol.Vmess or ProxyProtocol.Vless:
                settings["uuid"] = s.Secret;
                break;
            case ProxyProtocol.Trojan:
                settings["password"] = s.Secret;
                break;
            case ProxyProtocol.Shadowsocks when ss2022:
                var keys = s.Secret.Split(':');
                settings["method"] = s.Method;
                settings["psk"] = keys[^1];
                if (keys.Length > 1) settings["ipsk"] = new JsonArray(keys[..^1].Select(k => (JsonNode)k).ToArray());
                break;
            case ProxyProtocol.Shadowsocks:
                settings["method"] = s.Method;
                settings["password"] = s.Secret;
                break;
            case ProxyProtocol.Hysteria2:
                settings = new() { ["server"] = new JsonArray(new JsonObject { ["address"] = s.Address, ["port"] = s.Port }) };
                break;
        }
        return new()
        {
            ["protocol"] = ss2022 ? "shadowsocks2022" : s.Protocol.ToString().ToLowerInvariant(),
            ["tag"] = tag, ["settings"] = settings, ["streamSettings"] = Stream(s),
        };
    }

    static JsonObject Stream(Server s)
    {
        var t = new JsonObject();
        switch (s.Network)
        {
            case "tcp" when s.HeaderType == "http":
                t["headerSettings"] = HttpDisguise(s);
                break;
            case "ws":
                var (path, earlyData) = SplitEarlyData(s.Path);
                t["path"] = path;
                if (s.Host != "") t["header"] = new JsonArray(new JsonObject { ["key"] = "Host", ["value"] = s.Host });
                if (earlyData > 0) { t["maxEarlyData"] = earlyData; t["earlyDataHeaderName"] = "Sec-WebSocket-Protocol"; }
                break;
            case "httpupgrade":
                t["path"] = SplitEarlyData(s.Path).Path;
                t["host"] = s.Host != "" ? s.Host : s.Sni != "" ? s.Sni : s.Address;
                break;
            case "grpc":
                t["serviceName"] = s.Path;
                if (s.Host != "") t["host"] = s.Host;
                break;
            case "h2":
                t["path"] = s.Path == "" ? "/" : s.Path;
                if (s.Host != "") t["host"] = List(s.Host);
                break;
            case "kcp":
                if (s.Path != "") t["seed"] = new JsonObject { ["seed"] = s.Path };
                if (PacketDisguise(s.HeaderType) is { } kcpHeader) t["headerConfig"] = kcpHeader;
                break;
            case "quic":
                t["key"] = s.Path;
                t["security"] = new JsonObject { ["type"] = s.Host switch { "aes-128-gcm" => "AES128_GCM", "chacha20-poly1305" => "CHACHA20_POLY1305", _ => "NONE" } };
                if (PacketDisguise(s.HeaderType) is { } quicHeader) t["header"] = quicHeader;
                break;
            case "hysteria2":
                t["password"] = s.Secret;
                break;
        }
        var stream = new JsonObject { ["transport"] = s.Network, ["transportSettings"] = t };
        if (!s.Tls) return stream;

        var tls = new JsonObject { ["serverName"] = ServerName(s) };
        if (s.Alpn != "") tls["nextProtocol"] = List(s.Alpn);
        var imitate = s.Network is "tcp" or "ws" or "httpupgrade" or "grpc" or "h2" ? UtlsName(s.Fingerprint) : null;
        stream["security"] = imitate is null ? "tls" : "utls";
        stream["securitySettings"] = imitate is null ? tls : new JsonObject { ["tlsConfig"] = tls, ["imitate"] = imitate };
        return stream;
    }

    static string ServerName(Server s) =>
        s.Sni != "" ? s.Sni : s.Network is "ws" or "httpupgrade" or "h2" or "xhttp" && s.Host != "" ? s.Host.Split(',')[0] : s.Address;

    static JsonArray List(string csv) =>
        new(csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => (JsonNode)x).ToArray());

    static string? UtlsName(string fp) => fp.ToLowerInvariant() switch
    {
        "chrome" or "firefox" or "safari" or "ios" or "edge" or "360" or "qq" => fp.ToLowerInvariant() + "_auto",
        "android" => "android_11_okhttp",
        "random" or "randomized" => "randomized",
        _ => null,
    };

    static JsonObject? PacketDisguise(string type) => type switch
    {
        "srtp" => new() { ["@type"] = AnyPrefix + "srtp.Config" },
        "utp" => new() { ["@type"] = AnyPrefix + "utp.Config" },
        "wechat-video" => new() { ["@type"] = AnyPrefix + "wechat.VideoConfig" },
        "dtls" => new() { ["@type"] = AnyPrefix + "tls.PacketConfig" },
        "wireguard" => new() { ["@type"] = AnyPrefix + "wireguard.WireguardConfig" },
        _ => null,
    };

    static JsonObject HttpDisguise(Server s)
    {
        static JsonObject Header(string name, JsonNode value) => new() { ["name"] = name, ["value"] = value };
        return new()
        {
            ["@type"] = AnyPrefix + "http.Config",
            ["request"] = new JsonObject
            {
                ["uri"] = s.Path == "" ? new JsonArray("/") : List(s.Path),
                ["header"] = new JsonArray(
                    Header("Host", List(s.Host != "" ? s.Host : s.Address)),
                    Header("User-Agent", new JsonArray("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36")),
                    Header("Accept-Encoding", new JsonArray("gzip, deflate")),
                    Header("Connection", new JsonArray("keep-alive")),
                    Header("Pragma", new JsonArray("no-cache"))),
            },
            ["response"] = new JsonObject(),
        };
    }

    /// <summary>Links encode WebSocket early data as "?ed=2048" inside the path.</summary>
    static (string Path, int EarlyData) SplitEarlyData(string path)
    {
        if (path == "") return ("/", 0);
        var q = path.IndexOf('?');
        if (q < 0) return (path, 0);
        var ed = 0;
        var rest = path[(q + 1)..].Split('&').Where(p => !(p.StartsWith("ed=", StringComparison.Ordinal) && int.TryParse(p[3..], out ed))).ToArray();
        return (path[..q] + (rest.Length > 0 ? "?" + string.Join('&', rest) : ""), ed);
    }

    sealed record Rule(string Tag)
    {
        public string? Inbound { get; init; }
        public string? GeoSite { get; init; }
        public string? GeoIp { get; init; }
        public string? Network { get; init; }
        public int Port { get; init; }
        public IReadOnlyList<string> Domains { get; init; } = [];
        public IReadOnlyList<(string Ip, int Prefix)> Cidrs { get; init; } = [];

        public JsonObject ToV5()
        {
            var o = new JsonObject { ["tag"] = Tag };
            if (Inbound is not null) o["inboundTag"] = new JsonArray(Inbound);
            if (GeoSite is not null) o["geoDomain"] = new JsonArray(new JsonObject { ["code"] = GeoSite, ["filePath"] = "geosite.dat" });
            if (GeoIp is not null) o["geoip"] = new JsonArray(new JsonObject { ["code"] = GeoIp, ["filePath"] = "geoip.dat" });
            if (Domains.Count > 0) o["domain"] = new JsonArray(Domains.Select(d => (JsonNode)new JsonObject { ["type"] = "RootDomain", ["value"] = d }).ToArray());
            if (Cidrs.Count > 0)
                o["geoip"] = new JsonArray(new JsonObject { ["cidr"] = new JsonArray(Cidrs.Select(c => (JsonNode)new JsonObject { ["ipAddr"] = c.Ip, ["prefix"] = c.Prefix }).ToArray()) });
            return o;
        }

        public JsonObject ToV4()
        {
            var o = new JsonObject { ["type"] = "field", ["outboundTag"] = Tag };
            if (Network is not null) o["network"] = Network;
            if (Port > 0) o["port"] = Port;
            if (Inbound is not null) o["inboundTag"] = new JsonArray(Inbound);
            if (GeoSite is not null) o["domain"] = new JsonArray("geosite:" + GeoSite);
            if (GeoIp is not null) o["ip"] = new JsonArray("geoip:" + GeoIp);
            if (Domains.Count > 0) o["domain"] = new JsonArray(Domains.Select(d => (JsonNode)("domain:" + d)).ToArray());
            if (Cidrs.Count > 0) o["ip"] = new JsonArray(Cidrs.Select(c => (JsonNode)$"{c.Ip}/{c.Prefix}").ToArray());
            return o;
        }
    }

    /// <summary>First match wins; anything unmatched uses the first outbound, the proxy.</summary>
    /// <param name="tcpOnly">The server can't carry UDP. Questions for names get their answer from the core itself; browsers do without the rest.</param>
    static List<Rule> Rules(AppSettings s, bool tcpOnly = false)
    {
        List<Rule> rules = [new("api") { Inbound = "api-in" }, .. GuestRules(), .. UserRules("block", s.BlockRules), .. UserRules("proxy", s.ProxyRules), .. UserRules("direct", s.DirectRules)];
        if (tcpOnly) rules.InsertRange(1, [new("dns") { Network = "udp", Port = 53 }, new("block") { Network = "udp" }]);
        if (s.BlockAds) rules.Add(new("block") { GeoSite = "category-ads-all" });
        rules.Add(new("direct") { GeoIp = "private" });
        if (DirectSites.IsKnown(s.DirectCountry))
        {
            if (DirectSites.Domains(s.DirectCountry) is { Count: > 0 } domains) rules.Add(new("direct") { Domains = domains });
            if (DirectSites.List(s.DirectCountry) is { } list) rules.Add(new("direct") { GeoSite = list });
            rules.Add(new("direct") { GeoIp = s.DirectCountry });
        }
        return rules;
    }

    /// <summary>Other devices may use the connection, but not reach programs that only listen on this one.</summary>
    static IEnumerable<Rule> GuestRules() => from guest in (string[])["lan-http", "lan-socks"]
        from rule in (Rule[])[new("block") { Cidrs = [("127.0.0.0", 8), ("0.0.0.0", 8), ("::1", 128), ("::", 128)] }, new("block") { Domains = ["localhost"] }]
        select rule with { Inbound = guest };

    /// <summary>User rules are one domain, IP or CIDR per line. Domains also match their subdomains.</summary>
    static IEnumerable<Rule> UserRules(string tag, string text)
    {
        List<string> domains = [];
        List<(string, int)> cidrs = [];
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var slash = line.Split('/', 2);
            if (IPAddress.TryParse(slash[0], out var ip))
            {
                var max = ip.GetAddressBytes().Length * 8;
                cidrs.Add((ip.ToString(), slash.Length > 1 && int.TryParse(slash[1], out var p) && p >= 0 && p <= max ? p : max));
            }
            else domains.Add(line.TrimStart('*', '.').ToLowerInvariant());
        }
        if (domains.Count > 0) yield return new(tag) { Domains = domains };
        if (cidrs.Count > 0) yield return new(tag) { Cidrs = cidrs };
    }
}
