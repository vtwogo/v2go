using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class SubscriptionTests
{
    [Fact]
    public async Task Fetches_directly_when_the_proxy_cannot_reach_the_panel()
    {
        var ports = CoreProcess.FreePorts(2); // [1] stays closed and plays the broken proxy
        using var web = new HttpListener();
        web.Prefixes.Add($"http://127.0.0.1:{ports[0]}/");
        web.Start();
        var serve = Task.Run(async () =>
        {
            var c = await web.GetContextAsync();
            c.Response.Headers["Subscription-Userinfo"] = "upload=1; download=2; total=10; expire=1800000000";
            c.Response.Headers["Profile-Title"] = "base64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes("پنل"));
            c.Response.OutputStream.Write(Encoding.ASCII.GetBytes(Convert.ToBase64String("trojan://a@x.com:443#A\ntrojan://b@x.com:443#B"u8)));
            c.Response.Close();
        });
        var (sub, servers) = await SubscriptionService.FetchAsync(new() { Url = $"http://127.0.0.1:{ports[0]}/sub" }, ports[1]);
        await serve;
        Assert.Equal(("پنل", 3L, 10L), (sub.Name, sub.UsedBytes, sub.TotalBytes));
        Assert.All(servers, s => Assert.Equal(sub.Id, s.SubscriptionId));
        Assert.Equal(["A", "B"], servers.Select(s => s.Name));
    }

    /// <summary>With a full tunnel the VPN accepts every connection, also those that its server can't deliver.</summary>
    [Fact]
    public async Task Goes_past_the_tunnel_when_the_vpn_accepts_but_never_answers()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        using var web = new TcpListener(IPAddress.Loopback, 0);
        web.Start();
        var serve = Task.Run(async () =>
        {
            using var c = await web.AcceptTcpClientAsync();
            var stream = c.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 25\r\nConnection: close\r\n\r\ntrojan://a@x.com:443#Past"u8.ToArray());
        });
        var sub = new Subscription { Url = $"http://127.0.0.1:{((IPEndPoint)web.LocalEndpoint).Port}/sub" };
        var proxy = ((IPEndPoint)silent.LocalEndpoint).Port;
        // A card that doesn't exist proves that the direct way really uses the card.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAsync<HttpRequestException>(() => SubscriptionService.FetchAsync(sub, proxy, "no-such-card", new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token));
        watch.Restart();
        var loopback = NetworkInterface.GetAllNetworkInterfaces().First(n => n.NetworkInterfaceType == NetworkInterfaceType.Loopback).Name;
        var (_, servers) = await SubscriptionService.FetchAsync(sub, proxy, loopback);
        Assert.Equal("Past", Assert.Single(servers).Name);
        Assert.InRange(watch.Elapsed.TotalSeconds, 3, 10);
        await serve;
    }
}
