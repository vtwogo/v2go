using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;

namespace V2Go.Core;

/// <summary>What is remembered of newer versions: the last one found, the one whose notice was closed, and the last day (UTC) of asking.</summary>
public sealed class UpdateState
{
    public string? Found { get; set; }
    public string? Closed { get; set; }
    public DateOnly? Asked { get; set; }
}

/// <summary>Asks GitHub once a day whether there is a newer version. Nothing is downloaded or installed by itself.</summary>
public static class UpdateCheck
{
    /// <summary>The releases. While it is empty, nothing is asked.</summary>
    public static string Address { get; set; } = "https://github.com/vtwogo/v2go/releases";
    public static Version Current { get; set; } = typeof(UpdateCheck).Assembly.GetName().Version!;

    static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    public static bool IsDue(AppData data) => Address != "" && File is not null && data.Update.Asked != Today;

    /// <summary>The file for this device, or null where there is none.</summary>
    public static string? File { get; } = NameFor(OperatingSystem.IsAndroid() ? "android" : OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "", RuntimeInformation.ProcessArchitecture);

    public static string? NameFor(string system, Architecture processor) => (system, processor) switch
    {
        ("android", Architecture.Arm64) => "V2Go-android-arm64.apk",
        ("android", _) => "V2Go-android-tv.apk",
        ("windows", _) => "V2Go-windows-x64.zip",
        ("mac", Architecture.Arm64) => "V2Go-mac-apple.zip",
        ("mac", _) => "V2Go-mac-intel.zip",
        _ => null,
    };

    /// <summary>Always leads to the file of the latest version.</summary>
    public static string Download => $"{Address}/latest/download/{File}";

    /// <summary>The newer version to tell about, or null: there is none, or its notice was closed.</summary>
    public static string? News(AppData data) => data.Update is { Found: { } found } state && found != state.Closed && Read(found) is { } version && version > Read(Current.ToString(3)) ? found : null;

    static Version? Read(string text) => text.Split('.').Length == 3 && text.All(c => c is '.' or >= '0' and <= '9') && Version.TryParse(text, out var v) ? v : null;

    /// <summary>Asks through the connection. The address of the latest version leads on to its number; unlike GitHub's API it has no limit for the many users of one server. Returns false if there was no answer.</summary>
    public static async Task<bool> AskAsync(AppData data, int httpProxyPort, CancellationToken ct = default)
    {
        try
        {
            var handler = new SocketsHttpHandler { AllowAutoRedirect = false, Proxy = new WebProxy("127.0.0.1", httpProxyPort) };
            using var http = new HttpClient(handler.WithExtraRoots()) { Timeout = TimeSpan.FromSeconds(15) };
            using var reply = await http.GetAsync($"{Address}/latest", HttpCompletionOption.ResponseHeadersRead, ct);
            var number = reply.Headers.Location?.OriginalString.Split("/tag/v") is [_, var tag] ? tag : "";
            if (Read(number) is null) return false;
            (data.Update.Found, data.Update.Asked) = (number, Today);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }
}
