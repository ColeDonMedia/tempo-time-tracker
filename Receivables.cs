namespace Tempo;

public sealed record ReceivableRow(string Currency, decimal Outstanding, int OutstandingCount, decimal Overdue, int OverdueCount);

/// <summary>What clients owe, per currency, and the one definition of overdue: the local due date is before the local today.</summary>
public static class Receivables
{
    static DateTime LocalDate(DateTime utc, TimeZoneInfo tz) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz).Date;

    static bool Open(Invoice i) => i.Kind == "Invoice" && i.Status == "Issued" && i.Balance > 0;

    public static bool IsOverdue(Invoice inv, DateTime nowUtc, TimeZoneInfo tz) => Open(inv) && LocalDate(inv.DueUtc, tz) < LocalDate(nowUtc, tz);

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
