namespace Tempo;

/// <summary>"Deposit requested" on an invoice: a fixed amount or a percent of the total, shown as "Deposit due now" with the rest as "Balance after deposit". Display only: status and Balance never change.</summary>
public static class Deposits
{
    /// <summary>The deposit in the invoice's currency (rounded to its decimals, halves away from zero, never above the total); null when none was requested or for a quote.</summary>
    public static decimal? Due(Invoice inv)
    {
        if (inv.Kind == "Quote") return null;
        int dec = Fmt.Decimals(inv.Currency);
        decimal v;
        if (inv.DepositPercent is > 0m) v = Math.Round(inv.Total * Math.Min(inv.DepositPercent.Value, 100m) / 100m, dec, MidpointRounding.AwayFromZero);
        else if (inv.DepositFixed is > 0m) v = Math.Round(inv.DepositFixed.Value, dec, MidpointRounding.AwayFromZero);
        else return null;
        v = Math.Min(v, Math.Max(0m, inv.Total));
        return v > 0m ? v : null;
    }

    /// <summary>Reads the Deposit box: "" = none, "500" = a fixed amount, "25%" = a percent. Zero means none. Throws <see cref="InvoiceException"/> for anything else.</summary>
    public static (decimal? Fixed, decimal? Percent) Parse(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return (null, null);
        bool pct = t.EndsWith('%');
        if (pct) t = t[..^1].Trim();
        if (!Ui.TryDec(t, out var v) || v < 0 || (pct && v > 100) || t.Contains('%')) throw new InvoiceException("The deposit should be an amount like 500 or a percent like 25%.");
        if (v == 0) return (null, null);
        return pct ? (null, v) : (v, null);
    }

    /// <summary>The two totals rows for the PDF and preview (English keys, translate them): what is due now (less anything already paid) and what remains after the deposit. Empty when there is nothing to ask for.</summary>
    public static List<(string Key, string Value)> Rows(Invoice inv)
    {
        var rows = new List<(string, string)>();
        if (inv.Status != "Issued" || Due(inv) is not decimal dep) return rows;
        var now = dep - inv.AmountPaid;
        if (now <= 0m) return rows;
        rows.Add(("Deposit due now", Fmt.Money(now, inv.Currency)));
        rows.Add(("Balance after deposit", Fmt.Money(inv.Total - dep, inv.Currency)));
        return rows;
    }
}
