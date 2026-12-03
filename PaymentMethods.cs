namespace Tempo;

/// <summary>How a payment arrived. Stored as the English name ("" = not recorded, how every older payment reads); shown through Loc.</summary>
public static class PaymentMethods
{
    public static readonly string[] All = { "Venmo", "Stripe", "Square", "Cash", "Check", "Bank transfer", "Other" };

    /// <summary>The canonical name for what was typed (any case, "_" or "-" for a space), "" for blank, null when it is not a method.</summary>
    public static string? Parse(string? s)
    {
        var k = (s ?? "").Trim().Replace('_', ' ').Replace('-', ' ');
        while (k.Contains("  ")) k = k.Replace("  ", " ");
        if (k.Length == 0) return "";
        return All.FirstOrDefault(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The method of a payment: what was recorded, or for an older Stripe/Square payment (recorded only in its note) that service.</summary>
    public static string Of(Payment p)
    {
        var m = Parse(p.Method);
        if (!string.IsNullOrEmpty(m)) return m;
        return p.Note.Trim() is "Stripe" or "Square" ? p.Note.Trim() : "";
    }

    /// <summary>What a person recording a payment by hand most likely used: Venmo when the invoice's pay link is a Venmo link, else a bank transfer.</summary>
    public static string DefaultFor(Invoice inv) => Venmo.IsVenmoPayLink(inv.PayLink) ? "Venmo" : "Bank transfer";
}
