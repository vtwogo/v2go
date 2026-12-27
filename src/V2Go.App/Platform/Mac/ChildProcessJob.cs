using System.Diagnostics;
using System.Globalization;

namespace V2Go.App.Services;

/// <summary>Ends the core whenever this app ends, even if it is killed: a tiny shell loop watches both.</summary>
public static class ChildProcessJob
{
    public static void Add(Process core)
    {
        var info = new ProcessStartInfo("/bin/sh");
        foreach (var a in (string[])["-c", "while kill -0 $1 2>/dev/null; do kill -0 $2 2>/dev/null || { kill $1; exit; }; sleep 1; done", "v2go-watch",
            core.Id.ToString(CultureInfo.InvariantCulture), Environment.ProcessId.ToString(CultureInfo.InvariantCulture)]) info.ArgumentList.Add(a);
        Process.Start(info)?.Dispose();
    }
}
