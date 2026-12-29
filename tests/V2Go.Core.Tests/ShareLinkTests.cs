using System.Text;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class ShareLinkTests
{
    const string Id = "b831381d-6324-4d53-ad4f-8cda48b30811";
    static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
    static Server Parse(string link) => ShareLink.TryParse(link, out var s) ? s : throw new Exception("not parsed: " + link);

    [Fact]
    public void Vless_ws_tls()
    {
        var s = Parse($"vless://{Id}@ex.com:8443?encryption=none&security=tls&sni=a.com&fp=chrome&type=ws&host=h.com&path=%2Fp%3Fed%3D2048#%D8%AA%D8%B3%D8%AA");
        Assert.Equal((ProxyProtocol.Vless, "ex.com", 8443, "ws", "h.com", "/p?ed=2048", true, "a.com", "chrome", "تست"),
            (s.Protocol, s.Address, s.Port, s.Network, s.Host, s.Path, s.Tls, s.Sni, s.Fingerprint, s.Name));
        Assert.True(s.IsSupported);
    }

    [Theory]
    [InlineData("security=reality&pbk=mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY&type=ws", UnsupportedFeature.Transport)]
    [InlineData("security=tls&flow=xtls-rprx-direct", UnsupportedFeature.XtlsFlow)]
    [InlineData("security=tls&type=unheard-of", UnsupportedFeature.Transport)]
    [InlineData("security=tls&type=h2&flow=xtls-rprx-vision", UnsupportedFeature.Transport)]
    [InlineData("security=reality&pbk=mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY&flow=xtls-rprx-vision", UnsupportedFeature.None)]
    public void Flags_what_no_core_can_run(string query, UnsupportedFeature expected) =>
        Assert.Equal(expected, Parse($"vless://{Id}@ex.com:443?{query}#n").Unsupported);

    [Fact]
    public void Xray_is_used_only_where_v2ray_cannot_do_the_job()
    {
        Assert.Equal([Engine.V2rayV5, Engine.V2rayV4, Engine.Xray, Engine.Xray, Engine.Xray, Engine.Xray], new[] { "security=tls&fp=chrome", "security=tls&allowInsecure=1", "security=reality&pbk=mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY", "security=tls&flow=xtls-rprx-vision", "security=tls&type=xhttp", "encryption=mlkem768x25519plus.native.0rtt.x" }
            .Select(q => ConfigBuilder.EngineFor(Parse($"vless://{Id}@ex.com:443?{q}#n"))));
    }

    [Fact]
    public void Servers_saved_as_unsupported_by_version_1_0_start_working()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var link = $"vless://{Id}@ex.com:443?security=reality&pbk=mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY&sni=a.com#n";
        new DataStore(dir).Save(new AppData { Servers = { new Server { Id = "keep", Name = "mine", Address = "ex.com", Secret = Id, Unsupported = UnsupportedFeature.Reality, SourceLink = link } } });
        var s = Assert.Single(new DataStore(dir).Load().Servers);
        Assert.Equal(("keep", "mine", true, true), (s.Id, s.Name, s.IsSupported, s.Reality));
    }

    [Fact]
    public void Vmess_json_with_numeric_or_string_port()
    {
        foreach (var port in (string[])["443", "\"443\""])
        {
            var s = Parse("vmess://" + B64($$"""{"v":"2","ps":"n","add":"ex.com","port":{{port}},"id":"{{Id}}","aid":0,"net":"ws","type":"none","host":"h","path":"/x","tls":"tls"}"""));
            Assert.Equal((443, "ws", "/x", true), (s.Port, s.Network, s.Path, s.Tls));
        }
    }

    [Theory]
    [InlineData("trojan://p%40ss@ex.com:443?sni=a.com#n", "tcp", "", "a.com", true)]
    [InlineData("trojan://p%40ss@ex.com?security=tls&type=grpc&serviceName=g&sni=a.com#n", "grpc", "g", "a.com", true)]
    [InlineData("trojan://p%40ss@ex.com:443?peer=a.com&ws=1&wspath=%2Fw#n", "ws", "/w", "a.com", true)]
    [InlineData("trojan-go://p%40ss@ex.com:443/?sni=a.com&type=ws&host=h.com&path=%2Fw#n", "ws", "/w", "a.com", true)]
    [InlineData("trojan-go://p%40ss@ex.com:443/?sni=a.com&type=original#n", "tcp", "", "a.com", true)]
    [InlineData("trojan-go://p%40ss@ex.com:443/?sni=a.com&encryption=ss%3Baes-128-gcm%3Ax#n", "tcp", "", "a.com", false)]
    public void Trojan_forms(string link, string network, string path, string sni, bool supported)
    {
        var s = Assert.Single(ShareLink.ParseMany("text\n" + link));
        Assert.Equal((ProxyProtocol.Trojan, "p@ss", 443, network, path, sni, true, supported), (s.Protocol, s.Secret, s.Port, s.Network, s.Path, s.Sni, s.Tls, s.IsSupported));
    }

    [Theory]
    [InlineData("npvt://AAAA", true)]
    [InlineData("look: npvt-ssh://AAAA", true)]
    [InlineData("npv4://AAAA", true)]
    [InlineData("vless://x@y:1#npvt", false)]
    [InlineData("https://ex.com/npvt", false)]
    [InlineData(null, false)]
    public void Knows_the_locked_configs_of_npv(string? text, bool expected) => Assert.Equal(expected, ShareLink.IsNpv(text));

    [Fact]
    public void Shadowsocks_forms_agree()
    {
        var user = B64("chacha20-ietf-poly1305:p@s:s");
        foreach (var link in (string[])[$"ss://{user}@1.2.3.4:8388#n", $"ss://{B64("chacha20-ietf-poly1305:p@s:s@1.2.3.4:8388")}#n", "ss://chacha20-ietf-poly1305:p%40s%3As@1.2.3.4:8388#n"])
        {
            var s = Parse(link);
            Assert.Equal(("chacha20-poly1305", "p@s:s", "1.2.3.4", 8388, "n"), (s.Method, s.Secret, s.Address, s.Port, s.Name));
        }
    }

    [Fact]
    public void Trojan_defaults_to_tls_and_supports_ipv6()
    {
        var s = Parse("trojan://p%23w@[2001:db8::1]:443?sni=a.com");
        Assert.Equal(("p#w", "2001:db8::1", true, "2001:db8::1:443"), (s.Secret, s.Address, s.Tls, s.Name));
    }

    [Fact]
    public void Hysteria2_port_list_and_obfs()
    {
        Assert.Equal(443, Parse("hy2://pw@ex.com:443,5000-6000/?insecure=1").Port);
        var pin = string.Concat(Enumerable.Repeat("AB:", 32)).TrimEnd(':');
        foreach (var (query, engine) in new[] { ("", Engine.Xray), ("&insecure=1", Engine.V2rayV4), ($"&insecure=1&pinSHA256={pin}", Engine.Xray) })
        {
            var s = Parse($"hysteria2://pw@ex.com:443/?obfs=salamander&obfs-password=a%20bcd{query}");
            Assert.Equal((true, "a bcd", engine), (s.IsSupported, s.ObfsPassword, ConfigBuilder.EngineFor(s)));
            var again = Parse(ShareLink.ToLink(s with { SourceLink = null }));
            Assert.Equal((s.ObfsPassword, s.PinSha256, s.AllowInsecure), (again.ObfsPassword, again.PinSha256, again.AllowInsecure));
        }
        Assert.Equal(Engine.V2rayV5, ConfigBuilder.EngineFor(Parse("hysteria2://pw@ex.com:443/")));
        foreach (var query in (string[])["obfs=salamander", "obfs=salamander&obfs-password=abc", "obfs=gecko&obfs-password=abcdef"])
            Assert.Equal(UnsupportedFeature.HysteriaObfs, Parse($"hysteria2://pw@ex.com:443/?{query}").Unsupported);
    }

    [Theory]
    [InlineData("", "0e5751c026e543b2e8ab2eb06099daa1d1e5df47778f7787faab45cdf12fe3a8")]
    [InlineData("abc", "bddd813c634239723171ef3fee98579b94964e3bb1cb3e427262c8c068d52319")]
    public void Blake2b_matches_known_results(string text, string expected)
    {
        var hash = new byte[32];
        SalamanderRelay.Blake2b256(Encoding.UTF8.GetBytes(text), hash);
        Assert.Equal(expected, Convert.ToHexStringLower(hash));    }

    [Theory]
    [InlineData("")] [InlineData("vless://")] [InlineData("vless://this-is-neither-a-uuid-nor-short-enough@ex.com:443")] [InlineData("vless://b831381d-6324-4d53-ad4f-8cda48b30811@ex.com:443?security=reality&pbk=short")] [InlineData("vmess://%%%")]
    [InlineData("ss://zzz")] [InlineData("trojan://p@ex.com:99999")] [InlineData("trojan://p@ex.com:abc")] [InlineData("https://ex.com")]
    [InlineData("vmess://W10=")]
    public void Rejects_garbage(string link) => Assert.False(ShareLink.TryParse(link, out _));

    [Fact]
    public void Parses_base64_subscription_and_skips_junk()
    {
        var text = $"trojan://a@x.com:443#1\r\n\r\njunk\nvless://{Id}@y.com:443#2\n";
        Assert.Equal(2, ShareLink.ParseMany(text).Count);
        Assert.Equal(2, ShareLink.ParseMany(B64(text)).Count);
    }

    public static TheoryData<Server> AllKinds => new(Samples.All);

    [Theory, MemberData(nameof(AllKinds))]
    public void Generated_link_round_trips(Server s) =>
        Assert.Equal(s, Parse(ShareLink.ToLink(s)) with { Id = s.Id, SourceLink = null });

    [Fact]
    public void Merge_keeps_selection_and_other_servers()
    {
        var sub = new Subscription { Url = "https://s" };
        List<Server> Fetch(params string[] links) => links.Select(l => Parse(l) with { SubscriptionId = sub.Id }).ToList();
        var data = new AppData { Servers = { Parse("trojan://m@m.com:1#manual") } };
        SubscriptionService.Merge(data, sub, Fetch("trojan://a@x.com:443#A", "trojan://b@x.com:443#B"));
        data.SelectedServerId = data.Servers[1].Id;
        SubscriptionService.Merge(data, sub, Fetch("trojan://b@x.com:443#B", "trojan://c@x.com:443#C"));
        Assert.Equal(["B", "C", "manual"], data.Servers.Select(s => s.Name));
        Assert.Equal("B", data.Servers.Single(s => s.Id == data.SelectedServerId).Name);
        SubscriptionService.Merge(data, sub, Fetch("trojan://changed@x.com:443#B"));
        Assert.Equal("B", data.Servers.Single(s => s.Id == data.SelectedServerId).Name);
        Assert.Single(data.Subscriptions);
    }

    [Fact]
    public void Reads_subscription_user_info()
    {
        var (used, total, expires) = SubscriptionService.ParseUserInfo("upload=10; download=20; total=100; expire=1800000000");
        Assert.Equal((30, 100, 1800000000), (used, total, expires!.Value.ToUnixTimeSeconds()));
        Assert.Null(SubscriptionService.ParseUserInfo("upload=1; download=1; total=0; expire=0").Total);
    }

    [Fact]
    public void A_new_subscription_goes_first_and_an_update_keeps_its_place()
    {
        var data = new AppData { Servers = [new Server { Name = "own" }] };
        var (first, second) = (new Subscription { Url = "https://a.example" }, new Subscription { Url = "https://b.example" });
        List<Server> Fetch(Subscription sub, params string[] names) => [.. names.Select(n => new Server { Name = n, SourceLink = n, SubscriptionId = sub.Id })];
        SubscriptionService.Merge(data, first, Fetch(first, "a1", "a2"));
        SubscriptionService.Merge(data, second, Fetch(second, "b1"));
        Assert.Equal(["b1", "a1", "a2", "own"], data.Servers.Select(s => s.Name));
        SubscriptionService.Merge(data, first, Fetch(first, "a2", "a3"));
        Assert.Equal(["b1", "a2", "a3", "own"], data.Servers.Select(s => s.Name));
    }

    [Fact]
    public void The_default_country_is_used_but_a_saved_choice_stays()
    {
        var store = new DataStore(Directory.CreateTempSubdirectory().FullName);
        Assert.Equal("ir", store.Load().Settings.DirectCountry);
        store.Save(new AppData { Settings = { DirectCountry = "" } });
        Assert.Equal("", store.Load().Settings.DirectCountry);
    }

    [Theory]
    [InlineData("BypassIran", "ir")] [InlineData("BypassChina", "cn")] [InlineData("Global", "")]
    public void Store_reads_the_routing_of_earlier_versions(string old, string country)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, "data.json"), """{"Settings":{"Language":"fa","Routing":"OLD"}}""".Replace("OLD", old));
        var store = new DataStore(dir);
        var data = store.Load();
        Assert.Equal((country, "fa"), (data.Settings.DirectCountry, data.Settings.Language));
        store.Save(data);
        Assert.DoesNotContain("Routing", File.ReadAllText(Path.Combine(dir, "data.json")));
        Assert.Equal(country, store.Load().Settings.DirectCountry);
    }

    [Fact]
    public void Store_round_trips_and_survives_corruption()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var store = new DataStore(dir);
        store.Save(new AppData { Servers = [.. Samples.All], Settings = { DirectCountry = "ir" } });
        var loaded = store.Load();
        Assert.Equal(Samples.All, loaded.Servers);
        Assert.Equal("ir", loaded.Settings.DirectCountry);
        File.WriteAllText(Path.Combine(dir, "data.json"), "{oops");
        Assert.Empty(store.Load().Servers);
        Assert.True(File.Exists(Path.Combine(dir, "data.json.broken")));
    }
}

static class Samples
{
    const string Id = "b831381d-6324-4d53-ad4f-8cda48b30811";
    static readonly Server V = new() { Name = "سرور ۱", Protocol = ProxyProtocol.Vless, Address = "127.0.0.1", Port = 443, Secret = Id };
    public static readonly Server[] All =
    [
        V,
        new() { Name = "WG", Protocol = ProxyProtocol.WireGuard, Network = "wireguard", Address = "127.0.0.1", Port = 2408, Secret = "yAnz5TF+lXXJte14tji3zlMNq+hd2rYUIgJBgB3fBmk=", PublicKey = ShareLink.WarpKey, LocalAddress = "172.16.0.2/32, 2606:4700::2/128", Reserved = "1,2,3", Mtu = 1280 },
        new() { Name = "DNS", Protocol = ProxyProtocol.Dnstt, Network = "dnstt", Address = "t.example.com", Port = 53, PublicKey = "0000111122223333444455556666777788889999aaaabbbbccccddddeeeeffff", Mode = "ssh", User = "me", Secret = "pw", Resolvers = "8.8.8.8" },
        V with { Network = "ws", Path = "/a?ed=2048", Host = "h.com", Tls = true, Sni = "s.com", Fingerprint = "chrome", Alpn = "h2,http/1.1", AllowInsecure = true },
        V with { Network = "httpupgrade", Path = "/up", Host = "h.com", Tls = true, Sni = "s.com" },
        V with { Network = "grpc", Path = "svc", Host = "auth.com", Tls = true, Sni = "s.com", Fingerprint = "firefox" },
        V with { Network = "h2", Path = "/h2", Host = "h.com", Tls = true, Sni = "s.com" },
        V with { Network = "kcp", Path = "seed", HeaderType = "wechat-video" },
        V with { Network = "quic", Path = "key", Host = "aes-128-gcm", HeaderType = "srtp", Tls = true, Sni = "s.com" },
        V with { Network = "tcp", HeaderType = "http", Host = "h.com", Path = "/" },
        V with { Protocol = ProxyProtocol.Vmess, Network = "ws", Path = "/v", Host = "h.com" },
        V with { Protocol = ProxyProtocol.Trojan, Secret = "p@:#/w", Address = "::1", Tls = true, Sni = "s.com", Fingerprint = "random" },
        V with { Protocol = ProxyProtocol.Shadowsocks, Method = "aes-256-gcm", Secret = "pä:ss" },
        V with { Protocol = ProxyProtocol.Shadowsocks, Method = "2022-blake3-aes-128-gcm", Secret = "AAAAAAAAAAAAAAAAAAAAAA==" },
        V with { RealityKey = "mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY", RealityShortId = "0123abcd", RealitySpider = "/", Sni = "s.com", Fingerprint = "chrome", Flow = "xtls-rprx-vision" },
        V with { RealityKey = "mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY", Sni = "s.com", Network = "xhttp", Path = "/x", Host = "h.com", Mode = "stream-up", Extra = "{\"xPaddingBytes\":\"100-1000\"}" },
        V with { RealityKey = "mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY", Sni = "s.com", Network = "grpc", Path = "g", Mode = "multi" },
        V with { Network = "xhttp", Path = "/x", Tls = true, Sni = "s.com", Alpn = "h3" },
        V with { Protocol = ProxyProtocol.Vmess, Network = "xhttp", Path = "/x", Mode = "packet-up", Tls = true, Sni = "s.com" },
        V with { Protocol = ProxyProtocol.Trojan, Secret = "pw", RealityKey = "mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY", Sni = "s.com" },
        V with { Protocol = ProxyProtocol.Hysteria2, Network = "hysteria2", Secret = "pw", Tls = true, Sni = "s.com", AllowInsecure = true },
        V with { Protocol = ProxyProtocol.Hysteria2, Network = "hysteria2", Secret = "pw", Tls = true, Sni = "s.com", ObfsPassword = "ob fs", PinSha256 = new string('a', 64) },
        V with { Protocol = ProxyProtocol.Hysteria2, Network = "hysteria2", Secret = "pw", Tls = true, Sni = "s.com", ObfsPassword = "ob fs", AllowInsecure = true },
    ];
}
