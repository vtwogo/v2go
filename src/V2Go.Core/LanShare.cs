using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace V2Go.Core;

/// <summary>
/// Lets other devices on the local network use the running connection: one port that takes both HTTP and SOCKS5 and hands them to the core.
/// It is apart from the core, so that sharing starts and stops without connecting again.
/// </summary>
public sealed class LanShare : IDisposable
{
    public const int UsualPort = 10810;
    readonly TcpListener _listener;
    readonly CancellationTokenSource _stop = new();
    readonly ConcurrentDictionary<IPAddress, DateTime> _seen = new();
    readonly int _http, _socks;

    public int Port { get; }
    /// <summary>Devices that used the connection in the last two minutes.</summary>
    public int Devices => _seen.Values.Count(t => DateTime.UtcNow - t < TimeSpan.FromMinutes(2));

    /// <param name="http">Local port of the core for shared HTTP.</param>
    /// <param name="socks">Local port of the core for shared SOCKS5.</param>
    public LanShare(int port, int http, int socks)
    {
        (Port, _http, _socks) = (port, http, socks);
        _listener = new(IPAddress.Any, port);
        _listener.Start();
        _ = AcceptAsync();
    }

    async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try { _ = ServeAsync(await _listener.AcceptSocketAsync(_stop.Token)); }
            catch (SocketException) when (!_stop.IsCancellationRequested) { await Task.Delay(100); } // a guest that has already gone
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { return; }
        }
    }

    async Task ServeAsync(Socket guest)
    {
        using var core = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        using (guest)
            try
            {
                var from = ((IPEndPoint)guest.RemoteEndPoint!).Address;
                if (!IsLocal(from)) return; // never open to the internet, also not on a computer with a public address
                guest.NoDelay = core.NoDelay = true;
                var first = new byte[1];
                using (var patience = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    patience.CancelAfter(TimeSpan.FromSeconds(30));
                    if (await guest.ReceiveAsync(first, SocketFlags.Peek, patience.Token) == 0) return;
                }
                await core.ConnectAsync(IPAddress.Loopback, first[0] == 5 ? _socks : _http, _stop.Token);
                _seen[from] = DateTime.UtcNow;
                using var broken = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                await Task.WhenAll(PumpAsync(guest, core, from, broken), PumpAsync(core, guest, from, broken));
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    async Task PumpAsync(Socket from, Socket to, IPAddress guest, CancellationTokenSource broken)
    {
        var buffer = new byte[32 * 1024];
        try
        {
            int n;
            while ((n = await from.ReceiveAsync(buffer, broken.Token)) > 0)
            {
                _seen[guest] = DateTime.UtcNow;
                for (var sent = 0; sent < n;) sent += await to.SendAsync(buffer.AsMemory(sent, n - sent), broken.Token);
            }
            to.Shutdown(SocketShutdown.Send); // the other direction may go on
        }
        catch { broken.Cancel(); throw; }
    }

    /// <summary>Addresses of home and office networks and hotspots.</summary>
    public static bool IsLocal(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
    }

    /// <summary>The address other devices reach this one at, or null without a local network.</summary>
    public static IPAddress? Address()
    {
        List<(string, IPAddress, bool)> all = [];
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.OperationalStatus is not (OperationalStatus.Up or OperationalStatus.Unknown) || card.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp) continue;
                var properties = card.GetIPProperties();
                bool gateway;
                try { gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)); } catch (Exception e) when (e is PlatformNotSupportedException or NetworkInformationException or IOException or UnauthorizedAccessException) { gateway = false; }
                all.AddRange(properties.UnicastAddresses.Select(a => (card.Name, a.Address, gateway)));
            }
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { }
        return Choose(all);
    }

    /// <summary>The network with a way to the internet first, then a hotspot of this device. Mobile data, other VPNs and virtual machines don't count.</summary>
    public static IPAddress? Choose(IEnumerable<(string Card, IPAddress Address, bool Gateway)> all) => all
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && IsLocal(a.Address) && a.Address.GetAddressBytes()[0] != 169)
        .Where(a => !Others.Any(o => a.Card.StartsWith(o, StringComparison.OrdinalIgnoreCase)))
        .OrderByDescending(a => a.Gateway).Select(a => a.Address).FirstOrDefault();

    static readonly string[] Others = ["rmnet", "ccmni", "pdp", "v4-rmnet", "r_rmnet", "utun", "tun", "tap", "ppp", "ipsec", "wg", "vEthernet", "VMware", "VirtualBox", "vmnet", "docker", "br-", "veth", Tunnel.Name];

    public void Dispose() { _stop.Cancel(); _listener.Stop(); }
}
