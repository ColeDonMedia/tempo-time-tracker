using System.Text.RegularExpressions;

namespace Tempo;

public static partial class SelfTest
{
    static string PhKey(string s) => string.Join(",", Regex.Matches(s, @"\{\d+[^}]*\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal));

    /// <summary>Side-table languages (nl, pl, ru, tr): row shape, placeholders, duplicates, coverage and the picker gate.</summary>
    static void ExtraLanguages()
    {
        // the 95% gate
        Check("languages: gate needs 95% of the keys", Loc.MeetsGate(95, 100) && Loc.MeetsGate(1160, 1160) && !Loc.MeetsGate(94, 100) && !Loc.MeetsGate(0, 0), "MeetsGate");
        Check("languages: the original nine are always offered", Loc.Languages.All(l => Loc.Available().Any(a => a.Code == l.Code)), "Available");

        var english = new HashSet<string>(Loc.AllRows().Select(r => r.Split('|')[0]), StringComparer.Ordinal);
        foreach (var lang in Loc.Extras)
        {
            var rows = Loc.ExtraRowsFor(lang.Code);
            var bad = new List<string>(); var dupes = new List<string>(); var ph = new List<string>(); var unknown = new List<string>(); var same = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                var p = row.Split('|');
                if (p.Length != 2 || p[1].Length == 0) { bad.Add(row.Length > 60 ? row[..60] : row); continue; }
                if (!seen.Add(p[0])) dupes.Add(p[0]);
                if (!english.Contains(p[0])) unknown.Add(p[0]);
                if (PhKey(p[0]) != PhKey(p[1])) ph.Add(p[0]);
            }
            Check($"{lang.Code}: every row is \"English|translation\"", bad.Count == 0, string.Join("; ", bad.Take(3)));
            Check($"{lang.Code}: no duplicate keys", dupes.Count == 0, string.Join("; ", dupes.Take(3)));
            Check($"{lang.Code}: every key is an existing English UI string", unknown.Count == 0, $"{unknown.Count}: " + string.Join("; ", unknown.Take(3)));
            Check($"{lang.Code}: placeholders match English", ph.Count == 0, $"{ph.Count}: " + string.Join("; ", ph.Take(3)));
            double cov = Loc.Coverage(lang.Code);
            Console.WriteLine($"      {lang.Code} coverage: {cov:P1} ({Loc.ExtraTable(lang.Code).Count} of {english.Count} keys)");
            Check($"{lang.Code}: offered in the picker exactly when coverage is at least 95%", Loc.Available().Any(a => a.Code == lang.Code) == (cov >= Loc.MinCoverage), $"{cov:P1}");
        }
    }
}
