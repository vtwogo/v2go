using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.iOS;
using V2Go.Core;

namespace V2Go.App
{
    [Foundation.Register("AppDelegate")]
    public sealed class AppDelegate : AvaloniaAppDelegate<App>
    {
        static void Main(string[] args)
        {
            // With the iOS 26.0 SDK the packages give their general versions, which don't know that iOS keeps libraries in frameworks.
            foreach (var library in (System.Reflection.Assembly[])[typeof(SkiaSharp.SKCanvas).Assembly, typeof(HarfBuzzSharp.Buffer).Assembly])
                NativeLibrary.SetDllImportResolver(library, (name, _, _) => NativeLibrary.TryLoad(Path.Combine(Foundation.NSBundle.MainBundle.BundlePath, "Frameworks", name + ".framework", name), out var handle) ? handle : 0);
            UIKit.UIApplication.Main(args, null, typeof(AppDelegate));
        }
    }
}

namespace V2Go.App.Services
{
    /// <summary>
    /// The look of the app on an iPhone. It can't connect yet: iOS runs no programs of an app, so the cores have to become a library inside a network extension.
    /// </summary>
    static class Platform
    {
        public static bool TunnelOnly => true;
        public const KeyModifiers Command = KeyModifiers.Meta;
        public static string DataDirectory => Foundation.NSFileManager.DefaultManager.GetUrls(Foundation.NSSearchPathDirectory.ApplicationSupportDirectory, Foundation.NSSearchPathDomain.User)[0].Path!;
        public static readonly string[] CoreDirectories = ["core"];
        /// <summary>False when "Reduce Motion" is on in the system's settings.</summary>
        public static bool Motion => !UIKit.UIAccessibility.IsReduceMotionEnabled;
        public static string NoVpnYet => Strings.Language == "fa" ? "این نسخه فقط ظاهر برنامه است. اتصال VPN روی آیفون هنوز ساخته نشده." : "This version only shows the look of the app. The VPN for iPhone is not made yet.";

        public static bool HasCamera => false;
        public static Task<(bool Allowed, string? Text)> ScanAsync() => Task.FromResult((true, (string?)null));
        public static string? CopiedText() => null; // Avalonia reads it

        public static bool Open(string link)
        {
            var url = new Foundation.NSUrl(link);
            if (!UIKit.UIApplication.SharedApplication.CanOpenUrl(url)) return false;
            UIKit.UIApplication.SharedApplication.OpenUrl(url, new UIKit.UIApplicationOpenUrlOptions(), null);
            return true;
        }
    }

    static class SystemTunnel
    {
        public static bool OtherVpn() => false;
        public static string? Card() => "";
        public static Task<ITunnel> StartAsync(string coreDirectory, AppSettings settings, Action<string> log) => throw new CoreException(Platform.NoVpnYet);
    }

    public static class ChildProcessJob { public static void Add(Process core) { } }

    /// <summary>There is no opening at login on a phone.</summary>
    public static class Startup { public static bool Enabled { get => false; set { } } }

    /// <summary>An iPhone app can't set a proxy for the whole system.</summary>
    public sealed class SystemProxy(string directory)
    {
        public string Directory { get; } = directory;
        public void Enable(int httpPort) { }
        public void Restore() { }
    }
}
