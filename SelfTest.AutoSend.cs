using System.IO;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Text;

namespace Tempo;

// Unattended SMTP reminders (AutoSend.cs): UI-free, with an injected clock and a fake transport. Called from PaymentTests().
public static partial class SelfTest
{
    const string AutoPw = "S3cretAppPassw0rd";

    sealed class FakeTransport : IMailTransport
    {
        public readonly List<(SmtpConfig Cfg, string Pw, OutgoingMail Mail)> Sent = new();
        public readonly Queue<SendResult> Script = new();
        public SendResult Send(SmtpConfig cfg, string password, OutgoingMail mail)
        {
            Sent.Add((cfg, password, mail));
            return Script.Count > 0 ? Script.Dequeue() : new SendResult(SendOutcome.Accepted);
        }
    }

    sealed class AutoRig
    {
        public Workspace Data = new(); public AutoSendLocal Local = new(); public ReminderLocal Snooze = new(); public FakeTransport Tx = new();
        public DateTime Now = U(2026, 12, 2, 10);   // a Wednesday
        public readonly List<string> Log = new(); public int DataSaves; public bool LocalSaveFails; public readonly string Dir;
        public Func<Invoice, byte[]> Pdf = inv => Encoding.ASCII.GetBytes("%PDF-fake " + inv.Number);
        public Func<string, Invoice?>? Reload;
        public AutoRig()
        {
            Dir = Path.Combine(Path.GetTempPath(), "tempo-auto-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Dir);
            var s = Data.Settings;
            s.TimeZoneId = "UTC"; s.PaymentReminders = true; s.AutoSendReminders = true; s.DeviceId = "dev1";
            s.SmtpHost = "smtp.example.test"; s.SmtpPort = 587; s.SmtpUser = "me@studio.example"; s.SmtpFromAddress = "me@studio.example"; s.SmtpFromName = "Studio";
            s.AutoSendDeviceId = AutoReminders.ThisDevice(s); s.AutoSendApprovedUtc = U(2026, 12, 1);
            Data.SenderClaims.Add(new SenderClaim { DeviceId = s.AutoSendDeviceId, SinceUtc = U(2026, 12, 1) });   // this computer holds the synced sender claim
            State.Data = Data;
        }
        public Invoice Add(string no, string email = "ap@acme.example")
        {
            var i = Sent(no, U(2026, 11, 20, 12), U(2026, 10, 1), email); Data.Invoices.Add(i); return i;
        }
        public bool Fresh = true;
        /// <summary>Stands for the user having sent or approved every invoice as it is now: the engine only holds back later changes.</summary>
        public void Trust() { foreach (var i in Data.Invoices) if (!Local.Prints.ContainsKey(i.Id)) Local.Prints[i.Id] = AutoReminders.Print(i, Data); }
        public AutoReminderEngine Make()
        {
            Trust();
            return new(Data, Local, Snooze, Tx, () => Now, TimeZoneInfo.Utc, () => AutoPw, Pdf,
                () => { DataSaves++; return true; }, () => { if (LocalSaveFails) throw new IOException("disk full"); Local.Save(Dir); }, Log.Add, Reload, () => Fresh);
        }
    }

    static void AutoSendTests()
    {
        var keepData = State.Data;
        try
        {
            // each group on its own, so one that throws is reported and the rest still run
            foreach (var (name, group) in new (string, Action)[] { ("mail safe", AutoMailSafeTests), ("classify", AutoClassifyTests), ("window", AutoWindowTests), ("gate", AutoGateTests), ("flow", AutoSendFlowTests), ("failure", AutoFailureTests),
                ("idempotency", AutoIdempotencyTests), ("log and storage", AutoLogAndStorageTests), ("transport", AutoTransportTests), ("mcp", AutoMcpTests), ("sender claim", AutoSenderClaimTests), ("in flight", AutoInFlightTests),
                ("restore and secret", AutoRestoreAndSecretTests), ("fingerprint", AutoFingerprintTests), ("fingerprint more", AutoFingerprintMoreTests), ("safety", AutoSafetyTests), ("leak and drop", AutoLeakAndDropTests) })
                try { group(); } catch (Exception ex) { Check("auto-send group '" + name + "' ran without an exception", false, ex.GetType().Name + ": " + ex.Message); }
        }
        finally { State.Data = keepData; }
    }

    static void AutoMailSafeTests()
    {
        Check("mail safe: CR/LF and control characters are stripped from headers", MailSafe.Header("Reminder\r\nBcc: evil@x.example\t\u0007 now") == "ReminderBcc: evil@x.example now");
        Check("mail safe: header text is trimmed and capped", MailSafe.Header("  hi  ") == "hi" && MailSafe.Header(new string('a', 500)).Length == 200 && MailSafe.Header(null) == "");
        Check("mail safe: a plain address becomes a MailAddress", MailSafe.TryAddress("  ap@acme.example ")?.Address == "ap@acme.example");
        Check("mail safe: the display name is cleaned", MailSafe.TryAddress("me@studio.example", "Studio\r\nBcc: x@y.example")?.DisplayName == "StudioBcc: x@y.example");
        foreach (var bad in new[] { "", "   ", "a@b.example\r\nBcc: x@y.example", "a@b.example, c@d.example", "a@b.example;c@d.example", "Name <a@b.example>", "\"a b\"@c.example", "a@b", "@b.example", "a@", "a b@c.example", "a@b.example\n", "a@@b.example" })
            Check($"mail safe: refuses address {bad.Replace("\r", "\\r").Replace("\n", "\\n")}", MailSafe.TryAddress(bad) == null);

        var ok = new SmtpConfig("smtp.example.test", 587, "StartTls", "me", "me@studio.example", "Studio");
        Check("smtp config: a normal STARTTLS config is valid", ok.Validate() == null, ok.Validate());
        Check("smtp config: missing host, bad port, bad from are refused",
              ok with { Host = "" } is { } a && a.Validate() != null && (ok with { Port = 0 }).Validate() != null && (ok with { Port = 70000 }).Validate() != null && (ok with { FromAddress = "nope" }).Validate() != null);
        Check("smtp config: host with spaces or line breaks is refused", (ok with { Host = "smtp.example.test\r\nX" }).Validate() != null && (ok with { Host = "a b" }).Validate() != null);
        Check("smtp config: never plaintext - any security but STARTTLS is refused", (ok with { Security = "None" }).Validate() != null && (ok with { Security = "" }).Validate() != null && (ok with { Security = "Ssl" }).Validate() != null);
        Check("smtp config: port 465 (implicit TLS) is refused with a pointer to 587", (ok with { Port = 465 }).Validate() is { } m && m.Contains("587"));
        Check("smtp config: defaults are STARTTLS on 587", new AppSettings() is { SmtpPort: 587, SmtpSecurity: "StartTls", AutoSendReminders: false, AutoSendWeekdaysOnly: true, AutoSendFromHour: 8, AutoSendToHour: 18, AutoSendDailyCap: 10 } && new AppSettings().AutoSendApprovedUtc == null);
    }

    static void AutoClassifyTests()
    {
        SendOutcome C(SmtpStatusCode c, string m = "", Exception? inner = null) => SmtpErrors.Classify(c, m, inner).Outcome;
        Check("classify: 550 / 551 / 552 / 553 / 554 are a rejected recipient",
              C(SmtpStatusCode.MailboxUnavailable) == SendOutcome.RecipientRejected && C(SmtpStatusCode.UserNotLocalTryAlternatePath) == SendOutcome.RecipientRejected
              && C(SmtpStatusCode.ExceededStorageAllocation) == SendOutcome.RecipientRejected && C(SmtpStatusCode.MailboxNameNotAllowed) == SendOutcome.RecipientRejected
              && C(SmtpStatusCode.TransactionFailed) == SendOutcome.RecipientRejected);
        Check("classify: 421 / 450 / 451 / 452 are transient", C(SmtpStatusCode.ServiceNotAvailable) == SendOutcome.Transient && C(SmtpStatusCode.MailboxBusy) == SendOutcome.Transient
              && C(SmtpStatusCode.LocalErrorInProcessing) == SendOutcome.Transient && C(SmtpStatusCode.InsufficientStorage) == SendOutcome.Transient);
        Check("classify: not-permitted and authentication-required are auth failures", C(SmtpStatusCode.ClientNotPermitted) == SendOutcome.AuthFailed && C(SmtpStatusCode.MustIssueStartTlsFirst) == SendOutcome.AuthFailed);
        Check("classify: a server without STARTTLS is a config error", C(SmtpStatusCode.GeneralFailure, "The SMTP server does not support secure connections.") == SendOutcome.ConfigError);
        Check("classify: a refused connection is transient, an unknown failure is uncertain",
              C(SmtpStatusCode.GeneralFailure, "Failure sending mail.", new SocketException((int)SocketError.ConnectionRefused)) == SendOutcome.Transient
              && C(SmtpStatusCode.GeneralFailure, "Failure sending mail.", new IOException("reset")) == SendOutcome.Uncertain
              && C(SmtpStatusCode.GeneralFailure, "The operation has timed out.") == SendOutcome.Uncertain);
        Check("classify: 5.7.8 / 535 text is an auth failure", C(SmtpStatusCode.GeneralFailure, "5.7.8 Username and Password not accepted (535)") == SendOutcome.AuthFailed);
        Check("backoff: 15 min, 1 h, then 4 h", AutoReminders.Backoff(1) == TimeSpan.FromMinutes(15) && AutoReminders.Backoff(2) == TimeSpan.FromHours(1) && AutoReminders.Backoff(3) == TimeSpan.FromHours(4) && AutoReminders.Backoff(9) == TimeSpan.FromHours(4));
    }

    static void AutoWindowTests()
    {
        var s = new AppSettings();   // 8-18, weekdays only
        var tz = TimeZoneInfo.Utc;
        Check("window: open 08:00 to 17:59 on a weekday", AutoReminders.WindowOpen(s, U(2026, 12, 2, 8), tz) && AutoReminders.WindowOpen(s, U(2026, 12, 2, 17, 59), tz));
        Check("window: closed before 08:00 and from 18:00", !AutoReminders.WindowOpen(s, U(2026, 12, 2, 7, 59), tz) && !AutoReminders.WindowOpen(s, U(2026, 12, 2, 18), tz));
        Check("window: closed on Saturday and Sunday by default", !AutoReminders.WindowOpen(s, U(2026, 12, 5, 10), tz) && !AutoReminders.WindowOpen(s, U(2026, 12, 6, 10), tz));
        Check("window: weekends are fine when weekdays-only is off", AutoReminders.WindowOpen(new AppSettings { AutoSendWeekdaysOnly = false }, U(2026, 12, 5, 10), tz));
        Check("window: uses local time (UTC+9 at 23:30 UTC is 08:30 next morning)", AutoReminders.WindowOpen(s, U(2026, 12, 2, 23, 30), TimeZoneInfo.CreateCustomTimeZone("x", TimeSpan.FromHours(9), "x", "x")));
        Check("window: time gate says why", AutoReminders.TimeGate(s, U(2026, 12, 5, 10), tz) == SkipReason.NotWorkday && AutoReminders.TimeGate(s, U(2026, 12, 2, 6), tz) == SkipReason.OutsideHours && AutoReminders.TimeGate(s, U(2026, 12, 2, 10), tz) == SkipReason.None);
        Check("window: a nonsense window (from >= to) never opens", !AutoReminders.WindowOpen(new AppSettings { AutoSendFromHour = 18, AutoSendToHour = 8 }, U(2026, 12, 2, 10), tz));
    }

    static void AutoGateTests()
    {
        // happy path first, so every skip below is the only thing that changed
        var r = new AutoRig(); var inv = r.Add("INV-1"); var e = r.Make();
        Check("gate: a due, sent, unpaid invoice with a good address is eligible", e.Check(inv) == SkipReason.None && e.Gate() == SkipReason.None);

        var paid = r.Add("INV-P"); paid.Status = "Paid";
        var voided = r.Add("INV-V"); voided.Status = "Void";
        var unsent = r.Add("INV-U"); unsent.SentUtc = null;
        var settled = r.Add("INV-S"); settled.Payments.Add(new Payment { Amount = 100m });
        var quote = r.Add("Q-1"); quote.Kind = "Quote";
        Check("gate: paid, void, unsent, fully paid and quotes are skipped", e.Check(paid) != SkipReason.None && e.Check(voided) != SkipReason.None && e.Check(unsent) == SkipReason.NotSent && e.Check(settled) != SkipReason.None && e.Check(quote) != SkipReason.None);

        var sq = r.Add("INV-SQ"); sq.SquareInvoiceId = "sq1"; sq.SquareStatus = "UNPAID";
        r.Data.Settings.SquareReminders = true;
        Check("gate: Square sends its own reminders for Square-reminded invoices", e.Check(sq) == SkipReason.NotSent || e.Check(sq) == SkipReason.SquareHandles);
        r.Data.Settings.SquareReminders = false; r.Trust();
        Check("gate: with Square reminders off a Square invoice is eligible", e.Check(sq) == SkipReason.None);

        var c = new Client { Name = "Acme", Email = "ap@acme.example" }; r.Data.Clients.Add(c);
        var withClient = r.Add("INV-C"); withClient.ClientId = c.Id; withClient.ClientEmail = ""; r.Trust();
        Check("gate: a client's own address is used", e.Check(withClient) == SkipReason.None);
        c.NoAutoReminders = true;
        Check("gate: a client opted out of automatic reminders is skipped", e.Check(withClient) == SkipReason.ClientOptOut);
        c.NoAutoReminders = false; c.EmailSetBy = McpLimits.Assistant;
        Check("gate: an address set by an AI assistant and not yet confirmed is skipped", e.Check(withClient) == SkipReason.AssistantAddress);
        InvoiceContacts.ConfirmAssistantAddress(withClient, r.Data);
        Check("gate: once the user confirmed it, it is allowed", e.Check(withClient) == SkipReason.None);

        var noMail = r.Add("INV-N", ""); var badMail = r.Add("INV-B", "x@y.example\r\nBcc: z@y.example");
        Check("gate: no address and an unsafe address are skipped", e.Check(noMail) == SkipReason.NoAddress && e.Check(badMail) == SkipReason.BadAddress);

        var notDue = Sent("INV-F", U(2026, 12, 30), U(2026, 10, 1)); r.Data.Invoices.Add(notDue);
        Check("gate: an invoice with no reminder due is skipped", e.Check(notDue) == SkipReason.NotDue);

        // global gates
        var g = new AutoRig(); g.Add("INV-1");
        g.Data.Settings.AutoSendReminders = false;
        Check("gate: off by default and when switched off", new AutoRig().Make().Gate() == SkipReason.None && g.Make().Gate() == SkipReason.Off && new AppSettings().AutoSendReminders == false);
        g.Data.Settings.AutoSendReminders = true; g.Data.Settings.AutoSendDeviceId = "someone-else";
        Check("gate: only the designated device sends", g.Make().Gate() == SkipReason.WrongDevice);
        g.Data.Settings.AutoSendDeviceId = AutoReminders.ThisDevice(g.Data.Settings); g.Data.Settings.SmtpHost = "";
        Check("gate: incomplete SMTP settings do not send", g.Make().Gate() == SkipReason.BadConfig);
        g.Data.Settings.SmtpHost = "smtp.example.test"; g.Data.Settings.AutoSendApprovedUtc = null;
        Check("gate: the first send needs the one-time approval", g.Make().Gate() == SkipReason.NotApproved);
        g.Data.Settings.AutoSendApprovedUtc = g.Now; g.Now = U(2026, 12, 2, 20);
        Check("gate: outside the send window nothing goes", g.Make().Gate() == SkipReason.OutsideHours);
        g.Now = U(2026, 12, 5, 10);
        Check("gate: weekends are skipped", g.Make().Gate() == SkipReason.NotWorkday);
        Check("gate: the sender id differs per computer and per device id", AutoReminders.ThisDevice(new AppSettings { DeviceId = "a" }) != AutoReminders.ThisDevice(new AppSettings { DeviceId = "b" }) && AutoReminders.ThisDevice(new AppSettings { DeviceId = "a" }).StartsWith("a"));
    }

    static void AutoSendFlowTests()
    {
        var r = new AutoRig(); var inv = r.Add("INV-1");
        var e = r.Make();
        Check("send: nothing has been sent before a run", r.Tx.Sent.Count == 0 && inv.RemindersSent == 0);
        int n = e.RunOnce();
        Check("send: one due invoice sends one email", n == 1 && r.Tx.Sent.Count == 1);
        var m = r.Tx.Sent[0].Mail;
        Check("send: to the client, from the configured address, display name clean", m.To.Address == "ap@acme.example" && m.From.Address == "me@studio.example" && m.From.DisplayName == "Studio");
        Check("send: subject is a reminder and has no line breaks", m.Subject.Contains("INV-1") && !m.Subject.Contains('\r') && !m.Subject.Contains('\n'));
        Check("send: a fresh PDF is attached", m.AttachmentName is { } an && an.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && m.Attachment is { Length: > 0 } && Encoding.ASCII.GetString(m.Attachment).StartsWith("%PDF"));
        Check("send: the password reaches the transport and nothing else", r.Tx.Sent[0].Pw == AutoPw && r.Tx.Sent[0].Cfg.Host == "smtp.example.test");
        Check("send: recorded only after acceptance (RemindersSent, LastReminderUtc, saved once)", inv.RemindersSent == 1 && inv.LastReminderUtc == r.Now && r.DataSaves == 1);
        Check("send: a second run the same day sends nothing more", e.RunOnce() == 0 && r.Tx.Sent.Count == 1);
        Check("send: the status remembers the last send", e.Status().LastSentUtc == r.Now && e.Status().Gate == SkipReason.None);

        // pay link in the body is the balance-correct one
        var p = new AutoRig(); var vi = p.Add("INV-V1"); vi.Currency = "USD"; vi.Total = 100m; vi.PayLink = "https://venmo.com/studio-pay?txn=pay"; vi.Payments.Add(new Payment { Amount = 40m });
        p.Make().RunOnce();
        var expect = PayLinks.ForInvoice(vi);
        Check("send: the email carries the pay link for the current balance", expect.Contains("amount=60.00") && p.Tx.Sent.Count == 1 && p.Tx.Sent[0].Mail.Body.Contains(expect), expect);

        // the real PDF writer
        var pr = new AutoRig(); var ri = pr.Add("INV-PDF"); ri.Lines.Add(new InvoiceLine { Description = "Work", Hours = 1, Rate = 100, Amount = 100 }); ri.Language = "en";
        pr.Pdf = inv2 => { var t = Path.Combine(pr.Dir, "x.pdf"); InvoiceService.WritePdf(inv2, t); return File.ReadAllBytes(t); };
        pr.Make().RunOnce();
        Check("send: the attachment is a real invoice PDF", pr.Tx.Sent.Count == 1 && pr.Tx.Sent[0].Mail.Attachment is { Length: > 500 } pb && Encoding.ASCII.GetString(pb, 0, 5) == "%PDF-");

        // cap
        var cp = new AutoRig(); cp.Data.Settings.AutoSendDailyCap = 2; for (int i = 1; i <= 4; i++) cp.Add("INV-" + i);
        var ce = cp.Make();
        Check("cap: at most the daily cap per local day", ce.RunOnce() == 2 && ce.Gate() == SkipReason.DailyCap && ce.RunOnce() == 0);
        cp.Now = cp.Now.AddDays(1);
        Check("cap: it resets the next day", ce.Gate() == SkipReason.None);

        // approval
        var ap = new AutoRig(); ap.Add("INV-1"); ap.Data.Settings.AutoSendApprovedUtc = null;
        var ae = ap.Make();
        Check("approval: nothing is sent before it, but a preview of the first queued email exists", ae.RunOnce() == 0 && ap.Tx.Sent.Count == 0 && ae.Preview() is { } pv && pv.To.Address == "ap@acme.example" && pv.Subject.Contains("INV-1") && pv.Body.Length > 20);
        ae.Approve();
        Check("approval: after approving, the next run sends and the approval is stored", ap.Data.Settings.AutoSendApprovedUtc == ap.Now && ae.RunOnce() == 1);
        Check("approval: no preview when nothing is queued", new AutoRig().Make().Preview() == null);

        // test email
        var t = new AutoRig(); t.Add("INV-1"); var te = t.Make();
        var tr = te.SendTest();
        Check("test email: goes to the from address only, no attachment", tr.Outcome == SendOutcome.Accepted && t.Tx.Sent.Count == 1 && t.Tx.Sent[0].Mail.To.Address == "me@studio.example" && t.Tx.Sent[0].Mail.Attachment == null && t.Data.Invoices[0].RemindersSent == 0);
        t.Data.Settings.SmtpFromAddress = "bad"; Check("test email: refuses an invalid config without sending", t.Make().SendTest().Outcome == SendOutcome.ConfigError && t.Tx.Sent.Count == 1);
    }

    static void AutoFailureTests()
    {
        // re-check right before sending
        var r = new AutoRig(); var inv = r.Add("INV-1");
        r.Pdf = i => { i.Status = "Paid"; return new byte[] { 1 }; };   // paid while the PDF was being rendered
        Check("recheck: an invoice paid just before sending is not sent", r.Make().RunOnce() == 0 && r.Tx.Sent.Count == 0 && inv.RemindersSent == 0);

        var o = new AutoRig(); var oi = o.Add("INV-2");
        o.Reload = id => { oi.RemindersSent = 1; oi.LastReminderUtc = o.Now.AddMinutes(-1); return oi; };   // another device sent the reminder (synced)
        Check("recheck: a reminder another device just recorded is not sent again", o.Make().RunOnce() == 0 && o.Tx.Sent.Count == 0);

        var ov = new AutoRig(); var vi = ov.Add("INV-3"); vi.LastReminderUtc = ov.Now.AddHours(-2); vi.RemindersSent = 1;
        Check("recheck: LastReminderUtc from a synced device suppresses the send", ov.Make().RunOnce() == 0);

        // auth failure disables auto-send
        var a = new AutoRig(); a.Add("INV-1"); a.Add("INV-2"); a.Tx.Script.Enqueue(new SendResult(SendOutcome.AuthFailed, "535 bad credentials"));
        var ae = a.Make();
        Check("auth failure: stops, switches automatic sending off and keeps a persistent notice", ae.RunOnce() == 0 && a.Tx.Sent.Count == 1 && !a.Data.Settings.AutoSendReminders && a.Local.AuthFailedUtc != null && ae.Status().AuthFailed && a.Data.Invoices.All(i => i.RemindersSent == 0));
        Check("auth failure: the notice survives a reload from disk and later runs send nothing", AutoSendLocal.Load(a.Dir).AuthFailedUtc != null && a.Make().RunOnce() == 0 && a.Tx.Sent.Count == 1);

        // transient failures back off
        var t = new AutoRig(); var ti = t.Add("INV-1"); t.Add("INV-2");
        t.Tx.Script.Enqueue(new SendResult(SendOutcome.Transient, "421 try later"));
        var te = t.Make();
        Check("transient: the run stops, nothing is recorded, auto-send stays on", te.RunOnce() == 0 && t.Tx.Sent.Count == 1 && ti.RemindersSent == 0 && t.Data.Settings.AutoSendReminders);
        t.Now = t.Now.AddMinutes(14);
        Check("transient: no retry inside 15 minutes", te.RunOnce() == 0 && t.Tx.Sent.Count == 1 && te.Gate() == SkipReason.Backoff);
        t.Tx.Script.Enqueue(new SendResult(SendOutcome.Transient, "421 again"));
        t.Now = t.Now.AddMinutes(2);
        Check("transient: retry after 15 minutes, a second failure waits an hour", te.RunOnce() == 0 && t.Tx.Sent.Count == 2);
        t.Now = t.Now.AddMinutes(59);
        Check("transient: still waiting at 59 minutes", te.Gate() == SkipReason.Backoff);
        t.Now = t.Now.AddMinutes(2);
        Check("transient: sends after the hour and resets the backoff", te.RunOnce() == 2 && t.Local.Failures == 0 && t.Local.NextTryUtc == null && te.Status().LastError == "");

        // rejected recipient
        var x = new AutoRig(); var bad = x.Add("INV-BAD", "gone@acme.example"); var good = x.Add("INV-OK", "ok@acme.example");
        x.Tx.Script.Enqueue(new SendResult(SendOutcome.RecipientRejected, "550 no such user"));
        var xe = x.Make();
        Check("rejected: the other invoices still go, the bad one needs attention", xe.RunOnce() == 1 && bad.RemindersSent == 0 && good.RemindersSent == 1 && xe.Attention().Count == 1 && xe.Attention()[0].Number == "INV-BAD" && xe.Status().Attention == 1);
        x.Now = x.Now.AddDays(1);
        Check("rejected: it is not retried to the same address", xe.RunOnce() == 0 && xe.Check(bad) == SkipReason.NeedsAttention);
        bad.ClientEmail = "fixed@acme.example"; xe.Confirm(bad.Id);   // a changed address waits until the user has seen it
        Check("rejected: a corrected address is tried again", xe.Check(bad) == SkipReason.None && xe.Attention().Count == 0 && xe.RunOnce() == 1 && bad.RemindersSent == 1);
    }

    static void AutoIdempotencyTests()
    {
        // intent that cannot be saved means no send
        var f = new AutoRig(); f.Add("INV-1"); f.LocalSaveFails = true;
        Check("idempotent: if the sending intent cannot be saved, nothing is sent", f.Make().RunOnce() == 0 && f.Tx.Sent.Count == 0);

        // crash after the server took it but before anything was recorded: Begin + transport, no Finish
        var r = new AutoRig(); var inv = r.Add("INV-1");
        var e1 = r.Make(); var job = e1.Begin();
        Check("idempotent: intent is on disk before the transport is called", job != null && AutoSendLocal.Load(r.Dir).Entries.Any(x => x.InvoiceId == inv.Id && x.State == SendState.Sending));
        r.Tx.Send(job!.Config, job.Password, job.Mail);   // the message left; the app dies here
        var local2 = AutoSendLocal.Load(r.Dir);
        var e2 = new AutoReminderEngine(r.Data, local2, r.Snooze, r.Tx, () => r.Now, TimeZoneInfo.Utc, () => AutoPw, r.Pdf, () => true, () => local2.Save(r.Dir), r.Log.Add);
        Check("idempotent: after the crash the same step is never auto-sent again", e2.RunOnce() == 0 && r.Tx.Sent.Count == 1 && e2.Check(inv) == SkipReason.NeedsAttention);
        Check("idempotent: the uncertain step is surfaced for the user", e2.Attention() is { Count: 1 } at && at[0].State == SendState.Uncertain && e2.Status().Attention == 1);
        r.Now = r.Now.AddDays(8);
        Check("idempotent: it stays blocked on later days too", e2.RunOnce() == 0 && r.Tx.Sent.Count == 1);
        e2.CountAsSent(e2.Attention()[0].Key);
        Check("idempotent: 'count it as sent' records the reminder once and clears the notice", inv.RemindersSent == 1 && e2.Attention().Count == 0);

        var r2 = new AutoRig(); var inv2 = r2.Add("INV-2"); var e3 = r2.Make(); var j3 = e3.Begin(); r2.Tx.Send(j3!.Config, j3.Password, j3.Mail);
        var l3 = AutoSendLocal.Load(r2.Dir); var e4 = new AutoReminderEngine(r2.Data, l3, r2.Snooze, r2.Tx, () => r2.Now, TimeZoneInfo.Utc, () => AutoPw, r2.Pdf, () => true, () => l3.Save(r2.Dir));
        e4.RunOnce(); e4.SendAgain(e4.Attention()[0].Key);
        Check("idempotent: 'send again' is the user's explicit choice and sends the step once more", e4.RunOnce() == 1 && r2.Tx.Sent.Count == 2 && inv2.RemindersSent == 1);

        // accepted but the invoice save did not happen: reconcile records it without sending
        var a = new AutoRig(); var ai = a.Add("INV-3"); var ae = a.Make(); var aj = ae.Begin();
        a.Tx.Send(aj!.Config, aj.Password, aj.Mail);
        var lx = AutoSendLocal.Load(a.Dir); lx.Entries.First(en => en.Key == aj.Key).State = SendState.Accepted; lx.Save(a.Dir);
        var l5 = AutoSendLocal.Load(a.Dir); var e5 = new AutoReminderEngine(a.Data, l5, a.Snooze, a.Tx, () => a.Now, TimeZoneInfo.Utc, () => AutoPw, a.Pdf, () => { a.DataSaves++; return true; }, () => l5.Save(a.Dir));
        Check("idempotent: an accepted-but-unrecorded step is recorded on restart, not resent", e5.RunOnce() == 0 && ai.RemindersSent == 1 && a.Tx.Sent.Count == 1 && a.DataSaves >= 1);

        // a failed invoice save after acceptance still never double-sends
        var s = new AutoRig(); var si = s.Add("INV-4"); s.Trust(); var se = new AutoReminderEngine(s.Data, s.Local, s.Snooze, s.Tx, () => s.Now, TimeZoneInfo.Utc, () => AutoPw, s.Pdf, () => false, () => s.Local.Save(s.Dir));
        se.RunOnce();
        Check("idempotent: even if saving the data file fails, the step is not sent twice", si.RemindersSent == 1 && s.Tx.Sent.Count == 1 && se.RunOnce() == 0);
    }

    static void AutoMcpTests()
    {
        var r = new AutoRig(); r.Data.Settings.AllowAiChanges = true;
        var blob = string.Join("\n", McpTools.Tools.Select(t => t.Name + " " + t.Description + " " + t.Schema.ToJsonString())).ToLowerInvariant();
        Check("mcp: no tool or schema mentions SMTP, auto-send or the client opt-out", !new[] { "smtp", "autosend", "auto-send", "auto_send", "noautoreminders", "app password" }.Any(blob.Contains));
        var before = System.Text.Json.JsonSerializer.Serialize(r.Data.Settings);
        var a = Tool("add_client", "{\"name\":\"McpCo\",\"email\":\"x@mcp.example\",\"smtp_host\":\"evil.example\",\"AutoSendReminders\":true,\"NoAutoReminders\":true,\"autosend\":true}");
        Check("mcp: extra arguments cannot switch on auto-send or change SMTP settings", System.Text.Json.JsonSerializer.Serialize(r.Data.Settings) == before && r.Data.Clients.All(c => !c.NoAutoReminders), a.ToString());
    }

    static void AutoLogAndStorageTests()
    {
        var r = new AutoRig(); var inv = r.Add("INV-LOG"); inv.Note = "SECRETBODYNOTE";
        r.Make().RunOnce();
        var all = string.Join("\n", r.Log);
        Check("log: one line per send with the invoice number and outcome", r.Log.Count > 0 && all.Contains("INV-LOG") && all.Contains("Accepted"));
        Check("log: never the password or the email body", !all.Contains(AutoPw) && !all.Contains("friendly reminder") && !all.Contains("SECRETBODYNOTE"));
        var disk = File.ReadAllText(Path.Combine(r.Dir, AutoSendLocal.FileName));
        Check("local state: no password and no email body on disk", !disk.Contains(AutoPw) && !disk.Contains("friendly reminder"));
        var json = System.Text.Json.JsonSerializer.Serialize(r.Data.Settings);
        Check("settings: the password is never part of the settings (main data file)", !json.Contains(AutoPw) && !json.ToLowerInvariant().Contains("password") && json.Contains("SmtpHost"));

        var dir = Path.Combine(Path.GetTempPath(), "tempo-smtpsecret-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        SecretStore.Set(dir, AutoReminders.PasswordKey, AutoPw);
        var raw = Encoding.UTF8.GetString(File.ReadAllBytes(SecretStore.PathIn(dir)));
        Check("secret: the SMTP password round-trips through DPAPI and is not in the file as text", SecretStore.Get(dir, AutoReminders.PasswordKey) == AutoPw && !raw.Contains(AutoPw));

        // sync: settings and the password never travel; the per-client opt-out does
        var w = new Workspace(); w.Settings.SmtpHost = "smtp.private.example"; w.Settings.SmtpUser = "me@private.example"; w.Clients.Add(new Client { Name = "Acme", NoAutoReminders = true });
        var res = Sync.Step(w, new SyncState(), Array.Empty<SyncFile>(), "dev1", "me", DateTime.UtcNow);
        var wire = System.Text.Json.JsonSerializer.Serialize(res.Own);
        Check("sync: SMTP settings are never in the synced file", !wire.Contains("smtp.private.example") && !wire.Contains("me@private.example"));
        Check("sync: the per-client opt-out is synced with the client", wire.Contains("NoAutoReminders"));

        // MCP: assistants cannot reach any of this
        var names = McpTools.Tools.Select(t => t.Name.ToLowerInvariant()).ToList();
        Check("mcp: no tool for SMTP settings, automatic sending or the sender device", !names.Any(n => n.Contains("smtp") || n.Contains("auto") || n.Contains("sender") || n.Contains("password") || n.Contains("setting") || n.Contains("config")), string.Join(",", names));
        Check("mcp: send_reminder still only returns text (no mail goes out)", McpTools.Tools.First(t => t.Name == "send_reminder").Description.Contains("NOTHING", StringComparison.OrdinalIgnoreCase) || McpTools.Tools.First(t => t.Name == "send_reminder").Description.Contains("never", StringComparison.OrdinalIgnoreCase));
    }

    static void AutoTransportTests()
    {
        // a fake SMTP server on loopback that does NOT offer STARTTLS: credentials must never be sent to it
        var lines = new List<string>();
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(() =>
        {
            try
            {
                using var c = listener.AcceptTcpClient(); c.ReceiveTimeout = 3000;
                using var ns = c.GetStream(); using var rd = new StreamReader(ns, Encoding.ASCII); using var wr = new StreamWriter(ns, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                wr.WriteLine("220 fake ESMTP");
                string? line;
                while ((line = rd.ReadLine()) != null)
                {
                    lock (lines) lines.Add(line);
                    if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase)) { wr.WriteLine("250-fake"); wr.WriteLine("250 AUTH PLAIN LOGIN"); }
                    else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase)) { wr.WriteLine("221 bye"); break; }
                    else wr.WriteLine("250 ok");
                }
            }
            catch { }
        });
        var cfg = new SmtpConfig("127.0.0.1", port, "StartTls", "me@studio.example", "me@studio.example", "Studio");
        var mail = new OutgoingMail { From = MailSafe.TryAddress("me@studio.example", "Studio")!, To = MailSafe.TryAddress("ap@acme.example")!, Subject = "s", Body = "b" };
        var res = new SmtpTransport().Send(cfg, AutoPw, mail);
        try { server.Wait(4000); } catch { }
        listener.Stop();
        string seen; lock (lines) seen = string.Join("\n", lines);
        Check("transport: a server without STARTTLS is refused and never receives credentials", res.Outcome == SendOutcome.ConfigError && !seen.Contains("AUTH", StringComparison.OrdinalIgnoreCase) && !seen.Contains(AutoPw) && !seen.Contains("MAIL FROM", StringComparison.OrdinalIgnoreCase), res.Outcome + " " + res.Detail + " / " + seen);
        Check("transport: a plaintext or 465 config is refused before any connection", new SmtpTransport().Send(cfg with { Security = "None" }, AutoPw, mail).Outcome == SendOutcome.ConfigError && new SmtpTransport().Send(cfg with { Port = 465 }, AutoPw, mail).Outcome == SendOutcome.ConfigError);
        Check("transport: the failure detail never contains the password", !res.Detail.Contains(AutoPw));
    }
}
