using V2Go.Core;
using Avalonia.Media.Imaging;
using ImageSource = Avalonia.Media.IImage;

namespace V2Go.App.Services;

/// <summary>Round flag images from Assets/Flags. Windows has no flag emoji.</summary>
static class Flags
{
    static readonly Dictionary<string, ImageSource?> Cache = [];

    public static ImageSource? For(string serverName)
    {
        return Country.FromName(serverName) is { } code ? Of(code) : null;
    }

    public static ImageSource? Of(string code)
    {
        if (Cache.TryGetValue(code, out var image)) return image;
        try { using var file = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://v2go/Assets/Flags/{code}.png")); image = new Bitmap(file); }
        catch (IOException) { } // two letters that are not a country
        return Cache[code] = image;
    }
}
