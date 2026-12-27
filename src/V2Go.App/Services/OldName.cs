#if !ANDROID && !IOS
namespace V2Go.App.Services;

/// <summary>The app once had another name. What was saved under it is taken over at the first start, so nobody loses their configs.</summary>
static class OldName
{
    public const string Folder =
#if MACOS
        "V2Box Desktop", Id = "app.v2box.desktop";
#else
        "V2Box", Id = "V2Box";
#endif

    /// <summary>Gives back <paramref name="folder"/>, filled from the old folder beside it if it does not exist yet. The old one stays, as the old app may still be in use.</summary>
    public static string TakeOver(string folder)
    {
        var old = Path.Combine(Path.GetDirectoryName(folder)!, Folder);
        if (Directory.Exists(folder) || !Directory.Exists(old)) return folder;
        var part = folder + ".new"; // so that a copy that was cut off is not taken for a whole one
        try
        {
            if (Directory.Exists(part)) Directory.Delete(part, true);
            Directory.CreateDirectory(part);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(part, File.GetUnixFileMode(old));
            foreach (var file in Directory.GetFiles(old)) File.Copy(file, Path.Combine(part, Path.GetFileName(file)));
            Directory.Move(part, folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return old; } // then the old one is used once more
        return folder;
    }
}
#endif
