namespace Tempo;

/// <summary>Volume caps on what an AI assistant may create, counted from the saved data so they hold across separate --mcp runs. UI-free; the clock is injectable.</summary>
public static class McpLimits
{
    public const string Assistant = "AI assistant";
    public const int MaxInvoicesPerHour = 20, MaxPaymentsPerInvoice = 50;
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);
    public static Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;
    public static DateTime Now => Clock();

    /// <summary>The description an invoice is compared by: its line descriptions, trimmed and lower-cased.</summary>
    public static string DescriptionKey(Invoice inv) => string.Join("|", inv.Lines.Select(l => (l.Description ?? "").Trim().ToLowerInvariant()));

    /// <summary>A refusal message for a new assistant-created invoice (hourly cap or duplicate), or null when it may go ahead.</summary>
    public static string? CheckInvoice(Workspace d, Invoice draft, DateTime nowUtc)
    {
        var mine = d.Invoices.Where(i => i.CreatedBy == Assistant && i.CreatedUtc is not null).ToList();
        if (mine.Count(i => i.CreatedUtc > nowUtc.AddHours(-1)) >= MaxInvoicesPerHour)
            return $"An AI assistant can create at most {MaxInvoicesPerHour} invoices an hour in Tempo, and that limit has been reached. Nothing was created. Ask the user to create further invoices in Tempo, or to try again later.";
        var key = DescriptionKey(draft);
        if (mine.Any(i => i.Status != "Void" && i.CreatedUtc > nowUtc - DuplicateWindow && string.Equals(i.ClientName, draft.ClientName, StringComparison.OrdinalIgnoreCase)
                          && i.Total == draft.Total && DescriptionKey(i) == key))
            return "An invoice with the same client, amount and description was already created in the last 10 minutes, so nothing was created. If the user really wants another one, they should create it in Tempo.";
        return null;
    }

    /// <summary>A refusal message when the invoice already holds the most payments an assistant may add, else null.</summary>
    public static string? CheckPayment(Invoice inv) =>
        inv.Payments.Count(p => p.Source == Assistant) >= MaxPaymentsPerInvoice
            ? $"An AI assistant can record at most {MaxPaymentsPerInvoice} payments on one invoice, and {inv.Number} has reached that limit. Nothing was recorded. The user can record further payments in Tempo."
            : null;
}
