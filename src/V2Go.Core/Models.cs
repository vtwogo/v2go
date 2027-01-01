using System.Text.Json.Serialization;

namespace V2Go.Core;

public enum ProxyProtocol { Vmess, Vless, Trojan, Shadowsocks, Hysteria2, WireGuard, Dnstt, Masque }

/// <summary>Features that appear in share links but that neither bundled core can run. The first three were unsupported in 1.0 and remain so old data files load.</summary>
public enum UnsupportedFeature { None, Reality, XtlsFlow, Transport, VlessEncryption, ShadowsocksPlugin, ShadowsocksMethod, HysteriaObfs, WireGuardObfs, DnsTunnel, Locked }

public sealed record Server
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    /// <summary>Owning subscription, or null for servers added by hand.</summary>
    public string? SubscriptionId { get; init; }
    public string Name { get; init; } = "";
    public ProxyProtocol Protocol { get; init; }
    public string Address { get; init; } = "";
    public int Port { get; init; } = 443;
    /// <summary>UUID for VMess/VLESS, the own private key for WireGuard and for WARP over HTTP/2, password for everything else.</summary>
    public string Secret { get; init; } = "";
    public string Method { get; init; } = "";
    public string Network { get; init; } = "tcp";
    public string HeaderType { get; init; } = "none";
    public string Host { get; init; } = "";
    /// <summary>Path, gRPC service name, mKCP seed or QUIC key, depending on <see cref="Network"/>.</summary>
    public string Path { get; init; } = "";
    public bool Tls { get; init; }
    public string Sni { get; init; } = "";
    public string Alpn { get; init; } = "";
    public string Fingerprint { get; init; } = "";
    public bool AllowInsecure { get; init; }
    /// <summary>REALITY public key; REALITY is used when it is set.</summary>
    public string RealityKey { get; init; } = "";
    public string RealityShortId { get; init; } = "";
    public string RealitySpider { get; init; } = "";
    /// <summary>Post-quantum REALITY verification key (ML-DSA-65), usually empty.</summary>
    public string RealityVerify { get; init; } = "";
    /// <summary>XTLS Vision flow.</summary>
    public string Flow { get; init; } = "";
    /// <summary>VLESS encryption string, empty for none.</summary>
    public string Encryption { get; init; } = "";
    /// <summary>XHTTP mode, or "multi" for gRPC. For a DNS tunnel what is behind it: socks, ssh or shadowsocks.</summary>
    public string Mode { get; init; } = "";
    /// <summary>Extra XHTTP settings as JSON.</summary>
    public string Extra { get; init; } = "";
    /// <summary>Password of Hysteria2's "salamander" obfuscation, empty for none.</summary>
    public string ObfsPassword { get; init; } = "";
    /// <summary>SHA-256 of the only certificate to accept from a Hysteria2 server, as 64 hex digits, or empty.</summary>
    public string PinSha256 { get; init; } = "";
    /// <summary>Of the server: base64 for WireGuard and WARP, hex for a DNS tunnel.</summary>
    public string PublicKey { get; init; } = "";
    public string PreSharedKey { get; init; } = "";
    /// <summary>The own addresses inside a WireGuard network.</summary>
    public string LocalAddress { get; init; } = "";
    /// <summary>Three bytes such as "1,2,3" that WARP wants in every packet, or empty.</summary>
    public string Reserved { get; init; } = "";
    public int Mtu { get; init; }
    /// <summary>What is sent before a WireGuard handshake to hide it, as Xray's "finalmask" JSON, or empty.</summary>
    public string Noise { get; init; } = "";
    /// <summary>The DNS servers that carry a DNS tunnel, or empty for the usual ones. Its domain is the <see cref="Address"/>.</summary>
    public string Resolvers { get; init; } = "";
    public string User { get; init; } = "";
    /// <summary>For SSH behind a DNS tunnel, instead of a password.</summary>
    public string PrivateKey { get; init; } = "";
    public string Passphrase { get; init; } = "";
    public UnsupportedFeature Unsupported { get; init; }
    /// <summary>The link this server was imported from; cleared once the server is edited.</summary>
    public string? SourceLink { get; init; }

    [JsonIgnore] public bool Reality => RealityKey != "";
    [JsonIgnore] public bool IsWarp => Protocol == ProxyProtocol.Masque || Protocol == ProxyProtocol.WireGuard && PublicKey == ShareLink.WarpKey;
    /// <summary>The server gives all its answers to the connection opened last with the same key.</summary>
    [JsonIgnore] public bool IsAlone => Protocol is ProxyProtocol.WireGuard or ProxyProtocol.Masque;
    [JsonIgnore] public bool IsSupported => Unsupported == UnsupportedFeature.None;
}

public sealed record Subscription
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = "";
    public string Url { get; init; } = "";
    public DateTimeOffset? UpdatedAt { get; init; }
    public long? UsedBytes { get; init; }
    public long? TotalBytes { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}

public sealed class AppSettings
{
    public string Language { get; set; } = "";
    /// <summary>Two-letter code of the country whose sites are opened without the server, or empty to send everything through it.</summary>
    public string DirectCountry { get; set; } = "ir";
    /// <summary>What earlier versions saved instead of <see cref="DirectCountry"/>. Only read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Routing { get => null; set => DirectCountry = value switch { "BypassIran" => "ir", "BypassChina" => "cn", null => DirectCountry, _ => "" }; }
    public bool BlockAds { get; set; }
    public string DirectRules { get; set; } = "";
    public string ProxyRules { get; set; } = "";
    public string BlockRules { get; set; } = "";
    public string Dns { get; set; } = "https://1.1.1.1/dns-query";
    public int SocksPort { get; set; } = 10808;
    public int HttpPort { get; set; } = 10809;
    /// <summary>Share the connection with devices on the local network, see <see cref="LanShare"/>.</summary>
    public bool AllowLan { get; set; }
    public bool Mux { get; set; }
    public bool SetSystemProxy { get; set; } = true;
    /// <summary>Carry the traffic of the whole computer, see <see cref="Tunnel"/>, instead of setting the system proxy.</summary>
    public bool FullTunnel { get; set; } = true;
    /// <summary>Reach the server through WARP, see <see cref="ConfigBuilder.BuildCarrier"/>.</summary>
    public bool InsideWarp { get; set; }
    public bool AutoSelectFastest { get; set; }
    public bool ConnectOnLaunch { get; set; }
    /// <summary>Be part of the number of users, see <see cref="UsageCount"/>.</summary>
    public bool CountUsage { get; set; } = true;
    public string TestUrl { get; set; } = "https://www.gstatic.com/generate_204";
}

public sealed class AppData
{
    public AppSettings Settings { get; set; } = new();
    public List<Server> Servers { get; set; } = [];
    public List<Subscription> Subscriptions { get; set; } = [];
    public string? SelectedServerId { get; set; }
    public UsageState Usage { get; set; } = new();
    public UpdateState Update { get; set; } = new();
    /// <summary>The config that the app has made with a free account, see <see cref="Warp"/>.</summary>
    public string? WarpId { get; set; }
    /// <summary>Of the owner of the project, who has asked for the number of users on this device.</summary>
    public string? UsersPassword { get; set; }
}
