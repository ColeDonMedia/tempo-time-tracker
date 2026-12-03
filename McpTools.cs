using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Tempo;

/// <summary>What a tool call produced. The toast fields let a running Tempo window tell the user what an assistant just did.</summary>
public sealed class ToolOutcome
{
    public string Text = ""; public JsonNode? Structured; public bool IsError;
    public string? ToastKey; public string? ToastArg;
    public static ToolOutcome Ok(string text, JsonNode? structured = null) => new() { Text = text, Structured = structured };
    public static ToolOutcome Fail(string text) => new() { Text = text, IsError = true };
}

public sealed record ToolDef(string Name, string Description, JsonObject Schema, bool Write);

/// <summary>
/// The tools an AI assistant can use through MCP, written against State.Data and free of any UI.
/// Reads are always allowed; every write needs Settings.AllowAiChanges. There is deliberately no delete tool.
/// </summary>
public static class McpTools
{
    public const string ToastProject = "An AI assistant added project “{0}”";
    public const string ToastClient = "An AI assistant added client “{0}”";
    public const string ToastUpdated = "An AI assistant updated project “{0}”";
    public const string ToastInvoice = "An AI assistant created invoice {0}";
    public const string ToastPayment = "An AI assistant recorded a payment on {0}";
    public const string ToastPaid = "An AI assistant marked {0} as paid";
    public const string ToastEmailSet = "An AI assistant set the email for {0}";
    public const string ToastProjectEmail = "An AI assistant added project “{0}” and set its client's email";

    /// <summary>What an assistant is told when something unexpected fails: the exception type only (no paths); the full detail goes to stderr.</summary>
    public static string SafeMessage(Exception ex)
    {
        try { Console.Error.WriteLine("tempo mcp: " + ex); } catch { }
        return "Tempo could not do that (" + ex.GetType().Name + "). The details are in Tempo's own log, not shared with the assistant.";
    }

    public const string SwitchLabel = "Let AI assistants add and change projects, clients and invoices";
    const decimal MaxMoney = 10_000_000m;
    const int MaxName = 200, MaxNotes = 4000, MaxNotesTotal = 20000, MaxMilestonesPerCall = 50, MaxMilestonesPerProject = 200;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---------------- schemas ----------------
    static JsonObject Str(string d) => new() { ["type"] = "string", ["description"] = d };
    static JsonObject Num(string d) => new() { ["type"] = "number", ["description"] = d };
    static JsonObject Bool(string d) => new() { ["type"] = "boolean", ["description"] = d };
    static JsonObject Obj(JsonObject props, params string[] required)
    {
        var o = new JsonObject { ["type"] = "object", ["properties"] = props, ["additionalProperties"] = false };
        if (required.Length > 0) { var r = new JsonArray(); foreach (var s in required) r.Add(s); o["required"] = r; }
        return o;
    }
    static JsonObject MilestoneItems(string d) => new()
    {
        ["type"] = "array", ["description"] = d, ["maxItems"] = MaxMilestonesPerCall,
        ["items"] = Obj(new JsonObject { ["title"] = Str("Milestone title (max 200 characters)."), ["due_date"] = Str("Optional date, yyyy-mm-dd.") }, "title")
    };
    const string DateHelp = "yyyy-mm-dd (for example 2026-03-31). No other format is accepted.";

    public static IReadOnlyList<ToolDef> Tools { get; } = new List<ToolDef>
    {
        new("list_clients", "List the clients in Tempo (name, email, default hourly rate, currency). Use this to see who exists before adding a client or project.",
            Obj(new JsonObject { ["include_archived"] = Bool("Also list archived clients. Default false.") }), false),
        new("list_projects", "List the projects in Tempo with client, hourly rate, due date, the next upcoming deadline (project or milestone), milestone progress, hours tracked and the unbilled amount. Call this FIRST when importing work from email so you do not add duplicates.",
            Obj(new JsonObject { ["include_archived"] = Bool("Also list archived projects. Default false.") }), false),
        new("get_project", "Get one project in full: notes, every milestone with its id, due dates and billing totals. Find it by id, or by name (add client when several clients have a project with that name).",
            Obj(new JsonObject { ["id"] = Str("The project id from list_projects."), ["name"] = Str("The project name (case-insensitive). Use instead of id."), ["client"] = Str("Client name, to tell apart projects that share a name.") }), false),
        new("list_unbilled", "List projects that have billable time not yet on an invoice, with the unbilled hours and amount for each. Use it to decide what can be invoiced.",
            Obj(new JsonObject()), false),
        new("list_invoices", "List invoices and quotes: number, kind, client, project, status (Issued, Paid or Void), issue date, due date, total, balance still owed, currency and the client's email.",
            Obj(new JsonObject { ["status"] = Str("Only invoices with this status: Issued, Paid or Void.") }), false),
        new("add_client", "Add a client (a person or company that is billed). Safe to repeat: a client with the same name (ignoring case) is reused, and a missing email is filled in. Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject { ["name"] = Str("Client name (max 200 characters)."), ["email"] = Str("Billing email address, if known."), ["phone"] = Str("Phone number, if known (max 40 characters)."), ["contact_name"] = Str("Who to address invoices to, if different from the client name (max 200 characters).") }, "name"), true),
        new("add_project", "Add a project for a client. The client is created if it does not exist yet. If the same project name already exists for that client nothing is added and the existing one is reported. For flat-rate (fixed-price) work pass fixed_fee: the project then bills that amount once instead of tracked hours, in one invoice or in parts (see create_invoice). Everything is checked first, so a bad value creates nothing. Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject
            {
                ["name"] = Str("Project name (max 200 characters)."),
                ["client"] = Str("Client name. Created when new."),
                ["client_email"] = Str("The client's billing email, if known."),
                ["hourly_rate"] = Num("Hourly rate, 0 to 100000. Defaults to the client's default rate, else 0. With fixed_fee it is only used to see what the flat fee works out to per hour."),
                ["fixed_fee"] = Num("Optional flat fee for the whole project, above 0 and at most 10,000,000, in the client's currency. Makes it a fixed-fee project."),
                ["due_date"] = Str("Project deadline. " + DateHelp),
                ["notes"] = Str("Context for the user, for example where the work came from (max 4000 characters)."),
                ["job_site_address"] = Str("Where the work happens, if not the billing address (max 300 characters). Printed on the invoice."),
                ["job_status"] = Str("Where the job stands: Lead, Scheduled, In progress or Done."),
                ["milestones"] = MilestoneItems("Up to 50 milestones, each with a title and an optional due_date.")
            }, "name", "client"), true),
        new("update_project", "Change an existing project: set or clear its due date, set the hourly rate, ADD notes (existing notes are never overwritten) and add milestones (a milestone whose title already exists is skipped), or set a flat fee with fixed_fee (only for a project with no budget or a fixed fee already; never below what is already billed). Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject
            {
                ["project"] = Str("Project id or name."),
                ["client"] = Str("Client name, only to tell apart projects that share a name."),
                ["due_date"] = Str("New deadline. " + DateHelp + " An empty string clears it."),
                ["append_notes"] = Str("Text to add after the existing notes (max 4000 characters)."),
                ["hourly_rate"] = Num("New hourly rate, 0 to 100000."),
                ["job_site_address"] = Str("Where the work happens (max 300 characters). An empty string clears it."),
                ["job_status"] = Str("Lead, Scheduled, In progress or Done. An empty string clears it."),
                ["fixed_fee"] = Num("Set the flat fee, above 0 and at most 10,000,000. Refused when the project has an Hours, Amount or Retainer budget (that is changed in Tempo) or when it is lower than the fixed fee already billed."),
                ["add_milestones"] = MilestoneItems("Up to 50 milestones to add.")
            }, "project"), true),
        new("add_milestone", "Add one milestone to a project. The same title with the same date is not added twice. Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject
            {
                ["project"] = Str("Project id or name."), ["client"] = Str("Client name, only to tell apart projects that share a name."),
                ["title"] = Str("Milestone title (max 200 characters)."), ["due_date"] = Str("Optional. " + DateHelp)
            }, "project", "title"), true),
        new("complete_milestone", "Mark a milestone done (or not done). Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject
            {
                ["project"] = Str("Project id or name."), ["client"] = Str("Client name, only to tell apart projects that share a name."),
                ["milestone"] = Str("Milestone id or title."), ["done"] = Bool("true (default) to mark done, false to reopen.")
            }, "project", "milestone"), true),
        new("create_invoice", "Create and issue an invoice and save its PDF. For a client with no project (a one-off job), leave project out and pass client, amount and description: it bills that one flat line. For a project, without amount: bills all unbilled billable time and expenses of the project; for a fixed-fee project it bills the fixed fee that is still unbilled (plus unbilled expenses) instead of hours. With amount: bills just that amount as a flat line, for a part of a fixed fee (a deposit, a milestone payment; never more than the fee that remains) or, on any other project, a one-off flat charge that needs a description. With amount, tracked time and expenses are NOT included unless include_time / include_expenses are true. Returns the invoice number, total, the client's email and a ready-to-send email (to, subject, body) plus the PDF file name. Refuses when there is nothing to bill. It does NOT email anything. Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject
            {
                ["project"] = Str("Project id or name. Leave out to invoice a client directly (then client, amount and description are required)."), ["client"] = Str("Client name: tells apart projects that share a name, or, with no project, the client to invoice."),
                ["amount"] = Num("Optional flat amount to bill, above 0 and at most 10,000,000, before tax. On a fixed-fee project it is the part of the fee to bill now; elsewhere it becomes a flat line."),
                ["description"] = Str("What the flat line is for (max 200 characters). Required when amount is given for a project that has no fixed fee."),
                ["include_time"] = Bool("Add the project's unbilled billable time. Default true without amount (false for a fixed-fee project), false with amount."),
                ["include_expenses"] = Bool("Add the project's unbilled billable expenses. Default true without amount, false with amount.")
            }), true),
        new("email_invoice", "Open a draft email with the invoice PDF attached in the user's mail app. Tempo never sends it: the user reviews it and presses Send. Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject { ["invoice_number"] = Str("The invoice number, for example INV-2026-003.") }, "invoice_number"), true),
        new("record_payment", "Record a payment received on an issued invoice (not a quote or a void invoice). The amount must be above 0 and no more than the balance; when it covers the balance the invoice becomes paid. Payments can only be undone in Tempo. Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject
            {
                ["invoice_number"] = Str("The invoice number, for example INV-2026-003."), ["amount"] = Num("Amount received, above 0 and at most the invoice's balance."),
                ["method"] = Str("Optional: Venmo, Stripe, Square, Cash, Check, Bank transfer or Other. Default: Venmo for an invoice with a Venmo link, otherwise Bank transfer."),
                ["date"] = Str("Optional date received. " + DateHelp + " Default today."), ["note"] = Str("Optional note (max 200 characters).")
            }, "invoice_number", "amount"), true),
        new("mark_paid", "Mark an issued invoice as paid by recording a payment for exactly what is still owing. Payments can only be undone in Tempo. Needs the 'AI assistants' switch in Tempo's Settings.",
            Obj(new JsonObject
            {
                ["invoice_number"] = Str("The invoice number, for example INV-2026-003."),
                ["method"] = Str("Optional: Venmo, Stripe, Square, Cash, Check, Bank transfer or Other."), ["date"] = Str("Optional date received. " + DateHelp + " Default today.")
            }, "invoice_number"), true),
        new("list_overdue", "List the invoices that are overdue (issued, still owing, and due before today in the user's time zone: the same rule as the Receivables card in Tempo), with the balance, days overdue and per-currency totals.",
            Obj(new JsonObject()), false),
        new("send_reminder", "Write the payment reminder email for an open invoice and return it (to, subject, body) without sending anything. Tempo and this tool never send email, never open the mail app and change nothing: show the text to the user or use email_invoice to open a draft.",
            Obj(new JsonObject { ["invoice_number"] = Str("The invoice number, for example INV-2026-003.") }, "invoice_number"), false),
    };

    static readonly HashSet<string> WriteNames = Tools.Where(t => t.Write).Select(t => t.Name).ToHashSet();
    public static bool IsWrite(string name) => WriteNames.Contains(name);

    // ---------------- entry point ----------------
    public static ToolOutcome Call(string name, JsonObject args)
    {
        if (!Tools.Any(t => t.Name == name)) return ToolOutcome.Fail($"Unknown tool “{name}”. Use tools/list to see what is available.");
        if (IsWrite(name) && !State.Data.Settings.AllowAiChanges)
            return ToolOutcome.Fail($"Changes by AI assistants are turned off in Tempo. Ask the user to open Tempo, go to Settings → AI assistants, tick “{SwitchLabel}”, and then try again. Reading data still works.");
        try
        {
            return name switch
            {
                "list_clients" => ListClients(args),
                "list_projects" => ListProjects(args),
                "get_project" => GetProject(args),
                "list_unbilled" => ListUnbilled(),
                "list_invoices" => ListInvoices(args),
                "add_client" => AddClient(args),
                "add_project" => AddProject(args),
                "update_project" => UpdateProject(args),
                "add_milestone" => AddMilestone(args),
                "complete_milestone" => CompleteMilestone(args),
                "create_invoice" => CreateInvoice(args),
                "email_invoice" => EmailInvoice(args),
                "record_payment" => RecordPayment(args),
                "mark_paid" => MarkPaid(args),
                "list_overdue" => ListOverdue(),
                "send_reminder" => SendReminder(args),
                _ => ToolOutcome.Fail("Unknown tool.")
            };
        }
        catch (InvoiceException ex) { return ToolOutcome.Fail(ex.Message); }
        catch (Exception ex) { return ToolOutcome.Fail(SafeMessage(ex)); }
    }

    // ---------------- cleaning and validation ----------------
    static string Clamp(string s, int max)
    {
        s = s.Trim();
        if (s.Length > max) { s = s[..max]; if (char.IsHighSurrogate(s[^1])) s = s[..^1]; s = s.TrimEnd(); }
        return s;
    }

    /// <summary>A single line: control and invisible characters removed, tabs and line breaks become a space, trimmed, cut to <paramref name="max"/>.</summary>
    public static string CleanLine(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n') { sb.Append(' '); i++; continue; }
            if (c is '\r' or '\n' or '\t' or '\u0085' or (char)0x2028 or (char)0x2029) { sb.Append(' '); continue; }
            var cat = char.GetUnicodeCategory(c);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format) continue;
            sb.Append(c);
        }
        return Clamp(sb.ToString(), max);
    }

    /// <summary>Multi-line text (notes): line breaks kept as \n, tabs become a space, control and invisible characters removed.</summary>
    public static string CleanText(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n') { sb.Append('\n'); i++; continue; }
            if (c is '\r' or '\n' or '\u0085' or (char)0x2028 or (char)0x2029) { sb.Append('\n'); continue; }
            if (c == '\t') { sb.Append(' '); continue; }
            var cat = char.GetUnicodeCategory(c);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format) continue;
            sb.Append(c);
        }
        return Clamp(sb.ToString(), max);
    }

    static readonly Regex EmailRx = new(@"^[^\s@<>""',;:\\()\[\]]+@[^\s@<>""',;:\\()\[\]]+\.[^\s@<>""',;:\\()\[\]]{2,}\z", RegexOptions.Compiled);
    public static bool IsValidEmail(string s) => s.Length is > 0 and <= 254 && EmailRx.IsMatch(s);

    /// <summary>Only yyyy-MM-dd, read the same on every PC.</summary>
    public static bool TryParseDate(string s, out DateTime d)
    {
        if (DateTime.TryParseExact(s, "yyyy-MM-dd", Inv, DateTimeStyles.None, out d) && d.Year is >= 1990 and <= 2100) return true;
        d = default; return false;
    }

    static string? DateStr(DateTime? d) => d?.ToString("yyyy-MM-dd", Inv);

    /// <summary>An optional string argument: absent or null gives null; any other type is an error.</summary>
    static bool TryStr(JsonObject a, string key, out string? value, out string? err)
    {
        value = null; err = null;
        if (!a.TryGetPropertyValue(key, out var n) || n == null) return true;
        if (n is JsonValue v && v.TryGetValue<string>(out var s)) { value = s; return true; }
        err = $"“{key}” must be text."; return false;
    }

    /// <summary>Reads "job_status": absent = not given; "" clears; otherwise one of the four stages (any case), else an error.</summary>
    static bool TryJobStatus(JsonObject a, out bool given, out string status, out string? err)
    {
        given = false; status = ""; err = null;
        if (!TryStr(a, "job_status", out var raw, out err)) return false;
        if (!a.TryGetPropertyValue("job_status", out var n) || n == null) return true;
        var parsed = JobStatuses.Parse(raw);
        if (parsed == null) { err = "“job_status” must be Lead, Scheduled, In progress or Done."; return false; }
        given = true; status = parsed; return true;
    }

    static bool TryBool(JsonObject a, string key, bool def, out bool value, out string? err)
    {
        value = def; err = null;
        if (!a.TryGetPropertyValue(key, out var n) || n == null) return true;
        if (n is JsonValue v && v.TryGetValue<bool>(out var b)) { value = b; return true; }
        err = $"“{key}” must be true or false."; return false;
    }

    static bool TryRate(JsonObject a, string key, out decimal? value, out string? err)
    {
        value = null; err = null;
        if (!a.TryGetPropertyValue(key, out var n) || n == null) return true;
        decimal r;
        if (n is JsonValue v && (v.TryGetValue<decimal>(out r) || (v.TryGetValue<double>(out var dbl) && decimal.TryParse(dbl.ToString("R", Inv), NumberStyles.Float, Inv, out r))
            || (v.TryGetValue<string>(out var str) && decimal.TryParse(str, NumberStyles.Number, Inv, out r))))
        {
            if (r < 0 || r > 100000) { err = "“hourly_rate” must be between 0 and 100000."; return false; }
            value = Math.Round(r, 2); return true;
        }
        err = $"“{key}” must be a number."; return false;
    }

    /// <summary>An optional money argument: absent or null gives null; a number above 0 and at most 10,000,000 (rounded to cents) is accepted.</summary>
    static bool TryMoney(JsonObject a, string key, out decimal? value, out string? err)
    {
        value = null; err = null;
        if (!a.TryGetPropertyValue(key, out var n) || n == null) return true;
        decimal r;
        if (n is JsonValue v && (v.TryGetValue<decimal>(out r) || (v.TryGetValue<double>(out var dbl) && decimal.TryParse(dbl.ToString("R", Inv), NumberStyles.Float, Inv, out r))))
        {
            r = Math.Round(r, 2);
            if (r <= 0 || r > MaxMoney) { err = $"“{key}” must be a number above 0 and at most 10000000."; return false; }
            value = r; return true;
        }
        err = $"“{key}” must be a number."; return false;
    }

    /// <summary>An optional yyyy-mm-dd argument. <paramref name="present"/> says whether it was given; an empty string means "clear" and gives a null date.</summary>
    static bool TryDateArg(JsonObject a, string key, out bool present, out DateTime? value, out string? err)
    {
        present = false; value = null; err = null;
        if (!a.TryGetPropertyValue(key, out var n) || n == null) return true;
        if (!TryStr(a, key, out var s, out err)) return false;
        present = true;
        s = (s ?? "").Trim();
        if (s.Length == 0) return true;
        if (!TryParseDate(s, out var d)) { err = $"“{key}” must look like 2026-03-31 (yyyy-mm-dd)."; return false; }
        value = d; return true;
    }

    sealed record MsIn(string Title, DateTime? Due);

    static bool TryMilestones(JsonObject a, string key, out List<MsIn> list, out string? err)
    {
        list = new(); err = null;
        if (!a.TryGetPropertyValue(key, out var n) || n == null) return true;
        if (n is not JsonArray arr) { err = $"“{key}” must be a list."; return false; }
        if (arr.Count > MaxMilestonesPerCall) { err = $"At most {MaxMilestonesPerCall} milestones can be added in one call."; return false; }
        int i = 0;
        foreach (var item in arr)
        {
            i++;
            if (item is not JsonObject o) { err = $"Milestone {i} must be an object with a title."; return false; }
            if (!TryStr(o, "title", out var t, out err)) return false;
            var title = CleanLine(t, MaxName);
            if (title.Length == 0) { err = $"Milestone {i} needs a title."; return false; }
            if (!TryDateArg(o, "due_date", out _, out var due, out err)) { err = $"Milestone “{title}”: " + err; return false; }
            list.Add(new MsIn(title, due));
        }
        return true;
    }

    // ---------------- lookups ----------------
    static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    static Project? FindProject(string idOrName, string? client, out string? err)
    {
        err = null;
        var key = CleanLine(idOrName, MaxName);
        if (key.Length == 0) { err = "Say which project (its id or name)."; return null; }
        var d = State.Data;
        var byId = d.Projects.FirstOrDefault(p => p.Id == key);
        if (byId != null) return byId;
        var hits = d.Projects.Where(p => SameName(p.Name, key)).ToList();
        var cl = CleanLine(client, MaxName);
        if (cl.Length > 0) hits = hits.Where(p => SameName(State.ClientName(p), cl)).ToList();
        if (hits.Count == 0) { err = $"No project named “{key}”" + (cl.Length > 0 ? $" for client “{cl}”" : "") + ". Use list_projects to see the names."; return null; }
        if (hits.Count > 1)
        {
            err = $"More than one project is named “{key}” (clients: {string.Join(", ", hits.Select(p => "“" + State.ClientName(p) + "”"))}). Pass the client name, or use the project id."; return null;
        }
        return hits[0];
    }

    static decimal HoursOf(Project p) => Math.Round(State.Data.Sessions.Where(s => s.ProjectId == p.Id).Sum(s => s.DurationMilliseconds) / 3600000m, 2);
    static string CurrencyOf(Project p) => State.ClientOf(p) is { Currency.Length: > 0 } c ? c.Currency : State.Data.Settings.CurrencyCode;

    static JsonObject MilestoneJson(Milestone m) => new()
    {
        ["id"] = m.Id, ["title"] = m.Title, ["due_date"] = DateStr(m.DueDate), ["done"] = m.Done, ["done_utc"] = m.DoneUtc?.ToString("o", Inv)
    };

    static JsonObject ProjectRow(Project p)
    {
        var (done, total) = Schedule.Progress(p);
        var row = new JsonObject
        {
            ["id"] = p.Id, ["name"] = p.Name, ["client"] = State.ClientName(p), ["hourly_rate"] = p.HourlyRate,
            ["due_date"] = DateStr(p.DueDate), ["next_deadline"] = DateStr(Schedule.NextDeadline(p)), ["archived"] = p.Archived,
            ["milestones_done"] = done, ["milestones_total"] = total, ["hours_tracked"] = HoursOf(p),
            ["unbilled_amount"] = State.UnbilledFor(p.Id), ["currency"] = CurrencyOf(p),
            ["job_site_address"] = p.JobSiteAddress, ["job_status"] = p.JobStatus
        };
        if (p.BudgetType == "Fixed") { row["fixed_fee"] = p.BudgetValue; row["fixed_fee_billed"] = InvoiceService.FixedFeeBilled(p); }
        return row;
    }

    static ToolOutcome Json(string summary, JsonObject structured) => ToolOutcome.Ok(summary + "\n" + structured.ToJsonString(), structured);

    // ---------------- read tools ----------------
    static ToolOutcome ListClients(JsonObject a)
    {
        if (!TryBool(a, "include_archived", false, out var all, out var err)) return ToolOutcome.Fail(err!);
        var rows = new JsonArray();
        foreach (var c in State.Data.Clients.Where(c => all || !c.Archived).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            rows.Add(new JsonObject
            {
                ["id"] = c.Id, ["name"] = c.Name, ["email"] = c.Email, ["phone"] = c.Phone, ["contact_name"] = c.ContactName, ["default_rate"] = c.DefaultRate,
                ["currency"] = string.IsNullOrEmpty(c.Currency) ? State.Data.Settings.CurrencyCode : c.Currency, ["archived"] = c.Archived,
                ["projects"] = State.Data.Projects.Count(p => p.ClientId == c.Id)
            });
        return Json($"{rows.Count} client(s).", new JsonObject { ["clients"] = rows });
    }

    static ToolOutcome ListProjects(JsonObject a)
    {
        if (!TryBool(a, "include_archived", false, out var all, out var err)) return ToolOutcome.Fail(err!);
        var rows = new JsonArray();
        foreach (var p in State.Data.Projects.Where(p => all || !p.Archived).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)) rows.Add(ProjectRow(p));
        return Json($"{rows.Count} project(s).", new JsonObject { ["projects"] = rows });
    }

    static ToolOutcome GetProject(JsonObject a)
    {
        if (!TryStr(a, "id", out var id, out var err) || !TryStr(a, "name", out var name, out err) || !TryStr(a, "client", out var client, out err)) return ToolOutcome.Fail(err!);
        var key = string.IsNullOrWhiteSpace(id) ? name : id;
        if (string.IsNullOrWhiteSpace(key)) return ToolOutcome.Fail("Give the project's id or name.");
        var p = FindProject(key!, client, out err);
        if (p == null) return ToolOutcome.Fail(err!);
        var row = ProjectRow(p);
        row["client_email"] = State.ClientOf(p)?.Email ?? p.ClientEmail;
        row["notes"] = p.Notes;
        var ms = new JsonArray(); foreach (var m in p.Milestones) ms.Add(MilestoneJson(m));
        row["milestones"] = ms;
        return Json($"Project “{p.Name}”.", row);
    }

    static ToolOutcome ListUnbilled()
    {
        var rows = new JsonArray();
        foreach (var p in State.Data.Projects.Where(p => !p.Archived))
        {
            var ss = State.Data.Sessions.Where(s => s.ProjectId == p.Id && s.InvoiceId == null && s.Billable).ToList();
            var amount = ss.Sum(State.Earned);
            if (ss.Count == 0 || amount <= 0) continue;
            rows.Add(new JsonObject
            {
                ["id"] = p.Id, ["project"] = p.Name, ["client"] = State.ClientName(p),
                ["hours"] = Math.Round(ss.Sum(s => s.DurationMilliseconds) / 3600000m, 2), ["amount"] = amount, ["currency"] = CurrencyOf(p)
            });
        }
        return Json(rows.Count == 0 ? "Nothing is waiting to be invoiced." : $"{rows.Count} project(s) have unbilled time.", new JsonObject { ["projects"] = rows });
    }

    static ToolOutcome ListInvoices(JsonObject a)
    {
        if (!TryStr(a, "status", out var status, out var err)) return ToolOutcome.Fail(err!);
        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
        var rows = new JsonArray();
        foreach (var i in State.Data.Invoices.Where(i => status == null || string.Equals(i.Status, status, StringComparison.OrdinalIgnoreCase)).OrderByDescending(i => i.IssuedUtc))
            rows.Add(new JsonObject
            {
                ["number"] = i.Number, ["kind"] = i.Kind, ["client"] = i.ClientName, ["project"] = i.ProjectName, ["status"] = i.Status,
                ["issued"] = DateStr(State.ToLocal(i.IssuedUtc)), ["due_date"] = DateStr(State.ToLocal(i.DueUtc)),
                ["total"] = i.GrandTotal, ["balance"] = i.Balance, ["currency"] = i.Currency, ["email"] = i.ClientEmail
            });
        return Json($"{rows.Count} invoice(s).", new JsonObject { ["invoices"] = rows });
    }

    // ---------------- write tools ----------------
    static Client? FindClient(string name) => State.Data.Clients.FirstOrDefault(c => SameName(c.Name, name));

    static ToolOutcome AddClient(JsonObject a)
    {
        if (!TryStr(a, "name", out var n, out var err) || !TryStr(a, "email", out var e, out err)) return ToolOutcome.Fail(err!);
        var name = CleanLine(n, MaxName);
        if (name.Length == 0) return ToolOutcome.Fail("The client needs a name.");
        var email = CleanLine(e, 254);
        if (email.Length > 0 && !IsValidEmail(email)) return ToolOutcome.Fail($"“{email}” is not a valid email address.");
        if (!TryStr(a, "phone", out var ph, out err) || !TryStr(a, "contact_name", out var cnm, out err)) return ToolOutcome.Fail(err!);
        var phone = CleanLine(ph, 40); var contact = CleanLine(cnm, MaxName);
        var existing = FindClient(name);
        if (existing != null)
        {
            bool filled = existing.Email.Length == 0 && email.Length > 0;
            if (filled) { existing.Email = email; existing.EmailSetBy = McpLimits.Assistant; }
            bool more = false;
            if (existing.Phone.Length == 0 && phone.Length > 0) { existing.Phone = phone; more = true; }
            if (existing.ContactName.Length == 0 && contact.Length > 0) { existing.ContactName = contact; more = true; }
            if (filled || more) State.Notify();
            var eo = ToolOutcome.Ok($"Client “{existing.Name}” already existed" + (filled ? "; its email was filled in (the user was notified)." : "."),
                new JsonObject { ["id"] = existing.Id, ["name"] = existing.Name, ["email"] = existing.Email, ["already_existed"] = true });
            if (filled) { eo.ToastKey = ToastEmailSet; eo.ToastArg = existing.Name; }
            return eo;
        }
        var c = new Client { Name = name, Email = email, Phone = phone, ContactName = contact, EmailSetBy = email.Length > 0 ? McpLimits.Assistant : "" };
        State.Data.Clients.Add(c);
        State.Notify();
        var o = ToolOutcome.Ok($"Added client “{c.Name}”.", new JsonObject { ["id"] = c.Id, ["name"] = c.Name, ["email"] = c.Email, ["already_existed"] = false });
        o.ToastKey = ToastClient; o.ToastArg = c.Name;
        return o;
    }

    static ToolOutcome AddProject(JsonObject a)
    {
        if (!TryStr(a, "name", out var n, out var err) || !TryStr(a, "client", out var cn, out err) || !TryStr(a, "client_email", out var ce, out err)
            || !TryStr(a, "notes", out var nt, out err) || !TryRate(a, "hourly_rate", out var rate, out err)
            || !TryDateArg(a, "due_date", out _, out var due, out err) || !TryMilestones(a, "milestones", out var ms, out err)
            || !TryMoney(a, "fixed_fee", out var fixedFee, out err) || !TryStr(a, "job_site_address", out var js, out err) || !TryJobStatus(a, out _, out var jstat, out err)) return ToolOutcome.Fail(err!);
        var name = CleanLine(n, MaxName);
        if (name.Length == 0) return ToolOutcome.Fail("The project needs a name.");
        var clientName = CleanLine(cn, MaxName);
        if (clientName.Length == 0) return ToolOutcome.Fail("The project needs a client name.");
        var clientEmail = CleanLine(ce, 254);
        if (clientEmail.Length > 0 && !IsValidEmail(clientEmail)) return ToolOutcome.Fail($"“{clientEmail}” is not a valid email address.");

        var client = FindClient(clientName);
        var dup = State.Data.Projects.FirstOrDefault(p => SameName(p.Name, name) && (client != null ? p.ClientId == client.Id || SameName(p.Client, client.Name) : SameName(p.Client, clientName)));
        if (dup != null)
            return ToolOutcome.Ok($"Project “{dup.Name}” for “{State.ClientName(dup)}” already existed, so nothing was added.", ProjectRow(dup).WithFlag("already_existed", true));

        // everything is valid: only now change anything
        bool newClient = client == null, emailSet = false;
        if (client == null) { client = new Client { Name = clientName, Email = clientEmail, EmailSetBy = clientEmail.Length > 0 ? McpLimits.Assistant : "" }; State.Data.Clients.Add(client); }
        else if (client.Email.Length == 0 && clientEmail.Length > 0) { client.Email = clientEmail; client.EmailSetBy = McpLimits.Assistant; emailSet = true; }
        var p = new Project
        {
            Name = name, Client = client.Name, ClientId = client.Id, ClientEmail = client.Email, ClientAddress = client.Address,
            HourlyRate = rate ?? client.DefaultRate ?? 0m, DueDate = due, Notes = CleanText(nt, MaxNotes), Color = "blue", Billable = true,
            BudgetType = fixedFee != null ? "Fixed" : "None", BudgetValue = fixedFee ?? 0m,
            JobSiteAddress = CleanLine(js, 300), JobStatus = jstat
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in ms) if (seen.Add(m.Title)) p.Milestones.Add(new Milestone { Title = m.Title, DueDate = m.Due });
        State.Data.Projects.Add(p);
        State.Notify();
        var o = ToolOutcome.Ok($"Added project “{p.Name}” for “{client.Name}”" + (newClient ? " (new client)" : "") + $" with {p.Milestones.Count} milestone(s)."
            + (emailSet ? $" The email for the existing client “{client.Name}” was filled in (the user was notified)." : ""),
            ProjectRow(p).WithFlag("already_existed", false));
        o.ToastKey = emailSet ? ToastProjectEmail : ToastProject; o.ToastArg = p.Name;
        return o;
    }

    static ToolOutcome UpdateProject(JsonObject a)
    {
        if (!TryStr(a, "project", out var pn, out var err) || !TryStr(a, "client", out var cn, out err) || !TryDateArg(a, "due_date", out var hasDue, out var due, out err)
            || !TryStr(a, "append_notes", out var an, out err) || !TryRate(a, "hourly_rate", out var rate, out err) || !TryMilestones(a, "add_milestones", out var ms, out err)
            || !TryMoney(a, "fixed_fee", out var fixedFee, out err) || !TryStr(a, "job_site_address", out var js, out err) || !TryJobStatus(a, out var hasStatus, out var jstat, out err)) return ToolOutcome.Fail(err!);
        bool hasSite = a.TryGetPropertyValue("job_site_address", out var sn0) && sn0 != null;
        bool hasNotes = a.TryGetPropertyValue("append_notes", out var nn) && nn != null;
        bool hasMs = a.TryGetPropertyValue("add_milestones", out var mn) && mn != null;
        if (!hasDue && !hasNotes && rate == null && !hasMs && fixedFee == null && !hasSite && !hasStatus) return ToolOutcome.Fail("Nothing to change. Pass due_date, append_notes, hourly_rate, fixed_fee, job_site_address, job_status or add_milestones.");
        var p = FindProject(pn ?? "", cn, out err);
        if (p == null) return ToolOutcome.Fail(err!);
        if (fixedFee != null)
        {
            if (p.BudgetType is not ("None" or "" or "Fixed")) return ToolOutcome.Fail($"This project has a {p.BudgetType} budget; change it in Tempo.");
            var billed = InvoiceService.FixedFeeBilled(p);
            if (fixedFee < billed) return ToolOutcome.Fail($"“{p.Name}” has already billed {Fmt.Money(billed, CurrencyOf(p))} in fixed fees, so the fixed fee cannot be lowered to {Fmt.Money(fixedFee.Value, CurrencyOf(p))}.");
            if (billed > 0 && fixedFee > p.BudgetValue) return ToolOutcome.Fail($"“{p.Name}” has already billed {Fmt.Money(billed, CurrencyOf(p))} in fixed fees, so the fixed fee cannot be raised here. Change the fixed fee in Tempo.");
        }

        var extra = CleanText(an, MaxNotes);
        string? newNotes = null;
        if (extra.Length > 0)
        {
            newNotes = p.Notes.Trim().Length == 0 ? extra : p.Notes.TrimEnd() + "\n\n" + extra;
            if (newNotes.Length > MaxNotesTotal) return ToolOutcome.Fail("The project's notes would become too long.");
        }
        var fresh = ms.Where(m => !p.Milestones.Any(x => SameName(x.Title, m.Title))).GroupBy(m => m.Title, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        if (p.Milestones.Count + fresh.Count > MaxMilestonesPerProject) return ToolOutcome.Fail($"A project can hold at most {MaxMilestonesPerProject} milestones.");

        // validated: apply
        bool changed = false;
        if (hasDue && p.DueDate != due) { p.DueDate = due; changed = true; }
        if (rate != null && p.HourlyRate != rate) { p.HourlyRate = rate.Value; changed = true; }
        if (fixedFee != null && (p.BudgetType != "Fixed" || p.BudgetValue != fixedFee))
        {
            p.BudgetType = "Fixed"; p.BudgetValue = fixedFee.Value; p.AlertedWarn = p.AlertedOver = false; p.AlertPeriodKey = ""; changed = true;
        }
        if (hasSite && p.JobSiteAddress != CleanLine(js, 300)) { p.JobSiteAddress = CleanLine(js, 300); changed = true; }
        if (hasStatus && p.JobStatus != jstat) { p.JobStatus = jstat; changed = true; }
        if (newNotes != null) { p.Notes = newNotes; changed = true; }
        foreach (var m in fresh) { p.Milestones.Add(new Milestone { Title = m.Title, DueDate = m.Due }); changed = true; }
        if (!changed) return ToolOutcome.Ok($"Project “{p.Name}” already matched; nothing changed.", ProjectRow(p));
        State.Notify();
        var o = ToolOutcome.Ok($"Updated project “{p.Name}”" + (ms.Count > fresh.Count ? $" ({ms.Count - fresh.Count} milestone(s) already existed and were skipped)." : "."), ProjectRow(p));
        o.ToastKey = ToastUpdated; o.ToastArg = p.Name;
        return o;
    }

    static ToolOutcome AddMilestone(JsonObject a)
    {
        if (!TryStr(a, "project", out var pn, out var err) || !TryStr(a, "client", out var cn, out err) || !TryStr(a, "title", out var tn, out err)
            || !TryDateArg(a, "due_date", out _, out var due, out err)) return ToolOutcome.Fail(err!);
        var title = CleanLine(tn, MaxName);
        if (title.Length == 0) return ToolOutcome.Fail("The milestone needs a title.");
        var p = FindProject(pn ?? "", cn, out err);
        if (p == null) return ToolOutcome.Fail(err!);
        var dup = p.Milestones.FirstOrDefault(m => SameName(m.Title, title) && m.DueDate?.Date == due?.Date);
        if (dup != null) return ToolOutcome.Ok($"Milestone “{dup.Title}” already existed on “{p.Name}”.", MilestoneJson(dup).WithFlag("already_existed", true));
        if (p.Milestones.Count >= MaxMilestonesPerProject) return ToolOutcome.Fail($"A project can hold at most {MaxMilestonesPerProject} milestones.");
        var ms = new Milestone { Title = title, DueDate = due };
        p.Milestones.Add(ms);
        State.Notify();
        var o = ToolOutcome.Ok($"Added milestone “{title}” to “{p.Name}”.", MilestoneJson(ms).WithFlag("already_existed", false));
        o.ToastKey = ToastUpdated; o.ToastArg = p.Name;
        return o;
    }

    static ToolOutcome CompleteMilestone(JsonObject a)
    {
        if (!TryStr(a, "project", out var pn, out var err) || !TryStr(a, "client", out var cn, out err) || !TryStr(a, "milestone", out var mn, out err)
            || !TryBool(a, "done", true, out var done, out err)) return ToolOutcome.Fail(err!);
        var p = FindProject(pn ?? "", cn, out err);
        if (p == null) return ToolOutcome.Fail(err!);
        var key = CleanLine(mn, MaxName);
        var m = p.Milestones.FirstOrDefault(x => x.Id == key) ?? p.Milestones.FirstOrDefault(x => SameName(x.Title, key));
        if (m == null || key.Length == 0) return ToolOutcome.Fail($"No milestone “{key}” on “{p.Name}”. Use get_project to see its milestones.");
        if (m.Done == done) return ToolOutcome.Ok($"Milestone “{m.Title}” was already {(done ? "done" : "open")}.", MilestoneJson(m));
        Schedule.SetDone(m, done, DateTime.UtcNow);
        State.Notify();
        var o = ToolOutcome.Ok($"Milestone “{m.Title}” on “{p.Name}” is now {(done ? "done" : "open")}.", MilestoneJson(m));
        o.ToastKey = ToastUpdated; o.ToastArg = p.Name;
        return o;
    }

    static ToolOutcome CreateInvoice(JsonObject a)
    {
        if (!TryStr(a, "project", out var pn, out var err) || !TryStr(a, "client", out var cn, out err) || !TryMoney(a, "amount", out var amount, out err)
            || !TryStr(a, "description", out var dn, out err)) return ToolOutcome.Fail(err!);
        bool hasTime = a.TryGetPropertyValue("include_time", out var tn) && tn != null, hasExp = a.TryGetPropertyValue("include_expenses", out var xn) && xn != null;
        if (!TryBool(a, "include_time", true, out var incTime, out err) || !TryBool(a, "include_expenses", true, out var incExp, out err)) return ToolOutcome.Fail(err!);
        var desc = CleanLine(dn, MaxName);
        if (string.IsNullOrWhiteSpace(pn) && !string.IsNullOrWhiteSpace(cn)) return CreateClientInvoice(cn!, amount, desc);   // no project: just the client and one flat line
        var p = FindProject(pn ?? "", cn, out err);
        if (p == null) return ToolOutcome.Fail(err!);
        var opt = InvoiceService.Defaults(p);
        bool isFixed = p.BudgetType == "Fixed";
        if (amount != null)
        {
            opt.IncludeTime = hasTime && incTime; opt.IncludeExpenses = hasExp && incExp;   // a flat line alone, unless asked otherwise
            if (isFixed) { opt.FixedFee = amount; opt.FixedFeeDescription = desc; }
            else
            {
                if (desc.Length == 0) return ToolOutcome.Fail("Say what the flat amount is for: pass a description (for example “Logo licence”).");
                opt.FixedFee = null;
                opt.CustomLines.Add(new InvoiceLine { Description = desc, Hours = 1, Rate = amount.Value, Amount = amount.Value });
            }
        }
        else
        {
            if (hasTime) opt.IncludeTime = incTime;
            if (hasExp) opt.IncludeExpenses = incExp;
        }
        var draft = InvoiceService.Build(p, opt);   // refuses to bill more than a fixed fee (AllowFixedFeeOverrun stays false here)
        if (draft.Invoice.Lines.Count == 0 || draft.Invoice.Total <= 0)
        {
            if (isFixed && amount == null && p.BudgetValue > 0 && InvoiceService.FixedFeeRemaining(p) == 0m)
                return ToolOutcome.Fail($"Nothing unbilled for “{p.Name}”: the fixed fee of {Fmt.Money(p.BudgetValue, CurrencyOf(p))} is already fully billed, and there are no unbilled expenses.");
            return ToolOutcome.Fail($"Nothing unbilled for “{p.Name}”: there is no billable time or expense to put on an invoice.");
        }
        return IssueAndDescribe(draft);
    }

    /// <summary>An invoice for a client with no project: one flat line (amount + description), nothing tracked, nothing emailed.</summary>
    static ToolOutcome CreateClientInvoice(string clientName, decimal? amount, string desc)
    {
        var c = FindClient(CleanLine(clientName, MaxName));
        if (c == null) return ToolOutcome.Fail($"No client named “{CleanLine(clientName, MaxName)}”. Use list_clients to see the names, or add_client first.");
        if (amount == null || desc.Length == 0) return ToolOutcome.Fail("An invoice without a project needs an amount and a description of what it is for (for example “Faucet repair”).");
        var opt = InvoiceService.DefaultsFor(c);
        opt.CustomLines.Add(new InvoiceLine { Description = desc, Hours = 1, Rate = amount.Value, Amount = amount.Value });
        return IssueAndDescribe(InvoiceService.Build(null, opt, c));
    }

    static ToolOutcome IssueAndDescribe(InvoiceDraft draft)
    {
        var now = McpLimits.Now;
        if (McpLimits.CheckInvoice(State.Data, draft.Invoice, now) is { } refused) return ToolOutcome.Fail(refused);
        draft.Invoice.CreatedBy = McpLimits.Assistant; draft.Invoice.CreatedUtc = now;   // set before Issue saves
        var inv = InvoiceService.Issue(draft, InvoiceService.DefaultPdfPath(draft.Invoice));
        var (to, subject, body) = InvoiceEmail.Compose(inv, false, DateTime.UtcNow);
        var s = new JsonObject
        {
            ["number"] = inv.Number, ["total"] = inv.GrandTotal, ["currency"] = inv.Currency, ["client_name"] = inv.ClientName, ["client_email"] = inv.ClientEmail,
            ["pdf_file"] = Path.GetFileName(inv.FilePath), ["due_date"] = DateStr(State.ToLocal(inv.DueUtc)),
            ["email"] = new JsonObject { ["to"] = to, ["subject"] = subject, ["body"] = body }
        };
        var o = ToolOutcome.Ok($"Created invoice {inv.Number} for {Fmt.Money(inv.GrandTotal, inv.Currency)}. Nothing was emailed: use email_invoice to open a draft for the user to review and send.\n" + s.ToJsonString(), s);
        o.ToastKey = ToastInvoice; o.ToastArg = inv.Number;
        return o;
    }

    static ToolOutcome EmailInvoice(JsonObject a)
    {
        if (!TryStr(a, "invoice_number", out var num, out var err)) return ToolOutcome.Fail(err!);
        var key = CleanLine(num, 100);
        var inv = State.Data.Invoices.FirstOrDefault(i => string.Equals(i.Number, key, StringComparison.OrdinalIgnoreCase) && i.Status != "Void");
        if (key.Length == 0 || inv == null)
            return ToolOutcome.Fail($"No open invoice numbered “{key}”. Use list_invoices to see the numbers (voided invoices cannot be emailed).");
        var pdf = InvoiceService.EmailPdfPath(inv);
        try { Directory.CreateDirectory(Path.GetDirectoryName(pdf)!); InvoiceService.WritePdf(inv, pdf); }
        catch (Exception ex) { return ToolOutcome.Fail("Tempo could not create the PDF. " + SafeMessage(ex)); }
        var (to, subject, body) = InvoiceEmail.Compose(inv, false, DateTime.UtcNow);
        var owner = Mailer.OwnerHandle();   // read on this thread; the compose call runs on another one
        var task = Task.Run(() => Mailer.Compose(to, subject, body, pdf, owner));
        bool opened = true;
        if (task.Wait(5000)) opened = task.Result;   // not finished in time: the compose window is open and waiting for the user
        string how = "a draft email";
        if (!opened) { Mailer.Fallback(to, subject, body, pdf); how = "a mailto draft (no attachment: the PDF is shown in its folder to drag in)"; }
        var s = new JsonObject { ["number"] = inv.Number, ["to"] = to, ["subject"] = subject, ["pdf_file"] = Path.GetFileName(pdf), ["opened_in_mail_app"] = true, ["sent"] = false };
        return ToolOutcome.Ok($"Opened {how} for invoice {inv.Number}" + (to.Length == 0 ? " (the client has no email address yet)" : $" to {to}") + ". It has NOT been sent: the user must review it and press Send in their mail app.", s);
    }

    // ---------------- payments and reminders ----------------
    /// <summary>The issued invoice with this number that can still take a payment, or an error for the assistant.</summary>
    static bool TryOpenInvoice(JsonObject a, string what, out Invoice inv, out string? err)
    {
        inv = null!; err = null;
        if (!TryStr(a, "invoice_number", out var num, out err)) return false;
        var key = CleanLine(num, 100);
        var found = key.Length == 0 ? null : State.Data.Invoices.FirstOrDefault(i => string.Equals(i.Number, key, StringComparison.OrdinalIgnoreCase));
        if (found == null) { err = $"No invoice numbered “{key}”. Use list_invoices to see the numbers."; return false; }
        if (found.Kind != "Invoice") { err = $"{found.Number} is a quote: {what} applies to invoices only."; return false; }
        if (found.Status == "Void") { err = $"{found.Number} is void."; return false; }
        if (found.Status == "Paid" || found.Balance <= 0) { err = $"{found.Number} is already paid."; return false; }
        if (found.Status != "Issued") { err = $"{found.Number} is {found.Status}, not an issued invoice."; return false; }
        inv = found; return true;
    }

    static bool TryMethodDate(JsonObject a, Invoice inv, out string method, out DateTime dateUtc, out string? err)
    {
        method = ""; dateUtc = default;
        if (!TryStr(a, "method", out var m, out err)) return false;
        var parsed = PaymentMethods.Parse(CleanLine(m, 40));
        if (parsed == null) { err = "“method” must be one of: " + string.Join(", ", PaymentMethods.All) + "."; return false; }
        method = parsed.Length == 0 ? PaymentMethods.DefaultFor(inv) : parsed;
        if (!TryDateArg(a, "date", out var present, out var d, out err)) return false;
        dateUtc = present && d != null ? State.ToUtc(d.Value.Date.AddHours(12)) : DateTime.UtcNow;
        return true;
    }

    static JsonObject PaymentResult(Invoice inv, Payment p) => new()
    {
        ["number"] = inv.Number, ["status"] = inv.Status, ["paid_amount"] = p.Amount, ["method"] = p.Method, ["balance"] = inv.Balance, ["currency"] = inv.Currency, ["total"] = inv.GrandTotal
    };

    static ToolOutcome RecordPayment(JsonObject a)
    {
        if (!TryOpenInvoice(a, "recording a payment", out var inv, out var err)) return ToolOutcome.Fail(err!);
        if (!TryMoney(a, "amount", out var amount, out err)) return ToolOutcome.Fail(err!);
        if (amount == null) return ToolOutcome.Fail("“amount” is required.");
        if (amount > inv.Balance) return ToolOutcome.Fail($"{inv.Number} only has {Fmt.Money(inv.Balance, inv.Currency)} left to pay; {Fmt.Money(amount.Value, inv.Currency)} is more than that.");
        if (!TryMethodDate(a, inv, out var method, out var dateUtc, out err) || !TryStr(a, "note", out var note, out err)) return ToolOutcome.Fail(err!);
        if (McpLimits.CheckPayment(inv) is { } capped) return ToolOutcome.Fail(capped);
        var p = InvoiceService.RecordPayment(inv, amount.Value, dateUtc, method, CleanLine(note, 200));
        p.Source = McpLimits.Assistant;
        State.Notify();
        var s = PaymentResult(inv, p);
        var o = Json($"Recorded {Fmt.Money(p.Amount, inv.Currency)} ({method}) on {inv.Number}. " + (inv.Status == "Paid" ? "It is now paid." : $"{Fmt.Money(inv.Balance, inv.Currency)} is still owing."), s);
        o.ToastKey = ToastPayment; o.ToastArg = inv.Number;
        return o;
    }

    static ToolOutcome MarkPaid(JsonObject a)
    {
        if (!TryOpenInvoice(a, "marking as paid", out var inv, out var err)) return ToolOutcome.Fail(err!);
        if (!TryMethodDate(a, inv, out var method, out var dateUtc, out err)) return ToolOutcome.Fail(err!);
        if (McpLimits.CheckPayment(inv) is { } capped) return ToolOutcome.Fail(capped);
        var inSquare = IntegrationsUi.OpenInSquareAccount(inv);
        var p = InvoiceService.RecordPayment(inv, inv.Balance, dateUtc, method, "");
        p.Source = McpLimits.Assistant;
        State.Notify();
        var o = Json($"Marked {inv.Number} as paid ({Fmt.Money(p.Amount, inv.Currency)}, {method})." + (inSquare ? " It is still open in Square: the user should cancel it there if the client paid another way." : ""), PaymentResult(inv, p));
        o.ToastKey = ToastPaid; o.ToastArg = inv.Number;
        return o;
    }

    static ToolOutcome ListOverdue()
    {
        var now = DateTime.UtcNow; var tz = State.Tz;
        var rows = new JsonArray();
        foreach (var i in State.Data.Invoices.Where(i => Receivables.IsOverdue(i, now, tz)).OrderBy(i => i.DueUtc))
            rows.Add(new JsonObject
            {
                ["number"] = i.Number, ["client"] = i.ClientName, ["email"] = i.ClientEmail, ["due_date"] = DateStr(State.ToLocal(i.DueUtc)),
                ["days_overdue"] = (TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(now, DateTimeKind.Utc), tz).Date - State.ToLocal(i.DueUtc).Date).Days,
                ["balance"] = i.Balance, ["total"] = i.GrandTotal, ["currency"] = i.Currency
            });
        var totals = new JsonArray();
        foreach (var t in Receivables.Totals(State.Data.Invoices, now, tz))
            totals.Add(new JsonObject { ["currency"] = t.Currency, ["overdue"] = t.Overdue, ["overdue_count"] = t.OverdueCount, ["outstanding"] = t.Outstanding, ["outstanding_count"] = t.OutstandingCount });
        return Json($"{rows.Count} overdue invoice(s).", new JsonObject { ["invoices"] = rows, ["totals"] = totals });
    }

    static ToolOutcome SendReminder(JsonObject a)
    {
        if (!TryOpenInvoice(a, "a reminder", out var inv, out var err)) return ToolOutcome.Fail(err!);
        var (to, subject, body) = InvoiceEmail.Compose(inv, true, DateTime.UtcNow);
        var s = new JsonObject { ["number"] = inv.Number, ["to"] = to, ["subject"] = subject, ["body"] = body, ["sent"] = false };
        return Json($"Reminder text for {inv.Number}. NOTHING was sent and no mail app was opened: show it to the user, or use email_invoice to open a draft.", s);
    }

    static JsonObject WithFlag(this JsonObject o, string key, bool value) { o[key] = value; return o; }
}
