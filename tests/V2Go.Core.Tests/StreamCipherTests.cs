using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using static V2Go.Core.Tests.RealCore;

namespace V2Go.Core.Tests;

public class StreamCipherTests
{
    /// <summary>The results come from OpenSSL: 10000 bytes, password "pw", every byte of the IV 255.</summary>
    [Theory]
    [InlineData("aes-128-cfb", "a07fd0c5365e4c15d67553666d0c9d1b2c2ba821a0fa126a7aa1441ccb415654")]
    [InlineData("aes-192-cfb", "6db862ad9d50154148fb09c52993f11f2fb797cde70f24c0b3471f97682c8b78")]
    [InlineData("aes-256-cfb", "78030d27b2aff7bc86046d6b56f5b2211fd026d9b808327bc13959ebb64b6c77")]
    [InlineData("aes-128-ctr", "84b94768b5c139f779d8cc1985b1999fd3224eee860225dfd37a05b53ab577ce")]
    [InlineData("aes-192-ctr", "5c88993d52587e10fe2c36542729b4e66fccfcff4e0d755ae31393830f237cdc")]
    [InlineData("aes-256-ctr", "5ad65067fdc0318539cafec66026814da177fa4628dde2c7ed2086f4da3eb868")]
    [InlineData("chacha20-ietf", "14b66b96e0ac74d002c568dbe28bb4d4f960a8adc4c54cf244d3447ff1e96d7d")]
    [InlineData("chacha20", "4083961aaed10cd2b59b48651d17c011ddcade58d8374bc637c715a07c8e0093")]
    [InlineData("rc4-md5", "dc31991ea4e79821e52f4d2a746b2c667987d174a21d84c6cbddf3270cb70cc0")]
    public void Old_ciphers_match_openssl(string method, string expected)
    {
        var plain = Enumerable.Range(0, 10000).Select(i => (byte)(i * 7)).ToArray();
        var iv = Enumerable.Repeat((byte)255, StreamCipher.IvLength(method)).ToArray();
        var key = StreamCipher.Key(method, "pw");
        int[] parts = [1, 15, 16, 3, 13, 40, 4096, 5, 5000, 64, 747];
        void Run(byte[] data, bool encrypt, bool whole)
        {
            using var c = new StreamCipher(method, key, iv, encrypt);
            if (whole) { c.Apply(data); return; }
            var at = 0;
            foreach (var n in parts) { c.Apply(data.AsSpan(at, n)); at += n; }
            Assert.Equal(data.Length, at);
        }
        foreach (var whole in (bool[])[true, false])
        {
            var data = plain.ToArray();
            Run(data, true, whole);
            Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(data)));
            Run(data, false, !whole);
            Assert.Equal(plain, data);
        }
    }

    [Fact]
    public void Shadowsocks_ciphers_find_a_way_to_run()
    {
        static Server One(string method)
        {
            var user = Convert.ToBase64String(Encoding.UTF8.GetBytes(method + ":pw"));
            Assert.True(ShareLink.TryParse($"ss://{user}@ex.com:8388#n", out var s));
            Assert.True(ShareLink.TryParse(ShareLink.ToLink(s with { SourceLink = null }), out var again));
            Assert.Equal(s.Method, again.Method);
            return s;
        }
        foreach (var method in (string[])["xchacha20-ietf-poly1305", "XChaCha20-Poly1305", "2022-blake3-chacha20-poly1305"])
        {
            var s = One(method);
            Assert.Equal((true, Engine.Xray), (s.IsSupported, ConfigBuilder.EngineFor(s)));
            Assert.Empty(ConfigBuilder.Build(s, new(), 1).Relays);
        }
        foreach (var method in StreamCipher.Methods)
        {
            var config = ConfigBuilder.Build(One(method.ToUpperInvariant()), new() { Mux = true }, 1, new("card0", IPAddress.Parse("203.0.113.5")));
            var relay = Assert.Single(config.Relays);
            Assert.Equal(("203.0.113.5", 8388, "pw", "card0", method), (relay.Host, relay.Port, relay.Password, relay.Interface, relay.Method));
            Assert.DoesNotContain("203.0.113.5", config.Json); // the core only knows the relay, and must not look for it on the network card
            Assert.DoesNotContain("mux", config.Json);
            Assert.Equal(1, config.Json.Split("card0").Length - 1);
        }
        foreach (var method in (string[])["aes-192-gcm", "bf-cfb", "salsa20"]) Assert.Equal(UnsupportedFeature.ShadowsocksMethod, One(method).Unsupported);
    }

    /// <summary>A small Shadowsocks server: it answers web requests itself and sends packets back.</summary>
    sealed class Remote : IDisposable
    {
        readonly TcpListener _tcp = new(IPAddress.Loopback, CoreProcess.FreePorts(1)[0]);
        readonly UdpClient _udp;
        public readonly ConcurrentQueue<string> Seen = new();
        public int Port => ((IPEndPoint)_tcp.LocalEndpoint).Port;

        public Remote(string method, string password)
        {
            var key = StreamCipher.Key(method, password);
            var size = StreamCipher.IvLength(method);
            _tcp.Start();
            _udp = new(new IPEndPoint(IPAddress.Loopback, Port));
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var c = await _tcp.AcceptTcpClientAsync();
                    var s = c.GetStream();
                    var iv = new byte[size];
                    await s.ReadExactlyAsync(iv);
                    using var from = new StreamCipher(method, key, iv, false);
                    var text = "";
                    var b = new byte[4096];
                    while (!text.Contains("\r\n\r\n")) { var n = await s.ReadAsync(b); if (n == 0) break; from.Apply(b.AsSpan(0, n)); text += Encoding.Latin1.GetString(b, 0, n); }
                    Seen.Enqueue(text);
                    RandomNumberGenerator.Fill(iv);
                    using var to = new StreamCipher(method, key, iv, true);
                    var answer = (byte[])[.. "HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 300000\r\n\r\n"u8, .. new byte[300_000]];
                    to.Apply(answer);
                    await s.WriteAsync((byte[])[.. iv, .. answer]);
                }
            });
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    var got = await _udp.ReceiveAsync();
                    using var c = new StreamCipher(method, key, got.Buffer.AsSpan(0, size), false);
                    var plain = got.Buffer[size..];
                    c.Apply(plain);
                    var iv = RandomNumberGenerator.GetBytes(size);
                    using var back = new StreamCipher(method, key, iv, true);
                    back.Apply(plain);
                    await _udp.SendAsync((byte[])[.. iv, .. plain], got.RemoteEndPoint);
                }
            });
        }

        public void Dispose() { _tcp.Stop(); _udp.Dispose(); }
    }

    [Fact]
    public async Task Traffic_flows_through_the_old_ciphers()
    {
        foreach (var method in (string[])["aes-256-cfb", "aes-128-ctr", "chacha20-ietf", "rc4-md5"])
        {
            using var remote = new Remote(method, "pw");
            var server = new Server { Protocol = ProxyProtocol.Shadowsocks, Address = "127.0.0.1", Port = remote.Port, Method = method, Secret = "pw" };
            var results = new ConcurrentDictionary<string, int?>();
            await new LatencyTester(Dir).TestAsync([server with { Id = "a", Name = "good" }, server with { Id = "b", Name = "dead", Port = CoreProcess.FreePorts(1)[0] }], "http://web.example/", (s, ms) => results[s.Name] = ms);
            Assert.NotNull(results["good"]);
            Assert.Null(results["dead"]);

            var ports = CoreProcess.FreePorts(3);
            await using var core = await CoreProcess.StartAsync(Dir, ConfigBuilder.Build(server, new() { SocksPort = ports[0], HttpPort = ports[1], DirectCountry = "", Mux = true }, ports[2]), ports[1]);
            using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", ports[1]) });
            Assert.Equal(300_000, (await http.GetByteArrayAsync("http://web.example/")).Length);
            Assert.All(remote.Seen, t => Assert.StartsWith("\u0003\u000bweb.example\0PGET / HTTP/1.1", t));

            // Packets, through the core's SOCKS5 port
            using var control = new TcpClient();
            await control.ConnectAsync(IPAddress.Loopback, ports[0]);
            var stream = control.GetStream();
            var b = new byte[10];
            await stream.WriteAsync(new byte[] { 5, 1, 0 });
            await stream.ReadExactlyAsync(b.AsMemory(0, 2));
            await stream.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 });
            await stream.ReadExactlyAsync(b);
            using var udp = new UdpClient();
            udp.Connect(IPAddress.Loopback, b[8] << 8 | b[9]);
            byte[] packet = [0, 0, 0, 1, 8, 8, 4, 4, 1, 0, .. "hello"u8];
            byte[]? back = null;
            for (var i = 0; i < 10 && back is null; i++)
            {
                await udp.SendAsync(packet);
                try { back = (await udp.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(1))).Buffer; } catch (TimeoutException) { }
            }
            Assert.Equal(packet, back);
        }
    }
}
