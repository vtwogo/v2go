using Avalonia;
using Avalonia.Media;

namespace V2Go.App;

static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
#if !MACOS
        if (Services.SystemTunnel.RunHelper(args) is { } code) { Environment.ExitCode = code; return; }
#endif
        if (Services.Platform.IsFirst(() => App.Current.ShowWindow())) BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = true });
}
