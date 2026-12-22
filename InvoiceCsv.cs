using System.Globalization;
using System.Text;

namespace Tempo;

/// <summary>Accounting handoff: invoices (and optionally their lines) as RFC 4180 CSV text (CRLF, UTF-8 when written). Pure: no UI, no files.</summary>
public static class InvoiceCsv
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>One row per invoice. Totals: Total includes the late fee, so Balance = Total - Paid. One tax column per distinct tax label ("Tax", or "Tax: GST").</summary>
    public static string Invoices(IEnumerable<Invoice> invoices, DateTime? fromLocal = null, DateTime? toLocal = null)
    {
        var list = InRange(invoices, fromLocal, toLocal);
        var labels = new List<string>();
        foreach (var i in list) foreach (var t in InvoiceService.TaxLines(i)) if (!labels.Contains(t.Label)) labels.Add(t.Label);
        var sb = new StringBuilder();
        var head = new List<string> { "Number", "Kind", "Client", "Issue date", "Due date", "Status", "Currency", "Subtotal", "Discount" };
        head.AddRange(labels.Select(l => l == "Tax" ? "Tax" : "Tax: " + l));
        head.AddRange(new[] { "Late fee", "Total", "Paid", "Balance" });
        Row(sb, head.Select(Text));
        foreach (var i in list)
        {
            var taxable = i.Subtotal - i.DiscountAmount;
            var cells = new List<string>
            {
                Text(i.Number), Text(i.Kind), Text(i.ClientName), Date(i, i.IssuedUtc), Date(i, i.DueUtc), Text(i.Status), Text(i.Currency),
                Num(i.Subtotal, i.Currency), Num(i.DiscountAmount, i.Currency),
            };
            var tl = InvoiceService.TaxLines(i);
            foreach (var l in labels) cells.Add(Num(tl.Where(t => t.Label == l).Sum(t => InvoiceService.TaxFor(taxable, t.Percent)), i.Currency));
            cells.AddRange(new[] { Num(i.LateFeeAmount, i.Currency), Num(i.GrandTotal, i.Currency), Num(i.AmountPaid, i.Currency), Num(i.Balance, i.Currency) });
            Row(sb, cells);
        }
        return sb.ToString();
    }

    /// <summary>The line items of the same invoices, one row per line.</summary>
    public static string LineItems(IEnumerable<Invoice> invoices, DateTime? fromLocal = null, DateTime? toLocal = null)
    {
        var sb = new StringBuilder();
        Row(sb, new[] { "Invoice number", "Line", "Description", "Kind", "Quantity", "Unit", "Rate", "Amount", "Currency" }.Select(Text));
        foreach (var i in InRange(invoices, fromLocal, toLocal))
        {
            int n = 0;
            foreach (var l in i.Lines)
            {
                n++;
                bool hours = l.Kind is "Time" or "" || (l.Kind == "Custom" && InvoiceService.UnitOf(l).Length == 0);
                Row(sb, new[]
                {
                    Text(i.Number), n.ToString(Inv), Text(l.Description), Text(l.Kind),
                    l.Kind is "Time" or "Custom" ? l.Hours.ToString(hours ? "0.00" : "0.##", Inv) : "", Text(InvoiceService.UnitOf(l)),
                    l.Kind is "Time" or "Custom" ? Num(l.Rate, i.Currency) : "", Num(l.Amount, i.Currency), Text(i.Currency),
                });
            }
        }
        return sb.ToString();
    }

    /// <summary>Money received, one row per payment on invoices that are not void, oldest first; the range is by payment date.</summary>
    public static string Payments(IEnumerable<Invoice> invoices, DateTime? fromLocal, DateTime? toLocal)
    {
        var sb = new StringBuilder();
        Row(sb, new[] { "Date", "Invoice number", "Client", "Amount", "Currency", "Method", "Reference", "Note" }.Select(Text));
        var rows = invoices.Where(i => i.Kind == "Invoice" && i.Status != "Void").SelectMany(i => Statements.PaymentsOf(i).Select(p => (Inv: i, Pay: p)))
            .Where(x => (fromLocal == null || LocalOf(x.Inv, x.Pay.DateUtc).Date >= fromLocal.Value.Date) && (toLocal == null || LocalOf(x.Inv, x.Pay.DateUtc).Date <= toLocal.Value.Date))
            .OrderBy(x => x.Pay.DateUtc).ThenBy(x => x.Inv.Number, StringComparer.Ordinal);
        foreach (var (i, p) in rows)
            Row(sb, new[] { Date(i, p.DateUtc), Text(i.Number), Text(i.ClientName), Num(p.Amount, i.Currency), Text(i.Currency), Text(PaymentMethods.Of(p)), Text(p.Reference), Text(p.Note) });
        return sb.ToString();
    }

    /// <summary>Expenses for the accountant, oldest first. Amounts are in the base currency; only the receipt's file name is written, never its path.</summary>
    public static string Expenses(IEnumerable<Expense> expenses, Workspace d, DateTime? fromLocal, DateTime? toLocal)
    {
        var sb = new StringBuilder();
        Row(sb, new[] { "Date", "Project", "Client", "Description", "Amount", "Currency", "Billable", "Invoice number", "Receipt" }.Select(Text));
        var cur = d.Settings.CurrencyCode;
        foreach (var e in expenses.Where(e => (fromLocal == null || e.Date.Date >= fromLocal.Value.Date) && (toLocal == null || e.Date.Date <= toLocal.Value.Date)).OrderBy(e => e.Date))
        {
            var p = d.Projects.FirstOrDefault(x => x.Id == e.ProjectId);
            var client = d.Clients.FirstOrDefault(c => c.Id == p?.ClientId)?.Name ?? p?.Client ?? "";
            Row(sb, new[]
            {
                e.Date.ToString("yyyy-MM-dd", Inv), Text(p?.Name), Text(client), Text(e.Description), Num(e.Amount, cur), Text(cur), e.Billable ? "Yes" : "No",
                Text(d.Invoices.FirstOrDefault(i => i.Id == e.InvoiceId)?.Number), Text(System.IO.Path.GetFileName(e.ReceiptPath)),
            });
        }
        return sb.ToString();
    }

    static List<Invoice> InRange(IEnumerable<Invoice> invoices, DateTime? from, DateTime? to) =>
        invoices.Where(i => (from == null || LocalOf(i, i.IssuedUtc).Date >= from.Value.Date) && (to == null || LocalOf(i, i.IssuedUtc).Date <= to.Value.Date)).ToList();

    static DateTime LocalOf(Invoice i, DateTime utc)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(i.TimeZoneId); } catch { tz = State.Tz; }
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
    }

    static string Date(Invoice i, DateTime utc) => LocalOf(i, utc).ToString("yyyy-MM-dd", Inv);

    /// <summary>Amounts are real numbers (a negative stays negative), written with a dot and the currency's decimals.</summary>
    static string Num(decimal v, string currency) => v.ToString("F" + Fmt.Decimals(currency), Inv);

    /// <summary>Text cell: a leading = + - @ tab or CR is defused with a single quote so a spreadsheet never runs it; quoted per RFC 4180 when needed.</summary>
    static string Text(string? v)
    {
        v ??= "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    static void Row(StringBuilder sb, IEnumerable<string> cells) => sb.Append(string.Join(",", cells)).Append("\r\n");
}
