using System.Globalization;

namespace Tempo;

/// <summary>
/// Tempo's translation layer. English text is the key; every other language is looked up in a table
/// (see Strings.*.cs). Anything missing falls back to English, so a gap never breaks the UI.
/// </summary>
public static partial class Loc
{
    public sealed record Lang(string Code, string Name, string Culture)
    {
        public override string ToString() => Name;
    }

    // Order matches the columns of every row in the string tables.
    public static readonly Lang[] Languages =
    {
        new("en", "English", "en-US"),
        new("es", "Español", "es-ES"),
        new("fr", "Français", "fr-FR"),
        new("de", "Deutsch", "de-DE"),
        new("pt", "Português (Brasil)", "pt-BR"),
        new("it", "Italiano", "it-IT"),
        new("ja", "日本語", "ja-JP"),
        new("zh", "简体中文", "zh-CN"),
        new("ko", "한국어", "ko-KR"),
    };

    static Dictionary<string, string[]>? table;

    static Dictionary<string, string[]> Table
    {
        get
        {
            if (table != null) return table;
            var t = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var row in AllRows())
            {
                var parts = row.Split('|');
                if (parts.Length != Languages.Length) continue;      // malformed rows are ignored, never fatal
                t[parts[0]] = parts[1..];
            }
            return table = t;
        }
    }

    internal static int TableCount => Table.Count;

    /// <summary>Korean josa: turns 이(가), 을(를), 은(는), 와(과), (으)로 into the right form for the word in front of it.</summary>
    internal static string ResolveParticles(string text, string? code = "ko")
    {
        if (code != "ko" || text.IndexOf('(') < 0) return text;
        return ParticleRx.Replace(text, m =>
        {
            var (known, batchim, rieul) = FinalSound(text, m.Index);
            if (!known) return m.Value;                       // can't tell how the word ends: keep the 이(가) form the reader knows
            return m.Value switch
            {
                "이(가)" => batchim ? "이" : "가",
                "을(를)" => batchim ? "을" : "를",
                "은(는)" => batchim ? "은" : "는",
                "와(과)" => batchim ? "과" : "와",
                _ => batchim && !rieul ? "으로" : "로",       // (으)로: 로 after a vowel or ㄹ
            };
        });
    }

    static readonly System.Text.RegularExpressions.Regex ParticleRx = new(@"이\(가\)|을\(를\)|은\(는\)|와\(과\)|\(으\)로");

    // How the word that ends just before text[end] ends: (known, has a final consonant, final consonant is ㄹ)
    static (bool Known, bool Batchim, bool Rieul) FinalSound(string text, int end)
    {
        int i = end - 1;
        while (i >= 0 && ("”’\"')]}」』》> ".IndexOf(text[i]) >= 0)) i--;
        if (i < 0) return (false, false, false);
        char c = text[i];
        if (c >= '\uAC00' && c <= '\uD7A3') { int jong = (c - 0xAC00) % 28; return (true, jong != 0, jong == 8); }
        if (c >= '0' && c <= '9') return (true, "013678".IndexOf(c) >= 0, "178".IndexOf(c) >= 0);   // read as 영 일 이 삼 사 오 육 칠 팔 구
        c = char.ToLowerInvariant(c);
        if ("aeiouy".IndexOf(c) >= 0) return (true, false, false);          // Tempo, Square, Stripe
        if (c == 'l') return (true, true, true);
        if (c == 'm' || c == 'n') return (true, true, false);
        return (false, false, false);                                       // k, t, p, r, s ...: pronunciation decides, so don't guess
    }

    public static string Current { get; private set; } = "en";
    public static Lang CurrentLang => AllLanguages.First(l => l.Code == Current);
    public static CultureInfo Culture(string? code = null) =>
        CultureInfo.GetCultureInfo((AllLanguages.FirstOrDefault(l => l.Code == (code ?? Current)) ?? Languages[0]).Culture);

    /// <summary>Picks the saved language, or the Windows display language on first run, and applies it.</summary>
    public static void Init()
    {
        var s = State.Data.Settings;
        if (string.IsNullOrEmpty(s.Language) || Available().All(l => l.Code != s.Language))
        {
            var two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            s.Language = Available().Any(l => l.Code == two) ? two : "en";
            // first run: match the clock style Windows uses (most of the world uses 24-hour time)
            s.Use24Hour = !CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t');
        }
        Set(s.Language);
    }

    public static void Set(string code)
    {
        Current = AllLanguages.Any(l => l.Code == code) ? code : "en";
        var ci = Culture();
        CultureInfo.DefaultThreadCurrentCulture = ci;
        CultureInfo.DefaultThreadCurrentUICulture = ci;
        CultureInfo.CurrentCulture = ci;
        CultureInfo.CurrentUICulture = ci;
    }

    /// <summary>Translate an English UI string into the current language.</summary>
    public static string T(string en) => For(Current, en);

    /// <summary>Translate into a specific language (used for invoices, which remember the language they were issued in).</summary>
    public static string For(string? code, string en)
    {
        if (string.IsNullOrEmpty(en) || string.IsNullOrEmpty(code) || code == "en") return en;
        int i = Array.FindIndex(Languages, l => l.Code == code);
        if (i < 0) return ExtraTable(code).TryGetValue(en, out var x) ? x : en;
        if (i == 0) return en;
        return Table.TryGetValue(en, out var tr) && !string.IsNullOrEmpty(tr[i - 1]) ? tr[i - 1] : en;
    }

    /// <summary>Translate a template, then fill its {0}, {1}… placeholders.</summary>
    public static string F(string en, params object?[] args) => ResolveParticles(string.Format(Culture(), T(en), args), Current);
    public static string FFor(string? code, string en, params object?[] args) => ResolveParticles(string.Format(Culture(code), For(code, en), args), code ?? Current);

    /// <summary>"1 entry" / "5 entries": pick the right template by count, then fill {0}.</summary>
    public static string N(int count, string singular, string plural, params object?[] more) =>
        F(count == 1 ? singular : plural, new object?[] { count }.Concat(more).ToArray());

    /// <summary>Long-ish date like "Nov 17, 2026" in each language's natural order.</summary>
    public static string DatePattern(string? code = null) => (code ?? Current) switch
    {
        "ja" or "zh" => "yyyy年M月d日",
        "ko" => "yyyy년 M월 d일",
        "en" => "MMM d, yyyy",
        _ => "d MMM yyyy",
    };

    public static string ShortMonthDay(string? code = null) => (code ?? Current) switch
    {
        "ja" or "zh" => "M月d日",
        "ko" => "M월 d일",
        "en" => "MMM d",
        _ => "d MMM",
    };
}
