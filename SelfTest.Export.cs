namespace Tempo;

// Accounting exports and the invoice add-ons (CSV, deposits, auto late fees, UBL XML). UI-free.
public static partial class SelfTest
{
    static void ExportTests()
    {
        var keep = State.Data; var keepLang = Loc.Current;
        Loc.Set("en");
        try
        {
            CsvExportTests();
            DepositTests();
            LateFeeTests();
        }
        finally { State.Data = keep; Loc.Set(keepLang); }
    }

    static Invoice CsvInv(string no, string client, decimal rate, decimal hours, string cur = "USD", decimal tax = 0m)
    {
        var inv = new Invoice
        {
            Number = no, ClientName = client, Currency = cur, TimeZoneId = "UTC",
            IssuedUtc = new DateTime(2026, 3, 5, 12, 0, 0, DateTimeKind.Utc), DueUtc = new DateTime(2026, 4, 4, 12, 0, 0, DateTimeKind.Utc),
            TaxLabel = "Tax", TaxPercent = tax,
            Lines = { new InvoiceLine { Description = "Design", Hours = hours, Rate = rate, Amount = Math.Round(hours * rate, 2), Kind = "Time" } },
        };
        InvoiceService.ApplyTotals(inv);
        return inv;
    }

    static List<string> CsvRows(string csv) => csv.Split("\r\n").Where(l => l.Length > 0).ToList();

    static void CsvExportTests()
    {
        // empty set: header only
        var empty = InvoiceCsv.Invoices(Array.Empty<Invoice>());
        var er = CsvRows(empty);
        Check("csv: an empty set is just the header row", er.Count == 1 && er[0].StartsWith("Number,Kind,Client,Issue date,Due date,Status,Currency,Subtotal,Discount,") && er[0].EndsWith("Late fee,Total,Paid,Balance"), empty);

        // one invoice: totals, invariant culture, ISO dates
        var a = CsvInv("INV-1", "Acme", 100m, 2m, "USD", 10m);
        a.DiscountPercent = 10m; InvoiceService.ApplyTotals(a);                 // 200 - 20 = 180, tax 18, total 198
        a.LateFeeAmount = 5m;
        a.Payments.Add(new Payment { Amount = 50m });
        var csv = InvoiceCsv.Invoices(new[] { a });
        var rows = CsvRows(csv);
        var head = rows[0].Split(','); var cells = rows[1].Split(',');
        string Col(string h) => cells[Array.IndexOf(head, h)];
        Check("csv: one row per invoice, header names the tax column", rows.Count == 2 && head.Contains("Tax"), csv);
        Check("csv: dates are ISO yyyy-MM-dd in the invoice's zone", Col("Issue date") == "2026-03-05" && Col("Due date") == "2026-04-04", csv);
        Check("csv: subtotal, discount and tax use a dot and two decimals", Col("Subtotal") == "200.00" && Col("Discount") == "20.00" && Col("Tax") == "18.00", csv);
        Check("csv: total includes the late fee, paid and balance follow", Col("Late fee") == "5.00" && Col("Total") == "203.00" && Col("Paid") == "50.00" && Col("Balance") == "153.00", csv);
        Check("csv: status, kind and currency", Col("Status") == "Issued" && Col("Kind") == "Invoice" && Col("Currency") == "USD", csv);

        // a comma-decimal culture must not change the output
        var keepCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Check("csv: numbers stay invariant under a comma culture", InvoiceCsv.Invoices(new[] { a }) == csv);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = keepCulture; }

        // RFC 4180 quoting
        var q = CsvInv("INV-2", "Smith, \"Bob\" & Sons\nLtd", 10m, 1m);
        var qcsv = InvoiceCsv.Invoices(new[] { q });
        Check("csv: commas, quotes and newlines are quoted and quotes doubled", qcsv.Contains("\"Smith, \"\"Bob\"\" & Sons\nLtd\""), qcsv);
        Check("csv: lines end with CRLF", qcsv.EndsWith("\r\n") && !qcsv.Replace("\r\n", "").Replace("\n", "").Contains('\r'));
        Check("csv: plain text is not quoted", InvoiceCsv.Invoices(new[] { a }).Contains(",Acme,"));

        // formula injection
        foreach (var bad in new[] { "=SUM(A1)", "+1+1", "-2+3", "@cmd", "\tx" })
        {
            var inj = CsvInv("INV-3", bad, 10m, 1m);
            var ic = InvoiceCsv.Invoices(new[] { inj });
            Check("csv: a client starting with " + bad[0].ToString().Replace("\t", "TAB") + " is neutralised", ic.Contains("'" + bad) && !ic.Contains("," + bad + ",") && !ic.Contains(",\"" + bad), ic);
        }
        var injNo = CsvInv("=1+1", "Ok", 10m, 1m);
        Check("csv: the number column is neutralised too", InvoiceCsv.Invoices(new[] { injNo }).Contains("\r\n'=1+1,"));
        var credit = CsvInv("INV-4", "Ok", -10m, 1m);
        Check("csv: a negative amount stays a plain number", CsvRows(InvoiceCsv.Invoices(new[] { credit }))[1].Contains(",-10.00,"));

        // multi-tax: a column per distinct label across the set
        var m = CsvInv("INV-5", "Multi", 100m, 1m);
        m.Taxes = new() { new TaxLine { Label = "GST", Percent = 5m }, new TaxLine { Label = "PST", Percent = 7m } };
        InvoiceService.ApplyTotals(m);
        var g = CsvInv("INV-6", "Single", 100m, 1m, "USD", 5m); g.TaxLabel = "GST"; InvoiceService.ApplyTotals(g);
        var mcsv = InvoiceCsv.Invoices(new[] { m, g });
        var mrows = CsvRows(mcsv); var mh = mrows[0].Split(',');
        Check("csv: one column per distinct tax label, in first-seen order", mh.Contains("Tax: GST") && mh.Contains("Tax: PST") && Array.IndexOf(mh, "Tax: GST") < Array.IndexOf(mh, "Tax: PST") && !mh.Contains("Tax"), mrows[0]);
        var r1 = mrows[1].Split(','); var r2 = mrows[2].Split(',');
        Check("csv: each invoice fills only its own tax columns", r1[Array.IndexOf(mh, "Tax: GST")] == "5.00" && r1[Array.IndexOf(mh, "Tax: PST")] == "7.00" && r2[Array.IndexOf(mh, "Tax: GST")] == "5.00" && r2[Array.IndexOf(mh, "Tax: PST")] == "0.00", mcsv);
        var rc = CsvInv("INV-7", "EU", 100m, 1m, "EUR", 20m); rc.ReverseCharge = true; InvoiceService.ApplyTotals(rc);
        Check("csv: reverse charge has no tax amount and total equals subtotal", rc.Total == 100m && !InvoiceCsv.Invoices(new[] { rc }).Contains("Tax"));

        // zero-decimal currency
        var jp = CsvInv("INV-8", "Tokyo", 5000m, 1m, "JPY");
        var jrow = CsvRows(InvoiceCsv.Invoices(new[] { jp }))[1];
        Check("csv: a zero-decimal currency prints whole numbers", jrow == "INV-8,Invoice,Tokyo,2026-03-05,2026-04-04,Issued,JPY,5000,0,0,5000,0,5000", jrow);

        // quotes, void and range filter
        var quote = CsvInv("QUO-1", "Q", 10m, 1m); quote.Kind = "Quote"; quote.Status = "Sent";
        Check("csv: quotes carry their kind and status", CsvRows(InvoiceCsv.Invoices(new[] { quote }))[1].StartsWith("QUO-1,Quote,Q,"));
        var march = CsvInv("INV-M", "A", 1m, 1m); var may = CsvInv("INV-Y", "B", 1m, 1m); may.IssuedUtc = new DateTime(2026, 5, 20, 12, 0, 0, DateTimeKind.Utc);
        var ranged = CsvRows(InvoiceCsv.Invoices(new[] { march, may }, new DateTime(2026, 5, 1), new DateTime(2026, 5, 31)));
        Check("csv: the date range keeps only invoices issued inside it (inclusive)", ranged.Count == 2 && ranged[1].StartsWith("INV-Y,"), string.Join(" | ", ranged));
        var edge = CsvRows(InvoiceCsv.Invoices(new[] { march }, new DateTime(2026, 3, 5), new DateTime(2026, 3, 5)));
        Check("csv: a one-day range includes that day", edge.Count == 2);

        // line items
        var li = CsvInv("INV-9", "Lines", 100m, 1.5m);
        li.Lines.Add(new InvoiceLine { Description = "Stock, \"photos\"", Amount = 40m, Kind = "Expense" });
        var lrows = CsvRows(InvoiceCsv.LineItems(new[] { li }));
        Check("csv lines: a header and one row per line", lrows.Count == 3 && lrows[0].StartsWith("Invoice number,Line,Description,Kind,Quantity,Unit,Rate,Amount,Currency"), string.Join(" | ", lrows));
        Check("csv lines: quantity, rate and amount are invariant, text is quoted", lrows[1] == "INV-9,1,Design,Time,1.50,,100.00,150.00,USD" && lrows[2].Contains("\"Stock, \"\"photos\"\"\"") && lrows[2].EndsWith(",40.00,USD"), string.Join(" | ", lrows));
        Check("csv lines: an empty set is just the header", CsvRows(InvoiceCsv.LineItems(Array.Empty<Invoice>())).Count == 1);
    }

    static void DepositTests()
    {
        Invoice Dep(decimal total, string cur = "USD") { var i = CsvInv("D-1", "Acme", total, 1m, cur); return i; }
        var a = Dep(1000m);
        Check("deposit: none requested means no deposit and no rows", Deposits.Due(a) == null && Deposits.Rows(a).Count == 0);
        a.DepositFixed = 250m;
        Check("deposit: a fixed amount is due now", Deposits.Due(a) == 250m);
        var rows = Deposits.Rows(a);
        Check("deposit: the PDF rows say 'Deposit due now' and 'Balance after deposit'", rows.Count == 2 && rows[0] == ("Deposit due now", "$250.00") && rows[1] == ("Balance after deposit", "$750.00"), string.Join("|", rows));
        var b = Dep(1000m); b.DepositPercent = 30m;
        Check("deposit: a percent is taken of the total", Deposits.Due(b) == 300m);
        var c = Dep(333.33m); c.DepositPercent = 33m;
        Check("deposit: a percent rounds to cents (109.9989 -> 110.00)", Deposits.Due(c) == 110.00m, Deposits.Due(c).ToString());
        var h = Dep(0.05m); h.DepositPercent = 50m;
        Check("deposit: halves round away from zero (0.025 -> 0.03)", Deposits.Due(h) == 0.03m, Deposits.Due(h).ToString());
        var jp = Dep(1005m, "JPY"); jp.DepositPercent = 50m;
        Check("deposit: JPY has no decimals (502.5 -> 503)", Deposits.Due(jp) == 503m, Deposits.Due(jp).ToString());
        var jr = Deposits.Rows(jp);
        Check("deposit: JPY rows are whole yen", jr[0].Value == "¥503" && jr[1].Value == "¥502", string.Join("|", jr));
        var big = Dep(100m); big.DepositFixed = 500m;
        Check("deposit: more than the total is clamped to the total", Deposits.Due(big) == 100m && Deposits.Rows(big)[1].Value == "$0.00");
        var pc = Dep(100m); pc.DepositPercent = 150m;
        Check("deposit: over 100 percent is clamped to the total", Deposits.Due(pc) == 100m);
        var zero = Dep(100m); zero.DepositFixed = 0m; zero.DepositPercent = 0m;
        Check("deposit: zero means none", Deposits.Due(zero) == null);
        var neg = Dep(100m); neg.DepositFixed = -5m;
        Check("deposit: a negative deposit is ignored", Deposits.Due(neg) == null);
        var q = Dep(100m); q.DepositFixed = 10m; q.Kind = "Quote";
        Check("deposit: quotes never show one", Deposits.Due(q) == null && Deposits.Rows(q).Count == 0);
        var pd = Dep(1000m); pd.DepositFixed = 250m; pd.Payments.Add(new Payment { Amount = 250m });
        Check("deposit: nothing is 'due now' once the deposit is paid", Deposits.Rows(pd).Count == 0);
        var part = Dep(1000m); part.DepositFixed = 250m; part.Payments.Add(new Payment { Amount = 100m });
        Check("deposit: a part payment lowers what is due now; the balance logic is untouched", Deposits.Rows(part)[0].Value == "$150.00" && part.Balance == 900m && part.Status == "Issued");
        var paid = Dep(1000m); paid.DepositFixed = 250m; paid.Status = "Paid";
        var voidInv = Dep(1000m); voidInv.DepositFixed = 250m; voidInv.Status = "Void";
        Check("deposit: paid and void invoices show none", Deposits.Rows(paid).Count == 0 && Deposits.Rows(voidInv).Count == 0);
        var withLate = Dep(1000m); withLate.DepositPercent = 10m; withLate.LateFeeAmount = 50m;
        Check("deposit: the status and balance of an invoice with a deposit are unchanged", withLate.Balance == 1050m && Deposits.Due(withLate) == 100m);

        Check("deposit parse: empty means none", Deposits.Parse("") == (null, null) && Deposits.Parse("  ") == (null, null) && Deposits.Parse(null) == (null, null));
        Check("deposit parse: a number is a fixed amount", Deposits.Parse("500") == (500m, null) && Deposits.Parse("1,250.50".Replace(",", "")) == (1250.50m, null));
        Check("deposit parse: a trailing % is a percent", Deposits.Parse("25%") == (null, 25m) && Deposits.Parse(" 12.5 % ") == (null, 12.5m));
        Check("deposit parse: zero is none", Deposits.Parse("0") == (null, null) && Deposits.Parse("0%") == (null, null));
        Check("deposit parse: nonsense, negatives and percents over 100 throw", Throws(() => Deposits.Parse("abc")) && Throws(() => Deposits.Parse("-5")) && Throws(() => Deposits.Parse("101%")) && Throws(() => Deposits.Parse("5%%")));

        // it flows through the builder and survives saving
        var keep = State.Data;
        try
        {
            State.Data = new Workspace(); State.Normalize();
            var d = State.Data; d.Settings.CurrencyCode = "USD"; d.Billing.Name = "Studio";
            d.Clients.Add(new Client { Id = "c1", Name = "Acme" });
            d.InvoiceNumber = State.NextInvoiceNumber();
            var o = InvoiceService.DefaultsFor(d.Clients[0]);
            o.CustomLines.Add(new InvoiceLine { Description = "Build", Hours = 1, Rate = 1000, Amount = 1000m });
            o.DepositPercent = 20m;
            var inv = InvoiceService.Build(null, o, d.Clients[0]).Invoice;
            Check("deposit: the builder stores the requested deposit on the invoice", inv.DepositPercent == 20m && inv.DepositFixed == null && Deposits.Due(inv) == 200m);
            o.DepositPercent = null; o.DepositFixed = 75m;
            Check("deposit: a fixed deposit is stored too", InvoiceService.Build(null, o, d.Clients[0]).Invoice.DepositFixed == 75m);
            o.DepositFixed = null; o.DepositPercent = 120m;
            Check("deposit: the builder rejects a percent over 100", Throws(() => InvoiceService.Build(null, o, d.Clients[0])));
            o.DepositPercent = null;
            Check("deposit: no request leaves both null", InvoiceService.Build(null, o, d.Clients[0]).Invoice is { DepositFixed: null, DepositPercent: null });
            var json = System.Text.Json.JsonSerializer.Serialize(inv);
            var back = System.Text.Json.JsonSerializer.Deserialize<Invoice>(json)!;
            Check("deposit: it round-trips through JSON", back.DepositPercent == 20m && back.DepositFixed == null);
            var old = System.Text.Json.JsonSerializer.Deserialize<Invoice>("{\"Number\":\"X\"}")!;
            Check("deposit: an older file without the field loads as none", old.DepositFixed == null && old.DepositPercent == null);
            string pdf = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tempo-dep-" + Guid.NewGuid().ToString("N") + ".pdf");
            try { inv.TimeZoneId = State.Tz.Id; InvoiceService.WritePdf(inv, pdf); Check("deposit: an invoice with a deposit still renders a PDF", new System.IO.FileInfo(pdf).Length > 500); }
            finally { try { System.IO.File.Delete(pdf); } catch { } }
        }
        finally { State.Data = keep; }
    }

    static void LateFeeTests()
    {
        var now = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);          // CsvInv is due 2026-04-04: 27 days overdue
        AppSettings On(decimal pct = 5m, int grace = 7) => new AppSettings { AutoLateFees = true, LateFeePercent = pct, LateFeeGraceDays = grace };
        Invoice Late(decimal rate = 1000m) => CsvInv("L-1", "Acme", rate, 1m);
        var a = Late();
        var done = LateFees.ApplyDue(new[] { a }, On(), now);
        Check("late fee: an overdue unpaid invoice gets the fee once, 5% of the balance", done.Count == 1 && a.LateFeeAmount == 50m && a.Balance == 1050m, a.LateFeeAmount.ToString());
        Check("late fee: it is marked as added automatically", a.LateFeeAutoUtc == now);
        Check("late fee: a second run adds nothing (never twice)", LateFees.ApplyDue(new[] { a }, On(), now.AddDays(30)).Count == 0 && a.LateFeeAmount == 50m);
        Check("late fee: no compounding on later runs", LateFees.ApplyDue(new[] { a }, On(10m), now.AddDays(90)).Count == 0 && a.LateFeeAmount == 50m && a.GrandTotal == 1050m);

        var off = Late();
        Check("late fee: switched off by default", !new AppSettings().AutoLateFees && LateFees.ApplyDue(new[] { off }, new AppSettings { LateFeePercent = 5m }, now).Count == 0 && off.LateFeeAmount == 0m);

        var g = Late();
        var tbl = On(5m, 27);
        Check("late fee: exactly at the end of the grace period is not yet late", LateFees.ApplyDue(new[] { g }, tbl, now).Count == 0 && g.LateFeeAmount == 0m);
        Check("late fee: a moment after the grace period it applies", LateFees.ApplyDue(new[] { g }, tbl, now.AddSeconds(1)).Count == 1 && g.LateFeeAmount == 50m);
        var inGrace = Late();
        Check("late fee: inside the grace days nothing happens", LateFees.ApplyDue(new[] { inGrace }, On(5m, 40), now).Count == 0);
        var notDue = Late();
        Check("late fee: before the due date nothing happens", LateFees.ApplyDue(new[] { notDue }, On(5m, 0), new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc)).Count == 0);

        var paid = Late(); paid.Status = "Paid"; paid.PaidUtc = now;
        var voided = Late(); voided.Status = "Void";
        var quote = Late(); quote.Kind = "Quote";
        var zero = Late();
        var draft = Late(); draft.Status = "Draft";
        Check("late fee: paid invoices are skipped", LateFees.ApplyDue(new[] { paid }, On(), now).Count == 0 && paid.LateFeeAmount == 0m);
        Check("late fee: void invoices are skipped", LateFees.ApplyDue(new[] { voided }, On(), now).Count == 0 && voided.LateFeeAmount == 0m);
        Check("late fee: quotes never get one", LateFees.ApplyDue(new[] { quote }, On(), now).Count == 0 && quote.LateFeeAmount == 0m);
        Check("late fee: a zero percent rule adds nothing", LateFees.ApplyDue(new[] { zero }, On(0m), now).Count == 0 && zero.LateFeeAmount == 0m);

        var fully = Late(); fully.Payments.Add(new Payment { Amount = 1000m });
        Check("late fee: an invoice with nothing left to pay is skipped", LateFees.ApplyDue(new[] { fully }, On(), now).Count == 0);
        var part = Late(); part.Payments.Add(new Payment { Amount = 600m });
        LateFees.ApplyDue(new[] { part }, On(), now);
        Check("late fee: a part-paid invoice is charged on what is still owed (5% of 400 = 20)", part.LateFeeAmount == 20m && part.Balance == 420m, part.LateFeeAmount.ToString());
        var manual = Late(); manual.LateFeeAmount = 10m;
        Check("late fee: an invoice that already has a fee is left alone", LateFees.ApplyDue(new[] { manual }, On(), now).Count == 0 && manual.LateFeeAmount == 10m);

        var jp = CsvInv("L-JP", "Acme", 1005m, 1m, "JPY");
        LateFees.ApplyDue(new[] { jp }, On(5m), now);
        Check("late fee: JPY fees are whole yen (50.25 -> 50)", jp.LateFeeAmount == 50m, jp.LateFeeAmount.ToString());
        var tiny = Late(0.04m);
        Check("late fee: a fee that rounds to nothing is not added", LateFees.ApplyDue(new[] { tiny }, On(5m), now).Count == 0 && tiny.LateFeeAmount == 0m && tiny.LateFeeAutoUtc == null);

        var u = Late();
        var applied = LateFees.ApplyDue(new[] { u }, On(), now);
        LateFees.Undo(applied);
        Check("late fee undo: the fee is taken off again", u.LateFeeAmount == 0m && u.Balance == 1000m);
        Check("late fee undo: it is not added again on the next run", LateFees.ApplyDue(new[] { u }, On(), now.AddDays(1)).Count == 0 && u.LateFeeAmount == 0m);
        Check("late fee undo: the manual button still works afterwards", LateFees.Due(u, On(), now.AddDays(1), automatic: false));
        Check("late fee: the automatic and manual rules agree on a fresh overdue invoice", LateFees.Due(Late(), On(), now, automatic: true) && LateFees.Due(Late(), On(), now, automatic: false));
        var changed = Late(); LateFees.ApplyDue(new[] { changed }, On(), now);
        var kept = changed; kept.LateFeeAmount = 75m;      // the person edited the fee after it was added
        LateFees.Undo(new[] { kept });
        Check("late fee undo: a fee the person changed since is left alone", kept.LateFeeAmount == 75m);
        var old = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
        Check("late fee: an older settings file loads with the option off", !old.AutoLateFees);
    }
}
