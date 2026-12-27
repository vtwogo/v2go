using System.Net;
using System.Text.Json;
using V2Go.Core;

namespace V2Go.Core.Tests;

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
            foreach (var status in (int[])[503, 204])
            {
                var serve = Task.Run(async () =>
                {
                    var c = await web.GetContextAsync();
                    var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                    c.Response.StatusCode = status;
                    c.Response.Close();
                    return (c.Request.HttpMethod, c.Request.Url!.AbsolutePath, body);
                });
                Assert.Equal(status == 204, await UsageCount.SendAsync(data, ports[0]));
                var (method, path, sent) = await serve;
                Assert.Equal(("POST", "/api/ping"), (method, path));
                var fields = JsonSerializer.Deserialize<Dictionary<string, string>>(sent)!;
                Assert.Equal(["id", "os"], fields.Keys.Order());
                Assert.Matches("^[0-9a-f]{32}$", fields["id"]);
                Assert.Equal(data.Usage.Id, fields["id"]);
                Assert.Equal(status != 204, UsageCount.IsDue(data));
            }
            data.Usage.Sent = data.Usage.Sent!.Value.AddDays(-1);
            Assert.True(UsageCount.IsDue(data));
            data.Settings.CountUsage = false;
            Assert.False(UsageCount.IsDue(data));
        }
        finally { UsageCount.Address = ""; }
    }
}
