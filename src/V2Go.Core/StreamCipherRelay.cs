using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace V2Go.Core;

/// <summary>
/// Speaks the old Shadowsocks ciphers (AES-CFB, AES-CTR, ChaCha20, RC4-MD5), which both cores have dropped and many free servers still use.
/// The core reaches it as a SOCKS5 server on a local port. SOCKS5 and Shadowsocks write addresses alike, so what follows the command goes on encrypted.
/// </summary>
public sealed class StreamCipherRelay : IDisposable
{
    readonly RelayTarget _target;
    readonly byte[] _key;
    readonly TcpListener _listener;
    readonly CancellationTokenSource _stop = new();

    public StreamCipherRelay(RelayTarget target)
    {
        _target = target;
        _key = StreamCipher.Key(target.Method, target.Password);
        _listener = new(IPAddress.Loopback, target.LocalPort);
        _listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
            try { var s = await _listener.AcceptSocketAsync(_stop.Token); _ = Task.Run(() => ServeAsync(s)); }
            catch (SocketException) { }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or InvalidOperationException) { return; }
    }

    async Task ServeAsync(Socket core)
    {
        using var _ = core;
        try
        {
            core.NoDelay = true;
            using var stream = new NetworkStream(core);
            var b = new byte[262];
            await stream.ReadExactlyAsync(b.AsMemory(0, 2), _stop.Token);
            await stream.ReadExactlyAsync(b.AsMemory(2, b[1]), _stop.Token);
            await stream.WriteAsync(new byte[] { 5, 0 }, _stop.Token);
            await stream.ReadExactlyAsync(b.AsMemory(0, 5), _stop.Token); // version, command, 0, kind of address, its first byte
            var length = AddressLength(b.AsSpan(3, 2));
            if (length == 0) return;
            await stream.ReadExactlyAsync(b.AsMemory(5, length - 2), _stop.Token);
            if (b[1] == 1) await ConnectAsync(core, stream, b.AsMemory(3, length));
            else if (b[1] == 3) await AssociateAsync(core, stream);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    /// <summary>Bytes of an address with its port, from the kind of address and the byte after it; 0 if the kind is unknown.</summary>
    static int AddressLength(ReadOnlySpan<byte> start) => start[0] switch { 1 => 7, 3 => 4 + start[1], 4 => 19, _ => 0 };

    static byte[] Reply(byte status, int port) => [5, status, 0, 1, 127, 0, 0, 1, (byte)(port >> 8), (byte)port];

    async Task<Socket> OpenAsync(ProtocolType protocol)
    {
        var all = await Dns.GetHostAddressesAsync(_target.Host.Trim('[', ']'), _stop.Token);
        var ip = all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all[0];
        var socket = new Socket(ip.AddressFamily, protocol == ProtocolType.Tcp ? SocketType.Stream : SocketType.Dgram, protocol);
        try
        {
            if (protocol == ProtocolType.Tcp) socket.NoDelay = true;
            if (_target.Interface is { } card) Tunnel.Bind(socket, card);
            await socket.ConnectAsync(new IPEndPoint(ip, _target.Port), _stop.Token);
            return socket;
        }
        catch { socket.Dispose(); throw; }
    }

    async Task ConnectAsync(Socket core, NetworkStream stream, ReadOnlyMemory<byte> address)
    {
        Socket server;
        try { server = await OpenAsync(ProtocolType.Tcp); }
        catch (SocketException) { await stream.WriteAsync(Reply(5, 0), _stop.Token); return; }
        using (server)
        {
            await stream.WriteAsync(Reply(0, 0), _stop.Token);
            async Task Up()
            {
                var iv = RandomNumberGenerator.GetBytes(StreamCipher.IvLength(_target.Method));
                using var cipher = new StreamCipher(_target.Method, _key, iv, true);
                var data = new byte[32768];
                address.CopyTo(data);
                cipher.Apply(data.AsSpan(0, address.Length));
                await server.SendAsync((byte[])[.. iv, .. data.AsSpan(0, address.Length)], _stop.Token);
                for (int n; (n = await core.ReceiveAsync(data, _stop.Token)) > 0;) { cipher.Apply(data.AsSpan(0, n)); await SendAllAsync(server, data.AsMemory(0, n)); }
                server.Shutdown(SocketShutdown.Send);
            }
            async Task Down()
            {
                using var source = new NetworkStream(server);
                var iv = new byte[StreamCipher.IvLength(_target.Method)];
                await source.ReadExactlyAsync(iv, _stop.Token);
                using var cipher = new StreamCipher(_target.Method, _key, iv, false);
                var data = new byte[32768];
                for (int n; (n = await server.ReceiveAsync(data, _stop.Token)) > 0;) { cipher.Apply(data.AsSpan(0, n)); await SendAllAsync(core, data.AsMemory(0, n)); }
                core.Shutdown(SocketShutdown.Send);
            }
            // One side may finish first; an error on either ends both.
            Task up = Up(), down = Down(), first = await Task.WhenAny(up, down);
            try { await first; await (first == up ? down : up); }
            finally { core.Close(); server.Close(); _ = Task.WhenAll(up, down).ContinueWith(t => t.Exception, TaskScheduler.Default); }
        }
    }

    async Task SendAllAsync(Socket to, ReadOnlyMemory<byte> data)
    {
        while (data.Length > 0) data = data[await to.SendAsync(data, _stop.Token)..];
    }

    /// <summary>Packets, each encrypted by itself, for as long as the connection that asked for them stays open.</summary>
    async Task AssociateAsync(Socket core, NetworkStream stream)
    {
        using var local = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        local.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        Socket server;
        try { server = await OpenAsync(ProtocolType.Udp); }
        catch (SocketException) { await stream.WriteAsync(Reply(5, 0), _stop.Token); return; }
        using (server)
        {
            await stream.WriteAsync(Reply(0, ((IPEndPoint)local.LocalEndPoint!).Port), _stop.Token);
            EndPoint? from = null;
            var size = StreamCipher.IvLength(_target.Method);
            async Task Up()
            {
                var data = new byte[65536];
                while (true)
                    try
                    {
                        var got = await local.ReceiveFromAsync(data, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), _stop.Token);
                        from = got.RemoteEndPoint;
                        if (got.ReceivedBytes < 4 || data[2] != 0) continue; // parts of packets are never sent
                        var iv = RandomNumberGenerator.GetBytes(size);
                        using var cipher = new StreamCipher(_target.Method, _key, iv, true);
                        cipher.Apply(data.AsSpan(3, got.ReceivedBytes - 3));
                        await server.SendAsync((byte[])[.. iv, .. data.AsSpan(3, got.ReceivedBytes - 3)], _stop.Token);
                    }
                    catch (SocketException) when (!_stop.IsCancellationRequested) { await Task.Delay(10); } // this packet is lost
            }
            async Task Down()
            {
                var data = new byte[65536];
                while (true)
                    try
                    {
                        var n = await server.ReceiveAsync(data, _stop.Token);
                        if (n <= size || from is null) continue;
                        using var cipher = new StreamCipher(_target.Method, _key, data.AsSpan(0, size), false);
                        cipher.Apply(data.AsSpan(size, n - size));
                        await local.SendToAsync((byte[])[0, 0, 0, .. data.AsSpan(size, n - size)], SocketFlags.None, from, _stop.Token);
                    }
                    catch (SocketException) when (!_stop.IsCancellationRequested) { await Task.Delay(10); }
            }
            var both = Task.WhenAll(Up(), Down());
            try { while (await core.ReceiveAsync(new byte[64], _stop.Token) > 0) { } }
            finally { local.Close(); server.Close(); _ = both.ContinueWith(t => t.Exception, TaskScheduler.Default); }
        }
    }

    public void Dispose() { _stop.Cancel(); _listener.Stop(); }
}

/// <summary>One direction of a connection in one of the old Shadowsocks ciphers.</summary>
sealed class StreamCipher : IDisposable
{
    public static readonly string[] Methods =
    [
        "aes-128-cfb", "aes-192-cfb", "aes-256-cfb", "aes-128-ctr", "aes-192-ctr", "aes-256-ctr", "chacha20-ietf", "chacha20", "rc4-md5",
    ];

    const int Batch = 4096; // bytes of key stream made at once where it doesn't depend on the data; a multiple of both block sizes

    readonly string _method;
    readonly bool _encrypt, _cfb;
    readonly ICryptoTransform? _aes;
    readonly byte[] _iv, _blocks, _pad;
    readonly uint[]? _chacha;
    readonly byte[]? _rc4;
    int _used, _ready, _i, _j;

    public static int IvLength(string method) => method switch { "chacha20" => 8, "chacha20-ietf" => 12, _ => 16 };

    /// <summary>The key OpenSSL's EVP_BytesToKey makes of a password.</summary>
    public static byte[] Key(string method, string password)
    {
        var length = method.StartsWith("aes-", StringComparison.Ordinal) ? int.Parse(method.AsSpan(4, 3)) / 8 : method == "rc4-md5" ? 16 : 32;
        byte[] secret = Encoding.UTF8.GetBytes(password), key = [], last = [];
        while (key.Length < length) key = [.. key, .. last = MD5.HashData([.. last, .. secret])];
        return key[..length];
    }

    public StreamCipher(string method, byte[] key, ReadOnlySpan<byte> iv, bool encrypt)
    {
        (_method, _encrypt, _cfb, _iv, _blocks, _pad) = (method, encrypt, method.EndsWith("-cfb", StringComparison.Ordinal), iv.ToArray(), [], []);
        if (method == "rc4-md5")
        {
            var k = MD5.HashData([.. key, .. iv]);
            _rc4 = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            for (int i = 0, j = 0; i < 256; i++) { j = j + _rc4[i] + k[i & 15] & 255; (_rc4[i], _rc4[j]) = (_rc4[j], _rc4[i]); }
            return;
        }
        (_blocks, _pad) = (new byte[Batch], new byte[Batch]);
        if (method.StartsWith("aes-", StringComparison.Ordinal))
        {
            using var aes = Aes.Create();
            (aes.Key, aes.Mode, aes.Padding) = (key, CipherMode.ECB, PaddingMode.None);
            _aes = aes.CreateEncryptor();
            return;
        }
        _chacha = new uint[16];
        (_chacha[0], _chacha[1], _chacha[2], _chacha[3]) = (0x61707865, 0x3320646e, 0x79622d32, 0x6b206574);
        for (var i = 0; i < 8; i++) _chacha[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4));
        for (var i = 0; i < iv.Length / 4; i++) _chacha[16 - iv.Length / 4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(iv[(i * 4)..]);
    }

    /// <summary>Encrypts or decrypts the next bytes in place.</summary>
    public void Apply(Span<byte> data)
    {
        if (_rc4 is not null)
        {
            for (var n = 0; n < data.Length; n++)
            {
                _i = _i + 1 & 255; _j = _j + _rc4[_i] & 255;
                (_rc4[_i], _rc4[_j]) = (_rc4[_j], _rc4[_i]);
                data[n] ^= _rc4[_rc4[_i] + _rc4[_j] & 255];
            }
            return;
        }
        if (_cfb) { ApplyCfb(data); return; }
        while (data.Length > 0)
        {
            if (_used == _ready) { if (_aes is not null) NextCtr(); else NextChaCha(); (_used, _ready) = (0, Batch); }
            var n = Math.Min(data.Length, _ready - _used);
            Xor(data[..n], _pad.AsSpan(_used, n));
            _used += n;
            data = data[n..];
        }
    }

    /// <summary>In CFB the key stream of a block is the encrypted block before it, as sent. _iv collects the block in progress; _used counts its bytes.</summary>
    void ApplyCfb(Span<byte> data)
    {
        while (data.Length > 0)
        {
            if (_used is 0 or 16)
            {
                if (!_encrypt && data.Length >= 32)
                {
                    // All blocks before are known when decrypting, so many go at once.
                    var whole = Math.Min(data.Length & ~15, Batch);
                    _iv.CopyTo(_blocks, 0);
                    data[..(whole - 16)].CopyTo(_blocks.AsSpan(16));
                    data.Slice(whole - 16, 16).CopyTo(_iv);
                    _aes!.TransformBlock(_blocks, 0, whole, _pad, 0);
                    Xor(data[..whole], _pad.AsSpan(0, whole));
                    data = data[whole..];
                    _used = 0;
                    continue;
                }
                _aes!.TransformBlock(_iv, 0, 16, _pad, 0);
                _used = 0;
            }
            var n = Math.Min(data.Length, 16 - _used);
            if (!_encrypt) data[..n].CopyTo(_iv.AsSpan(_used));
            Xor(data[..n], _pad.AsSpan(_used, n));
            if (_encrypt) data[..n].CopyTo(_iv.AsSpan(_used));
            _used += n;
            data = data[n..];
        }
    }

    static void Xor(Span<byte> data, ReadOnlySpan<byte> pad)
    {
        var i = 0;
        for (; i + 8 <= data.Length; i += 8)
            BinaryPrimitives.WriteUInt64LittleEndian(data[i..], BinaryPrimitives.ReadUInt64LittleEndian(data[i..]) ^ BinaryPrimitives.ReadUInt64LittleEndian(pad[i..]));
        for (; i < data.Length; i++) data[i] ^= pad[i];
    }

    void NextCtr()
    {
        for (var o = 0; o < Batch; o += 16)
        {
            _iv.CopyTo(_blocks, o);
            for (var i = 15; i >= 0 && ++_iv[i] == 0; i--) { }
        }
        _aes!.TransformBlock(_blocks, 0, Batch, _pad, 0);
    }

    void NextChaCha()
    {
        Span<uint> x = stackalloc uint[16];
        for (var o = 0; o < Batch; o += 64)
        {
            _chacha.CopyTo(x);
            for (var round = 0; round < 10; round++)
            {
                Quarter(x, 0, 4, 8, 12); Quarter(x, 1, 5, 9, 13); Quarter(x, 2, 6, 10, 14); Quarter(x, 3, 7, 11, 15);
                Quarter(x, 0, 5, 10, 15); Quarter(x, 1, 6, 11, 12); Quarter(x, 2, 7, 8, 13); Quarter(x, 3, 4, 9, 14);
            }
            for (var i = 0; i < 16; i++) BinaryPrimitives.WriteUInt32LittleEndian(_pad.AsSpan(o + i * 4), x[i] + _chacha![i]);
            if (++_chacha![12] == 0 && _method == "chacha20") _chacha[13]++; // its counter has 64 bits
        }
    }

    static void Quarter(Span<uint> x, int a, int b, int c, int d)
    {
        x[a] += x[b]; x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 16);
        x[c] += x[d]; x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 12);
        x[a] += x[b]; x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 8);
        x[c] += x[d]; x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 7);
    }

    public void Dispose() => _aes?.Dispose();
}
