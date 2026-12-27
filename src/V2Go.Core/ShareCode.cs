using System.Buffers.Text;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace V2Go.Core;

/// <summary>
/// A config as one code, such as v2go-Ab3..., that survives messengers and is added with Paste. The code holds the whole config, packed but not
/// secret, so it needs no server and does not expire.
/// </summary>
public static partial class ShareCode
{
    const int Largest = 64 * 1024;

    public static string Create(Server server)
    {
        var link = ShareLink.ToLink(server);
        // The Base64 inside a vmess link does not pack well, so its content is taken.
        var vmess = link.StartsWith("vmess://", StringComparison.Ordinal);
        var content = vmess ? Convert.FromBase64String(link["vmess://".Length..]) : Encoding.UTF8.GetBytes(link);
        using var packed = new MemoryStream();
        packed.WriteByte(vmess ? (byte)2 : (byte)1);
        packed.Write(Sum(content));
        using (var deflate = new DeflateStream(packed, CompressionLevel.SmallestSize, true)) deflate.Write(content);
        return "v2go-" + Base64Url.EncodeToString(packed.ToArray());
    }

    /// <summary>Puts the link in place of every code in a text. Codes that were cut off or changed stay as they are.</summary>
    internal static string Expand(string text) => Codes().Replace(text, m => Read(m.Groups[1].Value) is { } link ? "\n" + link + "\n" : m.Value);

    static string? Read(string code)
    {
        try
        {
            var packed = Base64Url.DecodeFromChars(code);
            if (packed.Length < 4 || packed[0] is not (1 or 2)) return null;
            using var deflate = new DeflateStream(new MemoryStream(packed, 3, packed.Length - 3), CompressionMode.Decompress);
            var content = new byte[Largest];
            var length = deflate.ReadAtLeast(content, Largest, false);
            if (length == Largest || !Sum(content.AsSpan(0, length)).AsSpan().SequenceEqual(packed.AsSpan(1, 2))) return null;
            return packed[0] == 2 ? "vmess://" + Convert.ToBase64String(content, 0, length) : Encoding.UTF8.GetString(content, 0, length);
        }
        catch (Exception e) when (e is FormatException or InvalidDataException) { return null; }
    }

    static byte[] Sum(ReadOnlySpan<byte> content) => System.Security.Cryptography.SHA256.HashData(content)[..2];

    [GeneratedRegex("(?<![A-Za-z0-9])v2go-([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Codes();
}
