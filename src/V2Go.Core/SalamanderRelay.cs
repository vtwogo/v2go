using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;

namespace V2Go.Core;

/// <summary>What a <see cref="SalamanderRelay"/> or, with a method, a <see cref="StreamCipherRelay"/> needs: the local port the core talks to, the real server, and the network card if it matters. Without a password packets pass unchanged.</summary>
public sealed record RelayTarget(int LocalPort, string Host, int Port, string Password, string? Interface = null, string Method = "")
{
    /// <summary>For a <see cref="DnsTunnel"/> its whole config.</summary>
    public Server? Dns { get; init; }
}

/// <summary>
/// Adds Hysteria2's "salamander" obfuscation between v2ray, which lacks it, and the server.
/// Each packet becomes 8 random bytes followed by the data XORed with BLAKE2b-256(password + those bytes).
/// </summary>
public sealed class SalamanderRelay : IDisposable
{
    const int SaltSize = 8, KeySize = 32, IdleMilliseconds = 120_000;

    readonly RelayTarget _target;
    readonly byte[] _password;
    readonly Socket _local;
    readonly CancellationTokenSource _stop = new();
    /// <summary>One socket to the server per local port of the core. v2ray opens many at once when the first requests arrive together, so only silent ones are closed.</summary>
    readonly ConcurrentDictionary<EndPoint, Peer> _peers = new();

    sealed class Peer(Socket socket) { public readonly Socket Socket = socket; public long LastUsed = Environment.TickCount64; }

    public SalamanderRelay(RelayTarget target)
    {
        _target = target;
        _password = Encoding.UTF8.GetBytes(target.Password);
        _local = NewSocket(AddressFamily.InterNetwork);
        try { _local.Bind(new IPEndPoint(IPAddress.Loopback, target.LocalPort)); }
        catch { _local.Dispose(); throw; }
        _ = Task.Run(SendLoopAsync);
    }

    static Socket NewSocket(AddressFamily family)
    {
        var s = new Socket(family, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 4 << 20, SendBufferSize = 4 << 20 };
        if (OperatingSystem.IsWindows())
        {
            s.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null); // SIO_UDP_CONNRESET: an unreachable peer is not a receive error
            if (family == AddressFamily.InterNetwork) s.DontFragment = true; // QUIC finds the packet size by itself
        }
        return s;
    }

    async Task SendLoopAsync()
    {
        var plain = new byte[65536];
        var packet = new byte[65536 + SaltSize];
        IPEndPoint? server = null;
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var got = await _local.ReceiveFromAsync(plain, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), _stop.Token);
                server ??= await ResolveAsync();
                if (!_peers.TryGetValue(got.RemoteEndPoint, out var peer)) peer = await AddPeerAsync(got.RemoteEndPoint, server);
                peer.LastUsed = Environment.TickCount64;
                if (_password.Length == 0) { await peer.Socket.SendAsync(plain.AsMemory(0, got.ReceivedBytes), SocketFlags.None, _stop.Token); continue; }
                Random.Shared.NextBytes(packet.AsSpan(0, SaltSize));
                plain.AsSpan(0, got.ReceivedBytes).CopyTo(packet.AsSpan(SaltSize));
                Mask(_password, packet.AsSpan(0, SaltSize), packet.AsSpan(SaltSize, got.ReceivedBytes));
                await peer.Socket.SendAsync(packet.AsMemory(0, got.ReceivedBytes + SaltSize), SocketFlags.None, _stop.Token);
            }
            catch (SocketException) { } // this packet is lost; QUIC sends it again
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
        }
    }

    async Task<IPEndPoint> ResolveAsync()
    {
        var all = await Dns.GetHostAddressesAsync(_target.Host, _stop.Token);
        return new(all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all[0], _target.Port);
    }

    async Task<Peer> AddPeerAsync(EndPoint core, IPEndPoint server)
    {
        foreach (var (key, idle) in _peers)
            if (Environment.TickCount64 - idle.LastUsed > IdleMilliseconds && _peers.TryRemove(key, out _)) idle.Socket.Dispose();
        var socket = NewSocket(server.AddressFamily);
        try { if (_target.Interface is { } card) Tunnel.Bind(socket, card); await socket.ConnectAsync(server, _stop.Token); }
        catch { socket.Dispose(); throw; }
        var peer = _peers[core] = new Peer(socket);
        _ = Task.Run(() => ReceiveLoopAsync(core, peer));
        return peer;
    }

    async Task ReceiveLoopAsync(EndPoint core, Peer peer)
    {
        var packet = new byte[4096]; // QUIC packets stay below 1500 bytes
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var n = await peer.Socket.ReceiveAsync(packet, SocketFlags.None, _stop.Token);
                peer.LastUsed = Environment.TickCount64;
                if (_password.Length == 0) { await _local.SendToAsync(packet.AsMemory(0, n), SocketFlags.None, core, _stop.Token); continue; }
                if (n <= SaltSize) continue;
                Mask(_password, packet.AsSpan(0, SaltSize), packet.AsSpan(SaltSize, n - SaltSize));
                await _local.SendToAsync(packet.AsMemory(SaltSize, n - SaltSize), SocketFlags.None, core, _stop.Token);
            }
            catch (SocketException) when (!_stop.IsCancellationRequested) { await Task.Delay(10); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _local.Dispose();
        foreach (var p in _peers.Values) p.Socket.Dispose();
    }

    /// <summary>XORs the data with the key of this salt; doing it twice restores the data.</summary>
    internal static void Mask(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, Span<byte> data)
    {
        Span<byte> input = stackalloc byte[256];
        input = password.Length + salt.Length <= input.Length ? input[..(password.Length + salt.Length)] : new byte[password.Length + salt.Length];
        password.CopyTo(input);
        salt.CopyTo(input[password.Length..]);
        Span<byte> key = stackalloc byte[KeySize];
        Blake2b256(input, key);
        for (var i = 0; i < data.Length; i++) data[i] ^= key[i & (KeySize - 1)];
    }

    static readonly ulong[] Iv =
    [
        0x6a09e667f3bcc908, 0xbb67ae8584caa73b, 0x3c6ef372fe94f82b, 0xa54ff53a5f1d36f1,
        0x510e527fade682d1, 0x9b05688c2b3e6c1f, 0x1f83d9abfb41bd6b, 0x5be0cd19137e2179,
    ];

    static readonly byte[][] Sigma =
    [
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15], [14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3],
        [11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4], [7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8],
        [9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13], [2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9],
        [12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11], [13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10],
        [6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5], [10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0],
    ];

    /// <summary>BLAKE2b with a 32-byte result and no key (RFC 7693). .NET does not include it.</summary>
    internal static void Blake2b256(ReadOnlySpan<byte> input, Span<byte> output)
    {
        Span<ulong> h = stackalloc ulong[8], v = stackalloc ulong[16], m = stackalloc ulong[16];
        Span<byte> block = stackalloc byte[128];
        Iv.CopyTo(h);
        h[0] ^= 0x01010000 ^ KeySize;
        for (var offset = 0; ; offset += 128)
        {
            var last = input.Length - offset <= 128;
            block.Clear();
            (last ? input[offset..] : input.Slice(offset, 128)).CopyTo(block);
            for (var i = 0; i < 16; i++) m[i] = BinaryPrimitives.ReadUInt64LittleEndian(block[(i * 8)..]);
            h.CopyTo(v);
            Iv.CopyTo(v[8..]);
            v[12] ^= (ulong)(last ? input.Length : offset + 128);
            if (last) v[14] = ~v[14];
            for (var round = 0; round < 12; round++)
            {
                var s = Sigma[round % 10];
                Mix(v, 0, 4, 8, 12, m[s[0]], m[s[1]]); Mix(v, 1, 5, 9, 13, m[s[2]], m[s[3]]);
                Mix(v, 2, 6, 10, 14, m[s[4]], m[s[5]]); Mix(v, 3, 7, 11, 15, m[s[6]], m[s[7]]);
                Mix(v, 0, 5, 10, 15, m[s[8]], m[s[9]]); Mix(v, 1, 6, 11, 12, m[s[10]], m[s[11]]);
                Mix(v, 2, 7, 8, 13, m[s[12]], m[s[13]]); Mix(v, 3, 4, 9, 14, m[s[14]], m[s[15]]);
            }
            for (var i = 0; i < 8; i++) h[i] ^= v[i] ^ v[i + 8];
            if (last) break;
        }
        for (var i = 0; i < 4; i++) BinaryPrimitives.WriteUInt64LittleEndian(output[(i * 8)..], h[i]);
    }

    static void Mix(Span<ulong> v, int a, int b, int c, int d, ulong x, ulong y)
    {
        v[a] += v[b] + x; v[d] = BitOperations.RotateRight(v[d] ^ v[a], 32);
        v[c] += v[d]; v[b] = BitOperations.RotateRight(v[b] ^ v[c], 24);
        v[a] += v[b] + y; v[d] = BitOperations.RotateRight(v[d] ^ v[a], 16);
        v[c] += v[d]; v[b] = BitOperations.RotateRight(v[b] ^ v[c], 63);
    }
}
