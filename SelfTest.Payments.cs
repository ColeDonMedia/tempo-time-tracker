namespace Tempo;

public static partial class SelfTest
{
    static void PaymentTests()
    {
        ReminderRuleTests();
        VenmoTests();
        PayQrTests();
        ReminderEmailTests();
        ReminderNoticeTests();
        ReminderModelTests();
        PayLinkResolverTests();
        ContactAndReceivableTests();
        SquareReminderTests();
        AutoSendTests();
    }

    static void ReminderNoticeTests()
    {
        var keepLang = Loc.Current; Loc.Set("en");
        try
        {
            var utc = TimeZoneInfo.Utc;
            var s = new AppSettings { PaymentReminders = true };
            Invoice Inv(string no, DateTime dueUtc, string email = "ap@acme.example") => new() { Number = no, ClientName = "Acme", ClientEmail = email, Kind = "Invoice", Status = "Issued", Total = 100m, DueUtc = dueUtc, SentUtc = U(2026, 10, 1, 9) };
            var due = U(2026, 11, 20, 12);
            var i = Inv("INV-12", due);
            Check("notice: upcoming reads 'is due in 3 days'", PaymentReminders.Message(new(i, new(ReminderKind.Upcoming, 3))) == "INV-12 for Acme is due in 3 days", PaymentReminders.Message(new(i, new(ReminderKind.Upcoming, 3))));
            Check("notice: one day before reads 'is due in 1 day'", PaymentReminders.Message(new(i, new(ReminderKind.Upcoming, 1))) == "INV-12 for Acme is due in 1 day");
            Check("notice: due date reads 'is due today'", PaymentReminders.Message(new(i, new(ReminderKind.DueToday, 0))) == "INV-12 for Acme is due today");
            Check("notice: overdue reads 'is 9 days overdue'", PaymentReminders.Message(new(i, new(ReminderKind.Overdue, 9))) == "INV-12 for Acme is 9 days overdue");
            Check("notice: one day overdue is singular", PaymentReminders.Message(new(i, new(ReminderKind.Overdue, 1))) == "INV-12 for Acme is 1 day overdue");
            var noMail = PaymentReminders.Message(new(Inv("INV-13", due, ""), new(ReminderKind.DueToday, 0)));
            Check("notice: no email address says to add one", noMail.StartsWith("INV-13 for Acme is due today") && noMail.Contains("email address"), noMail);
            Check("notice: a summary counts the invoices", PaymentReminders.Summary(3) == "3 invoices need a payment reminder" && PaymentReminders.Summary(1) == "1 invoice needs a payment reminder", PaymentReminders.Summary(3));

            var list = new List<Invoice> { Inv("INV-1", due), Inv("INV-2", due.AddDays(10)), Inv("INV-3", due) };
            list[2].Status = "Paid";
            var pending = PaymentReminders.Pending(list, s, U(2026, 11, 20, 9), utc);
            Check("notice: only the unpaid invoice with a reminder due is picked", pending.Count == 1 && pending[0].Invoice.Number == "INV-1" && pending[0].Due.Kind == ReminderKind.DueToday, pending.Count.ToString());
            Check("notice: nothing is picked while reminders are off", PaymentReminders.Pending(list, new AppSettings(), U(2026, 11, 20, 9), utc).Count == 0);
            var local = new ReminderLocal(); local.MarkNoticed(list[0].Id, U(2026, 11, 20, 9));
            Check("notice: noticing is recorded on this device only, the invoice is untouched", local.NoticedUtc(list[0].Id) == U(2026, 11, 20, 9) && list[0].RemindersSent == 0 && list[0].LastReminderUtc == null);
            Check("notice: a nudge already shown today is not shown again (but the reminder stays due)", PaymentReminders.Notices(PaymentReminders.Pending(list, s, U(2026, 11, 20, 15), utc, local), local, U(2026, 11, 20, 15), utc).Count == 0 && PaymentReminders.Pending(list, s, U(2026, 11, 20, 15), utc, local).Count == 1);
        }
        finally { Loc.Set(keepLang); }
    }

    static void ReminderEmailTests()
    {
        var inv = new Invoice { Number = "INV-12", ClientName = "Acme", ClientEmail = "ap@acme.example", Currency = "USD", StudioName = "Sam's Studio", Total = 250m, DueUtc = U(2026, 11, 20, 12), TimeZoneId = "UTC" };
        var (_, s3, b3) = InvoiceEmail.Compose(inv, true, U(2026, 11, 17, 9));
        Check("reminder email before the due date says it is coming up, not overdue", b3.Contains("INV-12") && b3.Contains("3") && !b3.Contains("overdue") && b3.Contains(Fmt.Money(250m, "USD")) && s3.Contains("INV-12"), b3);
        var (_, _, b0) = InvoiceEmail.Compose(inv, true, U(2026, 11, 20, 9));
        Check("reminder email on the due date says it is due today", b0.Contains("due today") && !b0.Contains("overdue") && !b0.Contains("0 days"), b0);
        var (_, _, bo) = InvoiceEmail.Compose(inv, true, U(2026, 11, 29, 9));
        Check("reminder email after the due date still says how many days overdue", bo.Contains("9 days overdue"), bo);
        var (_, _, b1) = InvoiceEmail.Compose(inv, true, U(2026, 11, 19, 9));
        Check("reminder email one day before says tomorrow", b1.Contains("tomorrow") && !b1.Contains("1 days"), b1);
    }

    static void VenmoTests()
    {
        Check("venmo: a leading @ is stripped and spaces trimmed", Venmo.Normalize(" @acme-studio ") == "acme-studio" && Venmo.Normalize("acme_1") == "acme_1" && Venmo.Normalize(null) == "");
        Check("venmo: usernames of 5 to 30 letters, digits, - and _ are valid",
              Venmo.IsValidUsername("Acme-Studio_1") && Venmo.IsValidUsername("@acme5") && Venmo.IsValidUsername("abcde") && Venmo.IsValidUsername(new string('a', 30)));
        Check("venmo: too short, too long, spaces and symbols are invalid",
              !Venmo.IsValidUsername("abcd") && !Venmo.IsValidUsername(new string('a', 31)) && !Venmo.IsValidUsername("acme studio") && !Venmo.IsValidUsername("acme.studio")
              && !Venmo.IsValidUsername("acme/x1") && !Venmo.IsValidUsername("acme?x=1") && !Venmo.IsValidUsername("") && !Venmo.IsValidUsername(null) && !Venmo.IsValidUsername("@"));
        var link = Venmo.Link("@acme-studio", 1234.5m, "USD", "INV-12");
        Check("venmo: link has the profile, txn=pay, a 2-decimal amount and the encoded note", link == "https://venmo.com/acme-studio?txn=pay&amount=1234.50&note=Invoice%20INV-12", link);
        Check("venmo: the amount is always invariant (no thousands separator, dot decimal)", Venmo.Link("acme5", 0.5m, "usd", "INV-1") == "https://venmo.com/acme5?txn=pay&amount=0.50&note=Invoice%20INV-1");
        Check("venmo: a note with odd characters is url-encoded", Venmo.Link("acme5", 10m, "USD", "INV #5&6") == "https://venmo.com/acme5?txn=pay&amount=10.00&note=Invoice%20INV%20%235%266");
        Check("venmo: non-USD gives no link", Venmo.Link("acme5", 10m, "EUR", "INV-1") == null && Venmo.Link("acme5", 10m, "", "INV-1") == null);
        Check("venmo: a bad username or an amount of 0 gives no link", Venmo.Link("no", 10m, "USD", "INV-1") == null && Venmo.Link("acme5", 0m, "USD", "INV-1") == null && Venmo.Link("acme5", -1m, "USD", "INV-1") == null);
        Check("venmo: the link is a valid pay link for the invoice", SafeOpen.IsPayLink(link ?? "x") && Venmo.IsVenmoPayLink(link));
        Check("venmo: IsVenmoPayLink only matches our own links", !Venmo.IsVenmoPayLink("") && !Venmo.IsVenmoPayLink(null) && !Venmo.IsVenmoPayLink("https://buy.stripe.com/abc") && !Venmo.IsVenmoPayLink("https://evil.example/venmo.com/a?txn=pay") && !Venmo.IsVenmoPayLink("https://venmo.com/acme5"));
        Check("venmo: profile link", Venmo.ProfileLink("@acme-studio") == "https://venmo.com/acme-studio" && Venmo.ProfileLink("no") == null && SafeOpen.IsPayLink(Venmo.ProfileLink("acme5") ?? "x"));
        var dv = new AppSettings { VenmoUsername = "@acme5", DefaultPayLinkVenmo = true, DefaultPayLink = "https://buy.stripe.com/x" };
        var dvInv = new Invoice { Number = "INV-9", Currency = "USD", Total = 80m, LateFeeAmount = 5m };
        Check("venmo default: a USD invoice gets an amount-less Venmo link; the amount (balance, late fee included) is added when the link is shown", Venmo.DefaultPayLink(dv, dvInv) == "https://venmo.com/acme5?txn=pay" && PayLinks.ForInvoice(new Invoice { Number = "INV-9", Currency = "USD", Total = 80m, LateFeeAmount = 5m, PayLink = Venmo.DefaultPayLink(dv, dvInv) }) == "https://venmo.com/acme5?txn=pay&amount=85.00&note=Invoice%20INV-9", Venmo.DefaultPayLink(dv, dvInv));
        Check("venmo default: a non-USD invoice falls back to the default pay link", Venmo.DefaultPayLink(dv, new Invoice { Number = "INV-9", Currency = "EUR", Total = 80m }) == "https://buy.stripe.com/x");
        dv.DefaultPayLinkVenmo = false;
        Check("venmo default: with the Venmo default off the default pay link is used (invalid ones give none)", Venmo.DefaultPayLink(dv, dvInv) == "https://buy.stripe.com/x" && Venmo.DefaultPayLink(new AppSettings { DefaultPayLink = "http://nope" }, dvInv) == "");
        Check("venmo default: no username gives the default pay link, not a broken Venmo link", Venmo.DefaultPayLink(new AppSettings { DefaultPayLinkVenmo = true }, dvInv) == "");
        Check("venmo: Stripe matching leaves a Venmo link alone", link != null && StripeSync.WithReference(link, "INV-12") == link);
    }

    static void PayQrTests()
    {
        var inv = new Invoice { Number = "INV-12", PayLink = "https://buy.stripe.com/test_abc" };
        Check("qr: the screen and the PDF encode the same reference-tagged address", PayQr.Url(inv) == StripeSync.WithReference(inv.PayLink, inv.Number) && PayQr.Url(inv).Contains("tempo_INV-12"), PayQr.Url(inv));
        var plain = new Invoice { Number = "INV-3", PayLink = "https://venmo.com/acme5?txn=pay&amount=1.00&note=Invoice%20INV-3" };
        Check("qr: a non-Stripe link is encoded as is", PayQr.Url(plain) == plain.PayLink);
        var m = PayQr.Matrix(inv);
        Check("qr: matrix for a normal link is the same one QrCode makes", m != null && m.GetLength(0) == QrCode.Encode(PayQr.Url(inv))!.GetLength(0) && m.GetLength(0) >= 21);
        Check("qr: no pay link gives no matrix", PayQr.Matrix(new Invoice { Number = "INV-1", PayLink = "" }) == null);
        Check("qr: a link too long for the encoder gives null (not an exception)", PayQr.Matrix(new Invoice { Number = "INV-1", PayLink = "https://pay.example.com/" + new string('x', 400) }) == null);
        Check("qr: scale fills the target in whole pixels", PayQr.Scale(25, 290) == 8 && PayQr.PixelSize(25, 8) == 264 && PayQr.Scale(25, 33) == 1 && PayQr.Scale(25, 1) == 1);
        Check("qr: pixel size includes the quiet zone on both sides", PayQr.PixelSize(21, 1) == 29 && PayQr.PixelSize(21, 10, 0) == 210 && PayQr.PixelSize(21, 3, 2) == 75);
        var tiny = new bool[2, 2]; tiny[0, 0] = true; tiny[1, 1] = true;
        var px = PayQr.Pixels(tiny, 2, 1);   // (2 + 2) x 2 = 8 px a side
        Check("qr: pixels are black modules on a white quiet zone, scaled up",
              px.Length == 64 && px[0] == 255 && px[2 * 8 + 2] == 0 && px[3 * 8 + 3] == 0 && px[2 * 8 + 4] == 255 && px[4 * 8 + 4] == 0 && px[63] == 255 && px[4 * 8 + 2] == 255,
              string.Join(",", px.Take(16)));
        Check("qr: a real code has a white border and some dark pixels", m != null && RealQrOk(m));
    }

    static bool RealQrOk(bool[,] m)
    {
        int s = PayQr.Scale(m.GetLength(0), 300), side = PayQr.PixelSize(m.GetLength(0), s);
        var px = PayQr.Pixels(m, s);
        if (px.Length != side * side) return false;
        int edge = PayQr.QuietZone * s;
        for (int i = 0; i < side; i++) if (px[i] != 255 || px[(side - 1) * side + i] != 255 || px[i * side] != 255 || px[i * side + side - 1] != 255) return false;
        return px[edge * side + edge] == 0 && px.Count(b => b == 0) > 100;   // the finder pattern's corner is dark
    }

    static DateTime U(int y, int m, int d, int h = 0, int mi = 0) => new(y, m, d, h, mi, 0, DateTimeKind.Utc);

    static Invoice WithSent(Invoice i, int sent) { i.RemindersSent = sent; return i; }

    static void ReminderRuleTests()
    {
        var utc = TimeZoneInfo.Utc;
        var s = new AppSettings { PaymentReminders = true };   // defaults: 3 days before, on the due date, every 7 days overdue, max 5
        Invoice Inv(DateTime dueUtc) => new() { Number = "INV-12", ClientName = "Acme", Kind = "Invoice", Status = "Issued", Total = 100m, DueUtc = dueUtc, SentUtc = U(2026, 10, 1, 9) };
        var due = U(2026, 11, 20, 12);   // due Nov 20

        Check("reminders: defaults are off, 3 days before, on the due date, every 7 days, max 5",
              !new AppSettings().PaymentReminders && s.ReminderDaysBefore == 3 && s.ReminderOnDueDate && s.ReminderEveryDaysOverdue == 7 && s.ReminderMax == 5);
        var i0 = Inv(due);
        Check("reminders: nothing 4 days before", PaymentReminders.Due(i0, s, U(2026, 11, 16, 9), utc) == null);
        var up = PaymentReminders.Due(i0, s, U(2026, 11, 17, 9), utc);
        Check("reminders: upcoming 3 days before, says how many days", up is { Kind: ReminderKind.Upcoming, Days: 3 }, up?.ToString());
        Check("reminders: still upcoming the day before", PaymentReminders.Due(i0, s, U(2026, 11, 19, 9), utc) is { Kind: ReminderKind.Upcoming, Days: 1 });
        Check("reminders: due today on the due date", PaymentReminders.Due(i0, s, U(2026, 11, 20, 1), utc) is { Kind: ReminderKind.DueToday, Days: 0 });
        Check("reminders: the day after the due date is quiet (first overdue nudge is a week later)", PaymentReminders.Due(i0, s, U(2026, 11, 21, 9), utc) == null);
        Check("reminders: overdue after 7 days, says how many", PaymentReminders.Due(i0, s, U(2026, 11, 27, 9), utc) is { Kind: ReminderKind.Overdue, Days: 7 });

        var off = new AppSettings { PaymentReminders = false };
        Check("reminders: nothing when the setting is off", PaymentReminders.Due(i0, off, U(2026, 11, 20, 9), utc) == null);
        var onlyOverdue = new AppSettings { PaymentReminders = true, ReminderDaysBefore = 0, ReminderOnDueDate = false };
        Check("reminders: before-days 0 and due-date off leave only the overdue cadence",
              PaymentReminders.Due(i0, onlyOverdue, U(2026, 11, 18, 9), utc) == null && PaymentReminders.Due(i0, onlyOverdue, U(2026, 11, 20, 9), utc) == null
              && PaymentReminders.Due(i0, onlyOverdue, U(2026, 11, 27, 9), utc) != null);
        Check("reminders: overdue every-N 0 means none", PaymentReminders.Due(i0, new AppSettings { PaymentReminders = true, ReminderEveryDaysOverdue = 0 }, U(2026, 12, 30, 9), utc) == null);

        // no repeat inside the same step: the nudge is recorded
        var n = Inv(due); var nLocal = new ReminderLocal(); nLocal.Snooze(n.Id, U(2026, 11, 17, 9));
        Check("reminders: no repeat within the same step (snoozed)", PaymentReminders.Due(n, s, U(2026, 11, 17, 15), utc, nLocal) == null && PaymentReminders.Due(n, s, U(2026, 11, 19, 9), utc, nLocal) == null);
        Check("reminders: the next step still fires after an earlier snooze", PaymentReminders.Due(n, s, U(2026, 11, 20, 9), utc, nLocal) is { Kind: ReminderKind.DueToday });
        var od = Inv(due); var odLocal = new ReminderLocal(); odLocal.Snooze(od.Id, U(2026, 11, 27, 9));
        Check("reminders: a snoozed overdue step waits another full cadence", PaymentReminders.Due(od, s, U(2026, 12, 3, 9), utc, odLocal) == null && PaymentReminders.Due(od, s, U(2026, 12, 4, 9), utc, odLocal) is { Kind: ReminderKind.Overdue, Days: 14 });

        // manual reminders count and reset the cadence
        var man = Inv(due); man.LastReminderUtc = U(2026, 11, 30, 9); man.RemindersSent = 1;
        Check("reminders: a manual reminder resets the cadence", PaymentReminders.Due(man, s, U(2026, 12, 4, 9), utc) == null && PaymentReminders.Due(man, s, U(2026, 12, 7, 9), utc) is { Kind: ReminderKind.Overdue });
        var manUp = Inv(due); manUp.LastReminderUtc = U(2026, 11, 17, 8); manUp.RemindersSent = 1;
        Check("reminders: a manual reminder inside the window covers the upcoming step", PaymentReminders.Due(manUp, s, U(2026, 11, 18, 9), utc) == null);

        // max count
        var mx = Inv(due); mx.RemindersSent = 5; mx.LastReminderUtc = U(2026, 11, 1);
        Check("reminders: stops after the max count", PaymentReminders.Due(mx, s, U(2026, 12, 30, 9), utc) == null);
        mx.RemindersSent = 4;
        Check("reminders: one below the max still fires", PaymentReminders.Due(mx, s, U(2026, 12, 30, 9), utc) is { Kind: ReminderKind.Overdue });
        Check("reminders: max 0 means none", PaymentReminders.Due(i0, new AppSettings { PaymentReminders = true, ReminderMax = 0 }, U(2026, 11, 20, 9), utc) == null);

        // never for paid, void, quotes or a settled balance
        var paid = Inv(due); paid.Status = "Paid";
        var voided = Inv(due); voided.Status = "Void";
        var quote = Inv(due); quote.Kind = "Quote"; quote.Status = "Sent";
        var settled = Inv(due); settled.Payments.Add(new Payment { Amount = 100m, DateUtc = U(2026, 11, 1) });
        var now = U(2026, 11, 20, 9);
        Check("reminders: never for paid, void, quotes or a fully-paid balance",
              PaymentReminders.Due(paid, s, now, utc) == null && PaymentReminders.Due(voided, s, now, utc) == null && PaymentReminders.Due(quote, s, now, utc) == null && PaymentReminders.Due(settled, s, now, utc) == null);
        var part = Inv(due); part.Payments.Add(new Payment { Amount = 40m, DateUtc = U(2026, 11, 1) });
        Check("reminders: a part-paid invoice with a balance still counts", PaymentReminders.Due(part, s, now, utc) is { Kind: ReminderKind.DueToday });
        var noMail = Inv(due);
        Check("reminders: no client email still counts (the nudge says to add one)", noMail.ClientEmail == "" && PaymentReminders.Due(noMail, s, now, utc) != null);

        // time zone: the due day and "today" are the user's local dates
        var minus5 = TimeZoneInfo.CreateCustomTimeZone("t-5", TimeSpan.FromHours(-5), "t-5", "t-5");
        var late = Inv(U(2026, 11, 21, 2));   // Nov 20, 21:00 at UTC-5
        Check("reminders: 23:59 local on the due date is still 'due today'", PaymentReminders.Due(late, s, U(2026, 11, 21, 4, 59), minus5) is { Kind: ReminderKind.DueToday });
        Check("reminders: local midnight ends the due day", PaymentReminders.Due(late, s, U(2026, 11, 21, 5, 0), minus5) == null);
        Check("reminders: the same instant falls on a different local day in another zone", PaymentReminders.Due(late, s, U(2026, 11, 20, 12), utc) is { Kind: ReminderKind.Upcoming, Days: 1 } && PaymentReminders.Due(late, s, U(2026, 11, 20, 12), minus5) is { Kind: ReminderKind.DueToday });
        Check("reminders: local midnight starts the upcoming window", PaymentReminders.Due(late, s, U(2026, 11, 17, 4, 59), minus5) == null && PaymentReminders.Due(late, s, U(2026, 11, 17, 5, 0), minus5) is { Kind: ReminderKind.Upcoming, Days: 3 });

        // next reminder date
        Check("reminders: next date is the first nudge day", PaymentReminders.NextDate(i0, s, U(2026, 11, 1, 9), utc) == new DateTime(2026, 11, 17));
        Check("reminders: next date is today when one is due now", PaymentReminders.NextDate(i0, s, U(2026, 11, 20, 9), utc) == new DateTime(2026, 11, 20));
        var after = Inv(due); after.LastReminderUtc = U(2026, 11, 20, 9); after.RemindersSent = 2;
        Check("reminders: next date after a reminder is a cadence later", PaymentReminders.NextDate(after, s, U(2026, 11, 21, 9), utc) == new DateTime(2026, 11, 27));
        Check("reminders: no next date when off, paid or at the max", PaymentReminders.NextDate(i0, off, now, utc) == null && PaymentReminders.NextDate(paid, s, now, utc) == null && PaymentReminders.NextDate(WithSent(Inv(due), 5), s, now, utc) == null);

        // Square's own reminders: the same schedule as days relative to the due date
        Check("reminders: Square schedule is -3, 0, 7, 14, 21 by default", string.Join(",", PaymentReminders.Schedule(s)) == "-3,0,7,14,21", string.Join(",", PaymentReminders.Schedule(s)));
        Check("reminders: Square schedule honours the max count and stays inside -30..60 and 5 entries",
              string.Join(",", PaymentReminders.Schedule(new AppSettings { PaymentReminders = true, ReminderMax = 2 })) == "-3,0"
              && PaymentReminders.Schedule(new AppSettings { PaymentReminders = true, ReminderMax = 20, ReminderEveryDaysOverdue = 30, ReminderDaysBefore = 90 }).All(d => d is >= -30 and <= 60)
              && PaymentReminders.Schedule(new AppSettings { PaymentReminders = true, ReminderMax = 20 }).Count == 5);
        Check("reminders: Square schedule is empty when reminders are off", PaymentReminders.Schedule(off).Count == 0);

        // the Square invoice body carries those reminders on its payment request
        System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;
        var sq = new Invoice { Id = "0123456789abcdef0123456789abcdef", Number = "INV-12", Currency = "USD", Status = "Issued", ClientName = "Acme", ClientEmail = "ap@acme.example", TimeZoneId = "UTC", DueUtc = U(2026, 12, 1, 12) };
        var sqs = new AppSettings { PaymentReminders = true, SquareReminders = true };
        var pr = J(SquareSync.InvoiceBody(sq, "L1", "O1", "C1", "ik", new DateTime(2026, 11, 18), sqs)).GetProperty("invoice").GetProperty("payment_requests")[0];
        var rem = pr.TryGetProperty("reminders", out var rm) ? rm : default;
        Check("square reminders: five reminders, days relative to the due date, each with a message",
              rem.ValueKind == System.Text.Json.JsonValueKind.Array && rem.GetArrayLength() == 5
              && string.Join(",", rem.EnumerateArray().Select(r => r.GetProperty("relative_scheduled_days").GetInt32())) == "-3,0,7,14,21"
              && rem.EnumerateArray().All(r => r.GetProperty("message").GetString() is { Length: > 5 and <= 1000 }), rem.ToString());
        Check("square reminders: the message says due soon, due today, overdue",
              rem.ValueKind == System.Text.Json.JsonValueKind.Array && rem[0].GetProperty("message").GetString() != rem[1].GetProperty("message").GetString() && rem[1].GetProperty("message").GetString() != rem[2].GetProperty("message").GetString());
        Check("square reminders: none when reminders are off or no settings are passed",
              !J(SquareSync.InvoiceBody(sq, "L1", "O1", "C1", "ik", new DateTime(2026, 11, 18), off)).GetProperty("invoice").GetProperty("payment_requests")[0].TryGetProperty("reminders", out _)
              && !J(SquareSync.InvoiceBody(sq, "L1", "O1", "C1", "ik", new DateTime(2026, 11, 18))).GetProperty("invoice").GetProperty("payment_requests")[0].TryGetProperty("reminders", out _));
        Check("square reminders: the request type, due date and the rest of the body are unchanged",
              pr.GetProperty("request_type").GetString() == "BALANCE" && pr.GetProperty("due_date").GetString() == "2026-12-01");
    }
}
