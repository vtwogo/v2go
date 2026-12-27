using System.Text.RegularExpressions;

namespace V2Go.Core;

/// <summary>Guesses a server's country from its name, which is where providers write it.</summary>
public static partial class Country
{
    // Code, then names and cities to look for, in English and Persian.
    static readonly (string Code, string[] Words)[] Table =
    [
        ("us", ["united states", "usa", "america", "new york", "los angeles", "chicago", "dallas", "miami", "seattle", "silicon valley", "آمریکا", "امریکا", "ایالات متحده", "نیویورک"]),
        ("gb", ["united kingdom", "uk", "england", "britain", "london", "انگلیس", "انگلستان", "بریتانیا", "لندن"]),
        ("de", ["germany", "deutschland", "frankfurt", "berlin", "falkenstein", "nuremberg", "آلمان", "المان", "فرانکفورت", "برلین"]),
        ("nl", ["netherlands", "holland", "amsterdam", "هلند", "آمستردام"]),
        ("fr", ["france", "paris", "marseille", "فرانسه", "پاریس"]),
        ("fi", ["finland", "helsinki", "فنلاند", "هلسینکی"]),
        ("se", ["sweden", "stockholm", "سوئد", "استکهلم"]),
        ("no", ["norway", "oslo", "نروژ"]),
        ("dk", ["denmark", "copenhagen", "دانمارک"]),
        ("ch", ["switzerland", "zurich", "سوئیس", "سوییس", "زوریخ"]),
        ("at", ["austria", "vienna", "اتریش", "وین"]),
        ("be", ["belgium", "brussels", "بلژیک"]),
        ("it", ["italy", "milan", "rome", "ایتالیا", "میلان"]),
        ("es", ["spain", "madrid", "barcelona", "اسپانیا", "مادرید"]),
        ("pt", ["portugal", "lisbon", "پرتغال"]),
        ("ie", ["ireland", "dublin", "ایرلند"]),
        ("is", ["iceland", "reykjavik", "ایسلند"]),
        ("pl", ["poland", "warsaw", "لهستان", "ورشو"]),
        ("cz", ["czech", "czechia", "prague", "چک", "پراگ"]),
        ("hu", ["hungary", "budapest", "مجارستان"]),
        ("ro", ["romania", "bucharest", "رومانی"]),
        ("bg", ["bulgaria", "sofia", "بلغارستان"]),
        ("rs", ["serbia", "belgrade", "صربستان"]),
        ("gr", ["greece", "athens", "یونان"]),
        ("ee", ["estonia", "tallinn", "استونی"]),
        ("lv", ["latvia", "riga", "لتونی"]),
        ("lt", ["lithuania", "vilnius", "لیتوانی"]),
        ("lu", ["luxembourg", "لوکزامبورگ"]),
        ("md", ["moldova", "chisinau", "مولداوی"]),
        ("ua", ["ukraine", "kyiv", "kiev", "اوکراین"]),
        ("ru", ["russia", "moscow", "روسیه", "مسکو"]),
        ("tr", ["turkey", "turkiye", "türkiye", "istanbul", "ترکیه", "استانبول"]),
        ("ae", ["emirates", "uae", "dubai", "امارات", "دبی"]),
        ("ir", ["iran", "tehran", "ایران", "تهران"]),
        ("iq", ["iraq", "baghdad", "عراق"]),
        ("om", ["oman", "muscat", "عمان"]),
        ("qa", ["qatar", "doha", "قطر"]),
        ("bh", ["bahrain", "بحرین"]),
        ("sa", ["saudi", "riyadh", "عربستان"]),
        ("il", ["israel", "tel aviv", "اسرائیل"]),
        ("am", ["armenia", "yerevan", "ارمنستان", "ایروان"]),
        ("az", ["azerbaijan", "baku", "آذربایجان", "باکو"]),
        ("ge", ["georgia", "tbilisi", "گرجستان"]),
        ("kz", ["kazakhstan", "almaty", "قزاقستان"]),
        ("in", ["india", "mumbai", "bangalore", "هند", "بمبئی"]),
        ("sg", ["singapore", "سنگاپور"]),
        ("jp", ["japan", "tokyo", "osaka", "ژاپن", "توکیو"]),
        ("kr", ["korea", "seoul", "کره", "سئول"]),
        ("hk", ["hong kong", "hongkong", "هنگ کنگ", "هنگ‌کنگ"]),
        ("tw", ["taiwan", "taipei", "تایوان"]),
        ("cn", ["china", "beijing", "shanghai", "چین"]),
        ("my", ["malaysia", "kuala lumpur", "مالزی"]),
        ("th", ["thailand", "bangkok", "تایلند"]),
        ("vn", ["vietnam", "hanoi", "ویتنام"]),
        ("id", ["indonesia", "jakarta", "اندونزی"]),
        ("ph", ["philippines", "manila", "فیلیپین"]),
        ("au", ["australia", "sydney", "melbourne", "استرالیا", "سیدنی"]),
        ("nz", ["new zealand", "auckland", "نیوزیلند"]),
        ("ca", ["canada", "toronto", "montreal", "vancouver", "کانادا", "تورنتو"]),
        ("mx", ["mexico", "مکزیک"]),
        ("br", ["brazil", "sao paulo", "برزیل"]),
        ("ar", ["argentina", "buenos aires", "آرژانتین"]),
        ("cl", ["chile", "شیلی"]),
        ("za", ["south africa", "johannesburg", "آفریقای جنوبی"]),
        ("eg", ["egypt", "cairo", "مصر"]),
        ("cy", ["cyprus", "قبرس"]),
    ];

    [GeneratedRegex(@"\uD83C([\uDDE6-\uDDFF])\uD83C([\uDDE6-\uDDFF])")] private static partial Regex Flag();
    [GeneratedRegex(@"(?<![\p{L}])[A-Z]{2}(?![\p{L}])")] private static partial Regex Code();

    /// <summary>A lower-case two-letter code, or null. A flag wins over a name, and a name over a bare code such as "DE-1".</summary>
    public static string? FromName(string name)
    {
        if (Flag().Match(name) is { Success: true } flag)
            return $"{(char)('a' + flag.Groups[1].Value[0] - '\uDDE6')}{(char)('a' + flag.Groups[2].Value[0] - '\uDDE6')}";
        // The earliest name counts, so "Germany via Turkey" is Germany.
        var best = (Position: int.MaxValue, Code: (string?)null);
        foreach (var (code, words) in Table)
            foreach (var word in words)
                if (Find(name, word) is >= 0 and var at && at < best.Position) best = (at, code);
        if (best.Code is not null) return best.Code;
        foreach (Match m in Code().Matches(name))
            if (Array.Exists(Table, c => c.Code.Equals(m.Value, StringComparison.OrdinalIgnoreCase))) return m.Value.ToLowerInvariant();
        return null;
    }

    // Latitude and longitude of the city where most servers are.
    static readonly Dictionary<string, (double Lat, double Lon)> Places = new()
    {
        ["us"] = (40.7, -74), ["gb"] = (51.5, -0.1), ["de"] = (50.1, 8.7), ["nl"] = (52.4, 4.9), ["fr"] = (48.9, 2.4), ["fi"] = (60.2, 24.9),
        ["se"] = (59.3, 18.1), ["no"] = (59.9, 10.8), ["dk"] = (55.7, 12.6), ["ch"] = (47.4, 8.5), ["at"] = (48.2, 16.4), ["be"] = (50.9, 4.4),
        ["it"] = (45.5, 9.2), ["es"] = (40.4, -3.7), ["pt"] = (38.7, -9.1), ["ie"] = (53.3, -6.3), ["pl"] = (52.2, 21), ["cz"] = (50.1, 14.4),
        ["hu"] = (47.5, 19), ["ro"] = (44.4, 26.1), ["bg"] = (42.7, 23.3), ["rs"] = (44.8, 20.5), ["gr"] = (38, 23.7), ["ee"] = (59.4, 24.8),
        ["lv"] = (56.9, 24.1), ["lt"] = (54.7, 25.3), ["lu"] = (49.6, 6.1), ["md"] = (47, 28.9), ["ua"] = (50.5, 30.5), ["ru"] = (55.8, 37.6),
        ["tr"] = (41, 29), ["ae"] = (25.2, 55.3), ["ir"] = (35.7, 51.4), ["iq"] = (33.3, 44.4), ["om"] = (23.6, 58.4), ["qa"] = (25.3, 51.5),
        ["bh"] = (26.2, 50.6), ["sa"] = (24.7, 46.7), ["il"] = (32.1, 34.8), ["am"] = (40.2, 44.5), ["az"] = (40.4, 49.9), ["ge"] = (41.7, 44.8),
        ["kz"] = (43.2, 76.9), ["sg"] = (1.35, 103.8), ["jp"] = (35.7, 139.7), ["kr"] = (37.6, 127), ["hk"] = (22.3, 114.2), ["tw"] = (25, 121.5),
        ["cn"] = (31.2, 121.5), ["my"] = (3.1, 101.7), ["th"] = (13.8, 100.5), ["vn"] = (21, 105.8), ["id"] = (-6.2, 106.8), ["ph"] = (14.6, 121),
        ["au"] = (-33.9, 151.2), ["nz"] = (-36.8, 174.8), ["ca"] = (43.7, -79.4), ["mx"] = (19.4, -99.1), ["br"] = (-23.6, -46.6), ["ar"] = (-34.6, -58.4),
        ["cl"] = (-33.4, -70.7), ["za"] = (-26.2, 28), ["eg"] = (30, 31.2), ["cy"] = (35.2, 33.4), ["sk"] = (48.1, 17.1), ["si"] = (46.1, 14.5),
        ["hr"] = (45.8, 16), ["ba"] = (43.9, 18.4), ["al"] = (41.3, 19.8), ["mk"] = (42, 21.4), ["me"] = (42.4, 19.3), ["mt"] = (35.9, 14.5),
        ["by"] = (53.9, 27.6), ["af"] = (34.5, 69.2), ["pk"] = (24.9, 67), ["uz"] = (41.3, 69.2), ["tm"] = (37.9, 58.4), ["tj"] = (38.6, 68.8),
        ["kg"] = (42.9, 74.6), ["kw"] = (29.4, 48), ["jo"] = (31.9, 35.9), ["lb"] = (33.9, 35.5), ["sy"] = (33.5, 36.3), ["bd"] = (23.8, 90.4),
        ["lk"] = (6.9, 79.9), ["np"] = (27.7, 85.3), ["mn"] = (47.9, 106.9), ["kh"] = (11.6, 104.9), ["mo"] = (22.2, 113.5), ["ng"] = (6.5, 3.4),
        ["ke"] = (-1.3, 36.8), ["ma"] = (33.6, -7.6), ["tn"] = (36.8, 10.2), ["dz"] = (36.8, 3.1), ["co"] = (4.7, -74.1), ["pe"] = (-12, -77),
        ["cr"] = (9.9, -84.1), ["pa"] = (9, -79.5), ["ec"] = (-0.2, -78.5), ["is"] = (64.1, -21.9), ["in"] = (19.1, 72.9),
    };
    internal static IEnumerable<string> Codes => Table.Select(c => c.Code);

    /// <summary>Where to mark a country on the globe, or null if unknown.</summary>
    public static (double Lat, double Lon)? Place(string? code) => code is not null && Places.TryGetValue(code, out var place) ? place : null;

    /// <summary>The user's country as set in Windows. The time zone comes first, because many people keep a US region.</summary>
    public static string Local() => TimeZoneInfo.Local.Id is "Iran Standard Time" or "Asia/Tehran" ? "ir" : System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName.ToLowerInvariant();

    /// <summary>The name without flag emoji, which Windows can only draw as letters.</summary>
    public static string WithoutFlag(string name) => Flag().Replace(name, "").Trim() is { Length: > 0 } rest ? rest : name;

    static int Find(string text, string word)
    {
        for (var i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase))
            if ((i == 0 || !char.IsLetter(text[i - 1])) && (i + word.Length == text.Length || !char.IsLetter(text[i + word.Length]))) return i;
        return -1;
    }
}
