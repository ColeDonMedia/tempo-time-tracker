namespace Tempo;

public sealed record ReceivableRow(string Currency, decimal Outstanding, int OutstandingCount, decimal Overdue, int OverdueCount);

/// <summary>What clients owe, per currency, and the one definition of overdue: the local due date is before the local today.</summary>
public static class Receivables
{
    static DateTime LocalDate(DateTime utc, TimeZoneInfo tz) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz).Date;

    static bool Open(Invoice i) => i.Kind == "Invoice" && i.Status == "Issued" && i.Balance > 0;

    public static bool IsOverdue(Invoice inv, DateTime nowUtc, TimeZoneInfo tz) => Open(inv) && LocalDate(inv.DueUtc, tz) < LocalDate(nowUtc, tz);

    /// <summary>"€40.00  ·  $150.00": what is owed, one amount per currency, "" when nothing is owed.</summary>
    public static string OutstandingText(IEnumerable<ReceivableRow> rows) =>
        string.Join("  ·  ", rows.Where(r => r.Outstanding > 0).Select(r => Fmt.Money(r.Outstanding, r.Currency)));

    public static List<ReceivableRow> Totals(IEnumerable<Invoice> invoices, DateTime nowUtc, TimeZoneInfo tz)
    {
        var rows = new List<ReceivableRow>();
        foreach (var g in invoices.Where(Open).GroupBy(i => string.IsNullOrEmpty(i.Currency) ? "USD" : i.Currency).OrderBy(g => g.Key))
        {
            var od = g.Where(i => IsOverdue(i, nowUtc, tz)).ToList();
            rows.Add(new ReceivableRow(g.Key, g.Sum(i => i.Balance), g.Count(), od.Sum(i => i.Balance), od.Count));
        }
        return rows;
    }
}
