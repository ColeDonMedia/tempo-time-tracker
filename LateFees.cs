namespace Tempo;

/// <summary>The late-fee rule (a percent of what is still owed, once, after the grace period), shared by the manual button and the automatic option.</summary>
public static class LateFees
{
    /// <summary>The fee for this invoice: the percent of its balance, rounded to the currency's decimals.</summary>
    public static decimal Amount(Invoice inv, AppSettings s) =>
        Math.Round(inv.Balance * s.LateFeePercent / 100m, Fmt.Decimals(inv.Currency), MidpointRounding.AwayFromZero);

    /// <summary>Unpaid, non-void invoices (never quotes) with no fee yet, past due date plus grace days. Automatic runs also skip an invoice Tempo already charged once (so Undo sticks).</summary>
    public static bool Due(Invoice inv, AppSettings s, DateTime nowUtc, bool automatic) =>
        inv.Kind == "Invoice" && inv.Status == "Issued" && s.LateFeePercent > 0 && inv.LateFeeAmount == 0 && inv.Balance > 0
        && nowUtc > inv.DueUtc.AddDays(s.LateFeeGraceDays)
        && !(automatic && inv.LateFeeAutoUtc != null)
        && Amount(inv, s) > 0;

    /// <summary>Adds the fee to every invoice that is due, when "Apply late fees automatically" is on. Returns the invoices changed.</summary>
    public static List<Invoice> ApplyDue(IEnumerable<Invoice> invoices, AppSettings s, DateTime nowUtc)
    {
        var done = new List<Invoice>();
        if (!s.AutoLateFees) return done;
        foreach (var inv in invoices)
        {
            if (!Due(inv, s, nowUtc, true)) continue;
            inv.LateFeeAmount = Amount(inv, s);
            inv.LateFeeAutoUtc = nowUtc;
            inv.LateFeeAutoAmount = inv.LateFeeAmount;
            done.Add(inv);
        }
        return done;
    }

    /// <summary>Takes automatic fees off again (the auto marker stays, so they are not re-added). A fee the person changed since is left alone.</summary>
    public static void Undo(IEnumerable<Invoice> applied)
    {
        foreach (var inv in applied)
            if (inv.LateFeeAutoUtc != null && inv.LateFeeAmount > 0 && inv.LateFeeAmount == inv.LateFeeAutoAmount) inv.LateFeeAmount = 0;
    }
}
