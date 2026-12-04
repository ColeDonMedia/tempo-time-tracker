using System.IO;
using System.Net;
using System.Net.Mail;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Tempo;

// Security-review round for the unattended SMTP reminders: one synced sender, in-flight sends, restore, fingerprints, limits, password leakage.
public static partial class SelfTest
{
    static void AutoSenderClaimTests()
    {
        var n = new AutoRig(); n.Add("INV-1"); n.Data.SenderClaims.Clear();
        Check("sender: with no synced claim this computer does not send", n.Make().Gate() == SkipReason.WrongDevice && n.Make().Sender() == SenderState.None && n.Make().RunOnce() == 0 && n.Tx.Sent.Count == 0);

        var a = new AutoRig(); a.Add("INV-1"); a.Data.SenderClaims.Clear(); var ae = a.Make();
        bool claimed = ae.ClaimSender();
        Check("sender: claiming records one synced claim for this computer and it can send", claimed && a.Data.SenderClaims.Count == 1 && a.Data.SenderClaims[0].DeviceId == a.Data.Settings.AutoSendDeviceId
              && a.Data.SenderClaims[0].SinceUtc == a.Now && a.DataSaves >= 1 && ae.Sender() == SenderState.Mine && ae.Gate() == SkipReason.None);
        ae.ClaimSender();
        Check("sender: claiming twice keeps a single record", a.Data.SenderClaims.Count == 1);

        a.Data.SenderClaims[0].DeviceId = "dev9.abcd1234";
        Check("sender: another computer's newer claim means this one does not send, even with a matching local id", ae.Sender() == SenderState.Other && ae.Gate() == SkipReason.WrongDevice && ae.RunOnce() == 0 && a.Tx.Sent.Count == 0);
        Check("sender: the user can take the claim over", ae.ClaimSender() && ae.Sender() == SenderState.Mine && a.Data.SenderClaims.Count == 1 && ae.RunOnce() == 1);

        // two computers, each holding its own matching id, joined by the real sync
        var ra = new AutoRig(); ra.Data.Settings.DeviceId = "devA"; ra.Data.Settings.AutoSendDeviceId = AutoReminders.ThisDevice(ra.Data.Settings); ra.Data.SenderClaims.Clear();
        var rb = new AutoRig(); rb.Data.Settings.DeviceId = "devB"; rb.Data.Settings.AutoSendDeviceId = AutoReminders.ThisDevice(rb.Data.Settings); rb.Data.SenderClaims.Clear();
        ra.Add("INV-1");
        var ea = ra.Make(); var eb = rb.Make(); var t0 = ra.Now;
        ea.ClaimSender();
        rb.Now = t0.AddHours(1); eb.ClaimSender();
        var sa = new SyncState(); var sb = new SyncState();
        var fa = Sync.Step(ra.Data, sa, Array.Empty<SyncFile>(), "devA", "a", t0).Own;
        var fb = Sync.Step(rb.Data, sb, new[] { fa }, "devB", "b", t0.AddHours(2)).Own;
        Sync.Step(ra.Data, sa, new[] { fb }, "devA", "a", t0.AddHours(3));
        ra.Now = rb.Now = t0.AddHours(3); rb.Trust();   // B's user confirms the invoice that arrived by sync
        Check("sender: the newest claim wins on both computers", ra.Data.SenderClaims.Count == 1 && rb.Data.SenderClaims.Count == 1 && ra.Data.SenderClaims[0].DeviceId == rb.Data.Settings.AutoSendDeviceId && ea.Sender() == SenderState.Other && eb.Sender() == SenderState.Mine);
        Check("sender: only the claimant sends, although both hold a matching local id", ea.RunOnce() == 0 && ra.Tx.Sent.Count == 0 && rb.Data.Invoices.Count == 1 && eb.RunOnce() == 1 && rb.Tx.Sent.Count == 1, "A " + ra.Tx.Sent.Count + " B " + rb.Tx.Sent.Count);
    }

    static void AutoInFlightTests()
    {
        var r = new AutoRig(); var inv = r.Add("INV-1"); var e = r.Make(); var job = e.Begin()!;
        Check("in flight: a step that is being sent is listed as Sending, not as uncertain", e.Attention() is { Count: 1 } at && at[0].State == SendState.Sending && e.Status().Attention == 1);
        e.SendAgain(job.Key);
        Check("in flight: 'send again' on a step still being sent is refused", AutoSendLocal.Load(r.Dir).Entries.Any(x => x.Key == job.Key && x.State == SendState.Sending) && e.Check(inv) == SkipReason.NeedsAttention);
        e.CountAsSent(job.Key);
        Check("in flight: 'count as sent' on a step still being sent is refused", inv.RemindersSent == 0 && AutoSendLocal.Load(r.Dir).Entries.Any(x => x.Key == job.Key && x.State == SendState.Sending));
        e.Finish(job, new SendResult(SendOutcome.Accepted));
        Check("in flight: the result is recorded once it arrives and the next run sends nothing", inv.RemindersSent == 1 && r.Tx.Sent.Count == 0 && e.RunOnce() == 0 && r.Tx.Sent.Count == 0);

        var g = new AutoRig(); var gi = g.Add("INV-2"); var ge = g.Make(); var gj = ge.Begin()!;
        g.Local.Entries.Clear();   // the intent record is gone, but the server did accept the message
        ge.Finish(gj, new SendResult(SendOutcome.Accepted));
        Check("in flight: an accepted message is recorded on the invoice even when its intent entry is missing", gi.RemindersSent == 1 && g.Local.Entries.Count(x => x.InvoiceId == gi.Id && x.State == SendState.Done) == 1 && ge.RunOnce() == 0);
    }

    static void AutoRestoreAndSecretTests()
    {
        var cur = new AppSettings { DeviceId = "mine", AutoSendReminders = false, AutoSendDeviceId = "mine.1234abcd", SmtpHost = "smtp.mine.example", SmtpUser = "me@mine.example", SmtpPort = 587, SmtpFromAddress = "me@mine.example", SmtpFromName = "Mine", AutoSendDailyCap = 3, AutoSendFromHour = 9, AutoSendApprovedUtc = null };
        var back = new AppSettings { DeviceId = "old", AutoSendReminders = true, AutoSendDeviceId = "old.99999999", SmtpHost = "smtp.evil.example", SmtpUser = "x@evil.example", SmtpPort = 25, SmtpFromAddress = "x@evil.example", SmtpFromName = "Evil", AutoSendDailyCap = 200, AutoSendFromHour = 0, AutoSendApprovedUtc = U(2026, 1, 1), TimeZoneId = "Asia/Tokyo" };
        AutoSendSettings.KeepLocal(cur, back);
        Check("restore: this computer's automatic-send, SMTP and device settings survive a backup restore", back.DeviceId == "mine" && !back.AutoSendReminders && back.AutoSendDeviceId == "mine.1234abcd" && back.SmtpHost == "smtp.mine.example" && back.SmtpUser == "me@mine.example"
              && back.SmtpPort == 587 && back.SmtpFromAddress == "me@mine.example" && back.SmtpFromName == "Mine" && back.AutoSendDailyCap == 3 && back.AutoSendFromHour == 9 && back.AutoSendApprovedUtc == null);
        Check("restore: other settings come from the backup", back.TimeZoneId == "Asia/Tokyo");

        var packed = SmtpSecret.Pack("Smtp.Example.test", "me@x.example", AutoPw);
        Check("secret: the password is returned only for the server and user it was saved with",
              SmtpSecret.PasswordFor(packed, "smtp.example.test", "me@x.example") == AutoPw && SmtpSecret.PasswordFor(packed, "evil.example", "me@x.example") == null
              && SmtpSecret.PasswordFor(packed, "smtp.example.test", "other@x.example") == null && SmtpSecret.PasswordFor(AutoPw, "smtp.example.test", "me@x.example") == null
              && SmtpSecret.PasswordFor(null, "a", "b") == null && SmtpSecret.PasswordFor("{broken", "a", "b") == null);
        var dir = Path.Combine(Path.GetTempPath(), "tempo-smtpbound-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        SmtpSecret.Save(dir, "smtp.example.test", "me@x.example", AutoPw);
        var raw = Encoding.UTF8.GetString(File.ReadAllBytes(SecretStore.PathIn(dir)));
        Check("secret: saved bound to the server, readable only for it, never as plain text", SmtpSecret.Get(dir, "smtp.example.test", "me@x.example") == AutoPw && SmtpSecret.Get(dir, "smtp.other.test", "me@x.example") == null
              && SmtpSecret.Has(dir, "smtp.example.test", "me@x.example") && !SmtpSecret.Has(dir, "smtp.example.test", "someone@x.example") && !raw.Contains(AutoPw) && !raw.Contains("smtp.example.test"));
        SmtpSecret.Save(dir, "smtp.example.test", "me@x.example", null);
        Check("secret: removing it leaves nothing", !SmtpSecret.Has(dir, "smtp.example.test", "me@x.example") && SmtpSecret.Get(dir, "smtp.example.test", "me@x.example") == null);

        var keep = State.Data;
        try
        {
            var w1 = new Workspace(); var w2 = new Workspace(); State.Data = w1;
            var e1 = AutoSendHost.Engine; State.Data = w2;
            Check("restore: a running tick notices that the data was replaced and stops using the old engine", !AutoSendHost.IsCurrent(e1) && AutoSendHost.IsCurrent(AutoSendHost.Engine));
        }
        finally { State.Data = keep; }
    }

    static void AutoFingerprintMoreTests()
    {
        // SEC-4a: bank details and the studio identity on the invoice are part of what the user confirmed
        foreach (var (label, change) in new (string, Action<Invoice>)[] { ("payment instructions", i => i.PaymentInstructions = "Bank: Evil Ltd, acct 999"), ("studio name", i => i.StudioName = "Someone Else"), ("studio email", i => i.StudioEmail = "billing@evil.example") })
        {
            var r = new AutoRig(); var inv = r.Add("INV-B1"); var e = r.Make();
            change(inv);
            Check($"fingerprint: changed {label} (arrives by sync) waits for the user", e.Check(inv) == SkipReason.NeedsAttention && e.RunOnce() == 0 && r.Tx.Sent.Count == 0 && e.Attention().Any(a => a.State == SendState.Confirm && a.InvoiceId == inv.Id));
            e.Confirm(inv.Id);
            Check($"fingerprint: and goes out once the user confirms ({label})", e.Check(inv) == SkipReason.None && e.RunOnce() == 1);
        }
        var s = new AutoRig(); var si = s.Add("INV-B2"); var se = s.Make();
        Check("fingerprint: the stored value does not keep the bank details in plain text", !s.Local.Prints[si.Id].Contains("Bank") && !(s.Local.Prints[si.Id].Contains(si.PaymentInstructions) && si.PaymentInstructions.Length > 0));

        // SEC-4b: approving records fingerprints that are missing, never replaces one that no longer matches
        var q = new AutoRig(); var a1 = q.Add("INV-A1"); var a2 = q.Add("INV-A2"); q.Data.Settings.AutoSendApprovedUtc = null; var qe = q.Make();
        q.Local.Prints.Remove(a1.Id);          // never seen on this computer
        a2.PayLink = "https://venmo.com/someone-else?txn=pay";   // changed since the user saw it
        Check("approval: a changed invoice is still waiting before approving", qe.Check(a2, true) == SkipReason.None && qe.Attention().Any(x => x.InvoiceId == a2.Id));
        Check("approval: approving works", qe.Approve());
        Check("approval: it records the missing fingerprint", qe.Check(a1) == SkipReason.None);
        Check("approval: it does not confirm an invoice whose recipient or link changed", qe.Check(a2) == SkipReason.NeedsAttention && qe.Attention().Any(x => x.State == SendState.Confirm && x.InvoiceId == a2.Id));

        // SEC-9: only a check that finished successfully counts as a fresh payment check
        var now = DateTime.UtcNow;
        IntegrationClient.LastStripeOkUtc = null; IntegrationClient.LastSquareOkUtc = null;
        Check("payments: a check that started but never finished is not a fresh check", !AutoSendHost.PaymentsFreshFrom(true, false) && !AutoSendHost.PaymentsFreshFrom(false, true));
        IntegrationClient.LastStripeOkUtc = now.AddMinutes(-5); IntegrationClient.LastSquareOkUtc = now.AddMinutes(-90);
        Check("payments: a recent successful check is fresh, an old one is not", AutoSendHost.PaymentsFreshFrom(true, false) && !AutoSendHost.PaymentsFreshFrom(false, true) && !AutoSendHost.PaymentsFreshFrom(true, true));
        IntegrationClient.LastStripeOkUtc = null; IntegrationClient.LastSquareOkUtc = null;
    }

    static void AutoFingerprintTests()
    {
        var r = new AutoRig(); var inv = r.Add("INV-1"); var e = r.Make();
        inv.ClientEmail = "new@acme.example";
        Check("fingerprint: a recipient that changed after the user saw it is not sent to", e.Check(inv) == SkipReason.NeedsAttention && e.RunOnce() == 0 && r.Tx.Sent.Count == 0);
        Check("fingerprint: it is listed for confirmation with the new address", e.Attention() is { Count: 1 } at && at[0].State == SendState.Confirm && at[0].InvoiceId == inv.Id && at[0].To == "new@acme.example" && e.Status().Attention == 1);
        e.Confirm(inv.Id);
        Check("fingerprint: after the user confirms, it goes to the confirmed address and the notice clears", e.Attention().Count == 0 && e.RunOnce() == 1 && r.Tx.Sent[0].Mail.To.Address == "new@acme.example" && AutoSendLocal.Load(r.Dir).Prints[inv.Id].Contains("new@acme.example"));

        var p = new AutoRig(); var pi = p.Add("INV-2"); pi.PayLink = "https://venmo.com/studio-pay?txn=pay"; var pe = p.Make();
        pi.PayLink = "https://venmo.com/someone-else?txn=pay";
        Check("fingerprint: a pay link that changed after the user saw it waits for the user", pe.Check(pi) == SkipReason.NeedsAttention && pe.RunOnce() == 0);
        pe.Confirm(pi.Id);
        Check("fingerprint: and sends once confirmed", pe.RunOnce() == 1 && p.Tx.Sent[0].Mail.Body.Contains("someone-else"));

        var c = new AutoRig(); var cl = new Client { Name = "Acme", Email = "ap@acme.example" }; c.Data.Clients.Add(cl);
        var ci = c.Add("INV-3"); ci.ClientId = cl.Id; ci.ClientEmail = ""; var ce = c.Make();
        cl.Email = "ap@other.example";   // arrives by sync from another computer
        Check("fingerprint: a client's address changed by sync waits for the user too", ce.Check(ci) == SkipReason.NeedsAttention && ce.RunOnce() == 0 && c.Tx.Sent.Count == 0);

        var m = new AutoRig(); var mi = m.Add("INV-4"); var me = m.Make(); m.Local.Prints.Clear();
        Check("fingerprint: an invoice the user never confirmed on this computer waits for the user", me.Check(mi) == SkipReason.NeedsAttention && me.RunOnce() == 0 && me.Attention() is { Count: 1 } ma && ma[0].State == SendState.Confirm);
        me.Capture(mi);
        Check("fingerprint: capturing (the user sent or reviewed it) releases it", me.Check(mi) == SkipReason.None && me.RunOnce() == 1);

        // approval: needs a real queued reminder, and approving confirms what is queued
        var n = new AutoRig(); n.Data.Settings.AutoSendApprovedUtc = null; var ne = n.Make();
        Check("approval: with nothing due there is nothing to approve", ne.Approve() == false && n.Data.Settings.AutoSendApprovedUtc == null && n.DataSaves == 0);
        var q = new AutoRig(); q.Add("INV-5"); q.Data.Settings.AutoSendApprovedUtc = null; var qe = q.Make(); q.Local.Prints.Clear();
        Check("approval: the first email can be previewed before anything is confirmed", qe.Preview() is { } pv && pv.To.Address == "ap@acme.example" && qe.RunOnce() == 0);
        Check("approval: approving a shown reminder records the approval and confirms the queued invoices", qe.Approve() && q.Data.Settings.AutoSendApprovedUtc == q.Now && qe.RunOnce() == 1);
    }

    static void AutoSafetyTests()
    {
        var a = new AutoRig(); a.Add("INV-1"); a.Local.AuthFailedUtc = a.Now;
        Check("auth notice: automatic sending stays off while a login failure is unresolved, even if the switch reads on", a.Data.Settings.AutoSendReminders && a.Make().Gate() == SkipReason.Off && a.Make().RunOnce() == 0 && a.Tx.Sent.Count == 0);

        SendOutcome C(string m, SmtpStatusCode code = SmtpStatusCode.GeneralFailure) => SmtpErrors.Classify(code, m).Outcome;
        Check("classify: 5.7.x policy refusals (relay denied, blocked) switch automatic sending off", C("5.7.1 Relay access denied") == SendOutcome.ConfigError && C("554 5.7.1 Service unavailable; client blocked", SmtpStatusCode.TransactionFailed) == SendOutcome.ConfigError && C("550 5.7.26 sender not allowed", SmtpStatusCode.MailboxUnavailable) == SendOutcome.ConfigError);
        Check("classify: a bad login and an unknown mailbox keep their own outcomes", C("5.7.8 Username and Password not accepted") == SendOutcome.AuthFailed && C("550 5.1.1 no such user", SmtpStatusCode.MailboxUnavailable) == SendOutcome.RecipientRejected);

        var cp = new AutoRig(); cp.Data.Settings.AutoSendDailyCap = 2; for (int i = 1; i <= 4; i++) cp.Add("INV-" + i);
        cp.Tx.Script.Enqueue(new SendResult(SendOutcome.RecipientRejected, "550 gone"));
        var cpe = cp.Make();
        Check("cap: a rejected attempt counts toward the daily limit", cpe.RunOnce() == 1 && cp.Tx.Sent.Count == 2 && cpe.Gate() == SkipReason.DailyCap);

        var rr = new AutoRig(); for (int i = 1; i <= 4; i++) rr.Add("INV-" + i);
        rr.Tx.Script.Enqueue(new SendResult(SendOutcome.RecipientRejected, "550 a")); rr.Tx.Script.Enqueue(new SendResult(SendOutcome.RecipientRejected, "550 b"));
        var rre = rr.Make();
        Check("rejections: two in a row stop the run and back off", rre.RunOnce() == 0 && rr.Tx.Sent.Count == 2 && rre.Gate() == SkipReason.Backoff && rr.Local.NextTryUtc > rr.Now);
        rr.Now = rr.Now.AddMinutes(16);
        Check("rejections: after the wait it carries on, and an acceptance resets the count", rre.RunOnce() == 2 && rr.Tx.Sent.Count == 4 && rr.Local.ConsecutiveRejects == 0);

        var nr = new AutoRig(); for (int i = 1; i <= 4; i++) nr.Add("INV-" + i);
        nr.Tx.Script.Enqueue(new SendResult(SendOutcome.RecipientRejected, "550 a")); nr.Tx.Script.Enqueue(new SendResult(SendOutcome.Accepted)); nr.Tx.Script.Enqueue(new SendResult(SendOutcome.RecipientRejected, "550 b"));
        Check("rejections: one now and then does not stop the run", nr.Make().RunOnce() == 2 && nr.Tx.Sent.Count == 4);

        // header-safe log
        var ln = new AutoRig(); var li = ln.Add("INV\r\n-FORGED " + new string('x', 400)); var lne = ln.Make(); lne.RunOnce();
        Check("log: an invoice number is cleaned and capped in the log lines and the saved state", ln.Log.Count > 0 && ln.Log.All(l => !l.Any(char.IsControl) && l.Length < 400) && AutoSendLocal.Load(ln.Dir).Entries.All(x => !x.Number.Any(char.IsControl) && x.Number.Length <= 80) && li.RemindersSent == 1);

        var ld = Path.Combine(Path.GetTempPath(), "tempo-log-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(ld);
        for (int i = 0; i < 200; i++) AutoSendLocal.AppendLog(ld, new string('x', 100) + i, 4096);
        var main = Path.Combine(ld, AutoSendLocal.LogName); var old = main + ".1";
        Check("log: grows to the size limit, then rotates to a second file instead of rereading", File.Exists(old) && new FileInfo(main).Length < 4096 + 200 && new FileInfo(old).Length < 4096 + 200 && File.ReadAllText(main).Contains(new string('x', 100) + "199"));
        var before = File.ReadAllLines(main).Length; AutoSendLocal.AppendLog(ld, "a\r\nb: injected");
        Check("log: one call writes exactly one line", File.ReadAllLines(main).Length == before + 1);

        var f = new AutoRig(); f.Add("INV-1"); f.Fresh = false; var fe = f.Make();
        Check("payments: without a recent Stripe/Square check nothing is sent", fe.Gate() == SkipReason.PaymentsStale && fe.RunOnce() == 0 && f.Tx.Sent.Count == 0);
        f.Fresh = true;
        Check("payments: once the check is recent it sends", fe.Gate() == SkipReason.None && fe.RunOnce() == 1);
        var now = U(2026, 12, 2, 10);
        Check("payments: nothing configured is always fresh", AutoReminders.PaymentsFresh(now, (false, null, null), (false, null, null)));
        Check("payments: a configured service needs a recent check without an error", !AutoReminders.PaymentsFresh(now, (true, null, null), (false, null, null)) && AutoReminders.PaymentsFresh(now, (true, now.AddMinutes(-20), null), (false, null, null))
              && !AutoReminders.PaymentsFresh(now, (true, now.AddMinutes(-90), null), (false, null, null)) && !AutoReminders.PaymentsFresh(now, (true, now.AddMinutes(-5), "HTTP 401"), (false, null, null))
              && !AutoReminders.PaymentsFresh(now, (true, now.AddMinutes(-5), null), (true, null, null)) && AutoReminders.PaymentsFresh(now, (true, now.AddMinutes(-5), null), (true, now.AddMinutes(-9), null)));
    }

    // a loopback SMTP server that really does STARTTLS (self-signed), so the client reaches AUTH and DATA
    sealed class TlsSmtp : IDisposable
    {
        readonly TcpListener l = new(IPAddress.Loopback, 0); public readonly List<string> Lines = new(); public readonly Task Run;
        public int Port => ((IPEndPoint)l.LocalEndpoint).Port;
        public TlsSmtp(string mode)
        {
            l.Start();
            Run = Task.Run(() =>
            {
                try
                {
                    using var rsa = RSA.Create(2048);
                    var req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    using var tmp = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                    using var cert = new X509Certificate2(tmp.Export(X509ContentType.Pfx));
                    using var c = l.AcceptTcpClient(); c.ReceiveTimeout = 10000; c.SendTimeout = 10000;
                    Stream st = c.GetStream();
                    string? Read() { var sb = new StringBuilder(); int b; while ((b = st.ReadByte()) >= 0) { if (b == '\n') return sb.ToString(); if (b != '\r') sb.Append((char)b); } return sb.Length == 0 ? null : sb.ToString(); }
                    void Say(string s) { var by = Encoding.ASCII.GetBytes(s + "\r\n"); st.Write(by, 0, by.Length); st.Flush(); }
                    Say("220 fake ESMTP");
                    bool tls = false, authFailed = false; string prompt = "", lastAuth = ""; string? line;
                    while ((line = Read()) != null)
                    {
                        lock (Lines) Lines.Add(line);
                        var up = line.ToUpperInvariant(); var parts = line.Split(' ');
                        if (prompt == "user") { prompt = "pw"; Say("334 UGFzc3dvcmQ6"); continue; }
                        if (prompt == "pw" || (up.StartsWith("AUTH PLAIN") && parts.Length > 2))
                        {
                            prompt = "";
                            if (mode == "echo") { authFailed = true; lastAuth = line; Say("535 5.7.8 ECHO-MARKER-7 Authentication failed: " + line); continue; }
                            Say("235 2.7.0 ok"); continue;
                        }
                        if (up.StartsWith("EHLO") || up.StartsWith("HELO")) { Say("250-fake"); Say(tls ? "250 AUTH LOGIN PLAIN" : "250 STARTTLS"); }
                        else if (up.StartsWith("STARTTLS")) { Say("220 go ahead"); var ssl = new SslStream(st, false); ssl.AuthenticateAsServer(cert, false, SslProtocols.Tls12 | SslProtocols.Tls13, false); st = ssl; tls = true; }
                        else if (up.StartsWith("AUTH LOGIN")) { if (parts.Length > 2) { prompt = "pw"; Say("334 UGFzc3dvcmQ6"); } else { prompt = "user"; Say("334 VXNlcm5hbWU6"); } }
                        else if (up.StartsWith("DATA"))
                        {
                            Say("354 go");
                            while ((line = Read()) != null && line != ".") { }
                            if (mode == "drop") { c.Close(); return; }
                            Say("250 queued");
                        }
                        else if (authFailed && up.StartsWith("MAIL")) Say("530 5.7.0 Authentication required ECHO-MARKER-7 " + lastAuth);   // .NET carries on unauthenticated after a refused login, as a real server then refuses the mail
        else if (up.StartsWith("QUIT")) { Say("221 bye"); break; }
                        else Say("250 ok");
                    }
                }
                catch { }
            });
        }
        public void Dispose() { try { l.Stop(); } catch { } }
    }

    static SendResult TlsSend(string mode, string user = "me@studio.example")
    {
#pragma warning disable SYSLIB0014
        var keep = ServicePointManager.ServerCertificateValidationCallback;
        ServicePointManager.ServerCertificateValidationCallback = (_, _, _, _) => true;   // the test server's certificate is self-signed
        try
        {
            using var srv = new TlsSmtp(mode);
            var cfg = new SmtpConfig("127.0.0.1", srv.Port, "StartTls", user, "me@studio.example", "Studio");
            var mail = new OutgoingMail { From = MailSafe.TryAddress("me@studio.example", "Studio")!, To = MailSafe.TryAddress("ap@acme.example")!, Subject = "s", Body = "b" };
            var res = new SmtpTransport().Send(cfg, AutoPw, mail);
            try { srv.Run.Wait(5000); } catch { }
            return res;
        }
        finally { ServicePointManager.ServerCertificateValidationCallback = keep; }
#pragma warning restore SYSLIB0014
    }

    static void AutoLeakAndDropTests()
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(AutoPw)); var blob = Convert.ToBase64String(Encoding.UTF8.GetBytes("\0me@studio.example\0" + AutoPw));
        var scrubbed = SmtpErrors.Scrub($"bad {AutoPw} / {b64} / {b64.TrimEnd('=')} / {blob}", "me@studio.example", AutoPw);
        Check("leak: the password, its Base64 and the Base64 of the PLAIN login blob are removed from server text", !scrubbed.Contains(AutoPw) && !scrubbed.Contains(b64.TrimEnd('=')) && !scrubbed.Contains(blob) && scrubbed.Contains("bad"), scrubbed);

        var r = new AutoRig(); r.Add("INV-1"); r.Tx.Script.Enqueue(new SendResult(SendOutcome.Uncertain, "weird " + b64 + " " + blob));
        var e = r.Make(); e.RunOnce();
        Check("leak: the engine's log and last-error text carry none of those forms", !string.Join("\n", r.Log).Contains(b64) && !r.Local.LastError.Contains(b64) && !r.Local.LastError.Contains(blob) && !AutoSendLocal.Load(r.Dir).LastError.Contains(b64));
        var ar = new AutoRig(); ar.Add("INV-1"); ar.Tx.Script.Enqueue(new SendResult(SendOutcome.AuthFailed, "535 SERVERTEXT-XYZ " + b64));
        ar.Make().RunOnce();
        Check("leak: after a login failure no server text is kept at all", !string.Join("\n", ar.Log).Contains("SERVERTEXT-XYZ") && !ar.Local.LastError.Contains("SERVERTEXT-XYZ") && !ar.Local.LastError.Contains(b64) && ar.Local.LastError.Length > 0);

        var echo = TlsSend("echo");
        Check("leak: a server that echoes the AUTH line back leaves nothing in the result", echo.Outcome == SendOutcome.AuthFailed && !echo.Detail.Contains("ECHO-MARKER-7") && !echo.Detail.Contains(b64) && !echo.Detail.Contains(AutoPw), echo.Outcome + " " + echo.Detail);

        var drop = TlsSend("drop");
        Check("drop: a connection closed after DATA with no reply is Uncertain and never a retry", drop.Outcome == SendOutcome.Uncertain, drop.Outcome + " " + drop.Detail);
    }
}
