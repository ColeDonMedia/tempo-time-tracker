using System.IO;
using System.Text.Json;

namespace Tempo;

/// <summary>
/// Per-device reminder bookkeeping: when a notice was last shown and which steps were snoozed. It lives in State.Dir
/// (reminders.local.json, never synced) keyed by invoice id, so a background check never edits a synced invoice.
/// </summary>
public sealed class ReminderLocal
{
    public const string FileName = "reminders.local.json";

    public sealed class Entry { public DateTime? NoticedUtc { get; set; } public DateTime? SnoozedUtc { get; set; } }
    public Dictionary<string, Entry> Items { get; set; } = new();

    Entry Get(string id) { if (!Items.TryGetValue(id, out var e)) Items[id] = e = new Entry(); return e; }
    public DateTime? SnoozedUtc(string invoiceId) => Items.TryGetValue(invoiceId, out var e) ? e.SnoozedUtc : null;
    public DateTime? NoticedUtc(string invoiceId) => Items.TryGetValue(invoiceId, out var e) ? e.NoticedUtc : null;
    public void Snooze(string invoiceId, DateTime nowUtc) => Get(invoiceId).SnoozedUtc = nowUtc;
    public void MarkNoticed(string invoiceId, DateTime nowUtc) => Get(invoiceId).NoticedUtc = nowUtc;

    static DateTime Day(DateTime utc, TimeZoneInfo tz) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz).Date;

    /// <summary>At most one notice per invoice per local day on this device.</summary>
    public bool NoticeAllowed(string invoiceId, DateTime nowUtc, TimeZoneInfo tz) =>
        NoticedUtc(invoiceId) is not DateTime n || Day(n, tz) < Day(nowUtc, tz);

    public void Prune(IEnumerable<string> keepIds)
    {
        var keep = new HashSet<string>(keepIds);
        foreach (var k in Items.Keys.Where(k => !keep.Contains(k)).ToList()) Items.Remove(k);
    }

    static ReminderLocal? current; static string? currentDir;

    /// <summary>This device's store for the open data folder, loaded on first use.</summary>
    public static ReminderLocal Current
    {
        get { if (current == null || currentDir != State.Dir) { current = Load(State.Dir); currentDir = State.Dir; } return current; }
    }

    /// <summary>Saves the shared store; it is only a nudge log, so a failed write is ignored.</summary>
    public static void SaveCurrent() { try { current?.Save(State.Dir); } catch { } }

    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    /// <summary>Reads the file; a missing or damaged file is simply empty (it is only a nudge log).</summary>
    public static ReminderLocal Load(string dir)
    {
        try
        {
            var path = Path.Combine(dir, FileName);
            if (!File.Exists(path)) return new();
            return JsonSerializer.Deserialize<ReminderLocal>(File.ReadAllText(path), Opt) ?? new();
        }
        catch { return new(); }
    }

    /// <summary>Atomic write (temp file, then replace), like State.Save.</summary>
    public void Save(string dir)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName); var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opt));
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }
}
