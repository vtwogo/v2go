using System.Net;
using System.Net.Sockets;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class PortTests
{
    [Fact]
    public void Moves_away_from_ports_that_cannot_be_had()
    {
        var port = CoreProcess.FreePorts(1)[0];
        if (port > 60000) port -= 10000;
        while (CoreProcess.IsPortBusy(port)) port--;
        Assert.Equal(port, CoreProcess.UsablePort(port));
        Assert.NotEqual(port, CoreProcess.UsablePort(port, taken: port));

        // Bound but not listening: the list of listeners doesn't show it, as with the ranges that Windows sets aside.
        using var holder = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        holder.Bind(new IPEndPoint(IPAddress.Loopback, port));
        Assert.True(CoreProcess.IsPortBusy(port));
        var other = CoreProcess.UsablePort(port);
        Assert.NotEqual(port, other);
        Assert.False(CoreProcess.IsPortBusy(other));

        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, other));
        Assert.True(CoreProcess.IsPortBusy(other));
    }
}
