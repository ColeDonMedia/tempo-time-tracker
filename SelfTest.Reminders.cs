namespace Tempo;

// Payment reminder model, pay-link resolver, client contact and receivable tests (UI-free). Called from PaymentTests().
public static partial class SelfTest
{
    static Invoice Sent(string no, DateTime dueUtc, DateTime? sentUtc, string email = "ap@acme.example") =>
        new() { Number = no, ClientName = "Acme", ClientEmail = email, Kind = "Invoice", Status = "Issued", Total = 100m, DueUtc = dueUtc, SentUtc = sentUtc, TimeZoneId = "UTC" };

    static ReminderLocal SnoozedAt(Invoice i, DateTime utc) { var l = new ReminderLocal(); l.Snooze(i.Id, utc); return l; }

    /// <summary>The reminder model: due until handled, local per-device bookkeeping, sent gating, max count, consent.</summary>
    static void ReminderModelTests()
    {
        var utc = TimeZoneInfo.Utc;
        var s = new AppSettings { PaymentReminders = true };
        var due = U(2026, 11, 20, 12);

        // due until handled: a notice never consumes it
        var a = Sent("INV-1", due, U(2026, 10, 1));
        var loc = new ReminderLocal();
        Check("model: due today is due", PaymentReminders.Due(a, s, U(2026, 11, 20, 9), utc, loc) is { Kind: ReminderKind.DueToday });
        loc.MarkNoticed(a.Id, U(2026, 11, 20, 9));
        Check("model: a notice does not handle the reminder", PaymentReminders.Due(a, s, U(2026, 11, 20, 18), utc, loc) is { Kind: ReminderKind.DueToday });
        var up = Sent("INV-2", due, U(2026, 10, 1)); var upLoc = new ReminderLocal(); upLoc.MarkNoticed(up.Id, U(2026, 11, 17, 9));
        Check("model: an upcoming reminder stays due on later days until handled", PaymentReminders.Due(up, s, U(2026, 11, 18, 9), utc, upLoc) is { Kind: ReminderKind.Upcoming, Days: 2 });
        Check("model: snoozing skips only that step", PaymentReminders.Due(up, s, U(2026, 11, 18, 9), utc, SnoozedAt(up, U(2026, 11, 18, 8))) == null
              && PaymentReminders.Due(up, s, U(2026, 11, 20, 9), utc, SnoozedAt(up, U(2026, 11, 18, 8))) is { Kind: ReminderKind.DueToday });
        a.RemindersSent = 1; a.LastReminderUtc = U(2026, 11, 20, 10);
        Check("model: composing the email handles it", PaymentReminders.Due(a, s, U(2026, 11, 20, 18), utc, loc) == null);

        // what Mailer did decides whether it counts
        var m = Sent("INV-3", due, U(2026, 10, 1));
        Check("record: a cancelled compose changes nothing", !InvoiceEmail.Record(m, MailResult.Cancelled, true, U(2026, 11, 20, 9)) && m.RemindersSent == 0 && m.LastReminderUtc == null && m.SentUtc == U(2026, 10, 1));
        Check("record: a composed reminder counts once and stamps the date", InvoiceEmail.Record(m, MailResult.Composed, true, U(2026, 11, 20, 9)) && m.RemindersSent == 1 && m.LastReminderUtc == U(2026, 11, 20, 9));
        Check("record: the mailto fallback counts as composed", InvoiceEmail.Record(m, MailResult.Fallback, true, U(2026, 11, 27, 9)) && m.RemindersSent == 2);
        var inv = new Invoice { Number = "INV-4", Status = "Issued", Total = 50m };
        Check("record: a cancelled invoice email does not mark it sent", !InvoiceEmail.Record(inv, MailResult.Cancelled, false, U(2026, 11, 1, 9)) && inv.SentUtc == null);
        Check("record: a composed invoice email marks it sent (not a reminder)", InvoiceEmail.Record(inv, MailResult.Composed, false, U(2026, 11, 1, 9)) && inv.SentUtc == U(2026, 11, 1, 9) && inv.RemindersSent == 0 && inv.LastReminderUtc == null);
        InvoiceEmail.Record(inv, MailResult.Composed, false, U(2026, 11, 5, 9));
        Check("record: the first send time is kept", inv.SentUtc == U(2026, 11, 1, 9));

        // max count
        var mx = Sent("INV-5", due, U(2026, 10, 1)); mx.RemindersSent = 5; mx.LastReminderUtc = U(2026, 11, 1);
        Check("max: at the max there is no due entry, no notice and no next date", PaymentReminders.Due(mx, s, U(2026, 12, 30, 9), utc) == null
              && PaymentReminders.Pending(new[] { mx }, s, U(2026, 12, 30, 9), utc).Count == 0 && PaymentReminders.NextDate(mx, s, U(2026, 12, 30, 9), utc) == null);

        // sent gating
        var never = Sent("INV-6", due, null);
        Check("sent: a never-sent invoice gets no reminders", PaymentReminders.Due(never, s, U(2026, 11, 20, 9), utc) == null && !PaymentReminders.Applies(never, s) && !PaymentReminders.Sent(never));
        var viaCount = Sent("INV-7", due, null); viaCount.RemindersSent = 1; viaCount.LastReminderUtc = U(2026, 11, 1);
        var viaSquare = Sent("INV-8", due, null); viaSquare.SquareInvoiceId = "sq-1";
        Check("sent: SentUtc, a reminder already sent or a Square invoice each count as sent", PaymentReminders.Sent(Sent("x", due, U(2026, 11, 1))) && PaymentReminders.Sent(viaCount) && PaymentReminders.Sent(viaSquare));
        var late = Sent("INV-9", due, U(2026, 11, 18, 9));   // sent inside the 3-day window
        Check("sent: the before-due step is skipped when it was sent inside that window", PaymentReminders.Due(late, s, U(2026, 11, 19, 9), utc) == null && PaymentReminders.Due(late, s, U(2026, 11, 20, 9), utc) is { Kind: ReminderKind.DueToday });
        var early = Sent("INV-10", due, U(2026, 11, 10, 9));
        Check("sent: sent before the window keeps the before-due step", PaymentReminders.Due(early, s, U(2026, 11, 17, 9), utc) is { Kind: ReminderKind.Upcoming, Days: 3 });
        var sameDay = Sent("INV-11", due, U(2026, 11, 20, 9));
        Check("sent: the first reminder is never earlier than a day after sending", PaymentReminders.Due(sameDay, s, U(2026, 11, 20, 15), utc) == null
              && PaymentReminders.Due(Sent("INV-12", due, U(2026, 11, 19, 15)), s, U(2026, 11, 20, 9), utc) is { Kind: ReminderKind.DueToday });

        // Square consent: Square sends its own reminders when it is allowed to
        var sqOn = new AppSettings { PaymentReminders = true, SquareReminders = true };
        Check("square: a Square invoice is left out of Tempo's reminders when Square reminders are on, and counted when they are off",
              PaymentReminders.Due(viaSquare, sqOn, U(2026, 11, 20, 9), utc) == null && !PaymentReminders.Applies(viaSquare, sqOn)
              && PaymentReminders.Due(viaSquare, s, U(2026, 11, 20, 9), utc) is { Kind: ReminderKind.DueToday });
        Check("square: Square reminders default to off", !new AppSettings().SquareReminders);

        // the per-device store: once a day, never on the invoice, atomic file, forgiving load
        var id = "inv-1"; var l2 = new ReminderLocal();
        l2.MarkNoticed(id, U(2026, 11, 20, 9));
        Check("local: one notice per invoice per local day", !l2.NoticeAllowed(id, U(2026, 11, 20, 15), utc) && l2.NoticeAllowed(id, U(2026, 11, 21, 8), utc) && l2.NoticeAllowed("other", U(2026, 11, 20, 15), utc));
        var minus5 = TimeZoneInfo.CreateCustomTimeZone("t-5", TimeSpan.FromHours(-5), "t-5", "t-5");
        var l3 = new ReminderLocal(); l3.MarkNoticed(id, U(2026, 11, 21, 3));   // Nov 20, 22:00 local
        Check("local: the day is the local day", !l3.NoticeAllowed(id, U(2026, 11, 21, 4), minus5) && l3.NoticeAllowed(id, U(2026, 11, 21, 6), minus5));
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tempo-rl-" + Guid.NewGuid().ToString("N"));
        try
        {
            l2.Snooze("inv-2", U(2026, 11, 21, 9));
            l2.Save(dir);
            var back = ReminderLocal.Load(dir);
            Check("local: saved to reminders.local.json beside the data, no temp file left, and read back",
                  System.IO.File.Exists(System.IO.Path.Combine(dir, "reminders.local.json")) && ReminderLocal.FileName == "reminders.local.json" && System.IO.Directory.GetFiles(dir).Length == 1
                  && back.NoticedUtc(id) == U(2026, 11, 20, 9) && back.SnoozedUtc("inv-2") == U(2026, 11, 21, 9) && back.SnoozedUtc(id) == null);
            l2.Prune(new[] { id }); l2.Save(dir);
            Check("local: forgotten invoices are pruned", ReminderLocal.Load(dir).SnoozedUtc("inv-2") == null && ReminderLocal.Load(dir).NoticedUtc(id) != null);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "reminders.local.json"), "{ not json");
            Check("local: a damaged file loads as empty", ReminderLocal.Load(dir).NoticedUtc(id) == null);
            Check("local: a missing folder loads as empty", ReminderLocal.Load(System.IO.Path.Combine(dir, "nope")).NoticedUtc(id) == null);
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
        var before = System.Text.Json.JsonSerializer.Serialize(a);
        var l4 = new ReminderLocal(); l4.MarkNoticed(a.Id, U(2026, 11, 20, 9)); l4.Snooze(a.Id, U(2026, 11, 20, 9));
        Check("local: bookkeeping never touches the synced invoice", System.Text.Json.JsonSerializer.Serialize(a) == before && !before.Contains("Prompt"));

        // notices: only those not yet shown today
        var n1 = Sent("INV-20", due, U(2026, 10, 1)); var n2 = Sent("INV-21", due, U(2026, 10, 1));
        var l5 = new ReminderLocal(); l5.MarkNoticed(n1.Id, U(2026, 11, 20, 8));
        var nts = PaymentReminders.Notices(PaymentReminders.Pending(new[] { n1, n2 }, s, U(2026, 11, 20, 9), utc, l5), l5, U(2026, 11, 20, 9), utc);
        Check("notices: an invoice already announced today is skipped", nts.Count == 1 && nts[0].Invoice.Number == "INV-21");

        // startup ordering: after the first sync and payment check, or after the delay
        Check("startup: waits for the first sync and the Stripe/Square check", !PaymentReminders.ReadyToCheck(true, false, true, true, TimeSpan.FromSeconds(30)) && !PaymentReminders.ReadyToCheck(true, true, true, false, TimeSpan.FromSeconds(30))
              && PaymentReminders.ReadyToCheck(true, true, true, true, TimeSpan.FromSeconds(30)));
        Check("startup: gives up waiting after 90 seconds", PaymentReminders.ReadyToCheck(true, false, true, false, TimeSpan.FromSeconds(95)) && !PaymentReminders.ReadyToCheck(true, false, true, false, TimeSpan.FromSeconds(80)));
        Check("startup: nothing to wait for still gives the app a few seconds", !PaymentReminders.ReadyToCheck(false, false, false, false, TimeSpan.FromSeconds(2)) && PaymentReminders.ReadyToCheck(false, false, false, false, TimeSpan.FromSeconds(15)));
    }

    static void PayLinkResolverTests()
    {
        var venmo = "https://venmo.com/acme5?txn=pay";
        Check("venmo: the stored marker has no amount", Venmo.MarkerLink("@acme5") == venmo && Venmo.IsVenmoPayLink(venmo) && SafeOpen.IsPayLink(venmo) && Venmo.MarkerLink("no") == null);
        Invoice V(decimal total, decimal paid = 0, string link = "https://venmo.com/acme5?txn=pay")
        {
            var i = new Invoice { Number = "INV-1", Currency = "USD", Total = total, PayLink = link, Status = "Issued" };
            if (paid > 0) i.Payments.Add(new Payment { Amount = paid, DateUtc = U(2026, 11, 1) });
            return i;
        }
        Check("paylink: a $300 deposit on $1000 asks for the balance, 700.00", PayLinks.ForInvoice(V(1000m, 300m)) == "https://venmo.com/acme5?txn=pay&amount=700.00&note=Invoice%20INV-1", PayLinks.ForInvoice(V(1000m, 300m)));
        Check("paylink: an old link that stored the full amount is rebuilt with the balance", PayLinks.ForInvoice(V(1000m, 300m, "https://venmo.com/acme5?txn=pay&amount=1000.00&note=Invoice%20INV-1")).Contains("amount=700.00"));
        var lf = V(1000m); lf.LateFeeAmount = 50m;
        Check("paylink: a late fee gives the new balance", PayLinks.ForInvoice(lf).Contains("amount=1050.00"));
        var paid = V(1000m, 1000m); var paidStatus = V(1000m); paidStatus.Status = "Paid"; var voided = V(1000m); voided.Status = "Void";
        Check("paylink: a paid or settled invoice has no pay link at all", PayLinks.ForInvoice(paid) == "" && PayLinks.ForInvoice(paidStatus) == "" && PayLinks.ForInvoice(voided) == "");
        var stripe = new Invoice { Number = "INV-2", Total = 100m, Status = "Issued", PayLink = "https://buy.stripe.com/test_abc" };
        Check("paylink: other links are returned with the invoice reference", PayLinks.ForInvoice(stripe) == StripeSync.WithReference(stripe.PayLink, "INV-2"));
        var stripePaid = new Invoice { Number = "INV-2", Total = 100m, Status = "Paid", PayLink = "https://buy.stripe.com/test_abc" };
        Check("paylink: a paid invoice drops a Stripe link as well", PayLinks.ForInvoice(stripePaid) == "");
        Check("paylink: a draft with no total keeps its link (nothing is settled yet)", PayLinks.ForInvoice(new Invoice { Number = "INV-3", PayLink = "https://buy.stripe.com/x" }) != "");
        var eur = V(100m); eur.Currency = "EUR";
        Check("paylink: Venmo is USD only, so a EUR invoice gets none; no link stays none", PayLinks.ForInvoice(eur) == "" && PayLinks.ForInvoice(new Invoice { Number = "x", PayLink = "" }) == "");
        var dep = V(1000m, 300m);
        Check("paylink: the QR address, QR matrix and the email all use the balance", PayQr.Url(dep).Contains("amount=700.00") && PayQr.Matrix(dep) != null && InvoiceEmail.Compose(dep, false, U(2026, 11, 2)).Body.Contains("amount=700.00"));
        Check("paylink: a paid invoice has no QR and its email says nothing about paying online", PayQr.Matrix(paid) == null && PayQr.Url(paid) == "" && !InvoiceEmail.Compose(paid, false, U(2026, 11, 2)).Body.Contains("venmo.com"));
        var ddef = new AppSettings { VenmoUsername = "acme5", DefaultPayLinkVenmo = true, DefaultPayLink = "https://buy.stripe.com/x" };
        Check("paylink: the default for a USD invoice is the marker, for another currency the default link", Venmo.DefaultPayLink(ddef, "USD") == venmo && Venmo.DefaultPayLink(ddef, "EUR") == "https://buy.stripe.com/x");
        Check("paylink: the QR file name is a safe file name", InvoiceService.PayQrFileName(new Invoice { Number = "INV-12" }) == "INV-12-pay.png"
              && !InvoiceService.PayQrFileName(new Invoice { Number = "..\\..\\evil/x:y*" }).Any(c => c is '\\' or '/' or ':' or '*' or '?') && InvoiceService.PayQrFileName(new Invoice { Number = "a/b" }).EndsWith("-pay.png"));
    }

    static void ContactAndReceivableTests()
    {
        // client email: the invoice falls back to its client, and a change reaches unpaid invoices
        var d = new Workspace();
        var c = new Client { Name = "Acme", Email = "" }; d.Clients.Add(c);
        var p = new Project { Name = "Site", Client = "Acme", ClientId = c.Id }; d.Projects.Add(p);
        Invoice I(string no, string status = "Issued", string kind = "Invoice") => new() { Number = no, Kind = kind, Status = status, Total = 100m, ClientId = c.Id, ClientName = "Acme" };
        var i1 = I("A1"); var i2 = I("A2"); i2.ClientId = ""; i2.ProjectId = p.Id; var paid = I("A3", "Paid"); var voided = I("A4", "Void"); var quote = I("Q1", "Sent", "Quote");
        var other = I("B1"); other.ClientId = "someone-else"; other.ClientEmail = "b@b.example";
        d.Invoices.AddRange(new[] { i1, i2, paid, voided, quote, other });
        Check("contact: no client email anywhere gives an empty address", InvoiceContacts.EmailFor(i1, d) == "");
        c.Email = "ap@acme.example";
        Check("contact: an empty invoice email falls back to the client, also through the project", InvoiceContacts.EmailFor(i1, d) == "ap@acme.example" && InvoiceContacts.EmailFor(i2, d) == "ap@acme.example");
        Check("contact: the invoice's own email wins", InvoiceContacts.EmailFor(other, d) == "b@b.example");
        i1.ClientEmail = "old@acme.example";
        var n = InvoiceContacts.Propagate(d, c.Id, "new@acme.example");
        Check("contact: a changed client email reaches that client's unpaid issued invoices only",
              n == 2 && i1.ClientEmail == "new@acme.example" && i2.ClientEmail == "new@acme.example" && paid.ClientEmail == "" && voided.ClientEmail == "" && quote.ClientEmail == "" && other.ClientEmail == "b@b.example", n.ToString());
        Check("contact: an empty new email changes nothing", InvoiceContacts.Propagate(d, c.Id, "  ") == 0 && i1.ClientEmail == "new@acme.example");

        // one definition of overdue: the local due date is before the local today
        var utc = TimeZoneInfo.Utc; var minus5 = TimeZoneInfo.CreateCustomTimeZone("t-5", TimeSpan.FromHours(-5), "t-5", "t-5");
        Invoice R(DateTime due, decimal total = 100m, string cur = "USD") => new() { Number = "R", Kind = "Invoice", Status = "Issued", Total = total, Currency = cur, DueUtc = due };
        var r = R(U(2026, 11, 20, 12));
        Check("overdue: on the due date it is not overdue, the next local day it is", !Receivables.IsOverdue(r, U(2026, 11, 20, 23, 30), utc) && Receivables.IsOverdue(r, U(2026, 11, 21, 0, 30), utc));
        var r5 = R(U(2026, 11, 21, 2));   // Nov 20, 21:00 local
        Check("overdue: uses the local day", !Receivables.IsOverdue(r5, U(2026, 11, 21, 4, 59), minus5) && Receivables.IsOverdue(r5, U(2026, 11, 21, 5, 0), minus5));
        var rp = R(U(2026, 11, 1)); rp.Status = "Paid"; var rq = R(U(2026, 11, 1)); rq.Kind = "Quote"; var rz = R(U(2026, 11, 1)); rz.Payments.Add(new Payment { Amount = 100m, DateUtc = U(2026, 11, 2) });
        Check("overdue: paid, quotes and settled invoices are never overdue", !Receivables.IsOverdue(rp, U(2026, 12, 1), utc) && !Receivables.IsOverdue(rq, U(2026, 12, 1), utc) && !Receivables.IsOverdue(rz, U(2026, 12, 1), utc));

        // outstanding and overdue per currency, never summed across currencies
        var list = new List<Invoice> { R(U(2026, 11, 1), 300m), R(U(2026, 12, 20), 200m), R(U(2026, 11, 5), 80m, "EUR"), rp };
        list[0].Payments.Add(new Payment { Amount = 100m, DateUtc = U(2026, 11, 2) });
        var rows = Receivables.Totals(list, U(2026, 12, 1, 9), utc);
        var usd = rows.FirstOrDefault(x => x.Currency == "USD"); var eurRow = rows.FirstOrDefault(x => x.Currency == "EUR");
        Check("overview: outstanding and overdue are per currency, on the balance", rows.Count == 2 && usd != null && usd.Outstanding == 400m && usd.OutstandingCount == 2 && usd.Overdue == 200m && usd.OverdueCount == 1
              && eurRow != null && eurRow.Outstanding == 80m && eurRow.Overdue == 80m && eurRow.OverdueCount == 1, string.Join(";", rows));
        Check("overview: nothing outstanding gives no rows", Receivables.Totals(new[] { rp }, U(2026, 12, 1), utc).Count == 0);
    }

    static void SquareReminderTests()
    {
        var on = new AppSettings { PaymentReminders = true, SquareReminders = true };
        Invoice Sq(DateTime dueUtc) => new() { Id = "0123456789abcdef0123456789abcdef", Number = "INV-12", Currency = "USD", Status = "Issued", ClientName = "Acme", ClientEmail = "ap@acme.example", TimeZoneId = "UTC", DueUtc = dueUtc };
        string Dates(Invoice i, AppSettings st, DateTime today) => string.Join(",", SquareSync.ReminderDates(i, st, today).Select(x => x.ToString("MM-dd")));
        var today = new DateTime(2026, 11, 18);
        Check("square dates: a due date well ahead keeps all five", Dates(Sq(U(2026, 12, 1, 12)), on, today) == "11-28,12-01,12-08,12-15,12-22", Dates(Sq(U(2026, 12, 1, 12)), on, today));
        Check("square dates: Net-0 drops the before-due reminder", Dates(Sq(U(2026, 11, 18, 12)), on, today) == "11-18,11-25,12-02,12-09", Dates(Sq(U(2026, 11, 18, 12)), on, today));
        Check("square dates: Net-1 drops the before-due reminder too", Dates(Sq(U(2026, 11, 19, 12)), on, today) == "11-19,11-26,12-03,12-10", Dates(Sq(U(2026, 11, 19, 12)), on, today));
        Check("square dates: an overdue invoice counts from the clamped due date (today)", Dates(Sq(U(2026, 11, 8, 12)), on, today) == "11-18,11-25,12-02,12-09", Dates(Sq(U(2026, 11, 8, 12)), on, today));
        Check("square dates: a one-day-before reminder on Net-1 is today and stays", Dates(Sq(U(2026, 11, 19, 12)), new AppSettings { PaymentReminders = true, SquareReminders = true, ReminderDaysBefore = 1 }, today).StartsWith("11-18,11-19"));
        Check("square dates: none unless Square reminders and payment reminders are both on", Dates(Sq(U(2026, 12, 1, 12)), new AppSettings { PaymentReminders = true }, today) == "" && Dates(Sq(U(2026, 12, 1, 12)), new AppSettings { SquareReminders = true }, today) == "");
        System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;
        var pr = J(SquareSync.InvoiceBody(Sq(U(2026, 11, 18, 12)), "L1", "O1", "C1", "ik", today, on)).GetProperty("invoice").GetProperty("payment_requests")[0];
        Check("square body: only reminders that are still in the future are attached", pr.TryGetProperty("reminders", out var rem) && string.Join(",", rem.EnumerateArray().Select(r => r.GetProperty("relative_scheduled_days").GetInt32())) == "0,7,14,21", rem.ToString());
        Check("square body: nothing is attached without the Square reminders setting",
              !J(SquareSync.InvoiceBody(Sq(U(2026, 12, 1, 12)), "L1", "O1", "C1", "ik", today, new AppSettings { PaymentReminders = true })).GetProperty("invoice").GetProperty("payment_requests")[0].TryGetProperty("reminders", out _));
    }
}
