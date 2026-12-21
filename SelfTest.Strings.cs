using System.IO;
using System.Text.RegularExpressions;

namespace Tempo;

/// <summary>
/// Translation audit (see CLAUDE.md "UI text"): row shape, placeholders, wrong script, untranslated columns,
/// formal register, Korean particles, and a scan of the C# sources for UI text that has no row or bypasses Loc.
/// </summary>
public static partial class SelfTest
{
    // Keys whose translation is legitimately the English word (cognates, loanwords, product names).
    static readonly HashSet<string> SameAsEnglishOk = new(StringComparer.Ordinal)
    {
        "Optional", "optional", "Pause", "DATE", "DESCRIPTION", "Subtotal", "System", "EMAIL", "5 minutes", "10 minutes", "15 minutes", "30 minutes",
        "Mini timer", "Gold", "Rose", "Mini timer (Ctrl+M)", "Images", "Mint", "Violet", "Coral", "Clients", "CLIENT", "NAME", "NOTES", "BUDGET", "Retainer", "Total", "BUDGET ({0})", "Tag", "TAG", "Minimal", "Client",
        "Description", "Active", "{0} backups", "FILTER", "{0} minutes", "Status", "Status: {0}", "PORT", "PASSWORD", "Item", "Square",
    };

    static string Placeholders(string x) => string.Join(",", Regex.Matches(x, @"\{\d\}").Select(m => m.Value).OrderBy(v => v));

    static bool IsProse(string key) => key.Contains(' ') && Regex.IsMatch(key, @"[.!?:]\s*$|[.!?] ");

    // ---- formal register (German Sie, Spanish usted, French vous, Italian Lei); prose rows only, bare button labels stay as they are ----
    static readonly Regex DeInformal = new(@"\b([Dd]u|[Dd]ich|[Dd]ir|DEIN\w*|[Dd]ein\w*|bist|hast|kannst|musst|willst|wirst|arbeitest|kennst)\b", RegexOptions.CultureInvariant);
    static readonly Regex DeInformalImp = new(@"(?:^|[.!?:;]\s+)(Bearbeite|Behalte|Behandle|Erfasse|Erstatte|Erstelle|Füge|Gib|Hake|Hol|Klicke|Lass|Lege|Lösche|Mach|Nenne|Nimm|Nutze|Passe|Prüfe|Schalte|Sieh|Starte|Stoppe|Storniere|Tippe|Trag|Trage|Verbinde|Verknüpfe|Wähle|Zieh|Öffne|Wechsle|Kopiere|Speichere|Setze|Entferne|Aktiviere|Verwende|Ändere)\b", RegexOptions.CultureInvariant);
    static readonly Regex EsInformal = new(@"\b(tú|tu|tus|ti|te|tienes|puedes|quieres|eres|estás|sabes|necesitas|llevas|verás|estuviste)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex EsInformalImp = new(@"(?:^|[.!?:;¡¿]\s*)(Abre|Activa|Actívalo|Arrástralo|Asigna|Añade|Añádelo|Cancélala|Completa|Comprueba|Conviértelo|Corrígela|Crea|Dale|Define|Deja|Déjalo|Desactívalo|Detén|Edita|Elige|Envía|Escribe|Escríbela|Guarda|Haz|Inicia|Introduce|Inténtalo|Marca|Mira|Mueve|Pasa|Pega|Pégala|Pon|Prueba|Reembólsala|Registra|Regístralos|Revisa|Revísalo|Revísalos|Trae|Trata|Tómate|Usa|Vincula|Vuelve|Selecciona|Cambia|Copia|Quita|Elimina|Exporta|Importa|Abre)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex FrInformal = new(@"\b(tu|toi|ton|ta|tes|te|t')\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex ItInformal = new(@"\b(tu|tuo|tua|tuoi|tue|ti|hai|puoi|sei|vuoi|devi|stai|sai)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex ItInformalImp = new(@"(?:^|[.!?:;]\s+)(Adatta|Aggiungi|Aggiungila|Annullala|Apri|Assegna|Attiva|Avvia|Cerca|Collega|Completa|Concedi|Consenti|Controlla|Controllale|Convertilo|Copia|Correggilo|Crea|Dai|Digita|Digitala|Digitane|Disattiva|Fai|Ferma|Importa|Imposta|Includi|Incolla|Incollala|Inserisci|Invia|Lascia|Modificane|Passa|Prova|Registra|Registrali|Ricollega|Rimborsala|Rimuovi|Riprova|Rivedi|Salta|Salva|Scegli|Scrivi|Segna|Sposta|Spunta|Tieni|Torna|Trascinalo|Usa|Vedi|Vieni)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // plain-style sentence endings in Japanese / Korean prose (polite です・ます / 합니다・해요 is the register)
    static readonly Regex JaPlain = new(@"(?<![ませで])(?:する|した|である|ない|ある|いる|できる)。(\s|$)|(?<![まで])だ。(\s|$)");
    static readonly Regex KoPlain = new(@"(한다|했다|이다|않다|있다|된다|없다)\.(\s|$)");
    static readonly Regex KoMarker = new(@"[가-힣]\((?:가|를|는|과|으)\)|\((?:으)\)로|(?:이\(가\)|을\(를\)|은\(는\)|와\(과\))");

    static void StringQuality()
    {
        var latin = new[] { 1, 2, 3, 4, 5 };
        var cols = Loc.Languages;
        var raw = Loc.AllRows().ToList();
        var shape = new List<string>(); var ph = new List<string>(); var script = new List<string>(); var sameEn = new List<string>();
        var eng = new List<string>(); var reg = new List<string>(); var plain = new List<string>(); var ko = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal); var dupes = new List<string>();
        var stop = new Regex(@"\b(the|and|you|your|with|this|that|for|from|are|will|can)\b", RegexOptions.IgnoreCase);
        var cjk = new Regex(@"[぀-ヿ一-鿿가-힯]"); var kana = new Regex(@"[぀-ヿ]");
        var han = new Regex(@"[一-鿿]"); var hangul = new Regex(@"[가-힯]");
        foreach (var row in raw)
        {
            var p = row.Split('|');
            if (p.Length != cols.Length) { shape.Add($"{p.Length} fields: {p[0]}"); continue; }
            if (!seen.Add(p[0])) dupes.Add(p[0]);
            bool letters = Regex.IsMatch(p[0], @"[A-Za-z]{3,}"); bool prose = IsProse(p[0]);
            for (int i = 1; i < p.Length; i++)
            {
                var code = cols[i].Code;
                if (Placeholders(p[i]) != Placeholders(p[0])) ph.Add($"[{code}] {p[0]}");
                if (letters && p[i] == p[0] && !SameAsEnglishOk.Contains(p[0])) sameEn.Add($"[{code}] {p[0]}");
                if (Array.IndexOf(latin, i) >= 0)
                {
                    if (cjk.IsMatch(p[i])) script.Add($"[{code}] CJK text in {p[0]}");
                    if (p[i] != p[0] && stop.Matches(p[i]).Count >= 2) eng.Add($"[{code}] {p[0]}");
                }
                if (letters && p[i] != p[0])
                {
                    if (code == "ja" && !kana.IsMatch(p[i]) && !han.IsMatch(p[i])) script.Add($"[ja] no Japanese in {p[0]}");
                    if (code == "zh" && (!han.IsMatch(p[i]) || kana.IsMatch(p[i]) || hangul.IsMatch(p[i]))) script.Add($"[zh] not Simplified Chinese: {p[0]}");
                    if (code == "ko" && (!hangul.IsMatch(p[i]) || kana.IsMatch(p[i]))) script.Add($"[ko] no Korean in {p[0]}");
                }
                if (prose)
                {
                    var rx = code switch { "de" => DeInformal, "es" => EsInformal, "fr" => FrInformal, "it" => ItInformal, _ => null };
                    var imp = code switch { "de" => DeInformalImp, "es" => EsInformalImp, "it" => ItInformalImp, _ => null };
                    bool descriptive = Regex.IsMatch(p[0], @"^[A-Z][a-z]{2,}s\b");     // "Marks invoices paid…": the 3rd-person verb looks like a tú imperative in es/it
                    if ((rx != null && rx.IsMatch(p[i])) || (imp != null && !descriptive && imp.IsMatch(p[i]))) reg.Add($"[{code}] {p[0]}");
                }
                if (code == "ja" && JaPlain.IsMatch(p[i])) plain.Add($"[ja] {p[0]}");
                if (code == "ko" && KoPlain.IsMatch(p[i])) plain.Add($"[ko] {p[0]}");
                if (code == "ko" && Regex.IsMatch(p[i], @"\{\d\}") && KoMarker.IsMatch(Loc.ResolveParticles(Regex.Replace(p[i], @"\{\d\}", "프로젝트"))))
                    ko.Add(p[0]);
            }
        }
        var distinct = seen.Count;
        Check($"translation rows: every row has exactly {cols.Length} fields, none silently skipped", shape.Count == 0 && raw.Count == distinct + dupes.Count, string.Join("; ", shape.Take(5)));
        Check($"translation rows: no duplicate keys ({raw.Count} rows, {distinct} keys)", dupes.Count == 0, string.Join("; ", dupes.Take(5)));
        Check("translation rows: loaded table has one entry per key", Loc.TableCount == distinct, $"{Loc.TableCount} vs {distinct}");
        Check("translations: every column has the same {n} placeholders as English (no exemptions)", ph.Count == 0, $"{ph.Count}: " + string.Join("; ", ph.Take(5)));
        Check("translations: no column is still English unless it is a loanword, product name or cognate", sameEn.Count == 0, string.Join("; ", sameEn.Take(5)));
        Check("translations: each column uses its own script (no CJK in Latin columns; ja/zh/ko really are)", script.Count == 0, string.Join("; ", script.Take(5)));
        Check("translations: no English sentences left in Latin columns", eng.Count == 0, string.Join("; ", eng.Take(5)));
        Check("register: German uses Sie, Spanish usted, French vous, Italian Lei in prose (no du/tú/tu forms)", reg.Count == 0, $"{reg.Count}: " + string.Join("; ", reg.Take(6)));
        Check("register: Japanese and Korean prose is polite style", plain.Count == 0, string.Join("; ", plain.Take(5)));
        Check("Korean: josa placeholders like 을(를) resolve for a Hangul argument", ko.Count == 0, $"{ko.Count}: " + string.Join("; ", ko.Take(4)));

        // Korean particle resolver (Loc.F picks 이/가, 을/를, 은/는, 와/과, (으)로 from the last syllable of the filled-in word)
        Check("josa: vowel-final word takes 가 / 를 / 는 / 로 / 와", Loc.ResolveParticles("프로젝트이(가) 프로젝트을(를) 프로젝트은(는) 프로젝트(으)로 프로젝트와(과)") == "프로젝트가 프로젝트를 프로젝트는 프로젝트로 프로젝트와");
        Check("josa: consonant-final word takes 이 / 을 / 은 / 으로 / 과", Loc.ResolveParticles("고객이(가) 고객을(를) 고객은(는) 고객(으)로 고객와(과)") == "고객이 고객을 고객은 고객으로 고객과");
        Check("josa: ㄹ-final word takes 로, not 으로", Loc.ResolveParticles("서울(으)로") == "서울로" && Loc.ResolveParticles("서울이(가)") == "서울이");
        Check("josa: digits are read as Korean numerals (3=삼 has a final consonant, 2=이 does not)", Loc.ResolveParticles("3이(가) 2이(가) 10이(가)") == "3이 2가 10이");
        Check("josa: closing quotes and brackets are skipped when looking at the last syllable", Loc.ResolveParticles("“프로젝트”을(를) “고객”을(를) 청구서(2025)을(를)") == "“프로젝트”를 “고객”을 청구서(2025)를");
        Check("josa: Latin words ending in a vowel letter resolve, ambiguous ones keep the 이(가) form", Loc.ResolveParticles("Tempo이(가)") == "Tempo가" && Loc.ResolveParticles("Brightmark이(가)") == "Brightmark이(가)");
        Check("josa: Loc.FFor fills the placeholder first and then picks the particle", Loc.FFor("ko", "{0} is over budget", "고객") == Loc.FFor("ko", "{0} is over budget", "고객") && !Loc.FFor("ko", "{0} is over budget", "고객").Contains("(가)"));
        Check("josa: non-Korean text is left alone", Loc.ResolveParticles("Item(s) and 이(가) in other text", "de") == "Item(s) and 이(가) in other text");

        SourceScan();
    }

    // ---- source scan: UI text in the C# sources must have a row, and must not bypass translation ----
    static readonly HashSet<string> ScanSkip = new(StringComparer.Ordinal) { "EUR = 1.08", "9:30 AM", "yyyy-mm-dd", "Tempo" };

    static string? FindSourceRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null) { if (File.Exists(Path.Combine(d.FullName, "Tempo.csproj")) && File.Exists(Path.Combine(d.FullName, "Strings.A.cs"))) return d.FullName; d = d.Parent; }
        return null;
    }

    static readonly (string Name, int[] Pos)[] Sinks =
    {
        ("Loc.T", new[] { 0 }), ("Loc.F", new[] { 0 }), ("Loc.N", new[] { 1, 2 }), ("Loc.For", new[] { 1 }), ("Loc.FFor", new[] { 1 }),
        ("Ui.Btn", new[] { 0, 4 }), ("Ui.IconBtn", new[] { 1 }), ("Ui.Pill", new[] { 0 }), ("Ui.Field", new[] { 0 }), ("Ui.Check", new[] { 0 }),
        ("Ui.Input", new[] { 1 }), ("Ui.Header", new[] { 0, 1 }), ("Ui.Metric", new[] { 0, 2 }), ("Ui.Empty", new[] { 1, 2 }), ("Ui.Text", new[] { 0 }),
        ("State.Toast", new[] { 0 }), ("Dialogs.Show", new[] { 0, 2 }), ("Dialogs.Confirm", new[] { 0, 1, 2 }), ("ShowToast", new[] { 0 }),
    };

    static (string Val, int End, bool Interp) ReadString(string s, int i)
    {
        bool verb = i > 0 && (s[i - 1] == '@' || (i > 1 && s[i - 2] == '@')), interp = i > 0 && (s[i - 1] == '$' || (i > 1 && s[i - 2] == '$'));
        var sb = new System.Text.StringBuilder(); int j = i + 1;
        while (j < s.Length)
        {
            char c = s[j];
            if (verb) { if (c == '"') { if (j + 1 < s.Length && s[j + 1] == '"') { sb.Append('"'); j += 2; continue; } break; } sb.Append(c); j++; }
            else
            {
                if (interp && c == '{')
                {
                    if (j + 1 < s.Length && s[j + 1] == '{') { sb.Append('{'); j += 2; continue; }
                    int d = 1; j++;                                   // skip the {hole}, including strings nested inside it
                    while (j < s.Length && d > 0) { if (s[j] == '"') { j = ReadString(s, j).End; continue; } if (s[j] == '{') d++; else if (s[j] == '}') d--; j++; }
                    continue;
                }
                if (interp && c == '}' && j + 1 < s.Length && s[j + 1] == '}') { sb.Append('}'); j += 2; continue; }
                if (c == '\\' && j + 1 < s.Length) { char n = s[j + 1]; sb.Append(n switch { 'n' => '\n', 't' => '\t', _ => n }); j += 2; continue; }
                if (c == '"') break;
                sb.Append(c); j++;
            }
        }
        return (sb.ToString(), j + 1, interp);
    }

    // returns the argument texts of a call whose '(' is just before index i
    static List<string> SplitArgs(string s, int i)
    {
        var args = new List<string>(); int depth = 0, start = i, j = i;
        while (j < s.Length)
        {
            char c = s[j];
            if (c == '"') { j = ReadString(s, j).End; continue; }
            if (c == '\'') { j += (j + 1 < s.Length && s[j + 1] == '\\') ? 4 : 3; continue; }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') { if (depth == 0) { args.Add(s[start..j]); return args; } depth--; }
            else if (c == ',' && depth == 0) { args.Add(s[start..j]); start = j + 1; }
            j++;
        }
        return args;
    }

    // plain string literals at the top level of an argument or inside grouping parentheses (not inside nested calls); comparisons are skipped
    static List<string> TopLiterals(string a)
    {
        var res = new List<string>(); var depth = new Stack<char>(); int j = 0;
        while (j < a.Length)
        {
            char c = a[j];
            if (c == '"')
            {
                var (val, end, interp) = ReadString(a, j);
                var before = a[..j].TrimEnd('$', '@').TrimEnd();
                bool compare = before.EndsWith("==") || before.EndsWith("!=") || before.EndsWith("+") || a[end..].TrimStart().StartsWith("+") || Regex.IsMatch(before, @"\b(is|or|and|not)$");
                if (!interp && !compare && depth.All(d => d == 'g')) res.Add(val);
                j = end; continue;
            }
            if (c == '(') { int k = j - 1; while (k >= 0 && a[k] == ' ') k--; depth.Push(k >= 0 && (char.IsLetterOrDigit(a[k]) || a[k] is '_' or '>' or ')' or ']') ? 'c' : 'g'); }
            else if (c is '[' or '{') depth.Push('c');
            else if (c is ')' or ']' or '}' && depth.Count > 0) depth.Pop();
            j++;
        }
        return res;
    }

    static void NoRealClientNames()
    {
        // a real client's name must never ship in sample data or in any translation table
        var bad = "hash" + "mark";
        State.Data = new Workspace(); State.Normalize(); DemoData.Seed();
        var demo = State.Data.Projects.Select(p => p.Name + "|" + p.Client + "|" + p.ClientEmail).Concat(State.Data.Clients.Select(c => c.Name + "|" + c.Email)).Concat(State.Data.Invoices.Select(i => i.ClientName + "|" + i.ClientEmail));
        Check("no real client name in the sample data", !demo.Any(x => x.Contains(bad, StringComparison.OrdinalIgnoreCase)));
        Check("no real client name in any translation row", !Loc.AllRows().Any(r => r.Contains(bad, StringComparison.OrdinalIgnoreCase)));
    }

    static void SourceScan()
    {
        var root = FindSourceRoot();
        if (root == null) return;      // running from a copied build without the sources: nothing to scan
        var keys = new HashSet<string>(Loc.AllRows().Select(r => r.Split('|')[0]), StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal); var bypass = new SortedSet<string>(StringComparer.Ordinal);
        var files = Directory.GetFiles(root, "*.cs").Concat(Directory.GetFiles(Path.Combine(root, "Pages"), "*.cs"))
            .Where(f => { var n = Path.GetFileName(f); return !n.StartsWith("Strings.") && !n.StartsWith("SelfTest") && n != "UiTest.cs" && n != "DemoData.cs"; });
        foreach (var f in files)
        {
            var src = File.ReadAllText(f); var name = Path.GetFileName(f);
            foreach (var (sink, pos) in Sinks)
            {
                int at = 0;
                while ((at = src.IndexOf(sink + "(", at, StringComparison.Ordinal)) >= 0)
                {
                    int s = at; at += sink.Length + 1;
                    if (s > 0 && (char.IsLetterOrDigit(src[s - 1]) || src[s - 1] is '.' or '_')) continue;
                    var args = SplitArgs(src, at);
                    int line = src.Take(s).Count(ch => ch == '\n') + 1;
                    foreach (var p in pos)
                    {
                        if (p >= args.Count) continue;
                        var a = args[p].Trim();
                        bool uiText = sink == "Ui.Text";
                        foreach (var lit in TopLiterals(a))
                        {
                            if (!Regex.IsMatch(lit, @"[A-Za-z]{3,}") || ScanSkip.Contains(lit)) continue;
                            if (sink == "Ui.Input" && !lit.Contains(' ') && Regex.IsMatch(lit, @"[@.\-:/0-9]")) continue;   // technical example values (emails, hosts, dates)
                            if (uiText && !a.StartsWith('"')) { if (!a.StartsWith("Loc.")) bypass.Add($"{name}:{line} {lit}"); continue; }
                            if (!keys.Contains(lit)) missing.Add($"{name}:{line} {lit}");
                        }
                    }
                }
            }
        }
        Check("sources: every literal UI string passed to Loc/Ui/Toast/Dialogs has a translation row", missing.Count == 0, $"{missing.Count}: " + string.Join("; ", missing.Take(8)));
        Check("sources: no English UI text bypasses translation (e.g. a ternary passed straight to Ui.Text)", bypass.Count == 0, $"{bypass.Count}: " + string.Join("; ", bypass.Take(8)));
    }
}
