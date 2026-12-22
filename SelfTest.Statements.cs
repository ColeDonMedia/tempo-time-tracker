namespace Tempo;

// Client statements, payment receipts, duplicate invoice and the payments/expenses exports. UI-free.
public static partial class SelfTest
{
    static DateTime Utc(int m, int d) => new(2026, m, d, 12, 0, 0, DateTimeKind.Utc);

    static Invoice StInv(string no, string clientId, decimal amount, int issuedMonth, int dueMonth, string cur = "USD")
    {
        var inv = new Invoice
        {
            Number = no, ClientId = clientId, ClientName = "Client A", Currency = cur, TimeZoneId = "UTC", IssuedUtc = Utc(issuedMonth, 1), DueUtc = Utc(dueMonth, 1),
            Lines = { new InvoiceLine { Description = "Design", Amount = amount, Kind = "Custom", Hours = 1, Rate = amount } },
        };
        InvoiceService.ApplyTotals(inv);
        return inv;
    }

    static void StatementTests()
    {
        var keep = State.Data; var keepLang = Loc.Current;
        Loc.Set("en");
        try { StatementBuildTests(); ReceiptTests(); DuplicateTests(); PaymentsCsvTests(); }
        finally { State.Data = keep; Loc.Set(keepLang); }
    }

    static void StatementBuildTests()
    {
        var d = new Workspace(); State.Data = d;
        var c = new Client { Id = "c1", Name = "Client A" };
        d.Clients.Add(c); d.Clients.Add(new Client { Id = "c2", Name = "Client B" });
        var old = StInv("INV-1", "c1", 100m, 1, 2);                 // before the range: 100, 40 paid in February
        InvoiceService.RecordPayment(old, 40m, Utc(2, 10), "Cash", "");
        var mar = StInv("INV-2", "c1", 200m, 3, 4);
        mar.LateFeeAmount = 10m;
        InvoiceService.RecordPayment(mar, 50m, Utc(3, 15), "Bank transfer", "");
        var marked = StInv("INV-3", "c1", 70m, 3, 4);              // marked paid with no payment row
        marked.Status = "Paid"; marked.PaidUtc = Utc(3, 20);
        var voided = StInv("INV-4", "c1", 999m, 3, 4); voided.Status = "Void";
        var quote = StInv("QUO-1", "c1", 999m, 3, 4); quote.Kind = "Quote"; quote.Status = "Sent";
        var other = StInv("INV-5", "c2", 999m, 3, 4);
        var eur = StInv("INV-6", "c1", 30m, 3, 4, "EUR");
        var byName = StInv("INV-7", "", 5m, 3, 4);                 // no client id: matched by name
        d.Invoices.AddRange(new[] { old, mar, marked, voided, quote, other, eur, byName });

        var all = Statements.For(c, new DateTime(2026, 3, 1), new DateTime(2026, 5, 15), d);
        Check("statement: one section per currency, never summed across", all.Count == 2 && all.Select(x => x.Currency).SequenceEqual(new[] { "EUR", "USD" }), string.Join(",", all.Select(x => x.Currency)));
        var u = all.Last();
        Check("statement: the opening balance is what was owed before the range", u.Opening == 60m, u.Opening.ToString());
        Check("statement: invoices include the late fee; quotes, void and other clients are left out", u.Charged == 285m, u.Charged.ToString());
        Check("statement: an invoice marked paid with no payment row is not shown as owing", u.Received == 120m, u.Received.ToString());
        Check("statement: closing = opening + invoiced - received", u.Closing == 225m, u.Closing.ToString());
        Check("statement: lines run in date order with a running balance ending at the closing balance",
              u.Lines.Select(l => l.Date).SequenceEqual(u.Lines.Select(l => l.Date).OrderBy(x => x)) && u.Lines.Count == 5 && u.Lines.Last().Balance == u.Closing,
              string.Join(" | ", u.Lines.Select(l => $"{l.Number} {l.Charge} {l.Paid} {l.Balance}")));
        // as of 15 May: INV-1 due 1 Feb (103 days, 60), INV-2 due 1 Apr (44 days, 160), INV-7 due 1 Apr (5)
        Check("statement: open amounts are aged by days overdue at the end date", u.Aging.SequenceEqual(new[] { 0m, 0m, 165m, 0m, 60m }), string.Join(",", u.Aging));
        var early = Statements.For(c, new DateTime(2026, 3, 1), new DateTime(2026, 3, 10), d).Last();
        Check("statement: payments after the end date do not count", early.Received == 0m && early.Closing == 345m && early.Aging[0] == 285m, $"{early.Received} {early.Closing} {early.Aging[0]}");
        Check("statement: a client with nothing to show has no sections", Statements.For(new Client { Id = "c9", Name = "Nobody" }, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), d).Count == 0);
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tempo-statement-" + Guid.NewGuid().ToString("N") + ".pdf");
        try { Statements.WritePdf(c, all, new DateTime(2026, 3, 1), new DateTime(2026, 5, 15), "de", path); Check("statement: renders a PDF", new System.IO.FileInfo(path).Length > 500); }
        finally { try { System.IO.File.Delete(path); } catch { } }
    }

    static void ReceiptTests()
    {
        var inv = StInv("INV-9", "c1", 100m, 3, 4);
        var second = InvoiceService.RecordPayment(inv, 30m, Utc(3, 20), "Cash", "");
        var first = InvoiceService.RecordPayment(inv, 50m, Utc(3, 5), "Cash", "");
        Check("receipt: shows the balance right after that payment, in date order", Statements.BalanceAfter(inv, first) == 50m && Statements.BalanceAfter(inv, second) == 20m);
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tempo-receipt-" + Guid.NewGuid().ToString("N") + ".pdf");
        try { Statements.WriteReceipt(inv, first, path); Check("receipt: renders a PDF", new System.IO.FileInfo(path).Length > 500); }
        finally { try { System.IO.File.Delete(path); } catch { } }
    }

    static void DuplicateTests()
    {
        var d = new Workspace(); State.Data = d;
        var p = new Project { Id = "p1", Name = "Project 1", BudgetType = "Fixed", BudgetValue = 500m }; d.Projects.Add(p);
        var src = StInv("INV-2026-001", "c1", 100m, 3, 4);
        src.ProjectId = "p1"; src.Lines.Add(new InvoiceLine { Description = "Fee", Amount = 500m, Kind = "Fee" });
        src.Taxes.Add(new TaxLine { Label = "VAT", Percent = 20m }); InvoiceService.ApplyTotals(src);
        InvoiceService.RecordPayment(src, src.GrandTotal, Utc(3, 9), "Cash", "");
        src.LateFeeAmount = 9m; src.SentUtc = Utc(3, 2); src.RemindersSent = 2; src.LastReminderUtc = Utc(3, 8); src.SquareInvoiceId = "sq"; src.SquareStatus = "PAID";
        src.FilePath = "x.pdf"; src.SessionIds.Add("s1"); src.ExpenseIds.Add("e1"); src.RecurringId = "r1"; src.IncludeTimesheet = true;
        src.Timesheet.Add(new InvoiceLine { Description = "t" });
        d.Invoices.Add(src);

        var now = Utc(6, 1);
        var copy = InvoiceService.Duplicate(src, now);
        Check("duplicate: gets a new id and the next free number", copy.Id != src.Id && copy.Number != src.Number && copy.Number.StartsWith("INV-"), copy.Number);
        Check("duplicate: dated today with the same payment term", copy.IssuedUtc == now && copy.DueUtc - copy.IssuedUtc == src.DueUtc - src.IssuedUtc);
        Check("duplicate: carries no money, send, reminder or late-fee history",
              copy.Payments.Count == 0 && copy.Status == "Issued" && copy.PaidUtc == null && copy.SentUtc == null && copy.RemindersSent == 0 && copy.LastReminderUtc == null && copy.LateFeeAmount == 0 && copy.LateFeeAutoUtc == null);
        Check("duplicate: not tied to the old Square invoice, PDF, sessions, expenses or schedule",
              copy.SquareInvoiceId == "" && copy.SquareStatus == "" && copy.FilePath == "" && copy.SessionIds.Count == 0 && copy.ExpenseIds.Count == 0 && copy.RecurringId == "" && !copy.IncludeTimesheet && copy.Timesheet.Count == 0);
        Check("duplicate: same lines, tax and total as new objects", copy.Lines.Count == 2 && !ReferenceEquals(copy.Lines[0], src.Lines[0]) && copy.Taxes.Count == 1 && !ReferenceEquals(copy.Taxes[0], src.Taxes[0]) && copy.Total == src.Total, $"{copy.Total} {src.Total}");
        d.Invoices.Add(copy);
        Check("duplicate: a fixed fee billed twice is reported, not hidden", InvoiceService.OverbilledFee(copy));
        var q = StInv("QUO-2026-001", "c1", 10m, 3, 4); q.Kind = "Quote"; q.Status = "Declined";
        var qc = InvoiceService.Duplicate(q, now);
        Check("duplicate: a quote copies as a new quote", qc.Kind == "Quote" && qc.Status == "Sent" && qc.Number.StartsWith("QUO-") && !InvoiceService.OverbilledFee(qc), qc.Number + " " + qc.Status);
    }

    static void PaymentsCsvTests()
    {
        var d = new Workspace(); State.Data = d;
        var a = StInv("INV-1", "c1", 100m, 3, 4);
        InvoiceService.RecordPayment(a, 40m, Utc(3, 10), "Cash", "=note, one");
        var marked = StInv("INV-2", "c1", 70m, 3, 4); marked.Status = "Paid"; marked.PaidUtc = Utc(3, 2);
        var voided = StInv("INV-3", "c1", 5m, 3, 4); InvoiceService.RecordPayment(voided, 5m, Utc(3, 3), "Cash", ""); voided.Status = "Void";
        var rows = CsvRows(InvoiceCsv.Payments(new[] { a, marked, voided }, null, null));
        Check("payments csv: header then one row per payment, oldest first", rows.Count == 3 && rows[0] == "Date,Invoice number,Client,Amount,Currency,Method,Reference,Note" && rows[1].StartsWith("2026-03-02,INV-2,") && rows[2].StartsWith("2026-03-10,INV-1,"), string.Join(" | ", rows));
        Check("payments csv: an invoice marked paid with no payment row is still listed", rows.Count > 1 && rows[1].Contains(",70.00,USD,"));
        Check("payments csv: text cells are defused and quoted", rows.Count > 2 && rows[2].EndsWith("\"'=note, one\""), rows.Last());
        Check("payments csv: the range filters on the payment date", CsvRows(InvoiceCsv.Payments(new[] { a, marked }, new DateTime(2026, 3, 5), new DateTime(2026, 3, 31))).Count == 2);

        d.Settings.CurrencyCode = "USD";
        var p = new Project { Id = "p1", Name = "Project 1", Client = "Client A" }; d.Projects.Add(p);
        d.Invoices.Add(a);
        var es = new[]
        {
            new Expense { ProjectId = "p1", Date = new DateTime(2026, 3, 4), Description = "Fonts", Amount = 12.5m, Billable = true, InvoiceId = a.Id, ReceiptPath = @"C:\receipts\r1.png" },
            new Expense { ProjectId = "gone", Date = new DateTime(2026, 2, 1), Description = "Cab", Amount = 3m, Billable = false },
        };
        var x = CsvRows(InvoiceCsv.Expenses(es, d, null, null));
        Check("expenses csv: header and rows oldest first", x.Count == 3 && x[0] == "Date,Project,Client,Description,Amount,Currency,Billable,Invoice number,Receipt" && x[1].StartsWith("2026-02-01,"), string.Join(" | ", x));
        Check("expenses csv: project, client, invoice number and only the receipt's file name", x.Count == 3 && x[2] == "2026-03-04,Project 1,Client A,Fonts,12.50,USD,Yes,INV-1,r1.png", x.Last());
    }
}
