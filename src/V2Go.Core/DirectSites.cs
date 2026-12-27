namespace V2Go.Core;

/// <summary>Finds the sites of one country, so that they can be opened without the server: many of them only answer to addresses from their own country.</summary>
public static class DirectSites
{
    /// <summary>Every country in geoip.dat, from countries.txt: its code, and its name by language.</summary>
    public static readonly IReadOnlyList<(string Code, IReadOnlyDictionary<string, string> Names)> Countries = Load();

    static readonly HashSet<string> Known = [.. Countries.Select(c => c.Code)];

    /// <summary>Lists of a country's sites in geosite.dat. They also cover sites with addresses such as .com.</summary>
    static readonly Dictionary<string, string> Lists = new() { ["ir"] = "category-ir", ["cn"] = "cn", ["ru"] = "category-ru" };

    // Country domains that sites all over the world use (t.me, github.io, twitch.tv). For these countries only the IP address counts.
    static readonly HashSet<string> Shared = [.. "ac ag ai as bz cc cd cf co dj fm ga gg gq im io la ly me ml ms mu nu pw sc sh so st tk tl to tv vc vg ws".Split(' ')];

    static readonly Dictionary<string, string[]> OwnScript = new()
    {
        ["ae"] = ["xn--mgbaam7a8h"], ["am"] = ["xn--y9a3aq"], ["bd"] = ["xn--54b7fta0cc"], ["bg"] = ["xn--90ae"], ["by"] = ["xn--90ais"], ["cn"] = ["xn--fiqs8s", "xn--fiqz9s"],
        ["dz"] = ["xn--lgbbat1ad8j"], ["eg"] = ["xn--wgbh1c"], ["ge"] = ["xn--node"], ["gr"] = ["xn--qxam"], ["hk"] = ["xn--j6w193g"], ["in"] = ["xn--h2brj9c"], ["iq"] = ["xn--mgbtx2b"],
        ["ir"] = ["xn--mgba3a4f16a"], ["jo"] = ["xn--mgbayh7gpa"], ["kr"] = ["xn--3e0b707e"], ["kz"] = ["xn--80ao21a"], ["ma"] = ["xn--mgbc0a9azcg"], ["mk"] = ["xn--d1alf"], ["mn"] = ["xn--l1acc"],
        ["my"] = ["xn--mgbx4cd0ab"], ["om"] = ["xn--mgb9awbf"], ["pk"] = ["xn--mgbai9azgqp6j"], ["ps"] = ["xn--ygbi2ammx"], ["qa"] = ["xn--wgbl6a"], ["rs"] = ["xn--90a3ac"], ["ru"] = ["xn--p1ai"],
        ["sa"] = ["xn--mgberp4a5d4ar"], ["sg"] = ["xn--yfro4i67o"], ["sy"] = ["xn--ogbpf8fl"], ["th"] = ["xn--o3cw4h"], ["tn"] = ["xn--pgbs0dh"], ["tw"] = ["xn--kprw13d", "xn--kpry57d"], ["ua"] = ["xn--j1amh"],
    };

    /// <summary>False for "" and for codes the core would refuse to start with.</summary>
    public static bool IsKnown(string country) => Known.Contains(country);

    /// <summary>The country's top-level domains.</summary>
    public static IReadOnlyList<string> Domains(string country) =>
        Shared.Contains(country) ? [] : [country == "gb" ? "uk" : country, .. OwnScript.GetValueOrDefault(country, [])];

    public static string? List(string country) => Lists.GetValueOrDefault(country);

    static List<(string, IReadOnlyDictionary<string, string>)> Load()
    {
        using var reader = new StreamReader(typeof(DirectSites).Assembly.GetManifestResourceStream("countries.txt")!);
        var languages = reader.ReadLine()!.Split('|')[1..];
        List<(string, IReadOnlyDictionary<string, string>)> all = [];
        while (reader.ReadLine() is { } line)
            if (line.Split('|') is [var code, .. var names]) all.Add((code, languages.Zip(names).ToDictionary(p => p.First, p => p.Second)));
        return all;
    }
}
