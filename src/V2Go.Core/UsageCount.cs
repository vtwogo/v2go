using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace V2Go.Core;

/// <summary>What is remembered for counting users: a random number, and the last day (UTC) it was sent.</summary>
public sealed class UsageState
{
    public string? Id { get; set; }
    public DateOnly? Sent { get; set; }
}

/// <summary>Tells the statistics page (folder server) once a day that this copy is in use: a random number and the system, nothing else.</summary>
public static class UsageCount
{
    /// <summary>The project on Vercel, such as https://NAME.vercel.app. While it is empty, nothing is sent and the setting is hidden.</summary>
    public static string Address { get; set; } = "https://v2go.vercel.app";
    public static bool Exists => Address != "";

    static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    public static bool IsDue(AppData data) => Exists && data.Settings.CountUsage && data.Usage.Sent != Today;

    /// <summary>Sends through the connection, so the page sees the server's IP address and not the user's. Returns false if it did not arrive.</summary>
    public static async Task<bool> SendAsync(AppData data, int httpProxyPort, CancellationToken ct = default)
    {
        var (id, day) = (data.Usage.Id ??= RandomNumberGenerator.GetHexString(32, true), Today);
        try
        {
            using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", httpProxyPort) }.WithExtraRoots()) { Timeout = TimeSpan.FromSeconds(15) };
            using var reply = await http.PostAsJsonAsync(Address.TrimEnd('/') + "/api/ping", new { id, os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsAndroid() ? "android" : "mac" }, ct);
            if (!reply.IsSuccessStatusCode) return false;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
        if (data.Usage.Id == id) data.Usage.Sent = day; // unless it was switched off meanwhile
        return true;
    }
}
