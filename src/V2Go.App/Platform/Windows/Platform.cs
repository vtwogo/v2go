using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Input;

namespace V2Go.App.Services;

static class Platform
{
    static Mutex? _instance;
    static EventWaitHandle? _show;

    /// <summary>True on phones, where only a VPN can carry the traffic of other apps.</summary>
    public static bool TunnelOnly => false;
    public static bool HasCamera => false;
    public static Task<(bool Allowed, string? Text)> ScanAsync() => Task.FromResult((false, (string?)null));
    public static string? CopiedText() => null; // Avalonia reads it
    public const KeyModifiers Command = KeyModifiers.Control;
    public static string DataDirectory => OldName.TakeOver(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "v2go"));
    public static readonly string[] CoreDirectories = ["core"];
    /// <summary>False when "Animation effects" is off in the Windows settings.</summary>
    public static bool Motion => !SystemParametersInfo(0x1042, 0, out var on, 0) || on != 0; // SPI_GETCLIENTAREAANIMATION

    /// <summary>Opens a link in the program made for it; false if there is none.</summary>
    public static bool Open(string link)
    {
        try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose(); return true; }
        catch (Win32Exception) { return false; }
    }

    /// <summary>False if the app is running already; that one is then asked to show its window.</summary>
    public static bool IsFirst(Action show)
    {
        _instance = new(true, @"Local\v2go.Windows", out var first);
        _show = new(false, EventResetMode.AutoReset, @"Local\v2go.Windows.Show");
        if (first) ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Ui.Post(show), null, -1, false);
        else _show.Set();
        return first;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool SystemParametersInfo(int action, int size, out int value, int flags);
}
