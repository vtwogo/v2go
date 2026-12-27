using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace V2Go.Core;

/// <summary>Reads traffic counters from the core's gRPC API. The one call needed is small enough to encode by hand.</summary>
public sealed class StatsClient(int apiPort, Engine engine) : IDisposable
{
    readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };

    /// <summary>Total bytes sent and received through the proxy outbound since the core started.</summary>
    public async Task<(long Up, long Down)> GetProxyTrafficAsync(CancellationToken ct = default)
    {
        const string prefix = "outbound>>>proxy>>>traffic>>>";
        var pattern = Encoding.ASCII.GetBytes(prefix);
        var message = new byte[7 + pattern.Length];
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(1), pattern.Length + 2); // gRPC frame: flag, length
        message[5] = 0x0A; // field 1 (pattern), length-delimited
        message[6] = (byte)pattern.Length;
        pattern.CopyTo(message, 7);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{apiPort}/{(engine == Engine.Xray ? "xray" : "v2ray.core")}.app.stats.command.StatsService/QueryStats")
        {
            Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionExact, Content = new ByteArrayContent(message),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
        request.Headers.TE.ParseAdd("trailers");
        using var response = await _http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsByteArrayAsync(ct);

        long up = 0, down = 0;
        if (body.Length > 5)
            foreach (var (_, stat) in Fields(body.AsMemory(5)))
            {
                var name = ""; long value = 0;
                foreach (var (field, data) in Fields(stat))
                    if (field == 1) name = Encoding.UTF8.GetString(data.Span);
                    else if (field == 2) { var i = 0; value = (long)Varint(data.Span, ref i); }
                if (name == prefix + "uplink") up = value;
                if (name == prefix + "downlink") down = value;
            }
        return (up, down);
    }

    static IEnumerable<(int Field, ReadOnlyMemory<byte> Data)> Fields(ReadOnlyMemory<byte> m)
    {
        for (var i = 0; i < m.Length;)
        {
            var key = Varint(m.Span, ref i);
            var start = i;
            var length = (int)Varint(m.Span, ref i);
            if ((key & 7) == 2) { yield return ((int)(key >> 3), m.Slice(i, length)); i += length; }
            else yield return ((int)(key >> 3), m[start..i]);
        }
    }

    static ulong Varint(ReadOnlySpan<byte> s, ref int i)
    {
        ulong v = 0;
        for (var shift = 0; ; shift += 7) { var b = s[i++]; v |= (ulong)(b & 0x7F) << shift; if (b < 0x80) return v; }
    }

    public void Dispose() => _http.Dispose();
}
