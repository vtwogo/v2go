using System.Net;
using System.Net.Sockets;

namespace V2Go.Core;

/// <summary>
/// Passes name lookups on to the name server of the network this device is in, past the tunnel. Sites that are opened directly need it: some of their names
/// are known only inside their own country. The server is looked for again and again, because the device may move to another network.
/// </summary>
public sealed class HomeNames : IDisposable
{
    readonly UdpClient _local = new(new IPEndPoint(IPAddress.Loopback, 0));
    readonly Func<(IPAddress? Server, string Card)> _find;
    readonly int _port;
    (IPAddress? Server, string Card) _home;
    long _foundAt = long.MinValue / 2;

    public int Port => ((IPEndPoint)_local.Client.LocalEndPoint!).Port;

    /// <param name="find">The name server now, and the network card that leads to it; "" where the system leaves this app out of the tunnel.</param>
    public HomeNames(Func<(IPAddress? Server, string Card)> find, int port = 53)
    {
        (_find, _port) = (find, port);
        _ = RunAsync();
    }

    async Task RunAsync()
    {
        while (true)
            try { _ = AnswerAsync(await _local.ReceiveAsync()); }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { } // Windows reports here that an answer could not be delivered
    }

    async Task AnswerAsync(UdpReceiveResult question)
    {
        try
        {
            if (Environment.TickCount64 - _foundAt > 10_000) (_home, _foundAt) = (await Task.Run(_find), Environment.TickCount64);
            if (_home is not ({ } server, var card)) return;
            using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            if (card != "") Tunnel.Bind(socket, card);
            await socket.ConnectAsync(server, _port);
            await socket.SendAsync(question.Buffer);
            var answer = new byte[4096];
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var length = await socket.ReceiveAsync(answer, limit.Token);
            await _local.SendAsync(answer.AsMemory(0, length), question.RemoteEndPoint);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { _foundAt = long.MinValue / 2; } // the core asks elsewhere
    }

    public void Dispose() => _local.Dispose();
}
