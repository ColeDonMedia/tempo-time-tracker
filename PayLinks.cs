using System.Globalization;

namespace Tempo;

/// <summary>
/// The pay link an invoice shows right now (email, PDF, QR, preview). Our own Venmo link is stored without an amount and
/// rebuilt from the current balance each time, so a deposit, a late fee or a payment can never leave a stale amount behind.
/// </summary>
public static class PayLinks
{
    public static string ForInvoice(Invoice inv)
    {
        var link = inv.PayLink ?? "";
        if (link.Length == 0) return "";
        if (inv.Status is "Paid" or "Void") return "";
        if (inv.GrandTotal > 0 && inv.Balance <= 0) return "";   // fully settled by payments
        if (Venmo.IsVenmoPayLink(link))
        {
            if (inv.GrandTotal <= 0) return link;   // no total to rebuild from: leave it as stored
            var user = new Uri(link).AbsolutePath.Trim('/');
            return Venmo.Link(user, Math.Round(inv.Balance, 2), inv.Currency, inv.Number) ?? "";
        }
        return StripeSync.WithReference(link, inv.Number);
    }
}
