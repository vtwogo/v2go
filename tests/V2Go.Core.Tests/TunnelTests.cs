using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class TunnelTests
{
    static string? Dir => Environment.GetEnvironmentVariable("CORE_DIR");

    [Fact]
    public void Core_goes_past_the_tunnel_and_keeps_the_servers_name()
    {
        var bypass = new TunnelBypass("card0", IPAddress.Parse("203.0.113.5"));
        var named = new Server { Protocol = ProxyProtocol.Vless, Address = "vpn.example", Port = 443, Secret = Guid.NewGuid().ToString(), Tls = true, Network = "ws" };
        foreach (var server in (Server[])[named, named with { AllowInsecure = true }, named with { Flow = "xtls-rprx-vision", Network = "tcp" }])
        {
            var config = ConfigBuilder.Build(server, new(), 1, bypass);
            var bound = config.Engine == Engine.Xray || !OperatingSystem.IsWindows();
            var outbounds = JsonNode.Parse(config.Json)!["outbounds"]!.AsArray();
            Assert.Equal(bound ? 2 : 0, outbounds.Count(o => o!.ToJsonString().Contains("\"card0\"")));
            var proxy = outbounds[0]!.ToJsonString();
            Assert.Contains("203.0.113.5", proxy);
            Assert.Contains("\"serverName\":\"vpn.example\"", proxy);
            Assert.DoesNotContain("\"address\":\"vpn.example\"", proxy);
        }
        // v2ray's Hysteria2 can't choose the card by itself.
        var hysteria = named with { Protocol = ProxyProtocol.Hysteria2, Network = "hysteria2" };
        var relay = Assert.Single(ConfigBuilder.Build(hysteria, new(), 1, bypass).Relays);
        Assert.Equal(("203.0.113.5", "", "card0"), (relay.Host, relay.Password, relay.Interface));
        Assert.Empty(ConfigBuilder.Build(hysteria, new(), 1).Relays);
        Assert.DoesNotContain("card0", ConfigBuilder.Build(named, new(), 1).Json);
    }

    [Theory, InlineData("{}", true), InlineData("""{"Settings":{"Language":"en"}}""", true), InlineData("""{"Settings":{"FullTunnel":false}}""", false)]
    public void Tunnel_is_on_unless_switched_off(string saved, bool on)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "data.json"), saved);
        var store = new DataStore(folder);
        Assert.Equal(on, store.Load().Settings.FullTunnel);
        store.Save(store.Load());
        Assert.Equal(on, store.Load().Settings.FullTunnel);
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Xray_accepts_the_windows_tunnel()
    {
        var path = Path.Combine(Environment.GetEnvironmentVariable("TUNNEL_CONFIG_DIR") ?? Path.GetTempPath(), "v2go-windows-tunnel.json");
        File.WriteAllText(path, Tunnel.BuildConfig(new(), 10999, windows: true, new(IPAddress.Parse("192.168.1.1"), 53)).Json);
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(Dir!, OperatingSystem.IsWindows() ? "xray.exe" : "xray"), ["run", "-test", "-c", path, "-format", "json"]) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var xray = System.Diagnostics.Process.Start(start)!;
        var errors = xray.StandardError.ReadToEndAsync();
        var output = xray.StandardOutput.ReadToEnd() + errors.Result;
        xray.WaitForExit();
        Assert.True(xray.ExitCode == 0, output);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Silent_udp_gives_its_ports_back_sooner_than_tcp(bool windows)
    {
        // Measured with 400 exchanges: with one limit for all, both ports of each were held for five to ten minutes; now for one to two.
        var root = System.Text.Json.Nodes.JsonNode.Parse(Tunnel.BuildConfig(new() { SocksPort = 1, HttpPort = 2 }, 3, windows).Json)!;
        int Idle(int level) => (int)root["policy"]!["levels"]![level.ToString()]!["connIdle"]!;
        System.Text.Json.Nodes.JsonNode Way(string tag) => root["outbounds"]!.AsArray().Single(o => (string?)o!["tag"] == tag)!;
        Assert.True(Idle(0) < Idle(1));
        Assert.Equal(("http", 2, 1), ((string)Way("core")["protocol"]!, (int)Way("core")["settings"]!["port"]!, (int)Way("core")["settings"]!["level"]!));
        Assert.Equal(("socks", 1), ((string)Way("udp")["protocol"]!, (int)Way("udp")["settings"]!["port"]!)); // SOCKS without a user is always level 0
        Assert.Equal("core", (string)root["outbounds"]![0]!["tag"]!); // what no rule names
        Assert.Contains(root["routing"]!["rules"]!.AsArray(), r => (string?)r!["network"] == "udp" && (string?)r["outboundTag"] == "udp" && r["inboundTag"] is null);
    }

    [Fact]
    public void Mac_name_service_ignores_what_is_no_question()
    {
        if (!OperatingSystem.IsMacOS()) return;
        foreach (var bad in (byte[][])[[], new byte[12], [.. new byte[12], 5, 1], [.. new byte[12], 200, .. new byte[20]]]) Assert.Null(HomeNames.AskMac(bad, "lo0"));
        Assert.Null(HomeNames.AskMac([.. new byte[12], 1, (byte)'a', 0, 0, 1, 0, 1], "no-such-card"));
    }

    [Fact]
    public async Task Relay_without_password_passes_packets_unchanged()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = CoreProcess.FreePorts(1)[0];
        var card = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().First(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback).Name;
        using var relay = new SalamanderRelay(new(port, "127.0.0.1", ((IPEndPoint)server.Client.LocalEndPoint!).Port, "", card));
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await client.SendAsync("hi"u8.ToArray(), new IPEndPoint(IPAddress.Loopback, port));
        var got = await server.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("hi"u8.ToArray(), got.Buffer);
        await server.SendAsync("yo"u8.ToArray(), got.RemoteEndPoint);
        Assert.Equal("yo"u8.ToArray(), (await client.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5))).Buffer);
    }

    /// <summary>Plays the network interface: raw IP packets go in, and a name lookup and a web page come back through a VPN server.</summary>
    [Theory, InlineData(false, "ir"), InlineData(true, "ir"), InlineData(false, ""), InlineData(true, "")]
    public async Task Tunnel_carries_names_and_pages(bool xray, string country)
    {
        if (Dir is null || !OperatingSystem.IsMacOS()) return;
        var ports = CoreProcess.FreePorts(5);
        var web = new TcpListener(IPAddress.Loopback, 0);
        web.Start();
        var asked = new TaskCompletionSource<string>();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var c = await web.AcceptTcpClientAsync();
                var b = new byte[2048];
                var n = await c.GetStream().ReadAsync(b);
                if (n == 0) continue;
                asked.TrySetResult(Encoding.ASCII.GetString(b, 0, n));
                await c.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 4\r\nConnection: close\r\n\r\npong"u8.ToArray());
            }
        });
        using var names = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var q = await names.ReceiveAsync();
                var end = 12; while (q.Buffer[end] != 0) end += q.Buffer[end] + 1; end += 5;
                byte[] a = [.. q.Buffer[..2], 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0, .. q.Buffer[12..end], 0xc0, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 8, 8, 4, 4];
                await names.SendAsync(a, q.RemoteEndPoint);
            }
        });

        // The name server of the own network, which knows another address.
        using var homeServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var askedAtHome = 0;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var q = await homeServer.ReceiveAsync();
                Interlocked.Increment(ref askedAtHome);
                var end = 12; while (q.Buffer[end] != 0) end += q.Buffer[end] + 1; end += 5;
                byte[] a = [.. q.Buffer[..2], 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0, .. q.Buffer[12..end], 0xc0, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 9, 9, 9, 10];
                await homeServer.SendAsync(a, q.RemoteEndPoint);
            }
        });
        using var home = new HomeNames(q => HomeNames.AskServer(q, (IPEndPoint)homeServer.Client.LocalEndPoint!));

        var id = Guid.NewGuid().ToString();
        var remote = $$$"""
            {"log":{"loglevel":"warning"},
             "inbounds":[{"protocol":"{{{(xray ? "vless" : "vmess")}}}","listen":"127.0.0.1","port":{{{ports[0]}}},"settings":{"clients":[{"id":"{{{id}}}"}],"decryption":"none"}}],
             "outbounds":[{"protocol":"freedom","tag":"web","settings":{"redirect":"127.0.0.1:{{{((IPEndPoint)web.LocalEndpoint).Port}}}"}},
                          {"protocol":"freedom","tag":"names","settings":{"redirect":"127.0.0.1:{{{((IPEndPoint)names.Client.LocalEndPoint!).Port}}}"}}],
             "routing":{"rules":[{"type":"field","port":"53","outboundTag":"names"}]}}
            """;
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var server = await CoreProcess.StartAsync(Dir, new(remote, Engine.V2rayV4), ports[0], log.Enqueue);
        var settings = new AppSettings { SocksPort = ports[1], HttpPort = ports[2], Dns = "1.1.1.1", DirectCountry = country };
        var target = new Server { Protocol = xray ? ProxyProtocol.Vless : ProxyProtocol.Vmess, Address = "127.0.0.1", Port = ports[0], Secret = id, Network = "tcp", Encryption = xray ? "none" : "" };
        Assert.Equal(xray, ConfigBuilder.EngineFor(target) == Engine.Xray);
        await using var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(target, settings, ports[3], new("lo0", IPAddress.Loopback)), ports[2], log.Enqueue);

        var pair = new int[2];
        Assert.Equal(0, socketpair(1, 2, 0, pair));
        using var line = new Socket(new SafeSocketHandle(pair[0], true));
        fcntl(pair[0], 2, 1); // the core must not inherit our end
        CoreProcess tunnel;
        Environment.SetEnvironmentVariable("XRAY_TUN_FD", pair[1].ToString());
        try { tunnel = await CoreProcess.StartAsync(Dir, Tunnel.BuildConfig(settings, ports[4], false, new(IPAddress.Loopback, home.Port)), ports[4], log.Enqueue); }
        finally { Environment.SetEnvironmentVariable("XRAY_TUN_FD", null); }
        await using var running = tunnel;

        try
        {
            // Names: an address for IPv4, none for IPv6
            // The address must be a public one: private and reserved ones are opened directly. Nothing is sent to it.
            byte[] Question(byte type) => [0x12, type, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 4, .. "site"u8, 4, .. "test"u8, 0, 0, type, 0, 1];
            foreach (var type in (byte[])[1, 28])
            {
                await line.SendAsync(Packet(17, "198.18.53.2", 5353, 53, Question(type)));
                var answer = (await ReceiveAsync(line, 17)).Data;
                Assert.Equal((0x12, type), (answer[0], answer[1]));
                Assert.Equal(type == 1 ? 1 : 0, answer[7]);
                if (type == 1) Assert.Equal([8, 8, 4, 4], answer[^4..]);
            }
            Assert.Equal(0, askedAtHome);
            // Sites of the chosen country are asked for at home, those with other addresses on its list too.
            foreach (var (name, place) in ((string, string)[])[("shop.ir", "ir"), ("www.digikala.com", "ir")])
            {
                await line.SendAsync(Packet(17, "198.18.53.2", 5354, 53, [0x13, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, .. name.Split('.').SelectMany(p => (byte[])[(byte)p.Length, .. Encoding.ASCII.GetBytes(p)]), 0, 0, 1, 0, 1]));
                Assert.Equal(country == place ? [9, 9, 9, 10] : [8, 8, 4, 4], (await ReceiveAsync(line, 17)).Data[^4..]);
            }
            // A page, over a TCP connection made by hand
            await line.SendAsync(Packet(6, "8.8.4.4", 40001, 80, [], 0x02, 1000));
            var hello = await ReceiveAsync(line, 6);
            Assert.Equal(0x12, hello.Flags);
            await line.SendAsync(Packet(6, "8.8.4.4", 40001, 80, [], 0x10, 1001, hello.Seq + 1));
            await line.SendAsync(Packet(6, "8.8.4.4", 40001, 80, "GET / HTTP/1.1\r\nHost: site.test\r\n\r\n"u8.ToArray(), 0x18, 1001, hello.Seq + 1));
            var page = ""; var until = DateTime.UtcNow.AddSeconds(15);
            while (!page.EndsWith("pong") && DateTime.UtcNow < until) page += Encoding.ASCII.GetString((await ReceiveAsync(line, 6)).Data);
            Assert.EndsWith("pong", page);
            Assert.Contains("Host: site.test", await asked.Task);
        }
        catch (Exception e) { throw new InvalidOperationException(e.Message + "\n" + string.Join('\n', log.TakeLast(25)), e); }
    }

    static byte[] Packet(byte protocol, string to, ushort fromPort, ushort toPort, byte[] data, byte flags = 0, uint seq = 0, uint ack = 0)
    {
        byte[] body = protocol == 17
            ? [.. U16(fromPort), .. U16(toPort), .. U16((ushort)(8 + data.Length)), 0, 0, .. data]
            : [.. U16(fromPort), .. U16(toPort), .. U32(seq), .. U32(ack), 0x50, flags, 0xff, 0xff, 0, 0, 0, 0, .. data];
        byte[] ends = [198, 18, 53, 1, .. IPAddress.Parse(to).GetAddressBytes()];
        U16(Sum([.. ends, 0, protocol, .. U16((ushort)body.Length), .. body])).CopyTo(body, protocol == 17 ? 6 : 16);
        byte[] head = [0x45, 0, .. U16((ushort)(20 + body.Length)), 0, 1, 0, 0, 64, protocol, 0, 0, .. ends];
        U16(Sum(head)).CopyTo(head, 10);
        return [0, 0, 0, 2, .. head, .. body]; // utun puts the address family in front
    }

    static async Task<(byte Flags, uint Seq, byte[] Data)> ReceiveAsync(Socket line, byte protocol)
    {
        var b = new byte[4096];
        while (true)
        {
            var n = await line.ReceiveAsync(b).WaitAsync(TimeSpan.FromSeconds(10));
            var p = b[4..n];
            if (p[0] != 0x45 || p[9] != protocol) continue;
            var length = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(2));
            return protocol == 17 ? ((byte)0, 0u, p[28..length]) : (p[33], BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(24)), p[(20 + (p[32] >> 4) * 4)..length]);
        }
    }

    static byte[] U16(ushort v) => [(byte)(v >> 8), (byte)v];
    static byte[] U32(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
    static ushort Sum(byte[] b)
    {
        uint s = 0;
        for (var i = 0; i < b.Length; i += 2) s += (uint)(b[i] << 8 | (i + 1 < b.Length ? b[i + 1] : 0));
        while (s >> 16 != 0) s = (s & 0xffff) + (s >> 16);
        return (ushort)~s;
    }

    [DllImport("libc")] static extern int socketpair(int domain, int type, int protocol, int[] pair);
    [DllImport("libc")] static extern int fcntl(int fd, int command, int value);
}
