using System.IO;
using System.Windows.Media;

namespace Tempo;

public sealed class InvoiceException : Exception { public InvoiceException(string message) : base(message) { } }

public sealed class InvoiceDraft
{
    public Invoice Invoice { get; set; } = new();
    public List<Session> Sessions { get; set; } = new();
    public List<Expense> Expenses { get; set; } = new();
}

public static class InvoiceService
{
    // ---------------- drafting and issuing (UI-free; the Invoices page and headless callers share this) ----------------

    /// <summary>Everything the draft depends on. <see cref="Defaults"/> gives the values the Invoices page starts with.</summary>
    public sealed class Options
    {
        public string Kind = "Invoice";
        public string Number = "";
        public DateTime From, To;
        public string Grouping = "Task";
        public int DueDays;
        public string TaxLabel = "Tax"; public decimal TaxPercent;
        public string Tax2Label = ""; public decimal Tax2Percent;
        public bool ReverseCharge;
        public decimal DiscountPercent;
        public decimal? DepositFixed, DepositPercent;                // "deposit requested": at most one of them
        public string PoNumber = "", Note = "", PayLink = "", Template = "Classic";
        public bool IncludeTime = true, IncludeExpenses = true, IncludeTimesheet;
        public decimal? FixedFee;                                   // null = no fixed-fee line
        public string FixedFeeDescription = "";                     // "" = "{project} — Fixed fee"
        public bool AllowFixedFeeOverrun;                           // a person who saw the warning may bill past the fixed fee; assistants never do
        public List<InvoiceLine> CustomLines = new();
    }

    /// <summary>
    /// Fixed fee already billed on a project: the "Fee" lines of its invoices that are not void. Quotes never count (they bill nothing),
    /// and an invoice that was deleted is gone from the list, so it does not count either.
    /// </summary>
    public static decimal FixedFeeBilled(Project p) =>
        State.Data.Invoices.Where(i => i.ProjectId == p.Id && i.Kind != "Quote" && i.Status != "Void").Sum(i => i.Lines.Where(l => l.Kind == "Fee").Sum(l => l.Amount));

    /// <summary>
    /// A new, unsent invoice (or quote) with the same client, lines, taxes and terms, dated today. Nothing that happened to the
    /// original comes along: payments, late fee, send and reminder history, Square, the PDF, and the sessions and expenses it billed.
    /// </summary>
    public static Invoice Duplicate(Invoice src, DateTime nowUtc)
    {
        var d = State.Data; bool quote = src.Kind == "Quote";
        InvoiceLine Copy(InvoiceLine l) => new() { Description = l.Description, Hours = l.Hours, Rate = l.Rate, Amount = l.Amount, Kind = l.Kind, Unit = l.Unit };
        var inv = new Invoice
        {
            Kind = src.Kind, Status = quote ? "Sent" : "Issued", Number = quote ? NextQuoteNumber() : State.NextInvoiceNumber(), Language = src.Language,
            ProjectId = src.ProjectId, ProjectName = src.ProjectName, ClientId = src.ClientId, ClientName = src.ClientName, ClientEmail = src.ClientEmail,
            ClientAddress = src.ClientAddress, JobSiteAddress = src.JobSiteAddress, PoNumber = src.PoNumber, ClientTaxId = src.ClientTaxId, ReverseCharge = src.ReverseCharge,
            IssuedUtc = nowUtc, DueUtc = nowUtc + (src.DueUtc - src.IssuedUtc), PeriodFrom = State.TodayLocal, PeriodTo = State.TodayLocal, TimeZoneId = State.Tz.Id,
            Currency = src.Currency, Lines = src.Lines.Select(Copy).ToList(), TotalHours = src.TotalHours, DiscountPercent = src.DiscountPercent,
            TaxLabel = src.TaxLabel, TaxPercent = src.TaxPercent, Taxes = src.Taxes.Select(t => new TaxLine { Label = t.Label, Percent = t.Percent }).ToList(),
            DepositFixed = src.DepositFixed, DepositPercent = src.DepositPercent, Note = src.Note, PaymentInstructions = d.Billing.PaymentInstructions,
            StudioName = src.StudioName, StudioEmail = src.StudioEmail, StudioAddress = src.StudioAddress, TaxId = src.TaxId, LogoPath = src.LogoPath,
            Template = src.Template, PayLink = Venmo.DefaultPayLink(d.Settings, src.Currency),
        };
        ApplyTotals(inv);
        return inv;
    }

    /// <summary>True when this invoice bills a fixed fee and its project has now billed more than the whole fee.</summary>
    public static bool OverbilledFee(Invoice inv) =>
        inv.Kind != "Quote" && inv.Lines.Any(l => l.Kind == "Fee") && State.Data.Projects.FirstOrDefault(p => p.Id == inv.ProjectId) is { } p && FixedFeeBilled(p) > p.BudgetValue;

    /// <summary>What is left of a project's fixed fee to bill: the fee minus what is billed, never below zero.</summary>
    public static decimal FixedFeeRemaining(Project p) => Math.Max(0m, p.BudgetValue - FixedFeeBilled(p));

    /// <summary>The page's starting values for a project ("All unbilled" range, the client's terms and tax, a fixed fee for fixed-fee projects).</summary>
    public static Options Defaults(Project p, string kind = "Invoice")
    {
        var d = State.Data; var s = d.Settings; var c = State.ClientOf(p);
        bool quote = kind == "Quote";
        bool fixedProject = p.BudgetType == "Fixed" && !quote;
        var today = State.TodayLocal;
        var first = d.Sessions.Where(x => x.ProjectId == p.Id && x.InvoiceId == null).Select(x => State.ToLocal(x.StartedAtUtc).Date).DefaultIfEmpty(today).Min();
        return new Options
        {
            Kind = kind, Number = quote ? NextQuoteNumber() : d.InvoiceNumber, From = first, To = today, Grouping = s.InvoiceGrouping,
            DueDays = c?.PaymentTermsDays ?? (quote ? 30 : s.PaymentTermsDays), TaxLabel = s.TaxLabel, TaxPercent = c?.TaxPercent ?? s.DefaultTaxPercent,
            ReverseCharge = c?.ReverseCharge == true, Note = d.Billing.Note, PayLink = Venmo.DefaultPayLink(s, string.IsNullOrEmpty(c?.Currency) ? s.CurrencyCode : c!.Currency),
            Template = s.InvoiceTemplate, IncludeTime = !fixedProject, IncludeExpenses = true,
            FixedFee = fixedProject && FixedFeeRemaining(p) is > 0m and var rest ? rest : null,
        };
    }

    /// <summary>The page's starting values for an invoice with no project (line items only) for this client.</summary>
    public static Options DefaultsFor(Client c, string kind = "Invoice")
    {
        var d = State.Data; var s = d.Settings; bool quote = kind == "Quote"; var today = State.TodayLocal;
        return new Options
        {
            Kind = kind, Number = quote ? NextQuoteNumber() : d.InvoiceNumber, From = today, To = today, Grouping = s.InvoiceGrouping,
            DueDays = c.PaymentTermsDays ?? (quote ? 30 : s.PaymentTermsDays), TaxLabel = s.TaxLabel, TaxPercent = c.TaxPercent ?? s.DefaultTaxPercent, ReverseCharge = c.ReverseCharge, Note = d.Billing.Note,
            PayLink = Venmo.DefaultPayLink(s, string.IsNullOrEmpty(c.Currency) ? s.CurrencyCode : c.Currency),
            Template = s.InvoiceTemplate, IncludeTime = false, IncludeExpenses = false,
        };
    }

    /// <summary>The draft invoice for a project with the default options: unbilled billable time and expenses, the client's terms, the next number.</summary>
    public static InvoiceDraft Draft(string projectId, string kind = "Invoice")
    {
        var p = State.Proj(projectId) ?? throw new InvoiceException("Create a project to invoice.");
        return Build(p, Defaults(p, kind));
    }

    /// <summary>Builds a draft from explicit options. Changes nothing in the workspace.</summary>
    public static InvoiceDraft Build(Project? p, Options o, Client? client0 = null)
    {
        if (p == null && client0 == null) throw new InvoiceException("Choose a client or a project to invoice.");
        bool quote = o.Kind == "Quote";
        var d = State.Data; var s = d.Settings; var b = d.Billing;
        var client = p == null ? client0 : State.ClientOf(p);
        DateTime f = State.TodayLocal, t = f;
        if (!quote)
        {
            f = o.From; t = o.To;
            if (t < f) throw new InvoiceException("The end date is before the start date.");
        }
        if (o.TaxPercent < 0 || o.TaxPercent > 100 || o.Tax2Percent < 0 || o.Tax2Percent > 100) throw new InvoiceException("Tax % should be between 0 and 100.");
        if (o.DiscountPercent < 0 || o.DiscountPercent > 100) throw new InvoiceException("Discount % should be between 0 and 100.");
        if (o.DepositFixed is < 0 || o.DepositPercent is < 0 or > 100) throw new InvoiceException("The deposit should be an amount like 500 or a percent like 25%.");
        if (o.DueDays < 0 || o.DueDays > 365) throw new InvoiceException("Due days should be a number from 0 to 365.");

        var lines = new List<InvoiceLine>(); var sessions = new List<Session>(); var expenses = new List<Expense>();
        if (!quote)
        {
            if (p != null && o.IncludeTime) { var (tl, ss) = BuildLines(p, f, t, o.Grouping, s.RoundingMinutes); lines.AddRange(tl); sessions = ss; }
            if (p != null && o.IncludeExpenses) { var (el, es) = ExpenseLines(p, f, t); lines.AddRange(el); expenses = es; }
            if (p != null && o.FixedFee is decimal fa)
            {
                if (fa <= 0) throw new InvoiceException("Enter an amount greater than zero.");
                fa = Math.Round(fa, 2);
                if (p.BudgetType == "Fixed" && !o.AllowFixedFeeOverrun)
                {
                    var billed = FixedFeeBilled(p);
                    if (billed + fa > p.BudgetValue)
                    {
                        var cur = string.IsNullOrEmpty(client?.Currency) ? s.CurrencyCode : client!.Currency;
                        throw new InvoiceException(Loc.F("This would bill {0} in fixed fees for “{1}”, more than its fixed fee of {2}. Already billed: {3}.",
                            Fmt.Money(billed + fa, cur), p.Name, Fmt.Money(p.BudgetValue, cur), Fmt.Money(billed, cur)));
                    }
                }
                lines.Add(new InvoiceLine { Description = string.IsNullOrWhiteSpace(o.FixedFeeDescription) ? $"{p.Name} — {Loc.T("Fixed fee")}" : o.FixedFeeDescription.Trim(), Amount = fa, Kind = "Fee" });
            }
        }
        lines.AddRange(o.CustomLines.Where(l => !string.IsNullOrWhiteSpace(l.Description) || l.Amount != 0).Select(l => new InvoiceLine { Description = l.Description, Hours = l.Hours, Rate = l.Rate, Amount = l.Amount, Kind = "Custom", Unit = UnitOf(l) }));

        if (!quote && !SafeOpen.IsPayLink(o.PayLink.Trim())) throw new InvoiceException("Pay links must start with https://");
        var now = DateTime.UtcNow;
        var inv = new Invoice
        {
            Kind = quote ? "Quote" : "Invoice", Language = Loc.Current, Number = o.Number.Trim(), ProjectId = p?.Id ?? "", ProjectName = p?.Name ?? "", ClientId = client?.Id ?? "",
            ClientName = client?.Name ?? p?.Client ?? "", ClientEmail = client?.Email ?? p?.ClientEmail ?? "", ClientAddress = client?.Address ?? p?.ClientAddress ?? "", JobSiteAddress = (p?.JobSiteAddress ?? "").Trim(),
            PoNumber = o.PoNumber.Trim(), IssuedUtc = now, DueUtc = now.AddDays(o.DueDays), PeriodFrom = f, PeriodTo = t, TimeZoneId = State.Tz.Id,
            Currency = string.IsNullOrEmpty(client?.Currency) ? s.CurrencyCode : client!.Currency,
            Lines = lines, DiscountPercent = o.DiscountPercent, TaxLabel = string.IsNullOrWhiteSpace(o.TaxLabel) ? "Tax" : o.TaxLabel.Trim(), TaxPercent = o.TaxPercent,
            Note = o.Note.Trim(), PaymentInstructions = b.PaymentInstructions, StudioName = b.Name, StudioEmail = b.Email, StudioAddress = b.Address,
            TaxId = b.TaxId, LogoPath = b.LogoPath, Template = o.Template, PayLink = quote ? "" : o.PayLink.Trim(),
            SessionIds = sessions.Select(x => x.Id).ToList(), ExpenseIds = expenses.Select(x => x.Id).ToList(),
            IncludeTimesheet = !quote && o.IncludeTimesheet, Status = quote ? "Sent" : "Issued"
        };
        if (inv.IncludeTimesheet) inv.Timesheet = TimesheetLines(sessions);
        if (o.Tax2Percent > 0)
            inv.Taxes = new() { new TaxLine { Label = inv.TaxLabel, Percent = o.TaxPercent }, new TaxLine { Label = string.IsNullOrWhiteSpace(o.Tax2Label) ? "Tax" : o.Tax2Label.Trim(), Percent = o.Tax2Percent } };
        inv.ReverseCharge = o.ReverseCharge;
        if (!quote) { inv.DepositFixed = o.DepositFixed is > 0m ? o.DepositFixed : null; inv.DepositPercent = o.DepositFixed is > 0m ? null : o.DepositPercent is > 0m ? o.DepositPercent : null; }
        inv.ClientTaxId = client?.TaxId ?? "";
        ApplyTotals(inv);
        return new InvoiceDraft { Invoice = inv, Sessions = sessions, Expenses = expenses };
    }

    /// <summary>Throws an <see cref="InvoiceException"/> (plain-language message) when the draft can't be issued.</summary>
    public static void Validate(InvoiceDraft draft)
    {
        var inv = draft.Invoice;
        if (inv.Lines.Count == 0) throw new InvoiceException(inv.Kind == "Quote" ? "Add at least one line item." : "Nothing to invoice.");
        if (string.IsNullOrWhiteSpace(inv.Number)) throw new InvoiceException("Give the invoice a number.");
        if (State.Data.Invoices.Any(i => i.Number.Equals(inv.Number, StringComparison.OrdinalIgnoreCase) && i.Status != "Void"))
            throw new InvoiceException(Loc.F("Invoice number {0} is already used.", inv.Number));
    }

    /// <summary>
    /// Validates, writes the PDF when <paramref name="pdfPath"/> is given, links the time and expenses to the invoice, stores it,
    /// bumps the counters and saves. Nothing is changed if validation or the PDF fails. Throws <see cref="InvoiceException"/>.
    /// </summary>
    public static Invoice Issue(InvoiceDraft draft, string? pdfPath)
    {
        Validate(draft);
        var inv = draft.Invoice;
        if (!string.IsNullOrEmpty(pdfPath))
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(pdfPath));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                WritePdf(inv, pdfPath);
            }
            catch (Exception ex) { throw new InvoiceException(Loc.T("The invoice could not be saved: ") + ex.Message); }
            inv.FilePath = pdfPath;
        }
        var d = State.Data;
        foreach (var s in draft.Sessions) s.InvoiceId = inv.Id;
        foreach (var e in draft.Expenses) e.InvoiceId = inv.Id;
        d.Invoices.Add(inv);
        if (inv.Kind == "Quote") d.QuoteCounter = Math.Max(d.QuoteCounter, 1) + 1;
        else { d.InvoiceCounter = Math.Max(d.InvoiceCounter, 1) + 1; d.InvoiceNumber = State.NextInvoiceNumber(); }
        State.Notify();
        return inv;
    }

    /// <summary>Where the copy of an invoice that gets attached to an email is written: always Tempo's own invoices folder, never the path the record points at.</summary>
    public static string EmailPdfPath(Invoice inv) => Path.Combine(State.Dir, "invoices", SafeName($"{inv.Number} {inv.ClientName}") + ".pdf");

    /// <summary>Where a headless caller should write the PDF: Tempo's data folder, <c>invoices\&lt;number&gt;.pdf</c>. Never overwrites an existing file.</summary>
    public static string DefaultPdfPath(Invoice inv)
    {
        var stem = SafeFileStem(inv.Number);
        var dir = Path.Combine(State.Dir, "invoices");
        var path = Path.Combine(dir, stem + ".pdf");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"{stem} ({n}).pdf");
        return path;
    }

    /// <summary>A file name stem with no separators, no "..", no invalid characters; never empty.</summary>
    public static string SafeFileStem(string? s)
    {
        s = SafeName(s ?? "");
        while (s.Contains("..")) s = s.Replace("..", "-");
        s = s.Trim(' ', '.');
        return s.Length == 0 ? "invoice" : s.Length > 100 ? s[..100].TrimEnd(' ', '.') : s;
    }

    public static (List<InvoiceLine> Lines, List<Session> Sessions) BuildLines(Project p, DateTime fromLocal, DateTime toLocal, string grouping, int roundMinutes)
    {
        var s0 = State.ToUtc(fromLocal.Date);
        var s1 = State.ToUtc(toLocal.Date.AddDays(1));
        var ss = State.Data.Sessions
            .Where(s => s.ProjectId == p.Id && s.InvoiceId == null && s.Billable && s.StartedAtUtc >= s0 && s.StartedAtUtc < s1)
            .OrderBy(s => s.StartedAtUtc).ToList();

        string Key(Session s) => grouping switch
        {
            "Day" => State.ToLocal(s.StartedAtUtc).ToString("yyyy-MM-dd") + "|" + s.HourlyRate,
            "Entry" => s.Id,
            _ => (string.IsNullOrWhiteSpace(s.Task) ? "Work session" : s.Task.Trim()) + "|" + s.HourlyRate,
        };

        var lines = new List<InvoiceLine>();
        foreach (var g in ss.GroupBy(Key))
        {
            var first = g.First();
            var ms = g.Sum(s => s.DurationMilliseconds);
            double minutes = ms / 60000.0;
            if (roundMinutes > 0) minutes = Math.Ceiling(minutes / roundMinutes) * roundMinutes;
            var hours = Math.Max(0.01m, Math.Round((decimal)minutes / 60m, 2));
            var local = State.ToLocal(first.StartedAtUtc);
            string desc = grouping switch
            {
                "Day" => Fmt.Date(local) + " — " + string.Join(", ", g.Select(s => string.IsNullOrWhiteSpace(s.Task) ? "Work session" : s.Task.Trim()).Distinct().Take(3)),
                "Entry" => local.ToString("MMM d") + " — " + (string.IsNullOrWhiteSpace(first.Task) ? "Work session" : first.Task.Trim()),
                _ => string.IsNullOrWhiteSpace(first.Task) ? "Work session" : first.Task.Trim(),
            };
            lines.Add(new InvoiceLine { Description = desc, Hours = hours, Rate = first.HourlyRate, Amount = Math.Round(hours * first.HourlyRate, 2), Kind = "Time" });
        }
        return (lines, ss);
    }

    /// <summary>Billable, not-yet-invoiced expenses for a project in a date range, as invoice lines.</summary>
    public static (List<InvoiceLine> Lines, List<Expense> Expenses) ExpenseLines(Project p, DateTime fromLocal, DateTime toLocal)
    {
        var f = fromLocal.Date; var t = toLocal.Date;
        var es = State.Data.Expenses
            .Where(e => e.ProjectId == p.Id && e.InvoiceId == null && e.Billable && e.Date.Date >= f && e.Date.Date <= t)
            .OrderBy(e => e.Date).ToList();
        var lines = es.Select(e => new InvoiceLine
        {
            Description = Loc.F("Expense: {0}", string.IsNullOrWhiteSpace(e.Description) ? Loc.T("Expense") : e.Description) + " (" + Fmt.Date(e.Date) + ")",
            Amount = e.Amount, Kind = "Expense"
        }).ToList();
        return (lines, es);
    }

    /// <summary>A short list of the tracked time behind an invoice, attached as its last page.</summary>
    public static List<InvoiceLine> TimesheetLines(IEnumerable<Session> sessions) =>
        sessions.OrderBy(s => s.StartedAtUtc).Select(s => new InvoiceLine
        {
            Description = Fmt.Date(State.ToLocal(s.StartedAtUtc)) + "   " + (string.IsNullOrWhiteSpace(s.Task) ? Loc.T("Work session") : s.Task.Trim()),
            Hours = Math.Round(s.DurationMilliseconds / 3600000m, 2), Kind = "Time"
        }).ToList();

    /// <summary>The job-site line for the PDF and preview: trimmed, "" when the invoice has none.</summary>
    public static string JobSiteLine(Invoice inv) => (inv.JobSiteAddress ?? "").Trim();

    /// <summary>Adds a payment to an invoice and marks it paid when nothing is left owing. Shared by the Record payment dialog and the AI tools.</summary>
    public static Payment RecordPayment(Invoice inv, decimal amount, DateTime dateUtc, string method, string note)
    {
        var p = new Payment { DateUtc = dateUtc, Amount = Math.Round(amount, 2), Method = method, Note = note };
        inv.Payments.Add(p);
        if (inv.Balance <= 0) { inv.Status = "Paid"; inv.PaidUtc = dateUtc; }
        return p;
    }

    /// <summary>Closes an invoice that was paid outside Tempo: whatever is left is recorded as of the day it arrived.</summary>
    public static void MarkPaid(Invoice inv, DateTime dateUtc, string method, string note)
    {
        if (inv.Balance > 0) RecordPayment(inv, inv.Balance, dateUtc, method, note);
        else { inv.Status = "Paid"; inv.PaidUtc = dateUtc; }
    }

    /// <summary>One line of the PDF's payments list: date, method (when recorded) and amount, in the invoice's language and time zone.</summary>
    public static string PaymentLine(Invoice inv, Payment p)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(inv.TimeZoneId); } catch { tz = TimeZoneInfo.Local; }
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(p.DateUtc, DateTimeKind.Utc), tz);
        var method = PaymentMethods.Of(p);
        var parts = new List<string> { Fmt.Date(local, inv.Language) };
        if (method.Length > 0) parts.Add(Loc.For(inv.Language, method));
        parts.Add(Fmt.Money(p.Amount, inv.Currency));
        return string.Join("  ·  ", parts);
    }

    /// <summary>"added by AI assistant" for a payment an assistant recorded, "" for the user's own. Shown in the Record payment list only.</summary>
    public static string PaymentAuditNote(Payment p) => string.IsNullOrEmpty(p.Source) ? "" : Loc.T("added by AI assistant");

    public const int MaxUnitLength = 12;

    /// <summary>The unit as printed: trimmed, capped, and "" for hours (empty, h, hr, hrs, hour, hours in any case).</summary>
    public static string UnitOf(InvoiceLine l)
    {
        var u = (l.Unit ?? "").Trim();
        if (u.Length > MaxUnitLength) u = u[..MaxUnitLength].TrimEnd();
        return u.ToLowerInvariant() is "" or "h" or "hr" or "hrs" or "hour" or "hours" ? "" : u;
    }

    /// <summary>True when the quantity of this line is a count of something other than hours (so the table column is "Qty", not "Hours").</summary>
    public static bool HasOwnUnit(InvoiceLine l) => l.Kind == "Custom" && UnitOf(l).Length > 0;

    /// <summary>Column title for the quantity: "HOURS" (as it always was) unless a line counts something else, then "QTY".</summary>
    public static string QtyHeader(Invoice inv) => inv.Lines.Any(HasOwnUnit) ? "QTY" : "HOURS";

    /// <summary>What the quantity column shows for a line; empty for fees and expenses. Hours lines read "1.50" under HOURS and "1.50 h" under QTY.</summary>
    public static string QtyCell(Invoice inv, InvoiceLine l)
    {
        bool qty = QtyHeader(inv) == "QTY";
        if (l.Kind is "Time" or "") return l.Hours.ToString("0.00") + (qty ? " h" : "");
        if (l.Kind != "Custom") return "";
        var u = UnitOf(l);
        if (u.Length > 0) return l.Hours.ToString("0.##") + " " + u;
        return l.Hours.ToString("0.##") + (qty ? " h" : "");
    }

    public static void ApplyTotals(Invoice inv)
    {
        inv.TotalHours = inv.Lines.Where(l => l.Kind is "Time" or "").Sum(l => l.Hours);
        inv.Subtotal = inv.Lines.Sum(l => l.Amount);
        inv.DiscountAmount = Math.Round(inv.Subtotal * inv.DiscountPercent / 100m, 2);
        var taxable = inv.Subtotal - inv.DiscountAmount;
        if (inv.ReverseCharge) inv.TaxAmount = 0m;
        else if (inv.Taxes.Count > 0)
        {
            inv.TaxPercent = inv.Taxes.Sum(t => t.Percent);   // kept for older views that show one rate
            inv.TaxAmount = inv.Taxes.Sum(t => TaxFor(taxable, t.Percent));
        }
        else inv.TaxAmount = TaxFor(taxable, inv.TaxPercent);
        inv.Total = taxable + inv.TaxAmount;
    }

    public static decimal TaxFor(decimal taxable, decimal percent) => Math.Round(taxable * percent / 100m, 2);

    /// <summary>The tax lines an invoice shows: its own list, or the single legacy tax.</summary>
    public static List<TaxLine> TaxLines(Invoice inv) =>
        inv.ReverseCharge ? new() : inv.Taxes.Count > 0 ? inv.Taxes : inv.TaxPercent != 0 ? new() { new TaxLine { Label = inv.TaxLabel, Percent = inv.TaxPercent } } : new();

    public static string NextQuoteNumber()
    {
        var n = Math.Max(1, State.Data.QuoteCounter);
        string Make(int i) => $"QUO-{DateTime.Now.Year}-{i:000}";
        while (State.Data.Invoices.Any(i => i.Number == Make(n))) n++;
        return Make(n);
    }

    public static string PayQrFileName(Invoice inv) => SafeName(inv.Number) + "-pay.png";

    public static string SafeName(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '-');
        return s.Trim();
    }

    // ---------------- PDF (Tempo's own writer, see Pdf.cs) ----------------
    static Color Hex(string h) => (Color)ColorConverter.ConvertFromString(h);
    static readonly Color Ink = Hex("#1E2B34"), Muted = Hex("#5E6A74"), Faint = Hex("#8A949C"), Rule = Hex("#DDE2E0"),
                          RowRule = Hex("#E6EAE8"), HeadRule = Hex("#BFC7C4"), Blue = Hex("#0068F0"), Green = Hex("#008A5A"), White = Hex("#FFFFFF");

    public static void WritePdf(Invoice inv, string path)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(inv.TimeZoneId); } catch { tz = TimeZoneInfo.Local; }
        DateTime L(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        string D(DateTime d) => Fmt.Date(d, inv.Language);
        string Tr(string s) => Loc.For(inv.Language, s);
        string Mo(decimal v) => Fmt.Money(v, inv.Currency);

        bool quote = inv.Kind == "Quote";
        bool bold = inv.Template == "Bold", minimal = inv.Template == "Minimal";
        Color accent = minimal ? Ink : Blue;

        var w = new PdfWriter();
        bool letter = Fmt.UsLetter(inv.Currency);
        double PW = letter ? 612 : 595.28, PH = letter ? 792 : 841.89, M = 44, cw = PW - 2 * M, limit = PH - M - 24;
        var page = w.AddPage(PW, PH);
        double y = M;

        // the logo must be the copy Tempo keeps in its own data folder (never a network or arbitrary path)
        PdfWriter.Img? logo = SafeOpen.IsAllowed(inv.LogoPath, State.Dir, ".png", ".jpg", ".jpeg") && File.Exists(inv.LogoPath) ? w.LoadImage(inv.LogoPath) : null;

        double Para(PdfWriter.Page pg, double x, double top, double width, string text, double size, bool b, Color c)
        {
            foreach (var line in w.Wrap(text, width, size, b)) { pg.Text(x, top, line, size, b, c); top += size * 1.35; }
            return top;
        }

        // ---- header ----
        Color nameColor = bold ? White : Ink, subColor = bold ? Hex("#D6E6FF") : Muted, titleColor = bold ? White : accent;
        if (bold) { page.Rect(0, 0, PW, 108, Blue); y = 28; }
        double leftX = M;
        if (logo != null)
        {
            double k = Math.Min(54.0 / logo.Width, 54.0 / logo.Height);
            page.Image(logo, M, y, logo.Width * k, logo.Height * k);
            leftX += 66;
        }
        var name = string.IsNullOrWhiteSpace(inv.StudioName) ? Tr("Your studio") : inv.StudioName;
        double ny = Para(page, leftX, y, cw * 0.55 - (leftX - M), name, 17, true, nameColor);
        if (!string.IsNullOrWhiteSpace(inv.StudioEmail)) ny = Para(page, leftX, ny + 1, cw * 0.55, inv.StudioEmail, 10, false, subColor);
        double right = M + cw;
        page.TextRight(right, y - 2, Tr(quote ? "QUOTE" : "INVOICE"), minimal ? 22 : 26, true, titleColor);
        page.TextRight(right, y + 34, inv.Number, 12, true, bold ? White : Ink);
        string? stamp = null; Color stampColor = Green;
        if (quote) { if (inv.Status == "Accepted") stamp = Tr("Accepted").ToUpperInvariant(); else if (inv.Status == "Declined") { stamp = Tr("Declined").ToUpperInvariant(); stampColor = Faint; } }
        else if (inv.Status == "Paid") stamp = Tr("PAID") + (inv.PaidUtc is DateTime pd ? "  " + D(L(pd)) : "");
        else if (inv.Status == "Void") { stamp = Tr("VOID"); stampColor = Faint; }
        if (stamp != null) page.TextRight(right, y + 52, stamp, 10, true, bold ? White : stampColor);
        if (bold) y = 108 + 26;
        else
        {
            y = Math.Max(ny, y + 70) + 12;
            if (!minimal) page.Line(M, y, M + cw, y, 0.8, Rule);
            y += minimal ? 6 : 18;
        }

        // ---- parties + details ----
        double detW = 225, colW = (cw - detW - 24) / 2;
        double yb = y, yf = y, yd = y;
        page.Text(M, yb, Tr("BILL TO"), 8, true, Faint); yb += 13;
        yb = Para(page, M, yb, colW, inv.ClientName, 11, true, Ink);
        if (!string.IsNullOrWhiteSpace(inv.ProjectName)) yb = Para(page, M, yb, colW, inv.ProjectName, 10, false, Muted);
        if (!string.IsNullOrWhiteSpace(inv.ClientEmail)) yb = Para(page, M, yb, colW, inv.ClientEmail, 10, false, Muted);
        if (!string.IsNullOrWhiteSpace(inv.ClientAddress)) yb = Para(page, M, yb, colW, inv.ClientAddress, 10, false, Muted);
        if (JobSiteLine(inv).Length > 0)
        {
            page.Text(M, yb + 4, Tr("JOB SITE"), 8, true, Faint); yb += 17;
            yb = Para(page, M, yb, colW, JobSiteLine(inv), 10, false, Muted);
        }
        double fx = M + colW + 12;
        page.Text(fx, yf, Tr("FROM"), 8, true, Faint); yf += 13;
        if (!string.IsNullOrWhiteSpace(inv.StudioAddress)) yf = Para(page, fx, yf, colW, inv.StudioAddress, 10, false, Muted);
        if (!string.IsNullOrWhiteSpace(inv.TaxId)) yf = Para(page, fx, yf, colW, Tr("Tax ID: ") + inv.TaxId, 10, false, Muted);
        double dx = M + cw - detW;
        void Kv(string k, string v) { page.Text(dx, yd, k, 10, false, Faint); page.TextRight(dx + detW, yd, v, 10, true, Ink); yd += 14; }
        Kv(Tr("Issued date"), D(L(inv.IssuedUtc)));
        Kv(Tr(quote ? "Valid until" : "Due date"), D(L(inv.DueUtc)));
        if (!quote && inv.Lines.Any(l => l.Kind is "Time" or "")) Kv(Tr("Period"), D(inv.PeriodFrom) + " – " + D(inv.PeriodTo));
        if (!string.IsNullOrWhiteSpace(inv.PoNumber)) Kv(Tr("PO number"), inv.PoNumber);
        Kv(Tr("Currency"), inv.Currency);
        y = Math.Max(yb, Math.Max(yf, yd)) + 24;

        // ---- line items ----
        bool qtyCol = QtyHeader(inv) == "QTY";
        double c0 = cw * (qtyCol ? 5.4 : 6.0) / 10.4, c1 = cw * (qtyCol ? 1.8 : 1.2) / 10.4, c2 = cw * 1.5 / 10.4, c3 = cw * 1.7 / 10.4;
        double x1 = M + c0 + c1, x2 = x1 + c2, x3 = x2 + c3;
        void TableHeader()
        {
            page.Text(M, y, Tr("DESCRIPTION"), 8, true, Faint);
            page.TextRight(M + c0 + c1, y, Tr(QtyHeader(inv)), 8, true, Faint);
            page.TextRight(x2, y, Tr("RATE"), 8, true, Faint);
            page.TextRight(x3, y, Tr("AMOUNT"), 8, true, Faint);
            y += 16;
            page.Line(M, y, M + cw, y, 1, HeadRule);
        }
        TableHeader();
        foreach (var l in inv.Lines)
        {
            var lines = w.Wrap(l.Description, c0 - 14, 10, false);
            double rowH = lines.Count * 13.5 + 14;
            if (y + rowH > limit) { page = w.AddPage(PW, PH); y = M; TableHeader(); }
            double ty = y + 7;
            foreach (var ln in lines) { page.Text(M, ty, ln, 10, false, Ink); ty += 13.5; }
            bool time = l.Kind is "Time" or "";
            bool custom = l.Kind == "Custom";
            var qc = QtyCell(inv, l);
            if (qc.Length > 0) page.TextRight(M + c0 + c1, y + 7, qc, 10, false, Ink);
            if (time || custom) page.TextRight(x2, y + 7, Mo(l.Rate), 10, false, Ink);
            page.TextRight(x3, y + 7, Mo(l.Amount), 10, true, Ink);
            y += rowH;
            if (!minimal) page.Line(M, y, M + cw, y, 0.6, RowRule);
        }

        // ---- totals ----
        var rows = new List<(string K, string V, bool Big)>();
        if (inv.TotalHours > 0) rows.Add((Tr("Total hours"), inv.TotalHours.ToString("0.00"), false));
        rows.Add((Tr("Subtotal"), Mo(inv.Subtotal), false));
        if (inv.DiscountAmount != 0) rows.Add((Loc.FFor(inv.Language, "Discount ({0}%)", Fmt.Dec(inv.DiscountPercent)), "-" + Mo(inv.DiscountAmount), false));
        var taxableAmt = inv.Subtotal - inv.DiscountAmount;
        foreach (var tl in TaxLines(inv))
            rows.Add(($"{Tr(tl.Label)} ({Fmt.Dec(tl.Percent)}%)", Mo(TaxFor(taxableAmt, tl.Percent)), false));
        if (inv.ReverseCharge) rows.Add((Tr("VAT reverse charge"), Mo(0), false));
        if (inv.LateFeeAmount != 0) rows.Add((Tr("Late fee"), Mo(inv.LateFeeAmount), false));
        if (quote) rows.Add((Tr("Total").ToUpperInvariant(), Mo(inv.GrandTotal), true));
        else if (inv.Status == "Paid") rows.Add((Tr("TOTAL PAID"), Mo(inv.GrandTotal), true));
        else if (inv.AmountPaid > 0)
        {
            rows.Add((Tr("TOTAL DUE"), Mo(inv.GrandTotal), false));
            rows.Add((Tr("Paid to date"), "-" + Mo(inv.AmountPaid), false));
            rows.Add((Tr("BALANCE DUE"), Mo(inv.Balance), true));
        }
        else rows.Add((Tr("TOTAL DUE"), Mo(inv.GrandTotal), true));
        foreach (var (dk, dv) in Deposits.Rows(inv)) rows.Add((Tr(dk), dv, false));
        double totH = rows.Count * 18 + 30;
        y += 18;
        if (y + totH > limit) { page = w.AddPage(PW, PH); y = M; }
        double tw = 250, tx = M + cw - tw;
        foreach (var (k, v, big) in rows)
        {
            if (big) { page.Line(tx, y + 2, tx + tw, y + 2, 0.8, Rule); y += 10; }
            page.Text(tx, y + (big ? 3 : 0), k, big ? 12 : 10, true, big ? Ink : Muted);
            page.TextRight(tx + tw, y, v, big ? 15 : 10, true, big ? accent : Ink);
            y += big ? 26 : 18;
        }

        // ---- payments received (so the client sees how and when each was taken) ----
        if (!quote && inv.Payments.Count > 0)
        {
            double need = 16 + inv.Payments.Count * 14;
            if (y + need > limit) { page = w.AddPage(PW, PH); y = M; }
            y += 8;
            page.Text(M, y, Tr("PAYMENTS"), 8, true, Faint); y += 14;
            foreach (var pay in inv.Payments.OrderBy(x => x.DateUtc))
            {
                if (y + 14 > limit) { page = w.AddPage(PW, PH); y = M; }
                page.Text(M, y, PaymentLine(inv, pay), 10, false, Muted); y += 14;
            }
        }

        // ---- reverse-charge statement (required wording on EU B2B invoices) ----
        if (inv.ReverseCharge)
        {
            y += 6;
            var rc = Tr("Reverse charge: VAT to be accounted for by the customer.") + (string.IsNullOrWhiteSpace(inv.ClientTaxId) ? "" : "  " + Tr("Customer VAT ID: ") + inv.ClientTaxId);
            foreach (var ln in w.Wrap(rc, cw, 9.5, true))
            {
                if (y + 14 > limit) { page = w.AddPage(PW, PH); y = M; }
                page.Text(M, y, ln, 9.5, true, Muted); y += 13;
            }
        }

        // ---- payment details, pay link + QR, note ----
        y += 14;
        // Stripe payment links carry the invoice number, so Tempo can match the payment back to this invoice; Venmo links carry the balance
        var payUrl = PayQr.Url(inv);
        bool hasPay = !quote && payUrl.Length > 0;
        double qrSize = 84;
        if (!string.IsNullOrWhiteSpace(inv.PaymentInstructions) || hasPay)
        {
            var pl = w.Wrap(inv.PaymentInstructions ?? "", cw - (hasPay ? qrSize + 20 : 0), 10, false);
            double need = 20 + pl.Count * 13.5 + (hasPay ? Math.Max(qrSize, 52) : 0);
            if (y + need > limit) { page = w.AddPage(PW, PH); y = M; }
            double top = y;
            double textW = cw - (hasPay ? qrSize + 20 : 0);
            if (!string.IsNullOrWhiteSpace(inv.PaymentInstructions))
            {
                page.Text(M, y, Tr("PAYMENT DETAILS"), 8, true, Faint); y += 13;
                y = Para(page, M, y, textW, inv.PaymentInstructions, 10, false, Muted) + 8;
            }
            if (hasPay)
            {
                page.Text(M, y, Tr("PAY ONLINE"), 8, true, Faint); y += 13;
                var ll = w.Wrap(payUrl, textW, 10, true);
                double ly = y;
                foreach (var ln in ll) { page.Text(M, y, ln, 10, true, Blue); y += 13.5; }
                page.Link(M, ly, Math.Min(textW, w.Measure(ll[0], 10, true)), Math.Max(13.5, y - ly), payUrl);
                var qr = QrCode.Encode(payUrl);
                if (qr != null)
                {
                    int n = qr.GetLength(0);
                    double cell = qrSize / n, qx = M + cw - qrSize, qy = top;
                    for (int r = 0; r < n; r++)
                        for (int c = 0; c < n; c++)
                            if (qr[r, c]) page.Rect(qx + c * cell, qy + r * cell, cell + 0.15, cell + 0.15, Ink);
                    page.TextRight(M + cw, qy + qrSize + 3, Tr("Scan to pay"), 8, false, Faint);
                    y = Math.Max(y, qy + qrSize + 18);
                }
            }
            y += 10;
        }
        if (!string.IsNullOrWhiteSpace(inv.Note))
        {
            var nl = w.Wrap(inv.Note, cw, 10, false);
            if (y + nl.Count * 13.5 > limit) { page = w.AddPage(PW, PH); y = M; }
            Para(page, M, y, cw, inv.Note, 10, false, Muted);
        }

        // ---- timesheet appendix ----
        if (!quote && inv.IncludeTimesheet && inv.Timesheet.Count > 0)
        {
            page = w.AddPage(PW, PH); y = M;
            page.Text(M, y, Tr("TIMESHEET"), 22, true, accent);
            page.TextRight(M + cw, y + 6, inv.Number, 12, true, Ink);
            y += 40;
            double h0 = cw * 0.84;
            void TsHeader()
            {
                page.Text(M, y, Tr("DESCRIPTION"), 8, true, Faint);
                page.TextRight(M + cw, y, Tr("HOURS"), 8, true, Faint);
                y += 16; page.Line(M, y, M + cw, y, 1, HeadRule);
            }
            TsHeader();
            foreach (var l in inv.Timesheet)
            {
                var lines = w.Wrap(l.Description, h0 - 10, 10, false);
                double rowH = lines.Count * 13.5 + 10;
                if (y + rowH > limit) { page = w.AddPage(PW, PH); y = M; TsHeader(); }
                double ty = y + 5;
                foreach (var ln in lines) { page.Text(M, ty, ln, 10, false, Ink); ty += 13.5; }
                page.TextRight(M + cw, y + 5, l.Hours.ToString("0.00"), 10, false, Ink);
                y += rowH;
                if (!minimal) page.Line(M, y, M + cw, y, 0.5, RowRule);
            }
            if (y + 28 > limit) { page = w.AddPage(PW, PH); y = M; }
            y += 10;
            page.Text(M, y, Tr("Total hours"), 11, true, Ink);
            page.TextRight(M + cw, y, inv.Timesheet.Sum(l => l.Hours).ToString("0.00"), 11, true, Ink);
        }

        // ---- footers (need the final page count) ----
        var zone = tz.IsDaylightSavingTime(inv.IssuedUtc) ? tz.DaylightName : tz.StandardName;
        var off = tz.GetUtcOffset(inv.IssuedUtc);
        var tzNote = Loc.FFor(inv.Language, "Times recorded in {0} (UTC{1})", zone, (off < TimeSpan.Zero ? "-" : "+") + off.ToString("hh\\:mm"));
        for (int i = 0; i < w.PageCount; i++)
        {
            var pg = w.PageAt(i);
            pg.Text(M, PH - M + 6, tzNote, 8, false, Faint);
            pg.TextRight(M + cw, PH - M + 6, Loc.FFor(inv.Language, "Page {0} of {1}", i + 1, w.PageCount), 8, false, Faint);
        }

        w.Save(path, Loc.FFor(inv.Language, "Invoice {0}", inv.Number));
    }
}
