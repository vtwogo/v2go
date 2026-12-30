using System.Diagnostics;
using Android.Content;
using Android.Content.PM;
using Android.Provider;
using Avalonia.Input;
using V2Go.Core;

namespace V2Go.App.Services;

static class Platform
{
    static readonly Context Here = Android.App.Application.Context;

    public static bool TunnelOnly => true;
    public const KeyModifiers Command = KeyModifiers.Control;
    public static string DataDirectory => Here.FilesDir!.AbsolutePath;
    public static readonly string[] CoreDirectories = [PrepareCores()];
    /// <summary>False when animations are off in the system's settings.</summary>
    public static bool Motion => Settings.Global.GetFloat(Here.ContentResolver, Settings.Global.AnimatorDurationScale, 1) > 0;

    public static bool IsTv => (Here.GetSystemService(Context.UiModeService) as Android.App.UiModeManager)?.CurrentModeType == Android.Content.Res.UiMode.TypeTelevision
        || Here.PackageManager!.HasSystemFeature(PackageManager.FeatureLeanback);

    public static bool HasCamera => Here.PackageManager!.HasSystemFeature(PackageManager.FeatureCameraAny!);
    public static Task<(bool Allowed, string? Text)> ScanAsync() => MainActivity.ScanAsync();

    /// <summary>What was copied, as plain text. Messengers copy formatted text, which Avalonia doesn't read, and file managers a file.</summary>
    public static string? CopiedText()
    {
        if ((Here.GetSystemService(Context.ClipboardService) as ClipboardManager)?.PrimaryClip is not { } clip) return null;
        var text = string.Join('\n', Enumerable.Range(0, clip.ItemCount).Select(i => clip.GetItemAt(i)?.CoerceToText(Here)?.ToString()));
        return text.StartsWith("content://", StringComparison.Ordinal) ? null : text; // a picture
    }

    /// <summary>Opens a link in the app made for it; false if there is none.</summary>
    public static bool Open(string link)
    {
        try { Here.StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(link)).AddFlags(ActivityFlags.NewTask)); return true; }
        catch (ActivityNotFoundException) { return false; }
    }

    /// <summary>
    /// Android runs programs only from the folder of the app's libraries, so the cores are packed as libraries and get their real names here through links.
    /// The country lists are unpacked next to them once per installation.
    /// </summary>
    static string PrepareCores()
    {
        var folder = Path.Combine(DataDirectory, "core");
        Directory.CreateDirectory(folder);
        foreach (var name in (string[])["v2ray", "xray", "dnstt", "masque"])
        {
            var link = Path.Combine(folder, name);
            File.Delete(link); // the library folder changes with every update
            File.CreateSymbolicLink(link, Path.Combine(Here.ApplicationInfo!.NativeLibraryDir!, $"lib{name}.so"));
        }
        if (!OperatingSystem.IsAndroidVersionAtLeast(25)) TrustNewerRoots(Path.Combine(folder, "roots"));
        var stamp = Path.Combine(folder, "stamp");
        var version = Here.PackageManager!.GetPackageInfo(Here.PackageName!, 0)!.LastUpdateTime.ToString();
        if (File.Exists(stamp) && File.ReadAllText(stamp) == version) return folder;
        foreach (var name in (string[])["geoip.dat", "geosite.dat"]) Unpack(name, folder);
        File.WriteAllText(stamp, version);
        return folder;
    }

    /// <summary>Android before 7.1.1 doesn't know the authority of Let's Encrypt, which most servers use.</summary>
    static void TrustNewerRoots(string folder)
    {
        Directory.CreateDirectory(folder);
        Unpack("roots.pem", folder);
        TrustedRoots.Extra = [];
        TrustedRoots.Extra.ImportFromPemFile(Path.Combine(folder, "roots.pem"));
        Environment.SetEnvironmentVariable("SSL_CERT_DIR", $"/system/etc/security/cacerts:{folder}"); // for the cores
    }

    static void Unpack(string name, string folder)
    {
        using var from = Here.Assets!.Open(name);
        using var to = File.Create(Path.Combine(folder, name));
        from.CopyTo(to);
    }
}

/// <summary>Android ends the programs of an app together with the app.</summary>
public static class ChildProcessJob { public static void Add(Process core) { } }

/// <summary>There is no opening at login on a phone.</summary>
public static class Startup { public static bool Enabled { get => false; set { } } }

/// <summary>Android apps can't set a proxy for the whole system; the VPN does the work.</summary>
public sealed class SystemProxy(string directory)
{
    public string Directory { get; } = directory;
    public void Enable(int httpPort) { }
    public void Restore() { }
}
