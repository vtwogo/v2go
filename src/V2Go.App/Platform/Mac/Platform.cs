using Avalonia.Input;

namespace V2Go.App.Services;

static class Platform
{
    /// <summary>True on phones, where only a VPN can carry the traffic of other apps.</summary>
    public static bool TunnelOnly => false;
    public static bool HasCamera => false;
    public static Task<(bool Allowed, string? Text)> ScanAsync() => Task.FromResult((false, (string?)null));
    public static string? CopiedText() => null; // Avalonia reads it
    public const KeyModifiers Command = KeyModifiers.Meta;
    public static string DataDirectory => OldName.TakeOver(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Application Support/v2go"));
    /// <summary>In the app bundle the cores are in Contents/Resources, which is where code signing wants data files.</summary>
    public static readonly string[] CoreDirectories = ["core", "../Resources/core"];
    /// <summary>False when "Reduce motion" is on in System Settings.</summary>
    public static bool Motion => Ui.Run("/usr/bin/defaults", "read", "com.apple.universalaccess", "reduceMotion").Output.Trim() != "1";
    /// <summary>Opens a link in the program made for it; false if there is none.</summary>
    public static bool Open(string link) => Ui.Run("/usr/bin/open", link).Code == 0;
    /// <summary>macOS itself brings a running app to the front.</summary>
    public static bool IsFirst(Action show) => true;
}
