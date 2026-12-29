using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace V2Go.Core;

/// <summary>How a core reaches the internet while the full tunnel is on: past the tunnel, through the real network card.</summary>
/// <param name="Interface">Name of the card, such as en0 or Wi-Fi. Empty where the system itself leaves this app out of the tunnel (Android).</param>
/// <param name="Server">Address of the server in use. It has to be known before, as names are then looked up through the tunnel.</param>
public sealed record TunnelBypass(string Interface, IPAddress? Server = null);

/// <summary>
/// The full tunnel: an Xray that takes all traffic of the computer from a network interface and hands it to the SOCKS port of the core in use.
/// On macOS the interface comes from tunnel-helper.c; on Windows Xray makes it with wintun.dll.
/// </summary>
public static class Tunnel
{
    // Also in tunnel-helper.c.
    public const string Local = "198.18.53.1", DnsServer = "198.18.53.2", Local6 = "fd76:3267:6f::1";
    public const string Name = "v2go";

    // Xray has one time limit for silence, chosen by the user level. A UDP exchange holds two ports until then, and most are a single question and answer:
    // with the usual five minutes, a program that sends many could use up all ports of the computer. A TCP connection may well be silent for longer.
    const int Udp = 0, Tcp = 1;

    /// <param name="readyPort">Opened once the tunnel works.</param>
    /// <param name="home">The name server of the own network, for the sites that are opened directly.</param>
    public static CoreConfig BuildConfig(AppSettings settings, int readyPort, bool windows, IPEndPoint? home = null)
    {
        var tun = new JsonObject { ["name"] = windows ? Name : "utun", ["mtu"] = 1500, ["userLevel"] = Tcp };
        if (windows)
        {
            tun["gateway"] = new JsonArray(Local + "/30", Local6 + "/126");
            tun["dns"] = new JsonArray(DnsServer);
            tun["autoSystemRoutingTable"] = new JsonArray("0.0.0.0/0", "::/0");
            tun["autoOutboundsInterface"] = "auto";
            tun["autoSystemWfpBlockLeak"] = new JsonArray("dns", "misconfigtun");
        }
        JsonArray rules = [new JsonObject { ["inboundTag"] = new JsonArray("tun"), ["port"] = "53", ["outboundTag"] = "dns" }];
        // v2ray can't choose the network card on Windows (it passes the number in the wrong byte order), so its connections arrive here and go out directly.
        if (windows) rules.Add(new JsonObject { ["inboundTag"] = new JsonArray("tun"), ["process"] = new JsonArray("v2ray.exe"), ["outboundTag"] = "direct" });
        rules.Add(new JsonObject { ["inboundTag"] = new JsonArray("ready"), ["outboundTag"] = "block" });
        rules.Add(new JsonObject { ["inboundTag"] = new JsonArray("home"), ["outboundTag"] = "direct" });
        rules.Add(new JsonObject { ["network"] = "udp", ["outboundTag"] = "udp" }); // also the lookups of names that the first rule leads to
        var servers = new JsonArray(settings.Dns.Trim() is { Length: > 0 } d ? d : "1.1.1.1");
        if (home is not null && DirectSites.IsKnown(settings.DirectCountry))
        {
            // Some of these names are known only inside the country. If the home server does not answer in time, the other one is asked.
            var sites = DirectSites.Domains(settings.DirectCountry).Select(x => "domain:" + x);
            if (DirectSites.List(settings.DirectCountry) is { } list) sites = sites.Append("geosite:" + list);
            if (sites.Select(x => (JsonNode)x).ToArray() is { Length: > 0 } names)
                servers.Insert(0, new JsonObject { ["address"] = home.Address.ToString(), ["port"] = home.Port, ["domains"] = new JsonArray(names), ["skipFallback"] = true, ["tag"] = "home", ["timeoutMs"] = 2000 });
        }
        var root = new JsonObject
        {
            ["log"] = new JsonObject { ["loglevel"] = "warning", ["access"] = "none" },
            ["policy"] = new JsonObject { ["levels"] = new JsonObject { [$"{Udp}"] = new JsonObject { ["connIdle"] = 60 }, [$"{Tcp}"] = new JsonObject { ["connIdle"] = 300 } } },
            // Servers often have no IPv6, so programs are told that there is none.
            ["dns"] = new JsonObject { ["servers"] = servers, ["queryStrategy"] = "UseIPv4" },
            ["inbounds"] = new JsonArray(
                new JsonObject
                {
                    ["protocol"] = "tun", ["tag"] = "tun", ["settings"] = tun,
                    ["sniffing"] = new JsonObject { ["enabled"] = true, ["destOverride"] = new JsonArray("http", "tls", "quic") },
                },
                new JsonObject { ["protocol"] = "socks", ["tag"] = "ready", ["listen"] = "127.0.0.1", ["port"] = readyPort, ["settings"] = new JsonObject() }),
            ["outbounds"] = new JsonArray(
                // Only a user has a level, and SOCKS would insist on the password. The HTTP port of the core asks for none and ignores this one.
                new JsonObject { ["protocol"] = "http", ["tag"] = "core", ["settings"] = new JsonObject { ["address"] = "127.0.0.1", ["port"] = settings.HttpPort, ["user"] = "tunnel", ["pass"] = "", ["level"] = Tcp } },
                new JsonObject { ["protocol"] = "socks", ["tag"] = "udp", ["settings"] = new JsonObject { ["address"] = "127.0.0.1", ["port"] = settings.SocksPort } },
                new JsonObject { ["protocol"] = "freedom", ["tag"] = "direct", ["settings"] = new JsonObject { ["userLevel"] = Tcp } },
                new JsonObject { ["protocol"] = "blackhole", ["tag"] = "block" },
                new JsonObject { ["protocol"] = "dns", ["tag"] = "dns" }),
            ["routing"] = new JsonObject { ["domainStrategy"] = "AsIs", ["rules"] = rules },
        };
        return new(root.ToJsonString(new() { WriteIndented = true }), Engine.Xray);
    }

    /// <summary>The server's address, or null if its name can't be found.</summary>
    public static async Task<IPAddress?> ResolveAsync(string host, CancellationToken ct = default)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return ip;
        try
        {
            var all = await Dns.GetHostAddressesAsync(host, ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
            return all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all.FirstOrDefault();
        }
        catch (Exception e) when (e is SocketException or TimeoutException) { return null; }
    }

    /// <summary>A WireGuard server by its address. Its core looks up names through the server itself, and so could never find it. Others, and names that can't be found, stay as they are.</summary>
    public static async Task<Server> LocateAsync(Server s, CancellationToken ct = default) =>
        s.Protocol == ProxyProtocol.WireGuard && await ResolveAsync(s.Address, ct) is { } ip ? s with { Address = ip.ToString() } : s;

    /// <summary>Makes a socket of this app use the given network card.</summary>
    internal static void Bind(Socket socket, string card)
    {
        var index = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == card)?.GetIPProperties() is { } p
            ? socket.AddressFamily == AddressFamily.InterNetwork ? p.GetIPv4Properties().Index : p.GetIPv6Properties().Index : throw new SocketException((int)SocketError.NetworkDown);
        var v4 = socket.AddressFamily == AddressFamily.InterNetwork;
        var (level, option) = OperatingSystem.IsWindows() ? (v4 ? 0 : 41, 31) : v4 ? (0, 25) : (41, 125); // IP(V6)_UNICAST_IF, IP(V6)_BOUND_IF
        if (OperatingSystem.IsWindows() && v4) index = IPAddress.HostToNetworkOrder(index); // only this one
        socket.SetRawSocketOption(level, option, MemoryMarshal.AsBytes(new ReadOnlySpan<int>(in index)));
    }
}
