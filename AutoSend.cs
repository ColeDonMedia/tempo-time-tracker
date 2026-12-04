using System.IO;
using System.Net;
using System.Net.Mail;
using System.Text.Json;

namespace Tempo;

// Unattended payment-reminder emails over SMTP. UI-free so every rule is testable with an injected clock and a fake transport.
// Off by default; the MAPI "compose and press send" flow stays the default. See docs/README "Automatic reminder emails".

public enum SendOutcome { Accepted, AuthFailed, ConfigError, Transient, RecipientRejected, Uncertain }
public sealed record SendResult(SendOutcome Outcome, string Detail = "");

/// <summary>A message ready for the wire. The addresses are real MailAddress objects built only from validated input.</summary>
public sealed class OutgoingMail
{
    public MailAddress From { get; init; } = null!;
    public MailAddress To { get; init; } = null!;
    public string Subject { get; init; } = "";
    public string Body { get; init; } = "";
    public string? AttachmentName { get; init; }
    public byte[]? Attachment { get; init; }
}

public interface IMailTransport { SendResult Send(SmtpConfig cfg, string password, OutgoingMail mail); }

public sealed record SmtpConfig(string Host, int Port, string Security, string User, string FromAddress, string FromName)
{
    public static SmtpConfig From(AppSettings s) => new(s.SmtpHost, s.SmtpPort, s.SmtpSecurity, s.SmtpUser, s.SmtpFromAddress, s.SmtpFromName);
    /// <summary>English reason the settings cannot be used, or null when they can.</summary>
    public string? Validate()
    {
        var host = (Host ?? "").Trim();
        if (host.Length == 0) return "Enter the SMTP server name.";
        if (host.Length > 253 || host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return "The SMTP server name is not valid.";
        if (Port < 1 || Port > 65535) return "The SMTP port must be between 1 and 65535.";
        if (Port == 465) return "Port 465 uses implicit TLS, which this build cannot do. Use port 587 with STARTTLS.";
        if (!string.Equals(Security, "StartTls", StringComparison.OrdinalIgnoreCase)) return "Only STARTTLS is supported. Tempo never sends a password without encryption.";
        if ((User ?? "").Any(char.IsControl)) return "The user name is not valid.";
        if (MailSafe.TryAddress(FromAddress) == null) return "Enter a valid from address.";
        return null;
    }
}

public static class MailSafe
{
    /// <summary>Text for a mail header: control characters (CR, LF, tab...) are removed so nothing can start a new header line, then trimmed and capped.</summary>
    public static string Header(string? s, int max = 200)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var clean = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > max ? clean[..max].TrimEnd() : clean;
    }

    const string Forbidden = " ,;<>\"()[]\\:";

    /// <summary>A MailAddress built only from a plain user@host.tld that passed every check; anything fancy (lists, display forms, line breaks) is refused.</summary>
    public static MailAddress? TryAddress(string? raw, string? displayName = null)
    {
        if ((raw ?? "").Any(char.IsControl)) return null;   // a line break anywhere, even at the end, is a sign of header injection
        var a = (raw ?? "").Trim();
        if (a.Length == 0 || a.Length > 254 || a.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || Forbidden.Contains(c) || c > 126)) return null;
        var at = a.IndexOf('@');
        if (at <= 0 || at != a.LastIndexOf('@') || at == a.Length - 1) return null;
        var domain = a[(at + 1)..];
        if (!domain.Contains('.') || domain.StartsWith('.') || domain.EndsWith('.') || domain.Contains("..") || domain.StartsWith('-')) return null;
        try
        {
            var name = Header(displayName, 100);
            return name.Length == 0 ? new MailAddress(a) : new MailAddress(a, name, System.Text.Encoding.UTF8);
        }
        catch { return null; }
    }
}

public static class SmtpErrors
{
    public const string LoginRefused = "The server did not accept the user name or password.";

    /// <summary>Removes the password and every Base64 form a server might echo back: the password itself, and the PLAIN login blob (with and without padding).</summary>
    public static string Scrub(string text, string user, string pw)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(pw)) return text ?? "";
        string B(string v) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(v));
        var forms = new List<string> { B("\0" + user + "\0" + pw), B(user + "\0" + pw), B(pw), pw };
        foreach (var f in forms.ToList()) { var t = f.TrimEnd('='); if (t.Length > 0 && t != f) forms.Add(t); }
        foreach (var f in forms.Where(f => f.Length > 0).OrderByDescending(f => f.Length)) text = text.Replace(f, "***");
        return text;
    }

    static IEnumerable<Exception> Chain(Exception? e) { for (int i = 0; e != null && i < 6; i++, e = e.InnerException) yield return e; }

    /// <summary>Maps what SmtpClient reports onto what Tempo should do about it. Anything it cannot place is Uncertain (never resent automatically).</summary>
    public static SendResult Classify(SmtpStatusCode code, string message, Exception? inner = null)
    {
        var m = (message ?? "").Trim();
        SendResult R(SendOutcome o) => new(o, o == SendOutcome.AuthFailed ? LoginRefused : m);   // a login failure never carries the server's words
        var low = m.ToLowerInvariant();
        // 5.7.x is a policy refusal (relay denied, blocked, sender not allowed): the settings are wrong, so stop; only the login codes are a bad password
        if (System.Text.RegularExpressions.Regex.Match(low, @"\b5\.7\.(\d+)") is { Success: true } pm && pm.Groups[1].Value is not ("8" or "139"))
            return R(low.Contains("authenticat") ? SendOutcome.AuthFailed : SendOutcome.ConfigError);
        switch (code)
        {
            case SmtpStatusCode.ClientNotPermitted: case SmtpStatusCode.MustIssueStartTlsFirst: return R(SendOutcome.AuthFailed);
            case SmtpStatusCode.MailboxUnavailable: case SmtpStatusCode.UserNotLocalTryAlternatePath: case SmtpStatusCode.ExceededStorageAllocation:
            case SmtpStatusCode.MailboxNameNotAllowed: case SmtpStatusCode.TransactionFailed: return R(SendOutcome.RecipientRejected);
            case SmtpStatusCode.ServiceNotAvailable: case SmtpStatusCode.MailboxBusy: case SmtpStatusCode.LocalErrorInProcessing: case SmtpStatusCode.InsufficientStorage: return R(SendOutcome.Transient);
            case SmtpStatusCode.CommandUnrecognized: case SmtpStatusCode.SyntaxError: case SmtpStatusCode.CommandNotImplemented:
            case SmtpStatusCode.BadCommandSequence: case SmtpStatusCode.CommandParameterNotImplemented: return R(SendOutcome.ConfigError);
        }
        if (low.Contains("authenticat") || low.Contains("535") || low.Contains("5.7.8") || low.Contains("5.7.139")) return R(SendOutcome.AuthFailed);
        if (low.Contains("secure connection") || low.Contains("starttls") || low.Contains("certificate") || Chain(inner).Any(x => x is System.Security.Authentication.AuthenticationException)) return R(SendOutcome.ConfigError);
        foreach (var x in Chain(inner))
            if (x is System.Net.Sockets.SocketException se && se.SocketErrorCode is System.Net.Sockets.SocketError.ConnectionRefused or System.Net.Sockets.SocketError.HostNotFound
                or System.Net.Sockets.SocketError.NetworkUnreachable or System.Net.Sockets.SocketError.HostUnreachable or System.Net.Sockets.SocketError.TryAgain or System.Net.Sockets.SocketError.NetworkDown)
                return R(SendOutcome.Transient);
        return R(SendOutcome.Uncertain);
    }
}

public sealed class SmtpTransport : IMailTransport
{
    public SendResult Send(SmtpConfig cfg, string password, OutgoingMail mail)
    {
        var bad = cfg.Validate();
        if (bad != null) return new(SendOutcome.ConfigError, bad);
        if (!string.IsNullOrEmpty(cfg.User) && string.IsNullOrEmpty(password)) return new(SendOutcome.ConfigError, "No SMTP password is saved.");
        try
        {
            using var msg = new MailMessage { From = mail.From, Subject = mail.Subject, Body = mail.Body, SubjectEncoding = System.Text.Encoding.UTF8, BodyEncoding = System.Text.Encoding.UTF8, IsBodyHtml = false };
            msg.To.Add(mail.To);
            using var ms = mail.Attachment != null ? new MemoryStream(mail.Attachment, false) : null;
            if (ms != null) msg.Attachments.Add(new Attachment(ms, string.IsNullOrEmpty(mail.AttachmentName) ? "invoice.pdf" : mail.AttachmentName, "application/pdf"));
            using var c = new SmtpClient(cfg.Host.Trim(), cfg.Port) { EnableSsl = true, DeliveryMethod = SmtpDeliveryMethod.Network, Timeout = 30000, UseDefaultCredentials = false };
            if (!string.IsNullOrEmpty(cfg.User)) c.Credentials = new NetworkCredential(cfg.User, password);   // only ever used after STARTTLS (EnableSsl)
            c.Send(msg);
            return new(SendOutcome.Accepted);
        }
        catch (SmtpException ex) { return Redact(SmtpErrors.Classify(ex.StatusCode, ex.Message, ex.InnerException), cfg.User, password); }
        catch (Exception ex) { return Redact(SmtpErrors.Classify(SmtpStatusCode.GeneralFailure, ex.Message, ex), cfg.User, password); }
    }

    static SendResult Redact(SendResult r, string user, string pw) => r with { Detail = SmtpErrors.Scrub(r.Detail, user, pw) };
}

public enum SkipReason
{
    None, Off, WrongDevice, BadConfig, NotApproved, Backoff, NotWorkday, OutsideHours, DailyCap,
    PaymentsStale, NotDue, NotInvoice, Paid, Void, NotSent, SquareHandles, ClientOptOut, NoAddress, BadAddress, AssistantAddress, NeedsAttention,
}

public enum SendState { Sending, Accepted, Done, Uncertain, Rejected, Confirm }
public enum SenderState { None, Mine, Other }

/// <summary>This device's automatic-send state (autosend.local.json in the data folder, never synced, never pruned with invoices).</summary>
public sealed class AutoSendLocal
{
    public const string FileName = "autosend.local.json";
    public const string LogName = "autosend.log";
    public sealed class Entry
    {
        public string Key { get; set; } = ""; public string InvoiceId { get; set; } = ""; public string Number { get; set; } = "";
        public int Step { get; set; } public SendState State { get; set; } public DateTime Utc { get; set; }
        public string To { get; set; } = ""; public string Detail { get; set; } = "";
    }
    public List<Entry> Entries { get; set; } = new();
    public int Failures { get; set; }
    public DateTime? NextTryUtc { get; set; }
    public DateTime? LastSentUtc { get; set; }
    public string LastError { get; set; } = "";
    public DateTime? AuthFailedUtc { get; set; }
    public int ConsecutiveRejects { get; set; }
    /// <summary>The recipient and pay link the user last saw or confirmed for each invoice (invoice id to fingerprint). A change that arrives by sync waits for the user.</summary>
    public Dictionary<string, string> Prints { get; set; } = new();

    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>A missing or damaged file is empty. (Losing it only loses the duplicate guard for steps still in flight, which the synced invoice also covers.)</summary>
    public static AutoSendLocal Load(string dir)
    {
        try
        {
            var path = Path.Combine(dir, FileName);
            return File.Exists(path) ? JsonSerializer.Deserialize<AutoSendLocal>(File.ReadAllText(path), Opt) ?? new() : new();
        }
        catch { return new(); }
    }

    /// <summary>Atomic write; throws when it cannot write, because a send must not start without its intent on disk.</summary>
    public void Save(string dir)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName); var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opt));
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }

    /// <summary>Appends one line to the local send log (no passwords, no bodies). Kept to roughly the last thousand lines. Never throws.</summary>
    public static void AppendLog(string dir, string line, long maxBytes = 256 * 1024)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, LogName);
            var one = new string((line ?? "").Where(c => !char.IsControl(c)).ToArray());   // exactly one line, whatever was passed in
            if (one.Length > 300) one = one[..300];
            // when the file reaches its size, it becomes autosend.log.1 (replacing the older one): no reading, no rewriting
            if (new FileInfo(path) is { Exists: true } fi && fi.Length + one.Length + 2 > maxBytes) File.Move(path, path + ".1", true);
            File.AppendAllText(path, one + Environment.NewLine);
        }
        catch { }
    }
}

public sealed record AutoStatus(bool Enabled, SkipReason Gate, DateTime? LastSentUtc, DateTime? NextUtc, string LastError, bool AuthFailed, int Queued, int Attention);

public sealed class AutoSendJob
{
    public string InvoiceId = ""; public int Step; public string Key = ""; public OutgoingMail Mail = null!; public SmtpConfig Config = null!; public string Password = "";
}

public static class AutoReminders
{
    public const string PasswordKey = "smtp";

    /// <summary>15 minutes after the first failure, then 1 hour, then 4 hours.</summary>
    public static TimeSpan Backoff(int failures) => failures <= 0 ? TimeSpan.Zero : failures == 1 ? TimeSpan.FromMinutes(15) : failures == 2 ? TimeSpan.FromHours(1) : TimeSpan.FromHours(4);

    /// <summary>Identifies this installation on this Windows account. A copied data folder on another machine or account does not match, so it never sends.</summary>
    public static string ThisDevice(AppSettings s)
    {
        if (string.IsNullOrEmpty(s.DeviceId)) return "";
        var h = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Environment.MachineName + "|" + Environment.UserName));
        return s.DeviceId + "." + Convert.ToHexString(h, 0, 4).ToLowerInvariant();
    }

    /// <summary>What the user last saw for an invoice: where the reminder goes and which pay link it carries.</summary>
    public static string Print(Invoice inv, Workspace d)
    {
        // the bank details and studio identity the email's PDF carries: kept only as a hash
        var rest = (inv.PaymentInstructions ?? "") + "" + (inv.StudioName ?? "") + "" + (inv.StudioEmail ?? "");
        var h = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rest)), 0, 8);
        return InvoiceContacts.EmailFor(inv, d).Trim().ToLowerInvariant() + "|" + (inv.PayLink ?? "") + "|" + h;
    }

    /// <summary>When Stripe or Square is set up, a payment may have come in that stops the reminder: send only after a recent check that did not fail.</summary>
    public static bool PaymentsFresh(DateTime nowUtc, (bool Configured, DateTime? At, string? Error) stripe, (bool Configured, DateTime? At, string? Error) square)
    {
        static bool Ok(DateTime nowUtc, (bool Configured, DateTime? At, string? Error) x) => !x.Configured || (x.At is DateTime at && string.IsNullOrEmpty(x.Error) && nowUtc - at <= TimeSpan.FromMinutes(45));
        return Ok(nowUtc, stripe) && Ok(nowUtc, square);
    }

    public static SkipReason TimeGate(AppSettings s, DateTime nowUtc, TimeZoneInfo tz)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), tz);
        if (s.AutoSendWeekdaysOnly && local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return SkipReason.NotWorkday;
        int from = Math.Clamp(s.AutoSendFromHour, 0, 24), to = Math.Clamp(s.AutoSendToHour, 0, 24);
        return from < to && local.Hour >= from && local.Hour < to ? SkipReason.None : SkipReason.OutsideHours;
    }

    public static bool WindowOpen(AppSettings s, DateTime nowUtc, TimeZoneInfo tz) => TimeGate(s, nowUtc, tz) == SkipReason.None;
}

/// <summary>
/// The unattended sender. Begin() and Finish() belong on the UI thread (they touch the data); the transport call in between may run on a worker.
/// RunOnce() does all three synchronously, for tests. The intent to send is saved BEFORE the transport is called and the reminder is recorded
/// ONLY after the server accepted the message; an outcome nobody saw is Uncertain and is never resent without the user's say-so.
/// </summary>
public sealed class AutoReminderEngine
{
    readonly Workspace data; readonly AutoSendLocal local; readonly ReminderLocal snoozes; readonly IMailTransport transport;
    readonly Func<DateTime> clock; readonly TimeZoneInfo tz; readonly Func<string?> password; readonly Func<Invoice, byte[]> renderPdf;
    readonly Func<bool> saveData; readonly Action saveLocal; readonly Action<string>? log; readonly Func<string, Invoice?> reload;
    bool initialised; readonly Func<bool>? paymentsFresh;

    public AutoReminderEngine(Workspace data, AutoSendLocal local, ReminderLocal snoozes, IMailTransport transport, Func<DateTime> clock, TimeZoneInfo tz,
        Func<string?> password, Func<Invoice, byte[]> renderPdf, Func<bool> saveData, Action saveLocal, Action<string>? log = null, Func<string, Invoice?>? reload = null, Func<bool>? paymentsFresh = null)
    {
        this.paymentsFresh = paymentsFresh;
        this.data = data; this.local = local; this.snoozes = snoozes; this.transport = transport; this.clock = clock; this.tz = tz; this.password = password;
        this.renderPdf = renderPdf; this.saveData = saveData; this.saveLocal = saveLocal; this.log = log;
        this.reload = reload ?? (id => data.Invoices.FirstOrDefault(i => i.Id == id));
    }

    AppSettings S => data.Settings;
    DateTime Now => clock();
    static string Key(Invoice inv, int step) => inv.Id + ":" + step;
    void Log(string line) { try { log?.Invoke(CleanLine(line)); } catch { } }
    static string CleanLine(string? s) { var t = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()); return t.Length > 300 ? t[..300] : t; }
    static string Num(string? n) { var t = Clean(n); return t.Length > 80 ? t[..80] : t; }
    bool TrySaveLocal() { try { saveLocal(); return true; } catch { return false; } }
    static string Clean(string? s, string? secret = null)
    {
        var t = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray());
        if (!string.IsNullOrEmpty(secret)) t = t.Replace(secret, "***");
        return t.Length > 200 ? t[..200] : t;
    }

    /// <summary>First look after (re)start: a step that was "sending" when Tempo stopped has an unknown outcome.</summary>
    void Init()
    {
        if (initialised) return; initialised = true;
        bool dirty = false;
        foreach (var e in local.Entries.Where(x => x.State == SendState.Sending))
        { e.State = SendState.Uncertain; e.Detail = "Tempo closed before the result was known."; dirty = true; Log($"{Stamp()} {Num(e.Number)} step {e.Step} Uncertain (restart)"); }
        if (dirty) TrySaveLocal();
    }

    string Stamp() => Now.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    /// <summary>An accepted step is recorded on the invoice (once) and saved; it is Done when the data file is saved.</summary>
    void Settle(AutoSendLocal.Entry e)
    {
        var inv = reload(e.InvoiceId);
        if (inv != null && inv.RemindersSent < e.Step) InvoiceEmail.Record(inv, MailResult.Composed, true, e.Utc);
        if (inv == null || saveData()) { e.State = SendState.Done; TrySaveLocal(); }
    }

    void SettleAccepted() { foreach (var e in local.Entries.Where(x => x.State == SendState.Accepted).ToList()) Settle(e); }

    AutoSendLocal.Entry? Blocker(Invoice inv, string to)
    {
        var e = local.Entries.FirstOrDefault(x => x.Key == Key(inv, inv.RemindersSent + 1));
        if (e == null) return null;
        if (e.State == SendState.Rejected && !string.Equals(e.To, to, StringComparison.OrdinalIgnoreCase)) return null;   // the address was corrected
        return e;
    }

    bool PrintMatches(Invoice inv) => local.Prints.TryGetValue(inv.Id, out var p) && p == AutoReminders.Print(inv, data);

    /// <summary>Why this invoice is not sent now. The recipient and pay link must still be what the user saw (a change by sync waits for the user), unless the caller is only previewing.</summary>
    public SkipReason Check(Invoice inv, bool ignorePrints = false)
    {
        if (inv.Kind != "Invoice") return SkipReason.NotInvoice;
        if (inv.Status == "Void") return SkipReason.Void;
        if (inv.Status == "Paid" || inv.Balance <= 0) return SkipReason.Paid;
        if (inv.Status != "Issued" || !PaymentReminders.Sent(inv)) return SkipReason.NotSent;
        if (!PaymentReminders.Applies(inv, S)) return SkipReason.SquareHandles;
        if (InvoiceContacts.ClientOf(inv, data) is { NoAutoReminders: true }) return SkipReason.ClientOptOut;
        if (InvoiceContacts.AssistantAddress(inv, data) != null) return SkipReason.AssistantAddress;
        var to = InvoiceContacts.EmailFor(inv, data);
        if (to.Length == 0) return SkipReason.NoAddress;
        if (MailSafe.TryAddress(to) == null) return SkipReason.BadAddress;
        if (PaymentReminders.Due(inv, S, Now, tz, snoozes) == null) return SkipReason.NotDue;
        if (Blocker(inv, to) != null) return SkipReason.NeedsAttention;
        if (!ignorePrints && !PrintMatches(inv)) return SkipReason.NeedsAttention;
        return SkipReason.None;
    }

    int SentToday()
    {
        var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(Now, DateTimeKind.Utc), tz).Date;
        return local.Entries.Count(e => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(e.Utc, DateTimeKind.Utc), tz).Date == today);
    }

    /// <summary>Why nothing can be sent right now, or None.</summary>
    public SkipReason Gate()
    {
        if (!S.AutoSendReminders || local.AuthFailedUtc != null) return SkipReason.Off;   // an unresolved login failure keeps it off even if the switch reads on
        if (S.AutoSendDeviceId == "" || S.AutoSendDeviceId != AutoReminders.ThisDevice(S) || Sender() != SenderState.Mine) return SkipReason.WrongDevice;
        if (SmtpConfig.From(S).Validate() != null || (S.SmtpUser != "" && string.IsNullOrEmpty(password()))) return SkipReason.BadConfig;
        if (S.AutoSendApprovedUtc == null) return SkipReason.NotApproved;
        if (paymentsFresh != null && !paymentsFresh()) return SkipReason.PaymentsStale;
        if (local.NextTryUtc is DateTime n && n > Now) return SkipReason.Backoff;
        var t = AutoReminders.TimeGate(S, Now, tz);
        if (t != SkipReason.None) return t;
        if (SentToday() >= Math.Max(0, S.AutoSendDailyCap)) return SkipReason.DailyCap;
        return SkipReason.None;
    }

    IEnumerable<Invoice> Candidates(bool ignorePrints = false) =>
        data.Invoices.OrderBy(i => i.DueUtc).ThenBy(i => i.Number, StringComparer.Ordinal).ToList().Where(i => Check(i, ignorePrints) == SkipReason.None);

    OutgoingMail? BuildMail(Invoice inv, byte[]? pdf)
    {
        var from = MailSafe.TryAddress(S.SmtpFromAddress, S.SmtpFromName);
        var to = MailSafe.TryAddress(InvoiceContacts.EmailFor(inv, data));
        if (from == null || to == null) return null;
        var (_, subject, body) = InvoiceEmail.Compose(inv, true, Now);
        var file = new string(MailSafe.Header(inv.Number, 60).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
        return new OutgoingMail { From = from, To = to, Subject = MailSafe.Header(subject), Body = body, AttachmentName = pdf == null ? null : (file.Length == 0 ? "invoice" : file) + ".pdf", Attachment = pdf };
    }

    /// <summary>The email that would go out first, for the one-time approval. Not gated, so it can be shown before approval.</summary>
    public OutgoingMail? Preview()
    {
        Init();
        var inv = Candidates(true).FirstOrDefault();
        return inv == null ? null : BuildMail(inv, null);
    }

    /// <summary>Approves what Preview() shows. Refused (false) when there is no real queued reminder to look at. Approving also confirms the invoices that are queued now.</summary>
    public bool Approve()
    {
        if (Preview() == null) return false;
        foreach (var i in Candidates(true).ToList()) local.Prints.TryAdd(i.Id, AutoReminders.Print(i, data));   // only what was never seen: a changed one stays for "Confirm recipient"
        TrySaveLocal();
        S.AutoSendApprovedUtc = Now; saveData();
        return true;
    }

    SenderClaim? Claim() => data.SenderClaims.Where(c => c.Id == SenderClaim.TheId).OrderByDescending(c => c.SinceUtc).FirstOrDefault();

    /// <summary>Whether this computer holds the synced "I am the sender" claim. No claim is the same as not the sender.</summary>
    public SenderState Sender()
    {
        var c = Claim(); var me = AutoReminders.ThisDevice(S);
        if (c == null) return SenderState.None;
        return me != "" && c.DeviceId == me && S.AutoSendDeviceId == me ? SenderState.Mine : SenderState.Other;
    }

    /// <summary>Makes this computer the one sender (replacing another's claim) and syncs that on the next round.</summary>
    public bool ClaimSender()
    {
        var me = AutoReminders.ThisDevice(S); if (me == "") return false;
        S.AutoSendDeviceId = me;
        var c = Claim();
        if (c == null) data.SenderClaims.Add(new SenderClaim { DeviceId = me, SinceUtc = Now });
        else if (c.DeviceId != me) { c.DeviceId = me; c.SinceUtc = Now; }
        data.SenderClaims.RemoveAll(x => x.Id == SenderClaim.TheId && !ReferenceEquals(x, Claim()));
        return saveData();
    }

    /// <summary>The user saw this invoice's recipient and pay link (they sent or marked it themselves, or confirmed it): later changes wait for them.</summary>
    public void Capture(Invoice inv)
    {
        local.Prints[inv.Id] = AutoReminders.Print(inv, data);
        var live = data.Invoices.Select(i => i.Id).ToHashSet();
        foreach (var k in local.Prints.Keys.Where(k => !live.Contains(k)).ToList()) local.Prints.Remove(k);
        TrySaveLocal();
    }

    public void Confirm(string invoiceId) { if (data.Invoices.FirstOrDefault(i => i.Id == invoiceId) is { } inv) Capture(inv); }

    /// <summary>Picks the next invoice to send, re-checks it against fresh data, saves the intent, and returns the job. Null when there is nothing to send now.</summary>
    public AutoSendJob? Begin()
    {
        Init(); SettleAccepted();
        if (Gate() != SkipReason.None) return null;
        foreach (var inv0 in Candidates())
        {
            byte[] pdf;
            try { pdf = renderPdf(inv0); } catch (Exception ex) { Log($"{Stamp()} {Num(inv0.Number)} PdfFailed {Clean(ex.GetType().Name)}"); continue; }
            var inv = reload(inv0.Id);                                   // the invoice as it is right now, after the slow part
            if (inv == null || !ReferenceEquals(inv, inv0) || Check(inv) != SkipReason.None) { Log($"{Stamp()} {Num(inv0.Number)} Skipped (changed before sending)"); continue; }
            var mail = BuildMail(inv, pdf);
            if (mail == null) continue;
            int step = inv.RemindersSent + 1; var key = Key(inv, step);
            local.Entries.RemoveAll(e => e.Key == key || (e.Utc < Now.AddDays(-90) && e.State is SendState.Done or SendState.Rejected));
            var entry = new AutoSendLocal.Entry { Key = key, InvoiceId = inv.Id, Number = Num(inv.Number), Step = step, State = SendState.Sending, Utc = Now, To = mail.To.Address };
            local.Entries.Add(entry);
            if (!TrySaveLocal()) { local.Entries.Remove(entry); local.LastError = "Could not save the send log, so nothing was sent."; Log($"{Stamp()} {Num(inv.Number)} step {step} NotSent (cannot save state)"); return null; }
            return new AutoSendJob { InvoiceId = inv.Id, Step = step, Key = key, Mail = mail, Config = SmtpConfig.From(S), Password = password() ?? "" };
        }
        return null;
    }

    public void Finish(AutoSendJob job, SendResult r)
    {
        var e = local.Entries.FirstOrDefault(x => x.Key == job.Key);
        var detail = r.Outcome == SendOutcome.AuthFailed ? SmtpErrors.LoginRefused : Clean(SmtpErrors.Scrub(r.Detail, job.Config?.User ?? "", job.Password), job.Password); var num = Num(e?.Number ?? job.InvoiceId);
        Log($"{Stamp()} {num} step {job.Step} {r.Outcome} {detail}".TrimEnd());
        void Fail(bool backoff)
        {
            local.Failures++; local.LastError = detail.Length > 0 ? detail : r.Outcome.ToString();
            if (backoff) local.NextTryUtc = Now + AutoReminders.Backoff(local.Failures);
        }
        switch (r.Outcome)
        {
            case SendOutcome.Accepted:
                local.Failures = 0; local.NextTryUtc = null; local.LastError = ""; local.LastSentUtc = Now; local.ConsecutiveRejects = 0;
                if (e == null)   // the intent record is gone, but the server took the message: still record it, once
                {
                    e = new AutoSendLocal.Entry { Key = job.Key, InvoiceId = job.InvoiceId, Number = Num(reload(job.InvoiceId)?.Number ?? job.InvoiceId), Step = job.Step, To = job.Mail.To.Address };
                    local.Entries.Add(e);
                }
                e.State = SendState.Accepted; e.Utc = Now; e.Detail = ""; TrySaveLocal(); Settle(e);
                return;
            case SendOutcome.AuthFailed:
            case SendOutcome.ConfigError:
                if (e != null) local.Entries.Remove(e);
                Fail(false); local.AuthFailedUtc = Now; S.AutoSendReminders = false; saveData();
                break;
            case SendOutcome.Transient:
                if (e != null) local.Entries.Remove(e);
                Fail(true);
                break;
            case SendOutcome.RecipientRejected:
                if (e != null) { e.State = SendState.Rejected; e.Detail = detail; }
                if (++local.ConsecutiveRejects >= 2) { Fail(true); local.ConsecutiveRejects = 0; }   // two refusals in a row: something is wrong, stop and wait
                break;
            default:   // Uncertain
                if (e != null) { e.State = SendState.Uncertain; e.Detail = detail; }
                Fail(true);
                break;
        }
        TrySaveLocal();
    }

    SendResult Transport(AutoSendJob j)
    {
        try { return transport.Send(j.Config, j.Password, j.Mail); }
        catch (Exception ex) { return new(SendOutcome.Uncertain, ex.GetType().Name); }
    }

    /// <summary>Sends everything that is due and allowed right now, in order. Returns how many were accepted.</summary>
    public int RunOnce()
    {
        int sent = 0;
        for (int guard = 0; guard < 1000; guard++)
        {
            var job = Begin();
            if (job == null) break;
            var r = Transport(job);
            Finish(job, r);
            if (r.Outcome == SendOutcome.Accepted) sent++;
        }
        return sent;
    }

    /// <summary>Steps that need the user: an unknown outcome, or a recipient the server refused.</summary>
    public List<AutoSendLocal.Entry> Attention()
    {
        Init();
        var list = new List<AutoSendLocal.Entry>();
        foreach (var e in local.Entries)
        {
            var inv = data.Invoices.FirstOrDefault(i => i.Id == e.InvoiceId);
            if (inv == null || e.Step != inv.RemindersSent + 1 || inv.Status != "Issued" || inv.Balance <= 0) continue;
            if (Blocker(inv, InvoiceContacts.EmailFor(inv, data)) == e) list.Add(e);
        }
        // a recipient or pay link that is no longer what the user saw: shown with the new address, sent only after the user confirms
        foreach (var inv in data.Invoices.ToList())
            if (Check(inv, true) == SkipReason.None && !PrintMatches(inv))
                list.Add(new AutoSendLocal.Entry { Key = "confirm:" + inv.Id, InvoiceId = inv.Id, Number = Num(inv.Number), Step = inv.RemindersSent + 1, State = SendState.Confirm, Utc = Now, To = InvoiceContacts.EmailFor(inv, data).Trim() });
        return list;
    }

    /// <summary>The user says the email did go out: record the reminder without sending anything.</summary>
    public void CountAsSent(string key)
    {
        var e = local.Entries.FirstOrDefault(x => x.Key == key); if (e == null || e.State == SendState.Sending) return;   // still being sent: the result will come
        var inv = data.Invoices.FirstOrDefault(i => i.Id == e.InvoiceId);
        if (inv != null && inv.RemindersSent < e.Step) InvoiceEmail.Record(inv, MailResult.Composed, true, Now);
        if (saveData()) e.State = SendState.Done; else e.State = SendState.Accepted;
        e.Utc = Now; TrySaveLocal();
    }

    /// <summary>The user chose to try this step again; the next run may send it.</summary>
    public void SendAgain(string key) { local.Entries.RemoveAll(x => x.Key == key && x.State != SendState.Sending); TrySaveLocal(); }

    public AutoStatus Status()
    {
        Init();
        var gate = Gate(); int queued = S.AutoSendReminders ? Candidates().Count() : 0;
        DateTime? next = null;
        if (queued > 0 && gate is SkipReason.None or SkipReason.Backoff or SkipReason.NotWorkday or SkipReason.OutsideHours or SkipReason.DailyCap)
        {
            var t = gate == SkipReason.Backoff && local.NextTryUtc is DateTime n ? n : Now;
            var todayLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(Now, DateTimeKind.Utc), tz).Date;
            for (int i = 0; i < 8 * 96; i++, t = t.AddMinutes(15))
            {
                if (!AutoReminders.WindowOpen(S, t, tz)) continue;
                if (gate == SkipReason.DailyCap && TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(t, DateTimeKind.Utc), tz).Date <= todayLocal) continue;
                next = t; break;
            }
        }
        return new AutoStatus(S.AutoSendReminders, gate, local.LastSentUtc, next, local.LastError, local.AuthFailedUtc != null, queued, Attention().Count);
    }

    /// <summary>Sends a short test message to the configured from-address only. No invoice, no attachment, nothing recorded.</summary>
    public SendResult SendTest()
    {
        var cfg = SmtpConfig.From(S);
        var bad = cfg.Validate();
        if (bad != null) return new(SendOutcome.ConfigError, bad);
        var pw = password() ?? "";
        var self = MailSafe.TryAddress(cfg.FromAddress, cfg.FromName)!;
        var mail = new OutgoingMail { From = self, To = MailSafe.TryAddress(cfg.FromAddress)!, Subject = "Tempo test email", Body = "This is a test message from Tempo. Automatic payment reminders can use this account." };
        var r = Transport(new AutoSendJob { Mail = mail, Config = cfg, Password = pw });
        var shown = r.Outcome == SendOutcome.AuthFailed ? SmtpErrors.LoginRefused : Clean(SmtpErrors.Scrub(r.Detail, cfg.User, pw), pw);
        Log($"{Stamp()} test {r.Outcome} {shown}".TrimEnd());
        return r with { Detail = shown };
    }
}

/// <summary>The SMTP password is stored together with the server and user it belongs to, and is refused for any other.</summary>
public static class SmtpSecret
{
    sealed record Packed(string Host, string User, string Password);
    static string H(string? host) => (host ?? "").Trim().ToLowerInvariant();

    public static string Pack(string host, string user, string password) => JsonSerializer.Serialize(new Packed(H(host), (user ?? "").Trim(), password));

    public static string? PasswordFor(string? stored, string host, string user)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        try
        {
            var p = JsonSerializer.Deserialize<Packed>(stored, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (p == null || string.IsNullOrEmpty(p.Password) || H(p.Host) != H(host) || (p.User ?? "") != (user ?? "").Trim()) return null;
            return p.Password;
        }
        catch { return null; }   // a bare string from an older build, or damaged: not usable, the user types it again
    }

    public static void Save(string dir, string host, string user, string? password) =>
        SecretStore.Set(dir, AutoReminders.PasswordKey, string.IsNullOrEmpty(password) ? null : Pack(host, user, password));
    public static string? Get(string dir, string host, string user) => PasswordFor(SecretStore.Get(dir, AutoReminders.PasswordKey), host, user);
    public static bool Has(string dir, string host, string user) => Get(dir, host, user) != null;
}

/// <summary>Settings that belong to one computer and must survive a restore from a backup made elsewhere.</summary>
public static class AutoSendSettings
{
    static bool Local(string name) => name == nameof(AppSettings.DeviceId) || name.StartsWith("AutoSend", StringComparison.Ordinal) || name.StartsWith("Smtp", StringComparison.Ordinal);

    /// <summary>Copies this computer's automatic-send, SMTP and device settings from the current settings into the ones just restored.</summary>
    public static void KeepLocal(AppSettings from, AppSettings into)
    {
        foreach (var p in typeof(AppSettings).GetProperties().Where(p => p.CanRead && p.CanWrite && Local(p.Name))) p.SetValue(into, p.GetValue(from));
    }
}
