using System.Diagnostics;
using V2Go.Core;
using static V2Go.Core.Tests.RealCore;

namespace V2Go.Core.Tests;

/// <summary>Runs the real cores. Point CORE_DIR at a folder with v2ray, xray, geoip.dat and geosite.dat.</summary>
static class RealCore
{
    public static readonly string Dir = Environment.GetEnvironmentVariable("CORE_DIR") ?? throw new InvalidOperationException("Set CORE_DIR to run the core tests.");
    public static string V2ray => Path.Combine(Dir, new CoreConfig("", Engine.V2rayV5).Executable);
    public static string Xray => Path.Combine(Dir, new CoreConfig("", Engine.Xray).Executable);

    public static async Task<string> RunAsync(params string[] args) => await RunAsync(V2ray, args);

    public static async Task<string> RunAsync(string exe, string[] args)
    {
        var info = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["V2RAY_LOCATION_ASSET"] = info.Environment["XRAY_LOCATION_ASSET"] = Dir;
        using var p = Process.Start(info)!;
        var output = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        var text = await output + await error;
        return p.ExitCode == 0 ? text : throw new Exception(text);
    }

    public static async Task CheckAsync(CoreConfig config)
    {
        var path = Path.Combine(Path.GetTempPath(), $"v2go-test-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, config.Json);
        try
        {
            if (config.Engine == Engine.Xray) await RunAsync(Xray, ["run", "-test", "-c", path, "-format", "json"]);
            else await RunAsync("test", "-c", path, "-format", config.Format);
        }
        finally { File.Delete(path); }
    }
}

public class CoreConfigTests
{
    public static TheoryData<Server> AllKinds => new(Samples.All);

    [Theory, MemberData(nameof(AllKinds))]
    public Task Core_accepts_every_kind_of_server(Server s) => CheckAsync(ConfigBuilder.Build(s, new() { Mux = true }, 10085));

    [Theory, MemberData(nameof(AllKinds))]
    public Task Core_accepts_every_tls_server_with_insecure(Server s) => s.Tls ? CheckAsync(ConfigBuilder.Build(s with { AllowInsecure = true }, new() { Mux = true }, 10085)) : Task.CompletedTask;

    [Theory]
    [InlineData("", "1.1.1.1")] [InlineData("ir", "https://1.1.1.1/dns-query")] [InlineData("cn", "")] [InlineData("ru", "")] [InlineData("gb", "")] [InlineData("me", "")] [InlineData("not a country", "")]
    public async Task Core_accepts_routing(string country, string dns)
    {
        foreach (var server in (Server[])[Samples.All[0], Samples.All.First(s => s.Protocol == ProxyProtocol.Hysteria2), Samples.All.First(s => s.Reality)]) // one per engine
            await CheckAsync(ConfigBuilder.Build(server, RoutingSettings(country, dns), 10085));
    }

    /// <summary>The core does not start if a country is missing from geoip.dat.</summary>
    [Fact]
    public void Every_country_offered_is_in_the_core_data()
    {
        var data = File.ReadAllBytes(Path.Combine(Dir, "geoip.dat"));
        var at = 0;
        int Next() { int value = 0, shift = 0; byte b; do { b = data[at++]; value |= (b & 127) << shift; shift += 7; } while (b > 127); return value; }
        HashSet<string> found = [];
        while (at < data.Length)
        {
            at++; var end = Next() + at; // a list of entries, each starting with its code
            at++; var length = Next();
            found.Add(System.Text.Encoding.ASCII.GetString(data, at, length).ToLowerInvariant());
            at = end;
        }
        Assert.True(DirectSites.Countries.Count > 200);
        Assert.DoesNotContain(DirectSites.Countries, c => !found.Contains(c.Code));
    }

    [Fact]
    public void Domains_used_worldwide_do_not_skip_the_server()
    {
        Assert.Empty(DirectSites.Domains("me")); // t.me
        Assert.Empty(DirectSites.Domains("co"));
        Assert.Equal(["uk"], DirectSites.Domains("gb"));
        Assert.Contains("ir", DirectSites.Domains("ir"));
    }

    static AppSettings RoutingSettings(string country, string dns) => new()
    {
        DirectCountry = country, Dns = dns, BlockAds = true, AllowLan = true,
        DirectRules = "example.ir\r\n10.0.0.0/8\r\n2001:db8::/32", ProxyRules = "*.google.com", BlockRules = "1.2.3.4",
    };
}
