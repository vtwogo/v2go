using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace V2Go.App.Services;

/// <summary>
/// Turns the per-user Windows proxy on and restores exactly what was there before.
/// The previous state is kept on disk, so it is also restored on the next start if the app or PC went down while connected.
/// </summary>
public sealed class SystemProxy(string directory)
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    const string Bypass = "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;<local>";
    readonly string _backupPath = Path.Combine(directory, "proxy-backup.json");

    sealed record State(int Enable, string? Server, string? Override, string? AutoConfigUrl);

    public void Enable(int httpPort)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        if (!File.Exists(_backupPath))
        {
            var state = new State(key.GetValue("ProxyEnable") as int? ?? 0, key.GetValue("ProxyServer") as string, key.GetValue("ProxyOverride") as string, key.GetValue("AutoConfigURL") as string);
            Directory.CreateDirectory(directory);
            File.WriteAllText(_backupPath, JsonSerializer.Serialize(state));
        }
        Write(key, new(1, $"127.0.0.1:{httpPort}", Bypass, null));
    }

    /// <summary>Does nothing unless a previous <see cref="Enable"/> has not been undone.</summary>
    public void Restore()
    {
        if (!File.Exists(_backupPath)) return;
        State? state;
        try { state = JsonSerializer.Deserialize<State>(File.ReadAllText(_backupPath)); }
        catch (JsonException) { state = null; }
        using (var key = Registry.CurrentUser.CreateSubKey(KeyPath)) Write(key, state ?? new(0, null, null, null));
        File.Delete(_backupPath);
    }

    static void Write(RegistryKey key, State s)
    {
        void Set(string name, string? value) { if (value is null) key.DeleteValue(name, false); else key.SetValue(name, value); }
        Set("ProxyServer", s.Server);
        Set("ProxyOverride", s.Override);
        Set("AutoConfigURL", s.AutoConfigUrl);
        key.SetValue("ProxyEnable", s.Enable, RegistryValueKind.DWord);
        // Tell running programs to re-read the settings.
        InternetSetOption(0, 39, 0, 0); // INTERNET_OPTION_SETTINGS_CHANGED
        InternetSetOption(0, 37, 0, 0); // INTERNET_OPTION_REFRESH
    }

    [DllImport("wininet.dll", SetLastError = true)]
    static extern bool InternetSetOption(nint handle, int option, nint buffer, int length);
}
