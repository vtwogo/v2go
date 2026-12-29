using System.Globalization;
using V2Go.Core;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace V2Go.App.Services;

/// <summary>UI text, from Languages/*.txt. The window is rebuilt when the language changes, so lookups can be one-off.</summary>
public static class Strings
{
    /// <summary>The languages of the app: code, a country whose flag stands for it, and its own name.</summary>
    public static readonly IReadOnlyList<(string Code, string Flag, string Name)> Languages =
    [
        ("en", "gb", "English"), ("de", "de", "Deutsch"), ("es", "es", "Español"), ("fr", "fr", "Français"), ("tr", "tr", "Türkçe"),
        ("ru", "ru", "Русский"), ("fa", "ir", "فارسی"), ("ar", "sa", "العربية"), ("zh", "cn", "简体中文"),
    ];

    static readonly Dictionary<string, string> English = Load("en");
    static Dictionary<string, string> _texts = English;

    public static string Language { get; private set; } = "en";
    public static FlowDirection Direction => Language is "fa" or "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <param name="language">A code from <see cref="Languages"/>, or empty to follow the system.</param>
    public static void Use(string language)
    {
        if (language == "") language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        Language = Languages.Any(l => l.Code == language) ? language : "en";
        _texts = Language == "en" ? English : Load(Language);
    }

    /// <summary>Lines of key=text, where \n starts a new line. A key that ends in .mac, .win or .android is for that system only, and comes after the general one.</summary>
    public static Dictionary<string, string> Load(string language)
    {
#if MACOS
        const string own = ".mac";
#elif ANDROID || IOS
        const string own = ".android";
#else
        const string own = ".win";
#endif
        using var reader = new StreamReader(typeof(Strings).Assembly.GetManifestResourceStream($"Languages/{language}.txt")!);
        Dictionary<string, string> texts = [];
        while (reader.ReadLine() is { } line)
            if (line.Split('=', 2) is [var key, var text] && (!key.Contains('.') || key.EndsWith(own, StringComparison.Ordinal)))
                texts[key.Split('.')[0]] = text.Replace("\\n", "\n");
        return texts;
    }

    public static string Get(string key, params object[] args)
    {
        var text = _texts.GetValueOrDefault(key) ?? English.GetValueOrDefault(key, key);
        return args.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, args);
    }

    public static string Why(UnsupportedFeature f) => Get("why" + f);

    /// <summary>A size such as "1.2 MB", kept left-to-right inside right-to-left text.</summary>
    public static string Bytes(double n, string suffix = "")
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var i = 0;
        while (n >= 1000 && i < units.Length - 1) { n /= 1024; i++; }
        return string.Format(CultureInfo.InvariantCulture, i == 0 || n >= 100 ? "\u200E{0:0} {1}{2}" : "\u200E{0:0.0} {1}{2}", n, units[i], suffix);
    }
}

/// <summary>XAML access: Text="{s:T home}".</summary>
public sealed class TExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Strings.Get(key);
}
