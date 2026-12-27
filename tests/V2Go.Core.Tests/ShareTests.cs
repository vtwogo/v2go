using System.Net;
using System.Net.Sockets;
using System.Text;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class ShareTests
{
    static TcpListener Answering(string word)
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var s = await l.AcceptSocketAsync();
                var b = new byte[100];
                var n = await s.ReceiveAsync(b);
                await s.SendAsync(Encoding.ASCII.GetBytes($"{word}:{Convert.ToHexString(b, 0, n)}"));
            }
        });
        return l;
    }

    static async Task<string> SendAsync(int port, byte[] data)
    {
        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        await c.Client.SendAsync(data);
        return await new StreamReader(c.GetStream()).ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task One_port_takes_http_and_socks_and_stops_at_once()
    {
        using var http = Answering("http");
        using var socks = Answering("socks");
        var port = CoreProcess.FreePorts(1)[0];
        using (var share = new LanShare(port, ((IPEndPoint)http.LocalEndpoint).Port, ((IPEndPoint)socks.LocalEndpoint).Port))
        {
            Assert.Equal(0, share.Devices);
            Assert.Equal("http:47", await SendAsync(port, "G"u8.ToArray()));
            Assert.Equal("socks:0501", await SendAsync(port, [5, 1]));
            Assert.Equal(1, share.Devices);
        }
        await Assert.ThrowsAnyAsync<SocketException>(() => SendAsync(port, [5]));
    }

    [Theory]
    [InlineData("192.168.1.20", true), InlineData("10.2.3.4", true), InlineData("172.20.10.2", true), InlineData("::ffff:192.168.1.2", true)]
    [InlineData("8.8.8.8", false), InlineData("172.32.0.1", false), InlineData("100.64.0.1", false), InlineData("2001:db8::1", false)]
    public void Only_local_devices_are_served(string address, bool served) => Assert.Equal(served, LanShare.IsLocal(IPAddress.Parse(address)));

    [Fact]
    public void The_address_of_the_wifi_or_hotspot_is_shown()
    {
        static (string, IPAddress, bool) Card(string name, string ip, bool gateway = false) => (name, IPAddress.Parse(ip), gateway);
        Assert.Equal("192.168.1.5", LanShare.Choose([Card("utun4", "10.8.0.2", true), Card("bridge100", "192.168.2.1"), Card("en0", "192.168.1.5", true)])!.ToString());
        Assert.Equal("192.168.43.1", LanShare.Choose([Card("rmnet_data0", "10.50.1.2", true), Card("tun0", Tunnel.Local), Card("swlan0", "192.168.43.1")])!.ToString());
        Assert.Null(LanShare.Choose([Card("rmnet0", "10.50.1.2", true), Card("lo", "127.0.0.1"), Card("en0", "169.254.3.3")]));
    }

    const string Links = """
        vmess://eyJ2IjoiMiIsInBzIjoi2KLZhNmF2KfZhiDwn4ep8J+HqiIsImFkZCI6InYuZXhhbXBsZS5jb20iLCJwb3J0IjoiNDQzIiwiaWQiOiJiODMxMzgxZC02MzI0LTRkNTMtYWQ0Zi04Y2RhNDhiMzA4MTEiLCJhaWQiOiIwIiwibmV0Ijoid3MiLCJ0eXBlIjoibm9uZSIsImhvc3QiOiJ2LmV4YW1wbGUuY29tIiwicGF0aCI6Ii93cyIsInRscyI6InRscyJ9
        vless://b831381d-6324-4d53-ad4f-8cda48b30811@r.example.com:443?encryption=none&security=reality&pbk=SbVKOEMjK0sIlbwg4akyBg5mL5KZwwB-ed4eEE7YnRc&sid=0123abcd&sni=site.example&fp=chrome&flow=xtls-rprx-vision&type=tcp#My server 1
        trojan://p%40ss@t.example.com:443?sni=t.example.com#Trojan
        """;

    [Fact]
    public void A_code_brings_the_whole_config_through_a_messenger()
    {
        foreach (var server in ShareLink.ParseMany(Links))
        {
            var code = ShareCode.Create(server);
            Assert.Matches("^v2go-[A-Za-z0-9_-]+$", code);
            var back = Assert.Single(ShareLink.ParseMany($"سلام، این کد را بزن:\u200f {code}\nممنون"));
            Assert.Equal(ShareLink.ToLink(server), ShareLink.ToLink(back));
        }
        Assert.Equal(3, ShareLink.ParseMany(string.Join(' ', ShareLink.ParseMany(Links).Select(ShareCode.Create))).Count);
        Assert.Equal(4, ShareLink.ParseMany(Links + "\n" + ShareCode.Create(ShareLink.ParseMany(Links)[2])).Count);
    }

    [Fact]
    public void A_damaged_code_adds_nothing()
    {
        var code = ShareCode.Create(ShareLink.ParseMany(Links)[1]);
        foreach (var bad in (string[])[code[..^4], code[..20], "v2go-", "v2go-abc", code[..30] + (code[30] == 'A' ? 'B' : 'A') + code[31..]]) Assert.Empty(ShareLink.ParseMany(bad));
    }
}
