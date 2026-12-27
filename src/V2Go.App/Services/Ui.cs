using System.Diagnostics;
using Avalonia.Threading;

namespace V2Go.App.Services;

static class Ui
{
    public static string CoreDirectory { get; } = Platform.CoreDirectories.Select(p => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, p))).FirstOrDefault(Directory.Exists)
        ?? Path.Combine(AppContext.BaseDirectory, "core");

    public static void Post(Action action) => Dispatcher.UIThread.Post(action);
    /// <summary>Returns once everything posted so far has run.</summary>
    public static async Task DrainAsync() => await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

    /// <summary>Runs a system tool and returns what it printed.</summary>
    public static (int Code, string Output) Run(string tool, params string[] args)
    {
        var info = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var error = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output + error.Result);
    }
}

static class Look
{
    /// <summary>False when the user asked the system for less animation.</summary>
    public static bool Motion { get; set; } = Platform.Motion;
    /// <summary>Whether the app opens with an animation, see <see cref="Splash"/>. Only the first time after it was started.</summary>
    public static bool Opening { get; set; } = true;
    /// <summary>True on a television: a wide screen far away, used with a remote control.</summary>
    public static bool Tv { get; set; }
#if ANDROID
        = Platform.IsTv;
#endif
}
