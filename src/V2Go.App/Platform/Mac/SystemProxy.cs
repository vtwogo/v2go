using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace V2Go.App.Services;

/// <summary>
/// Turns the macOS web proxy on for the network services in use and restores exactly what was there before.
/// The previous state is kept on disk, so it is also restored on the next start if the app or Mac went down while connected.
/// </summary>
public sealed partial class SystemProxy
{
    static readonly string[] Bypass = ["localhost", "*.local", "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16"];
    readonly string _backupPath, _directory;
    readonly Lock _lock = new();
    int _port;

    public sealed record Proxy(bool On, string Server, string Port);
    public sealed record Service(string Name, Proxy Web, Proxy Secure, bool AutoOn, string[] Bypass);

    /// <summary>Runs networksetup; replaced in tests, which must not touch the real network settings.</summary>
    internal static Func<string[], (int Code, string Output)> Tool = ProxyHelper.Run;
    /// <summary>Asks for the permission that a refused change needs.</summary>
    internal static Func<bool> Permit = ProxyHelper.Install;
    /// <summary>Devices that are connected now, such as en0.</summary>
    internal static Func<IEnumerable<string>> Devices = () => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().UnicastAddresses.Any(a => !a.Address.IsIPv6LinkLocal)).Select(n => n.Name);

    public SystemProxy(string directory)
    {
        _directory = directory;
        _backupPath = Path.Combine(directory, "proxy-backup.json");
        // Changing from Wi-Fi to a cable, for example, brings in a service that has no proxy yet.
        NetworkChange.NetworkAddressChanged += (_, _) => { try { Apply(); } catch (IOException) { } };
    }

    public void Enable(int httpPort)
    {
        lock (_lock) _port = httpPort;
        Apply();
    }

    void Apply()
    {
        lock (_lock)
        {
            if (_port == 0) return;
            var saved = Load();
            var fresh = ServicesInUse().Where(n => saved.All(s => s.Name != n)).Select(Read).ToList();
            if (fresh.Count == 0) return;
            Directory.CreateDirectory(_directory);
            File.WriteAllText(_backupPath, JsonSerializer.Serialize(saved.Concat(fresh))); // before anything is changed
            var on = new Proxy(true, "127.0.0.1", _port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            void TurnOn() { foreach (var s in fresh) Write(new(s.Name, on, on, false, Bypass)); }
            try { TurnOn(); }
            catch (IOException e) when (e.Message.Contains("admin privileges"))
            {
                if (!Permit()) throw new IOException(Strings.Get("proxyRefused"));
                TurnOn();
            }
        }
    }

    /// <summary>Does nothing unless a previous <see cref="Enable"/> has not been undone.</summary>
    public void Restore()
    {
        lock (_lock)
        {
            _port = 0;
            if (!File.Exists(_backupPath)) return;
            foreach (var s in Load())
                try { Write(s); } catch (IOException) { } // a service that was removed meanwhile
            File.Delete(_backupPath);
        }
    }

    /// <summary>Whether macOS really uses our proxy. It doesn't while another VPN carries the connection.</summary>
    public static bool IsEffective(int port)
    {
        for (var i = 0; ; i++)
        {
            var now = Ui.Run("/usr/sbin/scutil", "--proxy").Output;
            if (now.Contains("HTTPEnable : 1") && now.Contains($"HTTPPort : {port}\n") && now.Contains("HTTPProxy : 127.0.0.1")) return true;
            if (i == 10) return false;
            Thread.Sleep(200); // macOS needs a moment to apply it
        }
    }

    List<Service> Load()
    {
        try { return File.Exists(_backupPath) ? JsonSerializer.Deserialize<List<Service>>(File.ReadAllText(_backupPath)) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    static IEnumerable<string> ServicesInUse()
    {
        var devices = Devices().ToHashSet();
        return ServiceLine().Matches(Call("-listnetworkserviceorder")).Where(m => devices.Contains(m.Groups[2].Value)).Select(m => m.Groups[1].Value.Trim());
    }

    static Service Read(string name)
    {
        static Proxy Parse(string text)
        {
            string Field(string key) => Regex.Match(text, $"^{key}: *(.*)$", RegexOptions.Multiline).Groups[1].Value.Trim();
            return new(Field("Enabled") == "Yes", Field("Server"), Field("Port"));
        }
        var bypass = Call("-getproxybypassdomains", name).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => !l.Contains(' ')).ToArray();
        return new(name, Parse(Call("-getwebproxy", name)), Parse(Call("-getsecurewebproxy", name)), Parse(Call("-getautoproxyurl", name)).On, bypass);
    }

    static void Write(Service s)
    {
        void Set(string kind, Proxy p)
        {
            // Setting an address also turns the proxy on.
            if (p.Server != "") Call($"-set{kind}", s.Name, p.Server, p.Port);
            Call($"-set{kind}state", s.Name, p.On ? "on" : "off");
        }
        Set("webproxy", s.Web);
        Set("securewebproxy", s.Secure);
        Call("-setautoproxystate", s.Name, s.AutoOn ? "on" : "off");
        Call(["-setproxybypassdomains", s.Name, .. s.Bypass is [] ? ["Empty"] : s.Bypass]);
    }

    static string Call(params string[] args)
    {
        var (code, output) = Tool(args);
        // It may report a failure in words only.
        return code == 0 && !output.Contains("** Error") ? output : throw new IOException("networksetup: " + output.Trim());
    }

    [GeneratedRegex(@"^\(\d+\) (.+)\n\(Hardware Port: .*, Device: (\S+)\)", RegexOptions.Multiline)]
    private static partial Regex ServiceLine();
}
