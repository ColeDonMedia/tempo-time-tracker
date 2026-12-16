namespace Tempo;

// Languages added after the original nine. Each has a side table of "English|translation" rows
// (Strings.Nl.cs ...) so the nine-column rows stay untouched. Missing keys fall back to English, and a
// language only shows in the Settings picker once it covers MinCoverage of the English keys.
public static partial class Loc
{
    public static readonly Lang[] Extras =
    {
        new("nl", "Nederlands", "nl-NL"),
        new("pl", "Polski", "pl-PL"),
        new("ru", "Русский", "ru-RU"),
        new("tr", "Türkçe", "tr-TR"),
    };

    public static IEnumerable<Lang> AllLanguages => Languages.Concat(Extras);

    internal const double MinCoverage = 0.95;

    internal static bool MeetsGate(int translated, int total) => total > 0 && translated >= Math.Ceiling(total * MinCoverage);

    /// <summary>Languages offered in the Settings picker: the original nine plus every extra that is complete enough.</summary>
    public static List<Lang> Available() => Languages.Concat(Extras.Where(l => Coverage(l.Code) >= MinCoverage)).ToList();

    internal static string[] ExtraRowsFor(string code) => code switch
    {
        "nl" => RowsNl,
        "pl" => RowsPl,
        "ru" => RowsRu,
        "tr" => RowsTr,
        _ => Array.Empty<string>(),
    };

    static readonly Dictionary<string, Dictionary<string, string>> extraTables = new();

    internal static Dictionary<string, string> ExtraTable(string code)
    {
        if (extraTables.TryGetValue(code, out var t)) return t;
        t = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in ExtraRowsFor(code))
        {
            var p = row.Split('|');
            if (p.Length == 2 && p[1].Length > 0) t[p[0]] = p[1];       // malformed rows are ignored, never fatal
        }
        return extraTables[code] = t;
    }

    /// <summary>Share of English keys that have a translation in this language (1.0 for the original nine).</summary>
    internal static double Coverage(string code)
    {
        if (code == "en" || Languages.Any(l => l.Code == code)) return 1.0;
        int have = ExtraTable(code).Keys.Count(k => Table.ContainsKey(k));
        return Table.Count == 0 ? 0 : (double)have / Table.Count;
    }
}
