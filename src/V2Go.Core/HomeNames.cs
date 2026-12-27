using System.Net;
using System.Net.Sockets;

namespace V2Go.Core;

/// <summary>
/// A small name server for the tunnel that has the lookups done by the network this device is in, not through the VPN. Sites that are opened directly need it:
/// some of their names are known only inside their own country.
/// </summary>
public sealed class HomeNames : IDisposable
{
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
    readonly UdpClient _local = new(new IPEndPoint(IPAddress.Loopback, 0));
    readonly Func<byte[], byte[]?> _ask;

    public int Port => ((IPEndPoint)_local.Client.LocalEndPoint!).Port;

    /// <param name="ask">Answers one DNS packet; null if there is no answer, and then the core asks elsewhere. Runs on its own thread.</param>
    public HomeNames(Func<byte[], byte[]?> ask)
    {
        _ask = ask;
        _ = RunAsync();
    }

    async Task RunAsync()
    {
        while (true)
            try { var question = await _local.ReceiveAsync(); _ = Task.Run(() => Answer(question)); }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { }
    }

    void Answer(UdpReceiveResult question)
    {
        try { if (_ask(question.Buffer) is { } answer) _local.Send(answer, question.RemoteEndPoint); }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
    }

    /// <summary>Asks a name server directly. Only where the system leaves this app out of the tunnel and lets it reach the router.</summary>
    public static byte[]? AskServer(byte[] question, IPEndPoint? server)
    {
        if (server is null) return null;
        using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = (int)Limit.TotalMilliseconds };
        socket.Connect(server);
        socket.Send(question);
        var answer = new byte[4096];
        return answer[..socket.Receive(answer)];
    }

    /// <summary>Asks the name service of macOS.</summary>
    public static byte[]? AskMac(byte[] question, string card) => MacNames.Ask(question, card, Limit);

    public void Dispose() => _local.Dispose();
}
