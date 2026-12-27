namespace V2Go.App.Services;

/// <summary>"Open at login", through a per-user launch agent.</summary>
public static class Startup
{
    static readonly string Agent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/LaunchAgents/app.v2go.desktop.plist");

    /// <summary>Opening at login, if it was chosen under the old name, goes on with this app.</summary>
    public static void TakeOver()
    {
        var old = Path.Combine(Path.GetDirectoryName(Agent)!, OldName.Id + ".plist");
        if (!File.Exists(old)) return;
        Enabled = true;
        File.Delete(old);
    }

    public static bool Enabled
    {
        get => File.Exists(Agent);
        set
        {
            if (!value) { File.Delete(Agent); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(Agent)!);
            File.WriteAllText(Agent, $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0"><dict>
                    <key>Label</key><string>app.v2go.desktop</string>
                    <key>ProgramArguments</key><array><string>{System.Security.SecurityElement.Escape(Environment.ProcessPath)}</string><string>--minimized</string></array>
                    <key>RunAtLoad</key><true/>
                    <key>ProcessType</key><string>Interactive</string>
                </dict></plist>
                """);
        }
    }
}
