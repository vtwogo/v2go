using System.Security.Cryptography;
using System.Text.Json;

namespace V2Go.Core;

/// <summary>What is remembered for counting users: a random number, the last day (UTC) it was sent, and where to.</summary>
public sealed class UsageState
{
    public string? Id { get; set; }
    public DateOnly? Sent { get; set; }
    public string? To { get; set; }
}

/// <summary>How many people use the app. The systems are those of the last 30 days; <see cref="Days"/> has the users of each of these, oldest first.</summary>
public sealed record UserNumbers(long Today, long Week, long Month, long All, long Mac, long Windows, long Android, IReadOnlyList<long> Days);

/// <summary>Tells the database (folder database) once a day that this copy is in use: a random number and the system, nothing else.</summary>
public static class UsageCount
{
    /// <summary>The project on Supabase. While it is empty, nothing is sent and the setting is hidden.</summary>
    public static string Address { get; set; } = "https://duhiefngivimpaxysklu.supabase.co";
    public static bool Exists => Address != "";

    static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    // Versions up to 1.0.2 counted somewhere else, so what they sent today does not count here.
    public static bool IsDue(AppData data) => Exists && data.Settings.CountUsage && (data.Usage.Sent != Today || data.Usage.To != Address);

    /// <summary>Sends through the connection, so the database sees the server's IP address and not the user's. Returns false if it did not arrive.</summary>
    public static async Task<bool> SendAsync(AppData data, int httpProxyPort, CancellationToken ct = default)
    {
        var (id, day, to) = (data.Usage.Id ??= RandomNumberGenerator.GetHexString(32, true), Today, Address);
        try
        {
            using var http = Backend.Client(httpProxyPort);
            var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsAndroid() ? "android" : "mac";
            if (Backend.State(await Backend.CallAsync(http, to, "ping", new() { ["id"] = id, ["os"] = os }, ct)) != "ok") return false;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
        if (data.Usage.Id == id) (data.Usage.Sent, data.Usage.To) = (day, to); // unless it was switched off meanwhile
        return true;
    }

    /// <summary>The numbers, for the owner of the project. Without them the state says why: wrong (the password) or busy (too many tries).</summary>
    /// <exception cref="HttpRequestException">The database can't be reached.</exception>
    public static async Task<(string State, UserNumbers? Numbers)> ReadAsync(string password, int? httpProxyPort, CancellationToken ct = default)
    {
        using var http = Backend.Client(httpProxyPort);
        var answer = await Backend.CallAsync(http, Address, "user_count", new() { ["password"] = password }, ct);
        if (Backend.State(answer) is not "ok" and var state) return (state ?? throw new HttpRequestException("Unknown answer"), null);
        try
        {
            long N(string name) => answer.GetProperty(name).GetInt64();
            return ("ok", new(N("today"), N("week"), N("month"), N("all"), N("mac"), N("windows"), N("android"), [.. answer.GetProperty("days").EnumerateArray().Select(d => d.GetInt64())]));
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or FormatException) { throw new HttpRequestException(e.Message, e); }
    }
}
