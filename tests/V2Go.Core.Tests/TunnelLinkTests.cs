using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using V2Go.Core;
using static V2Go.Core.Tests.RealCore;

namespace V2Go.Core.Tests;

/// <summary>WireGuard, WARP and DNS tunnels.</summary>
[Collection("Backend")] // they change the same address
public sealed class TunnelLinkTests
{
    const string Own = "yAnz5TF+lXXJte14tji3zlMNq+hd2rYUIgJBgB3fBmk=", Peer = "xTIBA5rboUvnH4htodjb6e697QjLERt1NAB4mZqp8Dg=";
    const string Hex = "0000111122223333444455556666777788889999aaaabbbbccccddddeeeeffff";

    static Server One(string text) => Assert.Single(ShareLink.ParseMany(text));

    /// <summary>Exported and read again it must be the same server.</summary>
    static Server Again(Server s)
    {
        var back = One(ShareLink.ToLink(s with { SourceLink = null }));
        Assert.Equal(s with { SourceLink = null }, back with { Id = s.Id, SourceLink = null });
        return s;
    }

    [Fact]
    public void Reads_wireguard_links()
    {
        var s = Again(One($"hi wireguard://{Uri.EscapeDataString(Own)}@engage.cloudflareclient.com:2408?publickey={Uri.EscapeDataString(ShareLink.WarpKey)}&reserved=1%2C2%2C3&address=172.16.0.2%2F32%2C2606%3A4700%3A110%3A8f81%3Ad551%3Aa0%3A532e%3Aa2b3%2F128&mtu=1420#My WARP"));
        Assert.True(s is { Protocol: ProxyProtocol.WireGuard, IsWarp: true, IsSupported: true, Address: "engage.cloudflareclient.com", Port: 2408, Secret: Own, Reserved: "1,2,3", Mtu: 1420, Name: "My WARP" });
        Assert.Equal("172.16.0.2/32, 2606:4700:110:8f81:d551:a0:532e:a2b3/128", s.LocalAddress);
        s = Again(One($"wg://{Own}@[2606:4700:d0::1]?publickey={Peer}&presharedkey={Peer}&reserved=AQID&ifp=2-3&ifps=10-20&ifpd=1"));
        Assert.True(s is { Address: "2606:4700:d0::1", Port: 2408, Reserved: "1,2,3", Mtu: 1280, LocalAddress: "172.16.0.2/32", IsWarp: false, PreSharedKey: Peer });
        Assert.Equal(3, JsonNode.Parse(s.Noise)!["udp"]![0]!["settings"]!["noise"]!.AsArray().Count);
        Assert.Equal("", One($"wireguard://{Own}@1.2.3.4:1?publickey={Peer}&reserved=0,0,0").Reserved);
        foreach (var bad in (string[])[$"wireguard://short@1.2.3.4:1?publickey={Peer}", $"wireguard://{Own}@1.2.3.4:1", $"wireguard://{Own}@1.2.3.4:1?publickey={Peer}&address=here", $"wireguard://{Own}@1.2.3.4:1?publickey={Peer}&reserved=1,2"])
            Assert.Empty(ShareLink.ParseMany(bad));
    }

    [Fact]
    public void Reads_wireguard_files_and_those_of_amnezia()
    {
        string File(string more) => $"\uFEFF[Interface]\r\nPrivateKey = {Own}\r\nAddress = 172.16.0.2/32\r\nAddress = 2606:4700::2/128\r\nDNS = 1.1.1.1\r\nMTU = 1280\r\n{more}\r\n[Peer] # the server\r\nPublicKey = {Peer}\r\nAllowedIPs = 0.0.0.0/0, ::/0\r\nEndpoint = 162.159.192.1:500 # fast\r\n";
        var s = Again(One(File("")));
        Assert.True(s is { Address: "162.159.192.1", Port: 500, Mtu: 1280, Noise: "", IsSupported: true, LocalAddress: "172.16.0.2/32, 2606:4700::2/128" });
        s = Again(One(File("Jc = 4\nJmin = 40\nJmax = 70\nS1 = 0\nS2 = 0\nH1 = 1\nH2 = 2\nH3 = 3\nH4 = 4\nI1 = <b 0xc200>")));
        var noise = JsonNode.Parse(s.Noise)!["udp"]![0]!["settings"]!["noise"]!.AsArray();
        Assert.True(s.IsSupported && noise.Count == 5 && noise[0]!["packet"]!.ToString() == "c200" && noise[1]!["rand"]!.ToString() == "40-70");
        Assert.Equal(UnsupportedFeature.WireGuardObfs, One(File("Jc = 4\nJmin = 40\nJmax = 70\nS1 = 86\nH1 = 1234")).Unsupported);
        Assert.Equal(2, ShareLink.ParseMany(File("") + "\n" + File("Jc = 1")).Count);
        Assert.Equal(s with { Id = "" }, One(Convert.ToBase64String(Encoding.UTF8.GetBytes(File("Jc = 4\nJmin = 40\nJmax = 70\nI1 = <b 0xc200>")))) with { Id = "" });
    }

    [Theory]
    [InlineData("""{"outbounds":[{"protocol":"wireguard","tag":"warp","settings":{"secretKey":"OWN","address":["172.16.0.2/32"],"peers":[{"publicKey":"PEER","endpoint":"1.2.3.4:2408"}],"reserved":[1,2,3],"mtu":1300}},{"protocol":"freedom"}]}""")]
    [InlineData("""{"outbounds":[{"type":"wireguard","tag":"warp","server":"1.2.3.4","server_port":2408,"local_address":["172.16.0.2/32"],"private_key":"OWN","peer_public_key":"PEER","reserved":[1,2,3],"mtu":1300},{"type":"direct","tag":"direct"}]}""")]
    [InlineData("""{"outbounds":[{"type":"direct","tag":"direct"}],"endpoints":[{"type":"wireguard","tag":"warp","address":["172.16.0.2/32"],"private_key":"OWN","mtu":1300,"peers":[{"address":"1.2.3.4","port":2408,"public_key":"PEER","allowed_ips":["0.0.0.0/0"],"reserved":[1,2,3]}]}]}""")]
    public void Reads_wireguard_in_json(string json)
    {
        var s = Again(One(json.Replace("OWN", Own).Replace("PEER", Peer)));
        Assert.True(s is { Name: "warp", Address: "1.2.3.4", Port: 2408, Reserved: "1,2,3", Mtu: 1300, LocalAddress: "172.16.0.2/32", IsSupported: true }, s.ToString());
    }

    [Fact]
    public void Reads_dns_tunnels()
    {
        var s = Again(One($"dnst://t.example.com/dnstt/ssh?pubkey={Hex.ToUpperInvariant()}&user=me&password=a%26b&resolver=8.8.8.8,https://dns.google/dns-query#My tunnel"));
        Assert.True(s is { Protocol: ProxyProtocol.Dnstt, Address: "t.example.com", Mode: "ssh", User: "me", Secret: "a&b", PublicKey: Hex, Name: "My tunnel", IsSupported: true });
        var json = $$$"""{"tag":"j","transport":{"type":"vaydns","domain":"t.example.com","pubkey":"{{{Hex}}}","dnstt_compat":true},"backend":{"type":"shadowsocks","method":"chacha20-ietf-poly1305","password":"p"}}""";
        s = Again(One("dnst://" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_')));
        Assert.True(s is { Mode: "shadowsocks", Method: "chacha20-poly1305", Secret: "p", IsSupported: true });
        s = Again(One($"dnstt://t.example.com?pubkey={Hex}&resolver=9.9.9.9"));
        Assert.True(s is { Mode: "socks", Resolvers: "9.9.9.9", Name: "t.example.com" });
        Assert.True(One($$"""{"name":"x","publicKey":"{{Hex}}","tunnelDomain":"t.example.com","tunnelType":"ssh","sshUsername":"me","sshPassword":"p"}""") is { Name: "x", Mode: "ssh", User: "me", Secret: "p" });
        Assert.Equal(UnsupportedFeature.DnsTunnel, One("dnst://t.example.com/slipstream/socks").Unsupported);
        Assert.Equal(UnsupportedFeature.DnsTunnel, One($"dnst://t.example.com/dnstt/custom?pubkey={Hex}").Unsupported);
        foreach (var bad in (string[])["dnst://t.example.com/dnstt/socks?pubkey=abc", $"dnst://-/dnstt/socks?pubkey={Hex}", $"dnst://t.example.com/dnstt/socks?pubkey={Hex}&resolver=ftp://x", "dnst://!!!"]) Assert.Empty(ShareLink.ParseMany(bad));
    }

    [Fact]
    public void Reads_links_of_slipnet()
    {
        string Link(string mode, string resolvers = "8.8.8.8:53:0,1.1.1.1:53:1", string doh = "", string way = "udp", string auth = "password", string key = "", string locked = "0")
        {
            var f = Enumerable.Repeat("", 62).ToArray();
            (f[0], f[1], f[2], f[3], f[4], f[11], f[12], f[13], f[15], f[16], f[21], f[22], f[23], f[24], f[31]) =
                ("24", mode, "نام", "t.example.com", resolvers, Hex, "su", "sp", "me", "pw", doh, way, auth, Convert.ToBase64String(Encoding.UTF8.GetBytes(key)), locked);
            return "slipnet://" + Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join('|', f)));
        }
        Assert.True(Again(One(Link("dnstt"))) is { Name: "نام", Mode: "socks", User: "su", Secret: "sp", Resolvers: "8.8.8.8:53, 1.1.1.1:53", IsSupported: true });
        Assert.True(Again(One(Link("dnstt_ssh"))) is { Mode: "ssh", User: "me", Secret: "pw", PrivateKey: "" });
        Assert.True(One(Link("dnstt_ssh", auth: "key", key: "KEY")) is { Secret: "", PrivateKey: "KEY" });
        Assert.Equal("https://dns.google/dns-query", One(Link("dnstt", doh: "https://dns.google/dns-query", way: "doh")).Resolvers);
        Assert.Equal("tls://8.8.8.8:853, tls://1.1.1.1:853", One(Link("dnstt", way: "dot")).Resolvers);
        Assert.Equal(UnsupportedFeature.DnsTunnel, One(Link("sayedns")).Unsupported);
        Assert.True(One(Link("dnstt", locked: "1")) is { Unsupported: UnsupportedFeature.Locked, Secret: "" });
        Assert.True(ShareLink.IsLockedSlipNet("slipnet-enc://AAAA") && !ShareLink.IsLockedSlipNet(Link("dnstt")));
    }

    [Theory]
    [InlineData("8.8.8.8", "udp://8.8.8.8:53/")] [InlineData("8.8.8.8:5353", "udp://8.8.8.8:5353/")] [InlineData("2001:4860:4860::8888", "udp://[2001:4860:4860::8888]:53/")]
    [InlineData("tls://dns.google", "tls://dns.google:853/")] [InlineData("https://dns.google/dns-query", "https://dns.google/dns-query")] [InlineData("ftp://x", null)]
    public void Understands_dns_servers(string text, string? url) => Assert.Equal(url, ShareLink.ResolverUrl(text)?.AbsoluteUri);

    [Fact]
    public void A_key_for_ssh_comes_back_as_it_was()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        using var ec = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        foreach (var pem in (string[])[rsa.ExportRSAPrivateKeyPem(), rsa.ExportPkcs8PrivateKeyPem(), ec.ExportECPrivateKeyPem()])
        {
            var s = new Server { Protocol = ProxyProtocol.Dnstt, Network = "dnstt", Address = "t.example.com", Port = 53, Name = "k", Mode = "ssh", User = "me", PublicKey = Hex, PrivateKey = pem };
            Assert.Equal(pem.ReplaceLineEndings("").Trim(), One(ShareLink.ToLink(s)).PrivateKey.ReplaceLineEndings("").Trim());
        }
    }

    // ---- With the real programs ----

    /// <summary>A page of 50,000 bytes, whatever address was asked for.</summary>
    static TcpListener Web(int port)
    {
        var web = new TcpListener(IPAddress.Loopback, port);
        web.Start();
        async Task Answer(TcpClient c)
        {
            using var _ = c;
            var stream = c.GetStream();
            for (var text = ""; !text.Contains("\r\n\r\n");) { var b = new byte[4096]; var n = await stream.ReadAsync(b); if (n == 0) return; text += Encoding.ASCII.GetString(b, 0, n); }
            await stream.WriteAsync((byte[])[.. "HTTP/1.1 200 OK\r\nContent-Length: 50000\r\nConnection: close\r\n\r\n"u8, .. new byte[50_000]]);
        }
        _ = Task.Run(async () => { try { while (true) _ = Answer(await web.AcceptTcpClientAsync()); } catch (Exception e) when (e is SocketException or ObjectDisposedException) { } });
        return web;
    }

    static async Task<int> SizeAsync(int proxy, string url)
    {
        using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", proxy) }) { Timeout = TimeSpan.FromSeconds(30) };
        return (await http.GetByteArrayAsync(url)).Length;
    }

    [Fact]
    public async Task Traffic_flows_through_wireguard_with_noise()
    {
        var ports = CoreProcess.FreePorts(7);
        using var web = Web(ports[0]);
        async Task<(string Own, string Peer)> Keys()
        {
            var lines = (await RunAsync(Xray, ["wg"])).Split('\n').Select(l => l.Split(": ")).Where(l => l.Length == 2).Select(l => l[1].Trim()).ToArray();
            return (lines[0], lines[1]);
        }
        var (server, client) = (await Keys(), await Keys());
        // Everything that arrives goes to the page of this test.
        var config = $$$"""
            {"log":{"loglevel":"warning"},"inbounds":[{"listen":"127.0.0.1","port":{{{ports[1]}}},"protocol":"wireguard","settings":{"secretKey":"{{{server.Own}}}","mtu":1280,"peers":[{"publicKey":"{{{client.Peer}}}","allowedIPs":["0.0.0.0/0"]}]}},
            {"listen":"127.0.0.1","port":{{{ports[2]}}},"protocol":"socks"}],"outbounds":[{"protocol":"freedom","settings":{"redirect":"127.0.0.1:{{{ports[0]}}}","firewall":[{"action":"allow"}]}}]}
            """;
        await using var far = await CoreProcess.StartAsync(Dir, new(config, Engine.Xray), ports[2]);
        var s = One($"wireguard://{Uri.EscapeDataString(client.Own)}@127.0.0.1:{ports[1]}?publickey={Uri.EscapeDataString(server.Peer)}&ifp=3");
        var settings = new AppSettings { SocksPort = ports[3], HttpPort = ports[4], DirectCountry = "" };
        await using (await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(s, settings, ports[5]), ports[4]))
            Assert.Equal(50_000, await SizeAsync(ports[4], "http://93.184.216.34/"));
        int? ms = null;
        await new LatencyTester(Dir).TestAsync([s with { Address = "localhost" }, s with { Id = "x", PublicKey = Peer }], "http://93.184.216.34/", (who, n) => { if (who.Id == s.Id) ms = n; else Assert.Null(n); });
        Assert.NotNull(ms);
        // The search passes over what does not answer.
        var found = await Warp.FindAsync(new(Dir), s, "http://93.184.216.34/", null, [s with { PublicKey = Peer }, s with { Id = "good" }]);
        Assert.True(found is { Server.Id: "good", Delay: > 0 });
        Assert.Null(await Warp.FindAsync(new(Dir), s, "http://93.184.216.34/", null, [s with { PublicKey = Peer }]));
        Assert.Equal("127.0.0.1", (await Tunnel.LocateAsync(s with { Address = "localhost" })).Address);
    }

    [Fact]
    public async Task Reaches_a_server_through_warp()
    {
        var ports = CoreProcess.FreePorts(10);
        using var web = Web(ports[0]);
        async Task<(string Own, string Peer)> Keys()
        {
            var lines = (await RunAsync(Xray, ["wg"])).Split('\n').Select(l => l.Split(": ")).Where(l => l.Length == 2).Select(l => l[1].Trim()).ToArray();
            return (lines[0], lines[1]);
        }
        var (server, client) = (await Keys(), await Keys());
        const string id = "b831381d-6324-4d53-ad4f-8cda48b30811", allow = "\"firewall\":[{\"action\":\"allow\"}]";
        // WARP leads everything to the server of the config, and that to the page of this test.
        await using var warp = await CoreProcess.StartAsync(Dir, new($$$"""
            {"inbounds":[{"listen":"127.0.0.1","port":{{{ports[1]}}},"protocol":"wireguard","settings":{"secretKey":"{{{server.Own}}}","mtu":1280,"peers":[{"publicKey":"{{{client.Peer}}}","allowedIPs":["0.0.0.0/0"]}]}},
            {"listen":"127.0.0.1","port":{{{ports[2]}}},"protocol":"socks"}],"outbounds":[{"protocol":"freedom","settings":{"redirect":"127.0.0.1:{{{ports[3]}}}",{{{allow}}}}}]}
            """, Engine.Xray), ports[2]);
        await using var far = await CoreProcess.StartAsync(Dir, new($$$"""
            {"inbounds":[{"listen":"127.0.0.1","port":{{{ports[3]}}},"protocol":"vless","settings":{"clients":[{"id":"{{{id}}}"}],"decryption":"none"}}],"outbounds":[{"protocol":"freedom","settings":{"redirect":"127.0.0.1:{{{ports[0]}}}",{{{allow}}}}}]}
            """, Engine.Xray), ports[3]);
        var carrier = One($"wireguard://{Uri.EscapeDataString(client.Own)}@127.0.0.1:{ports[1]}?publickey={Uri.EscapeDataString(server.Peer)}");
        var config = One($"vless://{id}@192.0.2.7:443?encryption=none&type=tcp#far"); // an address that only WARP can reach
        var settings = new AppSettings { SocksPort = ports[6], HttpPort = ports[7], DirectCountry = "" };
        await using (await CoreProcess.StartAsync(Dir, ConfigBuilder.BuildCarrier(carrier, ports[4], ports[5], null), ports[5]))
        await using (await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(config, settings, ports[8], inside: ports[4]), ports[7]))
            Assert.Equal(50_000, await SizeAsync(ports[7], "http://93.184.216.34/"));
        foreach (var s in (Server[])[carrier, One($"dnstt://t.example.com?pubkey={Hex}"), config with { Network = "kcp" }])
        {
            Assert.False(ConfigBuilder.CanGoInside(s));
            Assert.Throws<NotSupportedException>(() => ConfigBuilder.Build(s, settings, ports[8], inside: ports[4]));
        }
    }

    [Fact]
    public async Task Makes_a_free_warp_account_and_finds_an_address()
    {
        var port = CoreProcess.FreePorts(1)[0];
        using var web = new HttpListener();
        web.Prefixes.Add($"http://127.0.0.1:{port}/");
        web.Start();
        var before = Warp.Address;
        Warp.Address = $"http://127.0.0.1:{port}/v0";
        try
        {
            async Task<JsonNode> Answer(int status, string text)
            {
                var c = await web.GetContextAsync();
                Assert.Equal(("POST", "/v0/reg"), (c.Request.HttpMethod, c.Request.Url!.AbsolutePath));
                var asked = JsonNode.Parse(await new StreamReader(c.Request.InputStream).ReadToEndAsync())!;
                c.Response.StatusCode = status;
                c.Response.OutputStream.Write(Encoding.UTF8.GetBytes(text));
                c.Response.Close();
                return asked;
            }
            foreach (var (status, text) in ((int, string)[])[(429, ""), (200, "<html>"), (200, "{}"), (200, """{"config":{"peers":[]}}""")])
            {
                var serve = Answer(status, text);
                await Assert.ThrowsAsync<HttpRequestException>(() => Warp.CreateAsync(Dir, null));
                await serve;
            }
            var good = Answer(200, """{"config":{"client_id":"AQID","peers":[{"public_key":"KEY","endpoint":{"host":"engage.cloudflareclient.com:2408"}}],"interface":{"addresses":{"v4":"172.16.0.2","v6":"2606:4700::5"}}}}""".Replace("KEY", ShareLink.WarpKey));
            var s = Again(await Warp.CreateAsync(Dir, null));
            var sent = await good;
            Assert.True(s is { IsWarp: true, Address: "engage.cloudflareclient.com", Port: 2408, Reserved: "1,2,3", LocalAddress: "172.16.0.2, 2606:4700::5", Name: "WARP" });
            Assert.DoesNotContain(s.Secret, sent.ToJsonString()); // the private key stays here
            Assert.Equal(32, Convert.FromBase64String(sent["key"]!.ToString()).Length);
            Assert.True(DateTime.TryParse(sent["tos"]!.ToString(), out _));
            var places = Warp.Places(s);
            Assert.True(places.Count == 16 && places.Select(p => (p.Address, p.Port)).Distinct().Count() > 12 && places.All(p => p.Secret == s.Secret && IPAddress.TryParse(p.Address, out _)));
        }
        finally { Warp.Address = before; }
    }

    static (string Own, string Open) CurveKeys()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        return (Convert.ToBase64String(key.ExportECPrivateKey()), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public async Task Makes_an_account_for_warp_over_http_directly_or_through_the_database()
    {
        var port = CoreProcess.FreePorts(1)[0];
        using var web = new HttpListener();
        web.Prefixes.Add($"http://127.0.0.1:{port}/");
        web.Start();
        var before = (Warp.Address, UsageCount.Address);
        (Warp.Address, UsageCount.Address) = ($"http://127.0.0.1:{port}/v0", $"http://127.0.0.1:{port}");
        var server = CurveKeys().Open;
        var config = new JsonObject
        {
            ["peers"] = new JsonArray(new JsonObject { ["public_key"] = $"-----BEGIN PUBLIC KEY-----\n{server[..64]}\n{server[64..]}\n-----END PUBLIC KEY-----\n" }),
            ["interface"] = new JsonObject { ["addresses"] = new JsonObject { ["v4"] = "172.16.0.2", ["v6"] = "2606:4700::5" } },
        }.ToJsonString();
        List<string> asked = [];
        var blocked = false;
        _ = Task.Run(async () =>
        {
            while (web.IsListening)
                try
                {
                    var c = await web.GetContextAsync();
                    var path = c.Request.HttpMethod + " " + c.Request.Url!.AbsolutePath;
                    var body = JsonNode.Parse(await new StreamReader(c.Request.InputStream).ReadToEndAsync())!;
                    lock (asked) asked.Add($"{path} {body["key"]} {c.Request.Headers["Authorization"]}");
                    c.Response.StatusCode = blocked && path.Contains("/v0") ? 503 : 200;
                    var answer = path switch { "POST /v0/reg" => """{"id":"t.1","token":"secret"}""", "PATCH /v0/reg/t.1" => $$"""{"config":{{config}}}""", _ => $$"""{"state":"ok","config":{{config}}}""" };
                    c.Response.OutputStream.Write(Encoding.UTF8.GetBytes(answer));
                    c.Response.Close();
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
        });
        try
        {
            async Task<Server> MakeAsync(bool direct)
            {
                asked.Clear();
                var s = Again(await Warp.CreateForHttpAsync(null, direct));
                Assert.True(s is { Protocol: ProxyProtocol.Masque, IsWarp: true, IsSupported: true, Port: 443, Sni: "www.cloudflare.com", LocalAddress: "172.16.0.2, 2606:4700::5" } && s.PublicKey == server);
                Assert.All(asked, a => Assert.DoesNotContain(s.Secret, a)); // the private key stays here
                return s;
            }
            await MakeAsync(true);
            Assert.True(asked.Count == 2 && asked[0].StartsWith("POST /v0/reg ") && asked[1].StartsWith("PATCH /v0/reg/t.1 MFkw") && asked[1].EndsWith("Bearer secret"));
            await MakeAsync(false);
            Assert.StartsWith("POST /rest/v1/rpc/warp_account MFkw", Assert.Single(asked));
            blocked = true;
            await MakeAsync(true);
            Assert.Equal(2, asked.Count);
            config = "{}";
            await Assert.ThrowsAsync<HttpRequestException>(() => Warp.CreateForHttpAsync(null, true));
        }
        finally { (Warp.Address, UsageCount.Address) = before; }
    }

    [Fact]
    public async Task Runs_warp_over_http_and_tries_every_name()
    {
        var (own, open) = (CurveKeys().Own, CurveKeys().Open);
        var s = Again(One($"masque://{Uri.EscapeDataString(own)}@127.0.0.1:9?publickey={Uri.EscapeDataString(open)}&address=172.16.0.2&sni=a.example.com#W"));
        Assert.True(s is { Sni: "a.example.com", Port: 9, Name: "W" });
        Assert.Empty(ShareLink.ParseMany($"masque://{Uri.EscapeDataString(open)}@127.0.0.1:9?publickey={Uri.EscapeDataString(open)}&address=172.16.0.2"));
        var before = Process.GetProcessesByName("masque").Length;
        List<string> said = [];
        var ports = CoreProcess.FreePorts(3);
        await using (await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(s, new() { SocksPort = ports[0], HttpPort = ports[1] }, ports[2]), ports[1], l => { lock (said) said.Add(l); }))
        {
            Assert.Equal(before + 1, Process.GetProcessesByName("masque").Length);
            for (var i = 0; i < 40 && !said.ToArray().Any(l => l.Contains("refused")); i++) await Task.Delay(100);
            Assert.Contains(said, l => l.StartsWith("masque: ") && l.Contains("refused"));
        }
        Assert.Equal(before, Process.GetProcessesByName("masque").Length);
        Assert.Null(await Warp.FindAsync(new(Dir), s, "http://93.184.216.34/", null));
    }

    /// <summary>The key pair and the program of the other end, see tools/build-go.sh.</summary>
    static async Task<(Process Server, Server Client)> FarAsync(int dns, int to)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var program = Path.Combine(Dir, OperatingSystem.IsWindows() ? "dnstt-server.exe" : "dnstt-server");
        var (key, pub) = (Path.Combine(folder, "key"), Path.Combine(folder, "pub"));
        await RunAsync(program, ["-gen-key", "-privkey-file", key, "-pubkey-file", pub]);
        var info = new ProcessStartInfo(program) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in (string[])["-udp", $"127.0.0.1:{dns}", "-privkey-file", key, "t.example.com", $"127.0.0.1:{to}"]) info.ArgumentList.Add(a);
        return (Process.Start(info)!, One($"dnstt://t.example.com?pubkey={(await File.ReadAllTextAsync(pub)).Trim()}&resolver=127.0.0.1:{dns}"));
    }

    [Theory]
    [InlineData("socks", "")] [InlineData("socks", "me")] [InlineData("shadowsocks", "")]
    public async Task Traffic_flows_through_a_dns_tunnel(string mode, string user)
    {
        var ports = CoreProcess.FreePorts(7);
        using var web = Web(ports[0]);
        var inbound = mode == "socks" ? $$"""{"protocol":"socks","settings":{"auth":"{{(user == "" ? "noauth" : "password")}}","accounts":[{"user":"me","pass":"pw"}]}""" : """{"protocol":"shadowsocks","settings":{"method":"aes-256-gcm","password":"pw"}""";
        await using var far = await CoreProcess.StartAsync(Dir, new($$$"""{"inbounds":[{{{inbound}}},"listen":"127.0.0.1","port":{{{ports[1]}}}}],"outbounds":[{"protocol":"freedom","settings":{"redirect":"127.0.0.1:{{{ports[0]}}}","firewall":[{"action":"allow"}]}}]}""", Engine.Xray), ports[1]);
        var (server, client) = await FarAsync(ports[2], ports[1]);
        try
        {
            client = client with { Mode = mode, User = user, Secret = "pw", Method = mode == "socks" ? "" : "aes-256-gcm" };
            var settings = new AppSettings { SocksPort = ports[3], HttpPort = ports[4], DirectCountry = "" };
            var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(client, settings, ports[5]), ports[4]);
            var helper = Process.GetProcessesByName("dnstt").Length;
            Assert.Equal(50_000, await SizeAsync(ports[4], "http://93.184.216.34/"));
            await core.DisposeAsync();
            Assert.True(Process.GetProcessesByName("dnstt").Length < helper); // it does not stay behind
            int? ms = null;
            await new LatencyTester(Dir).TestAsync([client], "http://93.184.216.34/", (_, n) => ms = n);
            Assert.NotNull(ms);
        }
        finally { server.Kill(); }
    }

    [Fact]
    public async Task Says_when_the_dns_servers_cannot_be_found()
    {
        var ports = CoreProcess.FreePorts(3);
        var s = One($"dnstt://t.example.com?pubkey={Hex}&resolver=tls://nothing.invalid");
        var e = await Assert.ThrowsAsync<CoreException>(() => CoreProcess.StartAsync(Dir, ConfigBuilder.Build(s, new() { SocksPort = ports[0], HttpPort = ports[1] }, ports[2]), ports[1]));
        Assert.Contains("nothing.invalid", e.Message);
    }
}
