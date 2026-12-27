using Microsoft.Win32;

namespace V2Go.App.Services;

/// <summary>"Start with Windows", through the per-user Run key.</summary>
public static class Startup
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Starting with Windows, if it was chosen under the old name, goes on with this app.</summary>
    public static void TakeOver()
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        if (key.GetValue(OldName.Id) is null) return;
        Enabled = true;
        key.DeleteValue(OldName.Id, false);
    }

    public static bool Enabled
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(KeyPath); return key?.GetValue("v2go") is not null; }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (value) key.SetValue("v2go", $"\"{Environment.ProcessPath}\" --minimized"); else key.DeleteValue("v2go", false);
        }
    }
}
