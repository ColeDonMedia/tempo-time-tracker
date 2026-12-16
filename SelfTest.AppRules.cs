namespace Tempo;

// App-to-project rules for passive tracking: a pure evaluator over recent activity samples. UI-free.
public static partial class SelfTest
{
    static void AppRuleTests()
    {
        var now = new DateTime(2026, 6, 10, 14, 0, 0, DateTimeKind.Utc);
        var every = TimeSpan.FromSeconds(30);
        var none = new Dictionary<string, DateTime>();
        Func<string, bool> exists = id => id == "p1";
        AppRule R(string app = "figma", string title = "", int min = 10, string project = "p1", bool on = true) => new AppRule { Id = "r-" + app + title + min, App = app, TitleContains = title, Minutes = min, ProjectId = project, Enabled = on };
        // minutes of consecutive samples every 30 s that end at "now" (the newest sample is one tick old)
        List<ActivitySample> Run(string app, int minutes, string title = "", DateTime? end = null)
        {
            var last = (end ?? now) - every; var list = new List<ActivitySample>();
            for (var t = last - TimeSpan.FromMinutes(minutes) + every; t <= last; t += every) list.Add(new ActivitySample(t, app, title));
            return list;
        }
        AppRule? Eval(List<ActivitySample> s, List<AppRule> rules, bool track = true, bool running = false, IReadOnlyDictionary<string, DateTime>? snooze = null, DateTime? at = null) =>
            AppRules.Evaluate(s, rules, track, running, at ?? now, every, snooze ?? none, exists);

        var fig = R();
        Check("app rule: the app in front for the full N minutes is offered", Eval(Run("figma", 10), new() { fig }) == fig);
        Check("app rule: one minute short of N is not offered yet", Eval(Run("figma", 9), new() { fig }) == null);
        Check("app rule: the process name matches case-insensitively and with or without .exe", Eval(Run("FIGMA", 10), new() { fig }) == fig && Eval(Run("figma", 10), new() { R("Figma.exe") }) is not null);
        Check("app rule: another app does not match", Eval(Run("chrome", 30), new() { fig }) == null);
        Check("app rule: an app whose name only contains the rule's is not a match", Eval(Run("figma-helper", 30), new() { fig }) == null);

        var t1 = R("code", "tempo");
        Check("app rule: a title rule matches when the title contains the text (any case)", Eval(Run("code", 10, "Program.cs - TEMPO - Visual Studio Code"), new() { t1 }) == t1);
        Check("app rule: a title rule does not match another title", Eval(Run("code", 30, "notes.txt - other"), new() { t1 }) == null);
        Check("app rule: a title rule never matches samples recorded without titles", Eval(Run("code", 30, ""), new() { t1 }) == null);
        Check("app rule: an empty title field matches any title", Eval(Run("code", 10, "anything"), new() { R("code") }) is not null);

        var broken = Run("figma", 12, end: now - TimeSpan.FromMinutes(5)); broken.AddRange(Run("chrome", 5));
        Check("app rule: switching to another app ends the run, so earlier minutes do not count", Eval(broken, new() { fig }) == null);
        var gap = Run("figma", 6, end: now - TimeSpan.FromMinutes(6)); gap.AddRange(Run("figma", 5));
        Check("app rule: idle time (a hole in the samples) ends the run, so minutes before it do not count", Eval(gap, new() { fig }) == null);
        var gapOk = Run("figma", 6, end: now - TimeSpan.FromMinutes(6)); gapOk.AddRange(Run("figma", 10));
        Check("app rule: after the hole, a full run of N minutes counts again", Eval(gapOk, new() { fig }) == fig);
        Check("app rule: a run that ended minutes ago is not offered now (the app is no longer in front)", Eval(Run("figma", 20, end: now - TimeSpan.FromMinutes(5)), new() { fig }) == null);
        Check("app rule: a sample from a moment ago still counts as in front", Eval(Run("figma", 10, end: now + TimeSpan.FromSeconds(20)), new() { fig }) == fig);
        Check("app rule: no samples means no offer", Eval(new(), new() { fig }) == null);

        Check("app rule: nothing is offered while a timer is running", Eval(Run("figma", 30), new() { fig }, running: true) == null);
        Check("app rule: nothing is offered when activity tracking is off", Eval(Run("figma", 30), new() { fig }, track: false) == null);
        Check("app rule: a disabled rule is skipped", Eval(Run("figma", 30), new() { R(on: false) }) == null);
        Check("app rule: a rule whose project is gone is skipped", Eval(Run("figma", 30), new() { R(project: "gone") }) == null);
        Check("app rule: a rule with no app name never matches", Eval(Run("figma", 30), new() { R("") }) == null);
        Check("app rule: a rule asking for 0 minutes still needs one sample", Eval(Run("figma", 0), new() { R(min: 0) }) == null && Eval(Run("figma", 1), new() { R(min: 0) }) is not null);

        var snoozed = new Dictionary<string, DateTime> { [fig.Id] = now + TimeSpan.FromMinutes(30) };
        Check("app rule: a snoozed rule is not offered again", Eval(Run("figma", 30), new() { fig }, snooze: snoozed) == null);
        Check("app rule: it is offered again once the snooze has passed", Eval(Run("figma", 30, end: now + TimeSpan.FromMinutes(31)), new() { fig }, snooze: snoozed, at: now + TimeSpan.FromMinutes(31)) == fig);
        var other = R("code"); var both = new List<AppRule> { fig, other };
        Check("app rule: snoozing one rule leaves the others alone", Eval(Run("code", 30), both, snooze: snoozed) == other);
        Check("app rule: when two rules match the first in the list wins", Eval(Run("figma", 30), new() { R(min: 5), R(min: 10) })?.Minutes == 5);
        var d = new Dictionary<string, DateTime>(); AppRules.Snooze(d, fig, now);
        Check("app rule: Snooze records an hour from now", d[fig.Id] == now.AddMinutes(AppRules.SnoozeMinutes) && Eval(Run("figma", 30), new() { fig }, snooze: d) == null);

        var rt = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(new AppSettings { AppRules = { new AppRule { App = "figma", Minutes = 15, ProjectId = "p1" } } }))!;
        Check("app rule: rules are kept in the settings file", rt.AppRules.Count == 1 && rt.AppRules[0].App == "figma" && rt.AppRules[0].Minutes == 15);
        Check("app rule: an older settings file has no rules", System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!.AppRules.Count == 0);
        Check("app rule: the setting text tells people it needs activity tracking", AppRules.NeedsTrackingNote.Contains("Track which app"));

        // every string the last features show must have a real translation (not the English key) in Spanish and German
        var keys = new[]
        {
            AppRules.NeedsTrackingNote, "App rules", "{0} for {1} min: offer {2}", "(project removed)", "Remove rule", "Rule removed", "e.g. figma",
            "APP (PROCESS NAME)", "TITLE CONTAINS", "MINUTES IN FRONT", "OFFER THIS PROJECT", "Add rule", "No rules yet.",
            "Enter an app name and pick a project.", "Minutes should be between 1 and 480.", "You've had {0} open for {1} minutes. Start the timer on {2}?",
            "Apply late fees automatically", "Adds the late fee set below once to each unpaid invoice after its grace period. Undo is offered each time.",
            "Set a late fee % below to turn this on.", "Late fees added to {0} invoices", "Late fee removed",
            "Export line items", "CSV file", "Export e-invoice (UBL XML)", "E-invoice XML saved", "DEPOSIT REQUESTED (OPTIONAL)", "Deposit due now", "Balance after deposit"
        };
        foreach (var lang in new[] { "es", "de" })
        {
            var untranslated = keys.Where(k => Loc.For(lang, k) == k).ToList();
            Check($"translations ({lang}): every string added for CSV, deposits, late fees, e-invoice and app rules is translated", untranslated.Count == 0, string.Join(" | ", untranslated));
        }
        Check("translations: the app-rules note is looked up by its exact constant text", Loc.For("de", AppRules.NeedsTrackingNote).Contains("Regeln"));
    }
}
