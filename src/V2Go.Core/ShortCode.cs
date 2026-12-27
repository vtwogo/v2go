using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace V2Go.Core;

/// <summary>
/// A config behind eight letters, such as K7MP-2QXR. So few can't hold it, so it waits for an hour in the database (folder database), encrypted
/// with a key made from the code. The database never gets the code, only an id made from it.
/// </summary>
public static class ShortCode
{
    // Without 0, O, 1 and I, which look alike.
    const string Letters = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    const int Length = 8, Nonce = 12, Tag = 16, Largest = 16_000;

    /// <summary>Uses the same project as the number of users. While there is none, configs are shared with the long code.</summary>
    public static bool Exists => UsageCount.Exists;

    /// <summary>Takes a code as people write it: small letters, spaces or no dash. Null if the text is something else.</summary>
    public static string? Clean(string? text)
    {
        var code = new string([.. (text ?? "").Where(c => c is not ('-' or ' ' or '\n' or '\r' or '\t')).Take(Length + 1)]).ToUpperInvariant();
        return code.Length == Length && code.All(Letters.Contains) ? code : null;
    }

    /// <summary>The field while a code is typed: capital letters, and the dash comes by itself after the fourth.</summary>
    /// <param name="before">What was in the field. When something is deleted, a dash at the end does not come back.</param>
    public static (string Text, int Caret) Typed(string before, string text, int caret)
    {
        static string Only(string s) => new([.. s.Where(char.IsAsciiLetterOrDigit)]);
        var letters = Only(text).ToUpperInvariant();
        if (letters.Length > Length) letters = letters[..Length];
        var left = Math.Min(Only(text[..Math.Clamp(caret, 0, text.Length)]).Length, letters.Length);
        var dash = letters.Length > 4 || letters.Length == 4 && text.Length >= before.Length;
        return (dash ? $"{letters[..4]}-{letters[4..]}" : letters, dash && left >= 4 ? left + 1 : left);
    }

    /// <summary>Puts the config in the database. Null if it is too large for that.</summary>
    /// <param name="httpProxyPort">Of the connection, if there is one.</param>
    /// <exception cref="HttpRequestException">The database can't be reached or refuses.</exception>
    public static async Task<string?> CreateAsync(Server server, int? httpProxyPort, string? address = null, CancellationToken ct = default)
    {
        var content = Encoding.UTF8.GetBytes(ShareCode.Create(server));
        if (Base64Url.GetEncodedLength(content.Length + Nonce + Tag) > Largest) return null;
        using var http = Backend.Client(httpProxyPort);
        while (true)
        {
            var code = RandomNumberGenerator.GetString(Letters, Length);
            var (id, key) = await KeysAsync(code);
            var packed = new byte[Nonce + Tag + content.Length];
            RandomNumberGenerator.Fill(packed.AsSpan(0, Nonce));
            using (var aes = new AesGcm(key, Tag)) aes.Encrypt(packed.AsSpan(0, Nonce), content, packed.AsSpan(Nonce + Tag), packed.AsSpan(Nonce, Tag));
            var state = Backend.State(await Backend.CallAsync(http, address ?? UsageCount.Address, "save_code", new() { ["id"] = id, ["data"] = Base64Url.EncodeToString(packed) }, ct));
            if (state == "taken") continue; // someone has this code
            return state == "ok" ? $"{code[..4]}-{code[4..]}" : throw new HttpRequestException($"The database answered {state}.");
        }
    }

    /// <summary>The long code behind a short one, to be imported. Null if there is none, or not any more.</summary>
    /// <exception cref="HttpRequestException">The database can't be reached or refuses.</exception>
    public static async Task<string?> OpenAsync(string code, int? httpProxyPort, string? address = null, CancellationToken ct = default)
    {
        if (Clean(code) is not { } clean) return null;
        var (id, key) = await KeysAsync(clean);
        using var http = Backend.Client(httpProxyPort);
        var answer = await Backend.CallAsync(http, address ?? UsageCount.Address, "read_code", new() { ["id"] = id }, ct);
        if (Backend.State(answer) is not "ok" and var state) return state == "missing" ? null : throw new HttpRequestException($"The database answered {state}.");
        try
        {
            var packed = Base64Url.DecodeFromChars(answer.GetProperty("data").GetString());
            if (packed.Length <= Nonce + Tag) return null;
            var content = new byte[packed.Length - Nonce - Tag];
            using var aes = new AesGcm(key, Tag);
            aes.Decrypt(packed.AsSpan(0, Nonce), packed.AsSpan(Nonce + Tag), packed.AsSpan(Nonce, Tag), content);
            return Encoding.UTF8.GetString(content);
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return null; }
    }

    /// <summary>Slow on purpose, so that whoever has the database can't try all codes.</summary>
    static Task<(string Id, byte[] Key)> KeysAsync(string code) => Task.Run(() =>
    {
        // Part of the format: with another text, codes from other versions could not be read.
        var bytes = Rfc2898DeriveBytes.Pbkdf2(code, "V2 GO short code 1"u8, 200_000, HashAlgorithmName.SHA256, 48);
        return (Convert.ToHexStringLower(bytes.AsSpan(0, 16)), bytes[16..]);
    });
}
