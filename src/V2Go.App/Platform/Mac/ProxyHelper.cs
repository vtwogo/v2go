namespace V2Go.App.Services;

/// <summary>
/// The small root program that changes the proxy (proxy-helper.c). Many Macs refuse networksetup without an administrator,
/// so it is installed with the user's password the first time it is needed; after that connecting never asks again.
/// </summary>
static class ProxyHelper
{
    const string Installed = "/Library/PrivilegedHelperTools/app.v2go.desktop.proxy";
    static readonly string Bundled = Path.Combine(AppContext.BaseDirectory, "proxy-helper");

    /// <summary>Runs networksetup, through the helper for changes once that is installed.</summary>
    public static (int Code, string Output) Run(string[] args) =>
        Ui.Run(args[0].StartsWith("-set", StringComparison.Ordinal) && File.Exists(Installed) ? Installed : "/usr/sbin/networksetup", args);

    /// <summary>Shows the macOS password dialog and installs the helper. False if the user cancelled.</summary>
    public static bool Install() => Install(Bundled, Installed, Strings.Get("proxyPermission"));

    /// <summary>The same for any helper. The one with the old name of the app goes, as nothing would ever remove it.</summary>
    public static bool Install(string bundled, string installed, string message)
    {
        if (!File.Exists(bundled)) return false;
        const string script = """
            on run {src, dst, old, message}
                do shell script "mkdir -p /Library/PrivilegedHelperTools && rm -f " & quoted form of dst & " " & quoted form of old & " && cp " & quoted form of src & " " & quoted form of dst & " && chown root:admin " & quoted form of dst & " && chmod 4750 " & quoted form of dst with prompt message with administrator privileges
            end run
            """;
        return Ui.Run("/usr/bin/osascript", "-e", script, bundled, installed, installed.Replace("app.v2go.desktop", OldName.Id), message).Code == 0;
    }
}
