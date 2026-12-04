namespace Tempo;

/// <summary>A person or brand you bill. Projects, invoices and rates inherit their details.</summary>
public class Client
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Address { get; set; } = "";
    public string TaxId { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Phone { get; set; } = "";
    public string ContactName { get; set; } = "";         // who to address the invoice to (the person who pays, not necessarily the business name)
    public decimal? DefaultRate { get; set; }
    public string Currency { get; set; } = "";            // "" = use the app default
    public int? PaymentTermsDays { get; set; }
    public decimal? TaxPercent { get; set; }
    public bool ReverseCharge { get; set; }               // business customer abroad: invoices carry no tax
    public bool Archived { get; set; }
    /// <summary>"" when the email was typed in Tempo; "AI assistant" when an assistant last set it (the user is asked before an email goes to it).</summary>
    public string EmailSetBy { get; set; } = "";
    /// <summary>True = Tempo never sends this client's payment reminders by itself (you can still send them from your mail app). Synced with the client.</summary>
    public bool NoAutoReminders { get; set; }
    public override string ToString() => Name;
}

/// <summary>A dated checkpoint inside a project. Lives in Project.Milestones so sync and trash carry it for free.</summary>
public class Milestone
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public DateTime? DueDate { get; set; }                // local calendar date
    public bool Done { get; set; }
    public DateTime? DoneUtc { get; set; }
}

public class Expense
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProjectId { get; set; } = "";
    public DateTime Date { get; set; }                    // local calendar date
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public bool Billable { get; set; } = true;
    public string ReceiptPath { get; set; } = "";
    public string? InvoiceId { get; set; }
}

public class Payment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime DateUtc { get; set; }
    public decimal Amount { get; set; }
    public string Note { get; set; } = "";
    public string Method { get; set; } = "";              // "" (older payments) | Venmo | Stripe | Square | Cash | Check | Bank transfer | Other
    public string Reference { get; set; } = "";           // e.g. the Stripe checkout session id, so a payment is never recorded twice
    /// <summary>"" for a payment the user entered; "AI assistant" when it was recorded through MCP. An audit mark only: never printed on the PDF.</summary>
    public string Source { get; set; } = "";
}

/// <summary>Anything deleted waits here (as JSON) until the user empties the list, so deletes can be undone.</summary>
public class TrashItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "";               // Session | Project | Invoice | Client | Expense
    public string Label { get; set; } = "";
    public DateTime DeletedUtc { get; set; }
    public string Json { get; set; } = "";
}

public class ProjectBundle
{
    public Project Project { get; set; } = new();
    public List<Session> Sessions { get; set; } = new();
    public List<Expense> Expenses { get; set; } = new();
}

/// <summary>A retainer or any invoice that repeats: Tempo creates the next one when it's due.</summary>
public class RecurringInvoice
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Frequency { get; set; } = "Monthly";   // Weekly | Monthly | Quarterly
    public DateTime NextRun { get; set; }                // local date
    public bool Active { get; set; } = true;
    public List<InvoiceLine> Lines { get; set; } = new();
    public string TaxLabel { get; set; } = "Tax";
    public decimal TaxPercent { get; set; }
    public int DueDays { get; set; } = 14;
    public string Note { get; set; } = "";
    public string PoNumber { get; set; } = "";
}
