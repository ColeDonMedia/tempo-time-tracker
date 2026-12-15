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
}
