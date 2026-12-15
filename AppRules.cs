namespace Tempo;

/// <summary>One passive-tracking rule: when this app (and optionally a window title) has been in front for Minutes with no timer running, offer to start the timer on the project.</summary>
public class AppRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string App { get; set; } = "";             // process name, e.g. "figma" or "Figma.exe"
    public string TitleContains { get; set; } = "";   // optional, needs "Include window titles"
    public int Minutes { get; set; } = 10;
    public string ProjectId { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Rules that turn the opt-in activity samples into an offer ("Start the timer on Project P?"). Pure: it only reads the samples it is given.
/// Tempo never starts a timer from a rule; it asks, and a rule that was offered is snoozed so it does not nag.
/// </summary>
public static class AppRules
{
    public const int SnoozeMinutes = 60;
    public const string NeedsTrackingNote = "App rules only work while \"Track which app I'm using, to suggest entries I forgot\" is on. Tempo only offers to start the timer: it never starts one by itself.";

    static string Norm(string app) { app = app.Trim(); return app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app; }

    /// <summary>The app name matches exactly (any case, with or without .exe); a title rule needs the title to contain the text.</summary>
    public static bool Matches(AppRule r, ActivitySample s) =>
        r.App.Trim().Length > 0 && string.Equals(Norm(r.App), Norm(s.App), StringComparison.OrdinalIgnoreCase)
        && (r.TitleContains.Trim().Length == 0 || (s.Title ?? "").Contains(r.TitleContains.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The first rule whose app has been in front, without a break, for at least its minutes, up to now. A hole in the samples (idle or Tempo in front)
    /// or another app ends the run. Null when tracking is off, a timer is running, or the rule is disabled, snoozed or points at a missing project.
    /// </summary>
    public static AppRule? Evaluate(IReadOnlyList<ActivitySample> samples, IReadOnlyList<AppRule> rules, bool trackActivity, bool timerRunning,
        DateTime nowUtc, TimeSpan every, IReadOnlyDictionary<string, DateTime> snoozedUntil, Func<string, bool> projectExists)
    {
        if (!trackActivity || timerRunning || rules.Count == 0) return null;
        var s = samples.Where(x => x.Utc <= nowUtc).OrderBy(x => x.Utc).ToList();
        if (s.Count == 0) return null;
        var newest = s[^1];
        var maxGap = every + every;
        if (nowUtc - newest.Utc > maxGap) return null;       // the app is no longer in front
        foreach (var r in rules)
        {
            if (!r.Enabled || !projectExists(r.ProjectId) || !Matches(r, newest)) continue;
            if (snoozedUntil.TryGetValue(r.Id, out var until) && until > nowUtc) continue;
            int i = s.Count - 1;
            while (i > 0 && Matches(r, s[i - 1]) && s[i].Utc - s[i - 1].Utc <= maxGap) i--;
            if ((newest.Utc - s[i].Utc + every).TotalMinutes >= Math.Max(0, r.Minutes)) return r;
        }
        return null;
    }

    /// <summary>After an offer: do not offer this rule again for an hour.</summary>
    public static void Snooze(IDictionary<string, DateTime> snoozed, AppRule r, DateTime nowUtc) => snoozed[r.Id] = nowUtc.AddMinutes(SnoozeMinutes);
}
