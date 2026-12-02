using System.Globalization;
using System.Text.RegularExpressions;

namespace Tempo;

/// <summary>Venmo pay links. Tempo stores only the public username; Venmo can't tell Tempo when you're paid.</summary>
public static class Venmo
{
    static readonly Regex Name = new("^[A-Za-z0-9_-]{5,30}$", RegexOptions.Compiled);

    public static string Normalize(string? username) => (username ?? "").Trim().TrimStart('@').Trim();

    /// <summary>5-30 letters, digits, hyphens or underscores, with or without a leading @.</summary>
    public static bool IsValidUsername(string? username) => Name.IsMatch(Normalize(username));

    /// <summary>The profile link (used for the "Save Venmo QR code" button), or null when the username is not valid.</summary>
    public static string? ProfileLink(string? username) => IsValidUsername(username) ? "https://venmo.com/" + Normalize(username) : null;

    /// <summary>A pay link for this amount. Venmo works for USD only, so any other currency gives null.</summary>
    public static string? Link(string? username, decimal amount, string currency, string invoiceNumber)
    {
        if (!IsValidUsername(username) || amount <= 0 || !string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase)) return null;
        return ProfileLink(username) + "?txn=pay&amount=" + amount.ToString("F2", CultureInfo.InvariantCulture) + "&note=" + Uri.EscapeDataString("Invoice " + invoiceNumber);
    }

    /// <summary>The pay link a new invoice starts with, once its total is known: a Venmo link when that default is chosen (USD, valid username), else the default pay link.</summary>
    public static string DefaultPayLink(AppSettings s, Invoice inv)
    {
        if (s.DefaultPayLinkVenmo && Link(s.VenmoUsername, inv.GrandTotal, inv.Currency, inv.Number) is { } v) return v;
        return SafeOpen.IsPayLink(s.DefaultPayLink) ? s.DefaultPayLink : "";
    }

    /// <summary>True when the link was made by <see cref="Link"/> (so Tempo may recompute it when the total changes).</summary>
    public static bool IsVenmoPayLink(string? link)
    {
        if (string.IsNullOrWhiteSpace(link) || !Uri.TryCreate(link, UriKind.Absolute, out var u)) return false;
        return u.Scheme == Uri.UriSchemeHttps && u.Host == "venmo.com" && Name.IsMatch(u.AbsolutePath.Trim('/')) && u.Query.Contains("txn=pay", StringComparison.Ordinal);
    }
}
