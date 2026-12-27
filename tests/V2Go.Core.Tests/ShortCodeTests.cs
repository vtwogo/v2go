using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class ShortCodeTests
{
    [Theory]
    [InlineData("K7MP-2QXR", "K7MP2QXR")]
    [InlineData(" k7mp 2qxr\n", "K7MP2QXR")]
    [InlineData("K7MP2QX", null)]
    [InlineData("K7MP2QXRR", null)]
    [InlineData("K7MP2QX0", null)]
    [InlineData("https://", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Is_read_as_people_write_it(string? text, string? code) => Assert.Equal(code, ShortCode.Clean(text));

    [Fact]
    public async Task Carries_a_config_which_the_server_can_not_read()
    {
        var kept = new ConcurrentDictionary<string, string>();
        var requests = new ConcurrentQueue<string>();
        var address = $"http://127.0.0.1:{CoreProcess.FreePorts(1)[0]}/";
        using var web = new HttpListener();
        web.Prefixes.Add(address);
        web.Start();
        var refuse = 1;
        _ = Task.Run(async () =>
        {
            while (web.IsListening)
            {
                var c = await web.GetContextAsync();
                var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                requests.Enqueue(c.Request.Url + body);
                if (c.Request.HttpMethod == "POST")
                {
                    var fields = JsonSerializer.Deserialize<Dictionary<string, string>>(body)!;
                    if (refuse-- > 0) c.Response.StatusCode = 409; // the first code is taken
                    else { kept[fields["id"]] = fields["data"]; c.Response.StatusCode = 204; }
                }
                else if (kept.TryGetValue(c.Request.QueryString["id"]!, out var data)) c.Response.OutputStream.Write(System.Text.Encoding.ASCII.GetBytes(data));
                else c.Response.StatusCode = 404;
                c.Response.Close();
            }
        });
        var server = ShareLink.ParseMany("vless://11111111-2222-3333-4444-555555555555@secret.example:443?security=tls&type=ws#My config").Single();
        var code = (await ShortCode.CreateAsync(server, null, address))!;
        Assert.Matches("^[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}$", code);
        Assert.Equal(2, requests.Count);
        var opened = await ShortCode.OpenAsync(code.ToLowerInvariant().Replace("-", ""), null, address);
        Assert.Equal(ShareLink.ToLink(server), ShareLink.ToLink(ShareLink.ParseMany(opened!).Single()));
        Assert.Null(await ShortCode.OpenAsync("2222-2222", null, address));
        Assert.DoesNotContain(requests, r => r.Contains(code[..4]) && r.Contains(code[5..]) || r.Contains("secret") || r.Contains("v2go"));
        foreach (var id in kept.Keys) kept[id] = kept[id][..^4] + "AAAA"; // changed on the way
        Assert.Null(await ShortCode.OpenAsync(code, null, address));
        web.Stop();
        await Assert.ThrowsAsync<HttpRequestException>(() => ShortCode.OpenAsync(code, null, address));
    }
}
