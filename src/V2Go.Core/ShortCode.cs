using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;

namespace V2Go.Core;

/// <summary>
/// A config behind eight letters, such as K7MP-2QXR. So few can't hold it, so it waits for an hour on the server (folder server), encrypted
/// with a key made from the code. The server never gets the code, only an id made from it.
/// </summary>
public static class ShortCode
{
    // Without 0, O, 1 and I, which look alike.
    const string Letters = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    const int Length = 8, Nonce = 12, Tag = 16, Largest = 16_000;

    /// <summary>Uses the same project as the statistics. While there is none, configs are shared with the long code.</summary>
    public static bool Exists => UsageCount.Exists;

    /// <summary>Takes a code as people write it: small letters, spaces or no dash. Null if the text is something else.</summary>
    public static string? Clean(string? text)
    {
        var code = new string([.. (text ?? "").Where(c => c is not ('-' or ' ' or '\n' or '\r' or '\t')).Take(Length + 1)]).ToUpperInvariant();
        return code.Length == Length && code.All(Letters.Contains) ? code : null;
    }

    /// <summary>Puts the config on the server. Null if it is too large for that.</summary>
    /// <param name="httpProxyPort">Of the connection, if there is one.</param>
    /// <exception cref="HttpRequestException">The server can't be reached or refuses.</exception>
    public static async Task<string?> CreateAsync(Server server, int? httpProxyPort, string? address = null, CancellationToken ct = default)
    {
        var content = Encoding.UTF8.GetBytes(ShareCode.Create(server));
        if (Base64Url.GetEncodedLength(content.Length + Nonce + Tag) > Largest) return null;
        using var http = Client(httpProxyPort);
        while (true)
        {
            var code = RandomNumberGenerator.GetString(Letters, Length);
            var (id, key) = await KeysAsync(code);
            var packed = new byte[Nonce + Tag + content.Length];
            RandomNumberGenerator.Fill(packed.AsSpan(0, Nonce));
            using (var aes = new AesGcm(key, Tag)) aes.Encrypt(packed.AsSpan(0, Nonce), content, packed.AsSpan(Nonce + Tag), packed.AsSpan(Nonce, Tag));
            using var reply = await Send(() => http.PostAsJsonAsync(Url(address), new { id, data = Base64Url.EncodeToString(packed) }, ct));
            if (reply.StatusCode == HttpStatusCode.Conflict) continue; // someone has this code
            reply.EnsureSuccessStatusCode();
            return $"{code[..4]}-{code[4..]}";
        }
    }

    /// <summary>The long code behind a short one, to be imported. Null if there is none, or not any more.</summary>
    /// <exception cref="HttpRequestException">The server can't be reached or refuses.</exception>
    public static async Task<string?> OpenAsync(string code, int? httpProxyPort, string? address = null, CancellationToken ct = default)
    {
        if (Clean(code) is not { } clean) return null;
        var (id, key) = await KeysAsync(clean);
        using var http = Client(httpProxyPort);
        using var reply = await Send(() => http.GetAsync($"{Url(address)}?id={id}", ct));
        if (reply.StatusCode == HttpStatusCode.NotFound) return null;
        reply.EnsureSuccessStatusCode();
        try
        {
            var packed = Base64Url.DecodeFromChars(await reply.Content.ReadAsStringAsync(ct));
            if (packed.Length <= Nonce + Tag) return null;
            var content = new byte[packed.Length - Nonce - Tag];
            using var aes = new AesGcm(key, Tag);
            aes.Decrypt(packed.AsSpan(0, Nonce), packed.AsSpan(Nonce + Tag), packed.AsSpan(Nonce, Tag), content);
            return Encoding.UTF8.GetString(content);
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return null; }
    }

    static string Url(string? address) => (address ?? UsageCount.Address).TrimEnd('/') + "/api/code";

    static HttpClient Client(int? httpProxyPort)
    {
        var handler = new SocketsHttpHandler();
        if (httpProxyPort is { } port) handler.Proxy = new WebProxy("127.0.0.1", port);
        return new(handler.WithExtraRoots()) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 64 * 1024 };
    }

    static async Task<HttpResponseMessage> Send(Func<Task<HttpResponseMessage>> send)
    {
        try { return await send(); }
        catch (TaskCanceledException e) when (e.InnerException is TimeoutException) { throw new HttpRequestException(e.Message, e); }
    }

    /// <summary>Slow on purpose, so that whoever has the database can't try all codes.</summary>
    static Task<(string Id, byte[] Key)> KeysAsync(string code) => Task.Run(() =>
    {
        // Part of the format: with another text, codes from other versions could not be read.
        var bytes = Rfc2898DeriveBytes.Pbkdf2(code, "V2 GO short code 1"u8, 200_000, HashAlgorithmName.SHA256, 48);
        return (Convert.ToHexStringLower(bytes.AsSpan(0, 16)), bytes[16..]);
    });
}
