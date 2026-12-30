using System.Net;
using System.Text.Json;
using V2Go.Core;

namespace V2Go.Core.Tests;

[Collection("Backend")] // they change the same address
public class UsageCountTests
{
    [Fact]
    public async Task Is_sent_once_a_day_with_nothing_but_a_number_and_the_system()
    {
        UsageCount.Address = "";
        var data = new AppData();
        Assert.False(UsageCount.IsDue(data)); // no address
        var ports = CoreProcess.FreePorts(2); // [0] plays the proxy, [1] stays closed
        using var web = new HttpListener();
        web.Prefixes.Add($"http://127.0.0.1:{ports[0]}/");
        web.Start();
        UsageCount.Address = $"http://127.0.0.1:{ports[0]}/";
        try
        {
            Assert.True(UsageCount.IsDue(data));
            Assert.False(await UsageCount.SendAsync(data, ports[1]));
            Assert.True(UsageCount.IsDue(data)); // tried again later
            foreach (var (status, answer) in ((int, string)[])[(503, ""), (200, "\"busy\""), (200, "<html>"), (200, "\"ok\"")])
            {
                var serve = Task.Run(async () =>
                {
                    var c = await web.GetContextAsync();
                    var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                    c.Response.StatusCode = status;
                    c.Response.OutputStream.Write(System.Text.Encoding.ASCII.GetBytes(answer));
                    c.Response.Close();
                    return (c.Request.HttpMethod, c.Request.Url!.AbsolutePath, body);
                });
                Assert.Equal(answer == "\"ok\"", await UsageCount.SendAsync(data, ports[0]));
                var (method, path, sent) = await serve;
                Assert.Equal(("POST", "/rest/v1/rpc/ping"), (method, path));
                var fields = JsonSerializer.Deserialize<Dictionary<string, string>>(sent)!;
                Assert.Equal(["id", "os"], fields.Keys.Order());
                Assert.Matches("^[0-9a-f]{32}$", fields["id"]);
                Assert.Equal(data.Usage.Id, fields["id"]);
                Assert.Equal(answer != "\"ok\"", UsageCount.IsDue(data));
            }
            data.Usage.To = null; // sent today by a version that counted somewhere else
            Assert.True(UsageCount.IsDue(data));
            data.Usage.To = UsageCount.Address;
            Assert.False(UsageCount.IsDue(data));
            data.Usage.Sent = data.Usage.Sent!.Value.AddDays(-1);
            Assert.True(UsageCount.IsDue(data));
            data.Settings.CountUsage = false;
            Assert.False(UsageCount.IsDue(data));
        }
        finally { UsageCount.Address = ""; }
    }

    [Theory]
    [InlineData("""{"state":"ok","all":9,"month":7,"week":5,"today":3,"mac":1,"windows":2,"android":4,"days":[0,2,3]}""", "ok")]
    [InlineData("""{"state":"wrong"}""", "wrong")]
    [InlineData("""{"state":"busy"}""", "busy")]
    [InlineData("""{"state":"ok","all":9}""", null)]
    [InlineData("[]", null)]
    public async Task Numbers_are_read_with_the_password(string answer, string? state)
    {
        var before = UsageCount.Address;
        using var web = new HttpListener();
        UsageCount.Address = $"http://127.0.0.1:{CoreProcess.FreePorts(1)[0]}/";
        web.Prefixes.Add(UsageCount.Address);
        web.Start();
        try
        {
            var serve = Task.Run(async () =>
            {
                var c = await web.GetContextAsync();
                var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                c.Response.OutputStream.Write(System.Text.Encoding.ASCII.GetBytes(answer));
                c.Response.Close();
                return c.Request.Url!.AbsolutePath + body;
            });
            if (state is null) await Assert.ThrowsAsync<HttpRequestException>(() => UsageCount.ReadAsync("a \"password\"", null));
            else
            {
                var (got, numbers) = await UsageCount.ReadAsync("a \"password\"", null);
                Assert.Equal((state, state == "ok"), (got, numbers is not null));
                if (numbers is not null) Assert.Equal((3, 5, 7, 9, 1, 2, 4, "0 2 3"), (numbers.Today, numbers.Week, numbers.Month, numbers.All, numbers.Mac, numbers.Windows, numbers.Android, string.Join(' ', numbers.Days)));
            }
            var sent = await serve;
            Assert.StartsWith("/rest/v1/rpc/user_count{", sent);
            Assert.Equal("a \"password\"", JsonDocument.Parse(sent[sent.IndexOf('{')..]).RootElement.GetProperty("password").GetString());
        }
        finally { UsageCount.Address = before; }
    }
}
