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

    [Theory]
    [InlineData("", "k", 1, "K", 1)]
    [InlineData("K7M", "K7Mp", 4, "K7MP-", 5)] // the dash comes by itself
    [InlineData("K7MP-", "K7MP-2", 6, "K7MP-2", 6)]
    [InlineData("K7MP-", "K7MP--", 6, "K7MP-", 5)] // typed as well
    [InlineData("K7MP-", "K7MP", 4, "K7MP", 4)] // and can be deleted
    [InlineData("K7MP", "K7M", 3, "K7M", 3)]
    [InlineData("K7MP", "K7MP2", 5, "K7MP-2", 6)]
    [InlineData("K7MP-2", "K7P-2", 2, "K7P2", 2)] // changed in the middle
    [InlineData("", " k7mp 2qxr", 10, "K7MP-2QXR", 9)] // pasted
    [InlineData("K7MP-2QXR", "K7MP-2QXRA", 10, "K7MP-2QXR", 9)]
    public void Is_written_with_the_dash(string before, string text, int caret, string shown, int then) => Assert.Equal((shown, then), ShortCode.Typed(before, text, caret));

    [Fact]
    public async Task Carries_a_config_which_the_server_can_not_read()
    {
        var kept = new ConcurrentDictionary<string, string>();
        var requests = new ConcurrentQueue<string>();
        var address = $"http://127.0.0.1:{CoreProcess.FreePorts(1)[0]}/";
        using var web = new HttpListener();
        web.Prefixes.Add(address);
        web.Start();
        var (refuse, busy) = (1, false);
        _ = Task.Run(async () =>
        {
            while (web.IsListening)
            {
                var c = await web.GetContextAsync();
                var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                requests.Enqueue(c.Request.Url + body);
                var fields = JsonSerializer.Deserialize<Dictionary<string, string>>(body)!;
                string answer;
                if (c.Request.Url!.AbsolutePath == "/rest/v1/rpc/save_code")
                {
                    if (refuse-- > 0) answer = "\"taken\""; // the first code
                    else { kept[fields["id"]] = fields["data"]; answer = "\"ok\""; }
                }
                else answer = busy ? "{\"state\":\"busy\"}" : kept.TryGetValue(fields["id"], out var data) ? $"{{\"state\":\"ok\",\"data\":\"{data}\"}}" : "{\"state\":\"missing\"}";
                if (!(c.Request.Headers["apikey"] ?? "").StartsWith("sb_publishable_")) c.Response.StatusCode = 401;
                c.Response.OutputStream.Write(System.Text.Encoding.ASCII.GetBytes(answer));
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
        busy = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => ShortCode.OpenAsync(code, null, address)); // not the same as a wrong code
        web.Stop();
        await Assert.ThrowsAsync<HttpRequestException>(() => ShortCode.OpenAsync(code, null, address));
    }
}
