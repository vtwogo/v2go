using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using V2Go.Core;
using static V2Go.Core.Tests.RealCore;

namespace V2Go.Core.Tests;

public sealed class CoreTrafficTests : IDisposable
{
    const string Id = "b831381d-6324-4d53-ad4f-8cda48b30811";
    readonly HttpListener _web = new();
    readonly string _url;

    public CoreTrafficTests()
    {
        _url = $"http://127.0.0.1:{CoreProcess.FreePorts(1)[0]}/";
        _web.Prefixes.Add(_url);
        _web.Start();
        _ = Task.Run(async () =>
        {
            while (_web.IsListening)
            {
                HttpListenerContext c;
                try { c = await _web.GetContextAsync(); } catch { return; }
                c.Response.OutputStream.Write(new byte[50_000]);
                c.Response.Close();
            }
        });
    }

    public void Dispose() => _web.Close();

    static async Task<(JsonObject Inbound, Server Client)> ServerFor(string kind)
    {
        var port = CoreProcess.FreePorts(1)[0];
        var client = new Server { Address = "127.0.0.1", Port = port, Secret = Id, Protocol = ProxyProtocol.Vless, Name = kind };
        var settings = new JsonObject { ["clients"] = new JsonArray(new JsonObject { ["id"] = Id }), ["decryption"] = "none" };
        var stream = new JsonObject();
        async Task Tls()
        {
            stream["security"] = "tls";
            var cert = JsonNode.Parse(await RunAsync("tls", "cert", "-domain=localhost"))!;
            stream["tlsSettings"] = new JsonObject { ["certificates"] = new JsonArray(cert) };
        }
        switch (kind)
        {
            case "vless-tcp": break;
            case "vless-tcp-http":
                stream["tcpSettings"] = new JsonObject { ["header"] = new JsonObject { ["type"] = "http" } };
                client = client with { HeaderType = "http", Host = "h.com" };
                break;
            case "vless-ws-utls":
                stream["network"] = "ws"; stream["wsSettings"] = new JsonObject { ["path"] = "/p", ["maxEarlyData"] = 2048, ["earlyDataHeaderName"] = "Sec-WebSocket-Protocol" };
                await Tls();
                client = client with { Network = "ws", Path = "/p?ed=2048", Host = "localhost", Tls = true, Fingerprint = "chrome", AllowInsecure = true };
                break;
            case "vless-grpc-tls":
                stream["network"] = "grpc"; stream["grpcSettings"] = new JsonObject { ["serviceName"] = "svc" };
                await Tls();
                client = client with { Network = "grpc", Path = "svc", Sni = "localhost", Tls = true, AllowInsecure = true };
                break;
            case "vless-kcp":
                stream["network"] = "kcp"; stream["kcpSettings"] = new JsonObject { ["seed"] = "s", ["header"] = new JsonObject { ["type"] = "wechat-video" } };
                client = client with { Network = "kcp", Path = "s", HeaderType = "wechat-video" };
                break;
            case "vmess-ws":
                stream["network"] = "ws"; stream["wsSettings"] = new JsonObject { ["path"] = "/v" };
                settings.Remove("decryption");
                client = client with { Protocol = ProxyProtocol.Vmess, Network = "ws", Path = "/v" };
                break;
            case "trojan-tls":
                settings = new() { ["clients"] = new JsonArray(new JsonObject { ["password"] = "pw" }) };
                await Tls();
                client = client with { Protocol = ProxyProtocol.Trojan, Secret = "pw", Tls = true, Sni = "localhost", AllowInsecure = true };
                break;
            case "shadowsocks":
                settings = new() { ["method"] = "chacha20-poly1305", ["password"] = "pw", ["network"] = "tcp,udp" };
                client = client with { Protocol = ProxyProtocol.Shadowsocks, Method = "chacha20-poly1305", Secret = "pw" };
                break;
            case "hysteria2":
                settings = new(); stream["network"] = "hysteria2"; stream["hy2Settings"] = new JsonObject { ["password"] = "pw" };
                await Tls();
                client = client with { Protocol = ProxyProtocol.Hysteria2, Network = "hysteria2", Secret = "pw", Tls = true, Sni = "localhost", AllowInsecure = true };
                break;
        }
        // Go through the share link, so the whole path from pasted text to traffic is covered.
        if (!ShareLink.TryParse(ShareLink.ToLink(client), out client)) throw new Exception("link");
        return (new JsonObject { ["protocol"] = client.Protocol.ToString().ToLowerInvariant(), ["listen"] = "127.0.0.1", ["port"] = port, ["settings"] = settings, ["streamSettings"] = stream }, client);
    }

    [Fact]
    public async Task Traffic_flows_through_every_protocol_and_is_measured()
    {
        string[] kinds = ["vless-tcp", "vless-tcp-http", "vless-ws-utls", "vless-grpc-tls", "vless-kcp", "vmess-ws", "trojan-tls", "shadowsocks", "hysteria2"];
        var pairs = await Task.WhenAll(kinds.Select(ServerFor));
        var path = Path.Combine(Path.GetTempPath(), $"v2go-test-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, new JsonObject
        {
            ["log"] = new JsonObject { ["loglevel"] = "warning" },
            ["inbounds"] = new JsonArray(pairs.Select(p => (JsonNode)p.Inbound).ToArray()),
            ["outbounds"] = new JsonArray(new JsonObject { ["protocol"] = "freedom" }),
        }.ToJsonString());
        var info = new ProcessStartInfo(V2ray) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in (string[])["run", "-c", path, "-format", "json"]) info.ArgumentList.Add(a);
        using var remote = Process.Start(info)!;
        var remoteLog = new ConcurrentQueue<string?>();
        remote.OutputDataReceived += (_, e) => remoteLog.Enqueue(e.Data); remote.ErrorDataReceived += (_, e) => remoteLog.Enqueue(e.Data);
        remote.BeginOutputReadLine(); remote.BeginErrorReadLine();
        try
        {
            await Task.Delay(1500);
            Assert.False(remote.HasExited, string.Join('\n', remoteLog));

            // A dead server in the same batch must fail alone.
            var dead = pairs[0].Client with { Id = "dead", Name = "dead", Port = CoreProcess.FreePorts(1)[0] };
            var results = new ConcurrentDictionary<string, int?>();
            await new LatencyTester(Dir).TestAsync([.. pairs.Select(p => p.Client), dead], _url, (s, ms) => results[s.Name] = ms);
            Assert.Equal(["dead"], results.Where(r => r.Value is null).Select(r => r.Key));
            Assert.Equal(kinds.Length + 1, results.Count);

            // The same through another tunnel. All but those that can't must arrive, and nothing may find a way past it.
            var way = CoreProcess.FreePorts(4);
            CoreConfig Carrier() => new($$$"""{"inbounds":[{"listen":"127.0.0.1","port":{{{way[0]}}},"protocol":"socks","settings":{"udp":true}}],"outbounds":[{"protocol":"freedom","settings":{"firewall":[{"action":"allow"}]}}]}""", Engine.Xray);
            var inside = new ConcurrentDictionary<string, int?>();
            async Task InsideAsync(IEnumerable<Server> servers) { inside.Clear(); await new LatencyTester(Dir).TestAsync(servers, _url, (s, ms) => inside[s.Name] = ms, null, way[0]); }
            // Hysteria2 runs in Xray there, which takes a certificate of one's own only by its fingerprint.
            var pem = string.Join('\n', pairs[^1].Inbound["streamSettings"]!["tlsSettings"]!["certificates"]![0]!["certificate"]!.AsArray().Select(l => l!.ToString()));
            using var cert = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(pem);
            var pinned = pairs[^1].Client with { Id = "pinned", Name = "pinned", AllowInsecure = false, PinSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(cert.RawData)), SourceLink = null };
            List<Server> both = [.. pairs.Select(p => p.Client), pinned];
            await using (await CoreProcess.StartAsync(Dir, Carrier(), way[0])) await InsideAsync(both);
            Assert.Equal(["hysteria2", "vless-kcp"], inside.Where(r => r.Value is null).Select(r => r.Key).Order());
            await InsideAsync(both);
            Assert.All(inside, r => Assert.Null(r.Value));
            foreach (var client in (Server[])[pairs[0].Client, pairs[2].Client])
            {
                var settings = new AppSettings { SocksPort = way[1], HttpPort = way[2], ProxyRules = "127.0.0.1", Mux = true };
                await using var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(client, settings, way[3], inside: way[0]), way[2]);
                Assert.Null(await LatencyTester.MeasureAsync(way[2], _url, TimeSpan.FromSeconds(4)));
                await using var first = await CoreProcess.StartAsync(Dir, Carrier(), way[0]);
                using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", way[2]) });
                Assert.Equal(50_000, (await http.GetByteArrayAsync(_url)).Length);
            }

            // Full client config, once per config format. "private" is routed directly, so send loopback through the proxy explicitly to see counters move.
            foreach (var client in (Server[])[pairs[0].Client, pairs[2].Client])
            {
                var ports = CoreProcess.FreePorts(5);
                var settings = new AppSettings { SocksPort = ports[0], HttpPort = ports[1], ProxyRules = "127.0.0.1", Mux = true };
                var shared = (Http: ports[3], Socks: ports[4]);
                await using var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(client, settings, ports[2], null, shared), ports[1]);
                foreach (var proxy in (string[])[$"http://127.0.0.1:{ports[1]}", $"socks5://127.0.0.1:{ports[0]}"])
                {
                    using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy(proxy) });
                    Assert.Equal(50_000, (await http.GetByteArrayAsync(_url)).Length);
                }
                // Guests of the local network use the same server, by HTTP and by SOCKS5 on one port, but don't reach this computer's own programs.
                using (var share = new LanShare(CoreProcess.FreePorts(1)[0], shared.Http, shared.Socks))
                    foreach (var proxy in (string[])[$"http://127.0.0.1:{share.Port}", $"socks5://127.0.0.1:{share.Port}"])
                    {
                        using var guest = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy(proxy) }) { Timeout = TimeSpan.FromSeconds(10) };
                        var refused = await Record.ExceptionAsync(async () => { using var r = await guest.GetAsync(_url); r.EnsureSuccessStatusCode(); });
                        Assert.True(refused is HttpRequestException or TaskCanceledException, $"{proxy} reached a local program");
                        Assert.Equal(1, share.Devices);
                    }
                using var stats = new StatsClient(ports[2], ConfigBuilder.EngineFor(client));
                var (up, down) = await stats.GetProxyTrafficAsync();
                Assert.True(up > 0 && down > 100_000, $"up={up} down={down}");
            }
        }
        finally { remote.Kill(); File.Delete(path); }
    }

    [Fact]
    public async Task Utls_works_with_a_trusted_certificate()
    {
        foreach (var fingerprint in (string[])["chrome", "firefox", "safari", "ios", "edge", "android", "random"])
        {
            var ports = CoreProcess.FreePorts(3);
            var cert = JsonNode.Parse(await RunAsync("tls", "cert", "-domain=localhost"))!;
            var remote = new JsonObject
            {
                ["inbounds"] = new JsonArray(new JsonObject
                {
                    ["protocol"] = "vless", ["listen"] = "127.0.0.1", ["port"] = ports[0],
                    ["settings"] = new JsonObject { ["clients"] = new JsonArray(new JsonObject { ["id"] = Id }), ["decryption"] = "none" },
                    ["streamSettings"] = new JsonObject
                    {
                        ["network"] = "ws", ["wsSettings"] = new JsonObject { ["path"] = "/p" },
                        ["security"] = "tls", ["tlsSettings"] = new JsonObject { ["certificates"] = new JsonArray(cert.DeepClone()) },
                    },
                }),
                ["outbounds"] = new JsonArray(new JsonObject { ["protocol"] = "freedom" }),
            };
            var client = new Server { Address = "127.0.0.1", Port = ports[0], Secret = Id, Protocol = ProxyProtocol.Vless, Network = "ws", Path = "/p", Host = "localhost", Tls = true, Fingerprint = fingerprint };
            var config = ConfigBuilder.BuildForLatency([(client, ports[1])]);
            // Trust the throwaway certificate the way a real one is trusted through the system store.
            var root = JsonNode.Parse(config.Json)!;
            var pem = string.Join('\n', cert["certificate"]!.AsArray().Select(l => l!.ToString()));
            var security = root["outbounds"]![0]!["streamSettings"]!["securitySettings"]!;
            Assert.NotNull(security["imitate"]);
            security["tlsConfig"]!["certificate"] = new JsonArray(new JsonObject { ["usage"] = "AUTHORITY_VERIFY", ["Certificate"] = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(pem)) });

            await using var server = await CoreProcess.StartAsync(Dir, new(remote.ToJsonString(), Engine.V2rayV4), ports[0]);
            var log = new ConcurrentQueue<string>();
            await using var core = await CoreProcess.StartAsync(Dir, config with { Json = root.ToJsonString() }, ports[1], log.Enqueue);
            using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", ports[1]) });
            using var response = await http.GetAsync(_url);
            Assert.True(response.IsSuccessStatusCode, fingerprint + "\n" + string.Join('\n', log));
        }
    }

    /// <summary>A real REALITY server that borrows its identity from a local TLS 1.3 site, so nothing leaves the machine.</summary>
    [Fact]
    public async Task Reality_vision_and_xhttp_work_and_are_measured()
    {
        var ports = CoreProcess.FreePorts(8);
        var keys = (await RunAsync(Xray, ["x25519"])).Split('\n').Select(l => l.Split(':', 2)).Where(l => l.Length == 2).ToDictionary(l => l[0].Trim(), l => l[1].Trim());
        var privateKey = keys.First(k => k.Key.StartsWith("Private")).Value;
        var publicKey = keys.First(k => k.Key.StartsWith("Password") || k.Key.StartsWith("Public")).Value;
        var enc = (await RunAsync(Xray, ["vlessenc"])).Split('\n').Where(l => l.Contains("cryption\"")).Select(l => l.Split('"')[3]).ToArray();

        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=site.test", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var san = new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder(); san.AddDnsName("site.test"); request.CertificateExtensions.Add(san.Build());
        using var cert = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(30));
        JsonArray Lines(string pem) => new(pem.Split('\n').Select(l => (JsonNode)l).ToArray());

        JsonObject Inbound(int port, string network, string flow, string decryption = "none", bool reality = true)
        {
            var stream = new JsonObject { ["network"] = network };
            if (network == "xhttp") stream["xhttpSettings"] = new JsonObject { ["path"] = "/x" };
            if (network == "grpc") stream["grpcSettings"] = new JsonObject { ["serviceName"] = "g" };
            if (reality)
            {
                stream["security"] = "reality";
                stream["realitySettings"] = new JsonObject { ["target"] = $"127.0.0.1:{ports[0]}", ["serverNames"] = new JsonArray("site.test"), ["privateKey"] = privateKey, ["shortIds"] = new JsonArray("0123abcd") };
            }
            return new() { ["protocol"] = "vless", ["listen"] = "127.0.0.1", ["port"] = port, ["settings"] = new JsonObject { ["clients"] = new JsonArray(new JsonObject { ["id"] = Id, ["flow"] = flow }), ["decryption"] = decryption }, ["streamSettings"] = stream };
        }
        var remote = new JsonObject
        {
            ["log"] = new JsonObject { ["loglevel"] = "warning" },
            ["inbounds"] = new JsonArray(
                new JsonObject
                {
                    ["protocol"] = "vless", ["listen"] = "127.0.0.1", ["port"] = ports[0],
                    ["settings"] = new JsonObject { ["clients"] = new JsonArray(new JsonObject { ["id"] = Id }), ["decryption"] = "none" },
                    ["streamSettings"] = new JsonObject
                    {
                        ["security"] = "tls",
                        ["tlsSettings"] = new JsonObject
                        {
                            ["alpn"] = new JsonArray("h2", "http/1.1"),
                            ["certificates"] = new JsonArray(new JsonObject { ["certificate"] = Lines(cert.ExportCertificatePem()), ["key"] = Lines(rsa.ExportPkcs8PrivateKeyPem()) }),
                        },
                    },
                },
                Inbound(ports[1], "tcp", "xtls-rprx-vision"), Inbound(ports[2], "xhttp", ""), Inbound(ports[3], "grpc", ""), Inbound(ports[4], "tcp", "", enc[0], false)),
            ["outbounds"] = new JsonArray(new JsonObject { ["protocol"] = "freedom", ["settings"] = new JsonObject { ["finalRules"] = new JsonArray(new JsonObject { ["action"] = "allow" }) } }),
        };
        var log = new ConcurrentQueue<string>();
        await using var server = await CoreProcess.StartAsync(Dir, new(remote.ToJsonString(), Engine.Xray), ports[1], log.Enqueue);

        var real = $"security=reality&pbk={publicKey}&sid=0123abcd&sni=site.test&fp=chrome&spx=%2F";
        var clients = ShareLink.ParseMany($"""
            vless://{Id}@127.0.0.1:{ports[1]}?{real}&flow=xtls-rprx-vision&type=tcp#vision
            vless://{Id}@127.0.0.1:{ports[2]}?{real}&type=xhttp&path=%2Fx&mode=auto#xhttp
            vless://{Id}@127.0.0.1:{ports[3]}?{real}&type=grpc&serviceName=g#grpc
            vless://{Id}@127.0.0.1:{ports[4]}?encryption={enc[1]}&type=tcp#encryption
            vless://{Id}@127.0.0.1:{ports[1]}?{real.Replace("0123abcd", "ffff")}&flow=xtls-rprx-vision&type=tcp#wrong-short-id
            """);
        Assert.Equal(5, clients.Count);
        var results = new ConcurrentDictionary<string, int?>();
        await new LatencyTester(Dir).TestAsync(clients, _url, (s, ms) => results[s.Name] = ms);
        Assert.True(results.Where(r => r.Value is null).Select(r => r.Key).SequenceEqual(["wrong-short-id"]), string.Join(", ", results) + "\n" + string.Join('\n', log));

        var settings = new AppSettings { SocksPort = ports[5], HttpPort = ports[6], ProxyRules = "127.0.0.1", Mux = true, DirectCountry = "ir" };
        await using var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(clients[0], settings, ports[7]), ports[6]);
        using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", ports[6]) });
        Assert.Equal(50_000, (await http.GetByteArrayAsync(_url)).Length);
        using var stats = new StatsClient(ports[7], Engine.Xray);
        var (up, down) = await stats.GetProxyTrafficAsync();
        Assert.True(up > 0 && down > 50_000, $"up={up} down={down}");
    }

    /// <summary>A real obfuscated Hysteria2 server with a certificate nobody trusts, reached both through Xray and through our relay.</summary>
    [Fact]
    public async Task Hysteria2_obfs_works_and_is_measured()
    {
        var ports = CoreProcess.FreePorts(2);
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=site.test", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var san = new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder(); san.AddDnsName("site.test"); request.CertificateExtensions.Add(san.Build());
        using var cert = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(30));
        JsonArray Lines(string pem) => new(pem.Split('\n').Select(l => (JsonNode)l).ToArray());
        var remote = new JsonObject
        {
            ["log"] = new JsonObject { ["loglevel"] = "info" },
            ["inbounds"] = new JsonArray(
                new JsonObject
                {
                    ["protocol"] = "hysteria", ["listen"] = "127.0.0.1", ["port"] = ports[0], ["settings"] = new JsonObject { ["version"] = 2 },
                    ["streamSettings"] = new JsonObject
                    {
                        ["network"] = "hysteria", ["hysteriaSettings"] = new JsonObject { ["version"] = 2, ["auth"] = "pw" }, ["security"] = "tls",
                        ["tlsSettings"] = new JsonObject { ["alpn"] = new JsonArray("h3"), ["certificates"] = new JsonArray(new JsonObject { ["certificate"] = Lines(cert.ExportCertificatePem()), ["key"] = Lines(rsa.ExportPkcs8PrivateKeyPem()) }) },
                        ["finalmask"] = new JsonObject { ["udp"] = new JsonArray(new JsonObject { ["type"] = "salamander", ["settings"] = new JsonObject { ["password"] = "ob fs" } }) },
                    },
                },
                new JsonObject { ["protocol"] = "http", ["listen"] = "127.0.0.1", ["port"] = ports[1] }), // only shows that the server is up
            ["outbounds"] = new JsonArray(new JsonObject { ["protocol"] = "freedom", ["settings"] = new JsonObject { ["finalRules"] = new JsonArray(new JsonObject { ["action"] = "allow" }) } }),
        };
        var log = new ConcurrentQueue<string>();
        await using var server = await CoreProcess.StartAsync(Dir, new(remote.ToJsonString(), Engine.Xray), ports[1], log.Enqueue);

        var pin = Convert.ToHexString(cert.GetCertHash(System.Security.Cryptography.HashAlgorithmName.SHA256));
        var good = $"hysteria2://pw@127.0.0.1:{ports[0]}?sni=site.test&obfs=salamander&obfs-password=ob%20fs";
        var clients = ShareLink.ParseMany($"""
            {good}&pinSHA256={pin}#pinned
            {good.Replace("127.0.0.1", "localhost")}&insecure=1#insecure
            {good}#untrusted
            {good}&insecure=1&pinSHA256={new string('a', 64)}#wrong-pin
            {good.Replace("ob%20fs", "wrong")}&insecure=1#wrong-obfs
            {good.Replace("&obfs=salamander", "")}&insecure=1#no-obfs
            """);
        Assert.Equal(6, clients.Count);
        var results = new ConcurrentDictionary<string, int?>();
        await new LatencyTester(Dir).TestAsync(clients, _url, (s, ms) => results[s.Name] = ms);
        Assert.True(results.Where(r => r.Value is not null).Select(r => r.Key).Order().SequenceEqual(["insecure", "pinned"]), string.Join(", ", results) + "\n" + string.Join('\n', log));

        await Task.WhenAll(clients[..2].Select(async client =>
        {
            var local = CoreProcess.FreePorts(3);
            var settings = new AppSettings { SocksPort = local[0], HttpPort = local[1], ProxyRules = "127.0.0.1", Mux = true, DirectCountry = "ir" };
            var coreLog = new ConcurrentQueue<string>();
            await using var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(client, settings, local[2]), local[1], coreLog.Enqueue);
            using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", local[1]), MaxConnectionsPerServer = 60 }) { Timeout = TimeSpan.FromSeconds(20) };
            var clock = Stopwatch.StartNew();
            try
            {
                var all = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => http.GetByteArrayAsync(_url)));
                Assert.All(all, b => Assert.Equal(50_000, b.Length));
            }
            catch (Exception e) { throw new Exception($"{client.Name} after {clock.ElapsedMilliseconds} ms: {e.Message}\n" + string.Join('\n', coreLog.TakeLast(12)) + "\nSERVER\n" + string.Join('\n', log.TakeLast(12))); }
            using var stats = new StatsClient(local[2], ConfigBuilder.EngineFor(client));
            var (up, down) = await stats.GetProxyTrafficAsync();
            Assert.True(up > 0 && down > 10_000_000, $"{client.Name}: up={up} down={down}");
        }));
    }

    /// <summary>The server is dead, so nothing gets out through it; the core's log says which way each site was sent.</summary>
    [Theory]
    [InlineData("ir", "v2go-test.ir", true)] [InlineData("ir", "digikala.com", true)] [InlineData("ir", "v2go-test.de", false)]
    [InlineData("gb", "v2go-test.co.uk", true)] [InlineData("gb", "v2go-test.ir", false)] [InlineData("de", "v2go-test.de", true)] [InlineData("", "v2go-test.ir", false)]
    public async Task Sites_of_the_chosen_country_skip_the_server(string country, string site, bool direct)
    {
        foreach (var server in (Server[])[Samples.All[0], Samples.All.First(s => s.Reality)])
        {
            var ports = CoreProcess.FreePorts(4);
            var log = new ConcurrentQueue<string>();
            var settings = new AppSettings { SocksPort = ports[0], HttpPort = ports[1], DirectCountry = country, Dns = "127.0.0.1" };
            await using var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(server with { Address = "127.0.0.1", Port = ports[3] }, settings, ports[2]), ports[1], log.Enqueue);
            using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", ports[1]) }) { Timeout = TimeSpan.FromSeconds(25) };
            var request = http.GetAsync($"http://{site}/", HttpCompletionOption.ResponseHeadersRead);
            string? line = null;
            for (var i = 0; i < 100 && line is null; i++) { await Task.Delay(200); line = log.FirstOrDefault(l => l.Contains(site) && l.Contains("accepted") ); }
            Assert.True(line is not null && line.Contains("direct") == direct && line.Contains("proxy") != direct, $"{server.Name}: {line}\n" + string.Join('\n', log));
            http.CancelPendingRequests();
            try { (await request).Dispose(); } catch { } // fails or not: only the route matters
        }
    }

    [Fact]
    public async Task Bad_config_reports_the_core_error()
    {
        var e = await Assert.ThrowsAsync<CoreException>(() => CoreProcess.StartAsync(Dir, new("""{"outbounds":[{"protocol":"nope"}]}""", Engine.V2rayV5), 1));
        Assert.Contains("nope", e.Message);
    }

    [Fact]
    public async Task Crash_is_reported_but_a_normal_stop_is_not()
    {
        foreach (var kill in (bool[])[true, false])
        {
            var ports = CoreProcess.FreePorts(3);
            Process? process = null;
            var crashed = new TaskCompletionSource();
            var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(Samples.All[0], new() { SocksPort = ports[0], HttpPort = ports[1] }, ports[2]), ports[1], null, p => process = p);
            core.Crashed += _ => crashed.TrySetResult();
            if (kill) { process!.Kill(); await crashed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
            await core.DisposeAsync();
            if (!kill) { await Task.Delay(200); Assert.False(crashed.Task.IsCompleted); }
        }
    }
}
