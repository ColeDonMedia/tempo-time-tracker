using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Tempo;

/// <summary>App-wide workspace, safe persistence, timer logic and timezone-aware date maths.</summary>
public static class State
{
    public static readonly string Dir =
        Environment.GetEnvironmentVariable("TEMPO_DATA_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TempoStudio");
    public static string DataPath => Path.Combine(Dir, "tempo-data.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static Workspace Data { get; set; } = new();
    public static string? LoadNotice;
    public static event Action? Changed;
    public static event Action<string, bool>? ToastRequested;

    public static event Action<string, string, Action>? ToastActionRequested;

    public static void Toast(string message, bool error = false) => ToastRequested?.Invoke(Loc.T(message), error);

    /// <summary>Toast with an Undo button that brings the deleted item back.</summary>
    public static void ToastUndo(string message, TrashItem item) =>
        ToastActionRequested?.Invoke(Loc.T(message), Loc.T("Undo"), () => { if (TrashBin.Restore(item)) Toast("Restored"); });

    /// <summary>Toast with a button that runs <paramref name="action"/> (for an Undo that is not a trash restore).</summary>
    public static void ToastAction(string message, string label, Action action) => ToastActionRequested?.Invoke(Loc.T(message), Loc.T(label), action);

    public static Client? ClientOf(Project? p) => p == null ? null : Data.Clients.FirstOrDefault(c => c.Id == p.ClientId);
    public static string ClientName(Project? p) => ClientOf(p)?.Name ?? p?.Client ?? "";

    // ---------- persistence ----------
    public static void Load()
    {
        Directory.CreateDirectory(Dir);
        if (File.Exists(DataPath))
        {
            try
            {
                Data = Read(DataPath);
                var v1 = Path.Combine(Dir, "tempo-data.v1-backup.json");   // one-time safety copy of the original app's file
                if (!File.Exists(v1)) File.Copy(DataPath, v1);
            }
            catch
            {
                var bad = Path.Combine(Dir, $"tempo-data.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                try { File.Copy(DataPath, bad, true); } catch { }
                var bak = DataPath + ".bak";
                try { Data = Read(bak); LoadNotice = "Your data file was damaged, so Tempo restored the last good backup."; }
                catch { Data = new Workspace(); LoadNotice = "Your data file was damaged. A copy was kept next to it as tempo-data.corrupt-*.json."; }
            }
        }
        Normalize();
    }

    static Workspace Read(string path) =>
        JsonSerializer.Deserialize<Workspace>(File.ReadAllText(path), Json) ?? throw new InvalidDataException("empty");

    /// <summary>Older or hand-edited files (and sync peers) can carry explicit nulls: every string added since v1 reads as "" so nothing downstream throws.</summary>
    public static void NormalizeRecord(object? o)
    {
        switch (o)
        {
            case Project p: p.JobSiteAddress ??= ""; p.JobStatus ??= ""; p.Notes ??= ""; break;
            case Client c: c.Phone ??= ""; c.ContactName ??= ""; c.EmailSetBy ??= ""; break;
            case Invoice i:
                i.JobSiteAddress ??= ""; i.CreatedBy ??= "";
                i.Lines ??= new(); i.Timesheet ??= new(); i.Payments ??= new();
                foreach (var l in i.Lines) l.Unit ??= "";
                foreach (var l in i.Timesheet) l.Unit ??= "";
                foreach (var p in i.Payments) { p.Method ??= ""; p.Note ??= ""; p.Source ??= ""; p.Reference ??= ""; }
                break;
        }
    }

    public static void Normalize()
    {
        Data.Projects ??= new(); Data.Sessions ??= new(); Data.Invoices ??= new();
        Data.Settings ??= new(); Data.Billing ??= new(); Data.Timer ??= new();
        Data.Clients ??= new(); Data.Expenses ??= new(); Data.Trash ??= new(); Data.Recurring ??= new(); Data.SenderClaims ??= new();
        foreach (var s in Data.Sessions) s.Tags ??= new();
        foreach (var p in Data.Projects) { p.Milestones ??= new(); p.Notes ??= ""; }
        foreach (var p in Data.Projects) NormalizeRecord(p);
        foreach (var c in Data.Clients) NormalizeRecord(c);
        foreach (var i in Data.Invoices) NormalizeRecord(i);
        if (string.IsNullOrWhiteSpace(Data.Settings.TimeZoneId)) Data.Settings.TimeZoneId = TimeZoneInfo.Local.Id;

        // Older data keeps the client as text on each project; turn those into real client records (merged by name).
        foreach (var p in Data.Projects)
        {
            if (!string.IsNullOrEmpty(p.ClientId) && Data.Clients.Any(c => c.Id == p.ClientId)) continue;
            var name = (p.Client ?? "").Trim();
            if (name.Length == 0) continue;
            var c = Data.Clients.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (c == null) { c = new Client { Name = name, Email = p.ClientEmail ?? "", Address = p.ClientAddress ?? "" }; Data.Clients.Add(c); }
            else
            {
                if (c.Email.Length == 0) c.Email = p.ClientEmail ?? "";
                if (c.Address.Length == 0) c.Address = p.ClientAddress ?? "";
            }
            p.ClientId = c.Id;
        }
        if (string.IsNullOrWhiteSpace(Data.InvoiceNumber) || Data.Invoices.Any(i => i.Number == Data.InvoiceNumber))
            Data.InvoiceNumber = NextInvoiceNumber();
    }

    public static string NextInvoiceNumber()
    {
        var n = Math.Max(1, Data.InvoiceCounter);
        string Make(int i) => $"INV-{DateTime.Now.Year}-{i:000}";
        while (Data.Invoices.Any(i => i.Number == Make(n))) n++;
        return Make(n);
    }

    /// <summary>Atomic write: temp file, then replace, keeping the previous version as .bak.</summary>
    public static bool Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = DataPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Json));
            if (File.Exists(DataPath)) File.Replace(tmp, DataPath, DataPath + ".bak");
            else File.Move(tmp, DataPath);
            return true;
        }
        catch (Exception ex)
        {
            Toast(Loc.T("Tempo could not save your data: ") + ex.Message, true);
            return false;
        }
    }

    public static void Notify() { Save(); Changed?.Invoke(); }

    // ---------- lookups ----------
    public static Project? Proj(string? id) => Data.Projects.FirstOrDefault(p => p.Id == id);
    public static decimal Earned(Session s) => Math.Round(s.DurationMilliseconds / 3600000m * s.HourlyRate, 2);
    /// <summary>What a session is worth on an invoice: zero when it is marked non-billable.</summary>
    public static decimal Billed(Session s) => s.Billable ? Earned(s) : 0m;
    public static IEnumerable<Project> ActiveProjects => Data.Projects.Where(p => !p.Archived);

    // ---------- timezone ----------
    static TimeZoneInfo? _tz;
    public static TimeZoneInfo Tz
    {
        get
        {
            var id = Data.Settings.TimeZoneId;
            if (_tz == null || _tz.Id != id)
            {
                try { _tz = TimeZoneInfo.FindSystemTimeZoneById(id); } catch { _tz = TimeZoneInfo.Local; }
            }
            return _tz;
        }
    }
    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Tz);
    public static DateTime ToUtc(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (Tz.IsInvalidTime(local)) local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, Tz);
    }
    public static DateTime NowLocal => ToLocal(DateTime.UtcNow);
    public static DateTime TodayLocal => NowLocal.Date;
    public static DateTime WeekStart(DateTime localDate)
    {
        int first = Data.Settings.WeekStart switch { "Sunday" => 0, "Saturday" => 6, _ => 1 };
        return localDate.Date.AddDays(-(((int)localDate.DayOfWeek - first + 7) % 7));
    }
    public static string OffsetText(DateTime utc)
    {
        var o = Tz.GetUtcOffset(utc);
        return (o < TimeSpan.Zero ? "-" : "+") + o.ToString(@"hh\:mm");
    }

    // ---------- timer ----------
    // Each run (Start/Resume until Pause/Stop) is written as its own time entry while it runs, so entries, projects
    // and clients show tracked time without stopping, and time after a resume lands on the day it was worked.
    public static bool Running => Data.Timer.RunSinceUtc != null;
    public static bool HasTimer => Running || Data.Timer.AccumulatedMilliseconds > 0;
    public static long ElapsedMs
    {
        get
        {
            var t = Data.Timer;
            var ms = t.AccumulatedMilliseconds;
            if (t.RunSinceUtc is DateTime r) ms += (long)(DateTime.UtcNow - r).TotalMilliseconds;
            return Math.Max(0, ms);
        }
    }

    static Session? LiveSession => Data.Timer.LiveSessionId is string id ? Data.Sessions.FirstOrDefault(s => s.Id == id) : null;

    static DateTime lastCheckpointSave;

    /// <summary>Writes the running stretch into its time entry, splitting it at each local midnight. Saves at most every 30 s.</summary>
    public static void Checkpoint(DateTime nowUtc)
    {
        if (Data.Timer.RunSinceUtc is not DateTime r || nowUtc < r) return;
        bool split = false;
        for (var midnight = ToUtc(ToLocal(r).Date.AddDays(1)); midnight <= nowUtc; midnight = ToUtc(ToLocal(midnight).Date.AddDays(1)))
        {
            CloseRun(midnight);
            Data.Timer.RunSinceUtc = midnight;
            split = true;
        }
        WriteRun(nowUtc);
        if (split || (nowUtc - lastCheckpointSave).TotalSeconds >= 30) { lastCheckpointSave = nowUtc; Save(); }
    }

    /// <summary>Puts the run from RunSinceUtc to <paramref name="endUtc"/> into the live entry, creating it once it is a second long.</summary>
    static Session? WriteRun(DateTime endUtc)
    {
        var t = Data.Timer;
        if (t.RunSinceUtc is not DateTime start) return null;
        var live = LiveSession;
        if (t.LiveSessionId != null && (live == null || live.InvoiceId != null))
        {
            // The entry was deleted or invoiced meanwhile: leave it alone and carry on in a new entry from now.
            if (live != null) { t.AccumulatedMilliseconds += live.DurationMilliseconds; t.SavedMilliseconds += live.DurationMilliseconds; }
            t.RunSinceUtc = start = live?.EndedAtUtc ?? endUtc;
            t.LiveSessionId = null; live = null;
        }
        var ms = Math.Max(0, (long)(endUtc - start).TotalMilliseconds);
        if (live == null)
        {
            var project = Proj(t.ProjectId);
            if (project == null || ms < 1000) return null;
            live = new Session
            {
                ProjectId = project.Id, Task = t.Task.Trim(), StartedAtUtc = start,
                HourlyRate = project.HourlyRate, Billable = project.Billable, Source = "timer", Member = Data.Settings.MemberName,
            };
            Data.Sessions.Add(live);
            t.LiveSessionId = live.Id;
        }
        else if (ms < 1000)
        {
            Data.Sessions.Remove(live);      // the timer's own open entry, cut back to nothing (idle removal)
            t.LiveSessionId = null;
            return null;
        }
        live.EndedAtUtc = endUtc;
        live.DurationMilliseconds = ms;
        return live;
    }

    /// <summary>Ends the current run at <paramref name="endUtc"/>: its entry is final and its time joins the timer total.</summary>
    static Session? CloseRun(DateTime endUtc)
    {
        var t = Data.Timer;
        if (t.RunSinceUtc is null) return null;
        var s = WriteRun(endUtc);
        if (s != null)
        {
            if (t.Task.Trim().Length > 0) s.Task = t.Task.Trim();
            t.SavedMilliseconds += s.DurationMilliseconds;
        }
        t.AccumulatedMilliseconds += Math.Max(0, (long)(endUtc - t.RunSinceUtc.Value).TotalMilliseconds);
        t.RunSinceUtc = null;
        t.LiveSessionId = null;
        return s;
    }

    public static void StartTimer(string projectId, string task) => StartTimer(projectId, task, DateTime.UtcNow);
    public static void StartTimer(string projectId, string task, DateTime nowUtc)
    {
        var t = Data.Timer;
        if (Running) CloseRun(nowUtc);
        if (!HasTimer) { t.StartedAtUtc = nowUtc; t.SavedMilliseconds = 0; }
        t.ProjectId = projectId;
        t.Task = task;
        t.RunSinceUtc = nowUtc;
        t.LiveSessionId = null;
        Notify();
    }

    /// <summary>"I started 20 minutes ago": start the timer with that time already counted.</summary>
    public static void StartTimerAgo(string projectId, string task, int minutesAgo)
    {
        if (HasTimer) StopTimer();
        var now = DateTime.UtcNow;
        minutesAgo = Math.Clamp(minutesAgo, 0, 24 * 60);
        Data.Timer = new TimerSnapshot
        {
            ProjectId = projectId, Task = task, StartedAtUtc = now.AddMinutes(-minutesAgo), RunSinceUtc = now.AddMinutes(-minutesAgo),
        };
        Checkpoint(now);
        Notify();
    }

    public static void PauseTimer() => PauseTimer(DateTime.UtcNow);
    public static void PauseTimer(DateTime nowUtc)
    {
        if (Running) { Checkpoint(nowUtc); CloseRun(nowUtc); }
        Notify();
    }

    /// <summary>Drop time the user was away. Optionally stop and save the timer at the moment they left.</summary>
    public static void RemoveIdle(DateTime idleSinceUtc, bool stop) => RemoveIdle(idleSinceUtc, stop, DateTime.UtcNow);
    public static void RemoveIdle(DateTime idleSinceUtc, bool stop, DateTime nowUtc)
    {
        if (Data.Timer.RunSinceUtc is DateTime r)
        {
            CloseRun(idleSinceUtc > r ? idleSinceUtc : r);
            if (!stop) Data.Timer.RunSinceUtc = nowUtc;
        }
        if (stop) StopTimer(nowUtc); else Notify();
    }

    /// <summary>Throws away the run in progress. Runs already paused stay saved as time entries.</summary>
    public static void DiscardTimer()
    {
        if (LiveSession is Session live) Data.Sessions.Remove(live);
        Data.Timer = new TimerSnapshot { ProjectId = Data.Timer.ProjectId };
        Notify();
    }

    public static Session? StopTimer() => StopTimer(DateTime.UtcNow);
    public static Session? StopTimer(DateTime nowUtc)
    {
        var t = Data.Timer;
        var project = Proj(t.ProjectId);
        Session? saved = null;
        if (Running) { Checkpoint(nowUtc); saved = CloseRun(nowUtc); }
        // Time counted before entries were written while running (older data): save it the old way, as one entry.
        var ms = t.AccumulatedMilliseconds - t.SavedMilliseconds;
        if (project != null && ms >= 1000)
        {
            var start = t.StartedAtUtc ?? nowUtc.AddMilliseconds(-ms);
            var old = new Session
            {
                ProjectId = project.Id,
                Task = t.Task.Trim(),
                StartedAtUtc = start,
                EndedAtUtc = start.AddMilliseconds(ms),
                DurationMilliseconds = ms,
                HourlyRate = project.HourlyRate,
                Billable = project.Billable,
                Source = "timer",
                Member = Data.Settings.MemberName
            };
            Data.Sessions.Add(old);
            saved ??= old;
        }
        Data.Timer = new TimerSnapshot { ProjectId = t.ProjectId };
        Notify();
        if (saved != null) Budget.Check(project);
        return saved;
    }

    /// <summary>Move the timer to another project: saves the time so far to the old one and keeps running if it was.</summary>
    public static void SwitchProject(Project p)
    {
        var t = Data.Timer;
        if (t.ProjectId == p.Id) return;
        bool wasRunning = Running;
        if (HasTimer)
        {
            var ms = ElapsedMs; var old = Proj(t.ProjectId);
            if (StopTimer() != null) Toast(Loc.F("Saved {0} to {1}", Fmt.Hm(ms), old?.Name));
        }
        Data.Timer.ProjectId = p.Id; Data.Timer.Task = "";
        if (wasRunning) { StartTimer(p.Id, ""); Toast(Loc.F("Now tracking {0}", p.Name)); }
        else Notify();
    }

    // ---------- aggregates ----------
    public static long DayMs(DateTime localDay)
    {
        long ms = Data.Sessions.Where(s => ToLocal(s.StartedAtUtc).Date == localDay.Date).Sum(s => s.DurationMilliseconds);
        foreach (var (day, part) in UnsavedParts()) if (day == localDay.Date) ms += part;
        return ms;
    }
    public static long WeekMs(DateTime localDay)
    {
        var ws = WeekStart(localDay);
        return Enumerable.Range(0, 7).Sum(i => DayMs(ws.AddDays(i)));
    }
    public static decimal WeekEarned(DateTime localDay)
    {
        var ws = WeekStart(localDay); var we = ws.AddDays(7);
        var sum = Data.Sessions.Where(s => { var d = ToLocal(s.StartedAtUtc).Date; return d >= ws && d < we; }).Sum(Billed);
        if (Proj(Data.Timer.ProjectId) is Project { Billable: true } p)
            foreach (var (day, part) in UnsavedParts()) if (day >= ws && day < we) sum += Math.Round(part / 3600000m * p.HourlyRate, 2);
        return sum;
    }

    /// <summary>Timer time not in any entry yet, by local day: an older paused timer's total on its start day,
    /// and the running moments since the last checkpoint on today.</summary>
    static IEnumerable<(DateTime Day, long Ms)> UnsavedParts()
    {
        var t = Data.Timer;
        var old = t.AccumulatedMilliseconds - t.SavedMilliseconds;
        if (old > 0 && t.StartedAtUtc is DateTime st) yield return (ToLocal(st).Date, old);
        if (t.RunSinceUtc is DateTime r)
        {
            var now = DateTime.UtcNow;
            var running = (long)(now - r).TotalMilliseconds - (LiveSession?.DurationMilliseconds ?? 0);
            if (running > 0) yield return (ToLocal(now).Date, running);
        }
    }
    public static decimal Unbilled => Data.Sessions.Where(s => s.InvoiceId == null && s.Billable).Sum(Earned);
    public static decimal UnbilledFor(string projectId) => Data.Sessions.Where(s => s.InvoiceId == null && s.Billable && s.ProjectId == projectId).Sum(Earned);
}

public static class Fmt
{
    static readonly Dictionary<string, (string Sym, int Dec)> Cur = new()
    {
        ["USD"] = ("$", 2), ["EUR"] = ("€", 2), ["GBP"] = ("£", 2), ["CAD"] = ("CA$", 2), ["AUD"] = ("A$", 2),
        ["NZD"] = ("NZ$", 2), ["JPY"] = ("¥", 0), ["INR"] = ("₹", 2), ["CHF"] = ("CHF ", 2), ["SEK"] = ("kr ", 2),
        ["MXN"] = ("MX$", 2), ["BRL"] = ("R$", 2), ["SGD"] = ("S$", 2), ["ZAR"] = ("R ", 2),
    };
    public static IEnumerable<string> Currencies => Cur.Keys;
    /// <summary>Decimal places the currency uses (0 for JPY, 2 for everything Tempo knows or doesn't).</summary>
    public static int Decimals(string? code) => code != null && Cur.TryGetValue(code, out var c) ? c.Dec : 2;
    public static bool UsLetter(string code) => code is "USD" or "CAD" or "MXN";

    public static string Money(decimal v, string? code = null)
    {
        code ??= State.Data.Settings.CurrencyCode;
        var (sym, dec) = Cur.TryGetValue(code, out var c) ? c : (code + " ", 2);
        return (v < 0 ? "-" : "") + sym + Math.Abs(v).ToString("N" + dec, CultureInfo.InvariantCulture);
    }
    public static string Hm(long ms)
    {
        var m = (long)Math.Round(ms / 60000.0);
        return $"{m / 60}h {m % 60:00}m";
    }
    /// <summary>Live clock for the mini timer: whole hours and minutes, counted down (59 s is still 0h 00m).</summary>
    public static string ClockHm(long ms) { var m = Math.Max(0, ms) / 60000; return $"{m / 60}h {m % 60:00}m"; }
    public static string Clock(long ms) { var s = ms / 1000; return $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}"; }
    public static string Time(DateTime local) =>
        local.ToString(State.Data.Settings.Use24Hour ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);
    public static string Date(DateTime d, string? lang = null) => d.ToString(Loc.DatePattern(lang), Loc.Culture(lang));
    public static string DayHeading(DateTime d)
    {
        var t = State.TodayLocal;
        if (d.Date == t) return Loc.T("Today");
        if (d.Date == t.AddDays(-1)) return Loc.T("Yesterday");
        return d.ToString(d.Year == t.Year ? "dddd, MMM d" : "dddd, MMM d, yyyy", CultureInfo.CurrentCulture);
    }
    public static string Dec(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
