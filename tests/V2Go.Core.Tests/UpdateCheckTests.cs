using System.Net;
using System.Runtime.InteropServices;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class UpdateCheckTests
{
    [Fact]
    public async Task Tells_of_a_newer_version_until_its_notice_is_closed()
    {
        var ports = CoreProcess.FreePorts(2); // [0] plays the proxy, [1] stays closed
        using var web = new HttpListener();
        web.Prefixes.Add($"http://127.0.0.1:{ports[0]}/");
        web.Start();
        var (address, current) = (UpdateCheck.Address, UpdateCheck.Current);
        (UpdateCheck.Address, UpdateCheck.Current) = ($"http://127.0.0.1:{ports[0]}/releases", new(1, 0, 9, 0));
        try
        {
            var data = new AppData();
            async Task<bool> Ask(int status, string? to)
            {
                var serve = Task.Run(async () =>
                {
                    var c = await web.GetContextAsync();
                    Assert.Equal("/releases/latest", c.Request.Url!.AbsolutePath);
                    c.Response.StatusCode = status;
                    if (to is not null) c.Response.RedirectLocation = to;
                    c.Response.Close();
                });
                var answered = await UpdateCheck.AskAsync(data, ports[0]);
                await serve;
                return answered;
            }
            Assert.True(UpdateCheck.IsDue(data));
            Assert.False(await UpdateCheck.AskAsync(data, ports[1]));
            Assert.False(await Ask(503, null));
            Assert.False(await Ask(302, "https://github.com/login"));
            Assert.False(await Ask(302, "https://github.com/a/b/releases/tag/v1.0.10-beta"));
            Assert.True(UpdateCheck.IsDue(data)); // tried again later
            foreach (var (tag, news) in ((string, string?)[])[("1.0.8", null), ("1.0.9", null), ("1.0.10", "1.0.10"), ("2.0.0", "2.0.0")])
            {
                Assert.True(await Ask(302, $"https://github.com/a/b/releases/tag/v{tag}"));
                Assert.Equal(news, UpdateCheck.News(data));
            }
            Assert.False(UpdateCheck.IsDue(data));
            data.Update.Closed = "2.0.0";
            Assert.Null(UpdateCheck.News(data));
            await Ask(302, "https://github.com/a/b/releases/tag/v2.0.1");
            Assert.Equal("2.0.1", UpdateCheck.News(data));
            UpdateCheck.Current = new(2, 0, 1, 0); // installed
            Assert.Null(UpdateCheck.News(data));
        }
        finally { (UpdateCheck.Address, UpdateCheck.Current) = (address, current); }
    }

    [Theory]
    [InlineData("android", Architecture.Arm64, "V2Go-android-arm64.apk")]
    [InlineData("android", Architecture.Arm, "V2Go-android-tv.apk")]
    [InlineData("windows", Architecture.X64, "V2Go-windows-x64.zip")]
    [InlineData("mac", Architecture.Arm64, "V2Go-mac-apple.zip")]
    [InlineData("mac", Architecture.X64, "V2Go-mac-intel.zip")]
    [InlineData("", Architecture.Arm64, null)]
    public void Knows_the_file_of_each_device(string system, Architecture processor, string? file) => Assert.Equal(file, UpdateCheck.NameFor(system, processor));
}
