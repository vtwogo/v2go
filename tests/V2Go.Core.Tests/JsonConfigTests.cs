using System.Text.Json.Nodes;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class JsonConfigTests
{
    const string Id = "b831381d-6324-4d53-ad4f-8cda48b30811", Key = "mKQmdZlrsN6Uuq3WgDiMNRLwZ4DYmRHdk8mbAXeYvCY";

    static Server One(string text) => Assert.Single(ShareLink.ParseMany(text));

    /// <summary>What the app writes for a core it also reads back as the same server.</summary>
    [Theory]
    [InlineData($"vless://{Id}@ex.com:443?security=reality&pbk={Key}&sid=ab&spx=%2Fs&sni=a.com&fp=firefox&flow=xtls-rprx-vision#n")]
    [InlineData($"vless://{Id}@ex.com:8443?security=tls&sni=a.com&alpn=h2,http%2F1.1&fp=chrome&type=xhttp&path=%2Fp&host=h.com&mode=packet-up#n")]
    [InlineData($"vless://{Id}@ex.com:443?security=reality&pbk={Key}&sni=a.com&fp=chrome&type=grpc&serviceName=svc&authority=au.com&mode=multi#n")]
    [InlineData($"vless://{Id}@ex.com:443?security=tls&allowInsecure=1&sni=a.com&type=ws&path=%2Fp&host=h.com#n")]
    [InlineData($"vless://{Id}@ex.com:443?security=tls&allowInsecure=1&sni=a.com&type=h2&path=%2Fp&host=h.com#n")]
    [InlineData("trojan://pa%20ss@ex.com:443?security=tls&allowInsecure=1&sni=a.com&type=tcp#n")]
    [InlineData("hysteria2://pass@ex.com:443?sni=a.com&obfs=salamander&obfs-password=secret#n")]
    public void Reads_configs_of_the_cores(string link)
    {
        Assert.True(ShareLink.TryParse(link, out var server));
        var json = JsonNode.Parse(ConfigBuilder.Build(server, new(), 1).Json)!.AsObject();
        json["remarks"] = "n";
        Assert.Equal(server with { Id = "", SourceLink = null }, One(json.ToJsonString()) with { Id = "" });
    }

    [Fact]
    public void Reads_older_v2ray_configs_with_comments()
    {
        var s = One($$"""
            {
              // from a friend
              "inbounds": [{ "port": 1080, "protocol": "socks" }],
              "outbounds": [
                { "tag": "proxy", "protocol": "vmess",
                  "settings": { "vnext": [{ "address": "ex.com", "port": 8080, "users": [{ "id": "{{Id}}", "alterId": 0, "security": "auto" }] }] },
                  "streamSettings": { "network": "ws", "wsSettings": { "path": "/p", "headers": { "Host": "h.com" } } }, },
                { "tag": "direct", "protocol": "freedom", "settings": {} },
                { "tag": "block", "protocol": "blackhole" },
              ]
            }
            """);
        Assert.Equal((ProxyProtocol.Vmess, "ex.com", 8080, Id, "ws", "h.com", "/p", false, "ex.com:8080"), (s.Protocol, s.Address, s.Port, s.Secret, s.Network, s.Host, s.Path, s.Tls, s.Name));
    }

    [Fact]
    public void Reads_lists_of_configs_and_skips_broken_ones()
    {
        string Config(string name, string port) => $$"""{ "remarks": "{{name}}", "outbounds": [{ "protocol": "vless", "settings": { "address": "ex.com", "port": {{port}}, "id": "{{Id}}", "encryption": "none" } }, { "protocol": "dns" }] }""";
        var servers = ShareLink.ParseMany($"[{Config("یک", "1")}, {Config("bad", "\"x\"")}, {Config("bad", "99999")}, {Config("دو", "\"2\"")}, 5, null]");
        Assert.Equal([("یک", 1), ("دو", 2)], servers.Select(s => (s.Name, s.Port)));
    }

    [Fact]
    public void Reads_sing_box()
    {
        var servers = ShareLink.ParseMany($$"""
            { "outbounds": [
              { "type": "selector", "tag": "select", "outbounds": ["a", "b"] },
              { "type": "vless", "tag": "a", "server": "a.com", "server_port": 443, "uuid": "{{Id}}", "flow": "xtls-rprx-vision",
                "tls": { "enabled": true, "server_name": "sni.com", "utls": { "enabled": true, "fingerprint": "chrome" }, "reality": { "enabled": true, "public_key": "{{Key}}", "short_id": "ab" } } },
              { "type": "trojan", "tag": "b", "server": "b.com", "server_port": 8443, "password": "pw", "tls": { "enabled": true, "insecure": true, "alpn": ["h2"] },
                "transport": { "type": "ws", "path": "/p", "headers": { "Host": "h.com" }, "max_early_data": 2048 } },
              { "type": "hysteria2", "tag": "c", "server": "c.com", "server_port": 443, "password": "pw", "obfs": { "type": "salamander", "password": "secret" }, "tls": { "enabled": true } },
              { "type": "shadowsocks", "tag": "d", "server": "d.com", "server_port": 1, "method": "chacha20-ietf-poly1305", "password": "pw" },
              { "type": "direct", "tag": "direct" } ] }
            """);
        Assert.Equal(["a", "b", "c", "d"], servers.Select(s => s.Name));
        Assert.All(servers, s => Assert.True(s.IsSupported));
        Assert.Equal((Key, "ab", "sni.com", false), (servers[0].RealityKey, servers[0].RealityShortId, servers[0].Sni, servers[0].Tls));
        Assert.Equal(("ws", "/p?ed=2048", "h.com", "h2", true, true), (servers[1].Network, servers[1].Path, servers[1].Host, servers[1].Alpn, servers[1].Tls, servers[1].AllowInsecure));
        Assert.Equal("secret", servers[2].ObfsPassword);
        Assert.Equal("chacha20-poly1305", servers[3].Method);
    }

    [Fact]
    public void Reads_small_forms()
    {
        Assert.Equal(("n", "ws", true), One($$"""{ "v": "2", "ps": "n", "add": "ex.com", "port": "443", "id": "{{Id}}", "net": "ws", "tls": "tls" }""") is var a ? (a.Name, a.Network, a.Tls) : default);
        Assert.Equal(("n", 8388), One("""{ "version": 1, "servers": [{ "remarks": "n", "server": "ex.com", "server_port": 8388, "method": "aes-256-gcm", "password": "pw" }] }""") is var b ? (b.Name, b.Port) : default);
    }

    [Theory]
    [InlineData("{}")] [InlineData("[]")] [InlineData("{ \"a\": ")] [InlineData("{ \"outbounds\": 5 }")] [InlineData("{ \"outbounds\": [{ \"protocol\": \"vless\", \"settings\": { \"vnext\": [] } }] }")]
    [InlineData("[[[[]]]]")] [InlineData("{ \"protocol\": { \"x\": 1 } }")] [InlineData("https://ex.com/sub")]
    public void Finds_nothing_in_other_json(string text) => Assert.Empty(ShareLink.ParseMany(text));

    [Fact]
    public void Finds_links_in_the_middle_of_a_message()
    {
        var servers = ShareLink.ParseMany($"سلام، این کانفیگ جدید:\u200F vless://{Id}@a.com:443?security=tls#My server 🇩🇪 \r\n`trojan://pw@b.com:443#two` \n vless://{Id}@c.com:1#three vless://{Id}@d.com:1#four");
        Assert.Equal([("a.com", "My server 🇩🇪"), ("b.com", "two"), ("c.com", "three"), ("d.com", "four")], servers.Select(s => (s.Address, s.Name)));
    }

    [Fact]
    public void Short_texts_become_the_uuid_that_the_cores_make_of_them() => // xray uuid -i not-a-uuid
        Assert.Equal("9b70e619-d7b3-55b1-b743-756ebd573b4e", One("vless://not-a-uuid@ex.com:443").Secret);
}
