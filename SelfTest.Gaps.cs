using System.IO;

namespace Tempo;

// Invoicing-gap batch: no-project invoices, line units, contacts/job sites, payment methods, safer "mark unpaid", MCP money tools,
// per-currency outstanding, Square drafts, recurring fixed-fee guard. UI-free, like the rest of the suite.
public static partial class SelfTest
{
    static void GapTests()
    {
        var keep = State.Data; var keepLang = Loc.Current;
        Loc.Set("en");
        try
        {
            NoProjectInvoiceTests();
            NoProjectMcpTests();
            LineUnitTests();
            ContactJobSiteTests();
            PaymentMethodTests();
        UnpaidUndoTests();
        MarkPaidTests();
        McpPaymentTests();
        VenmoHintTests();
        OutstandingTests();
        SquareDraftTests();
        OldFormatTests();
        PaymentRemovalUndoTests();
        }
        finally { State.Data = keep; Loc.Set(keepLang); }
    }

    static Workspace GapWorkspace()
    {
        State.Data = new Workspace(); State.Normalize();
        var d = State.Data;
        d.Settings.CurrencyCode = "USD"; d.Settings.PaymentTermsDays = 14; d.Settings.DefaultTaxPercent = 0m;
        d.Billing.Name = "Studio"; d.Billing.Email = "me@studio.test";
        return d;
    }

    // ---------- 1. an invoice with no project ----------
    static void NoProjectInvoiceTests()
    {
        var d = GapWorkspace();
        var c = new Client { Id = "c1", Name = "Dana's Plumbing", Email = "dana@x.test", Address = "1 Main St", Currency = "EUR", PaymentTermsDays = 30, TaxPercent = 8m };
        d.Clients.Add(c);
        d.Projects.Add(new Project { Id = "p1", Name = "Other", ClientId = "c1" });
        d.Sessions.Add(S("p1", 2, 50, true, 1));   // unbilled time on a project must NOT leak into a no-project invoice

        var o = InvoiceService.DefaultsFor(c);
        Check("no project: defaults take the client's terms, tax and no time/expenses/fixed fee",
              o.DueDays == 30 && o.TaxPercent == 8m && !o.IncludeTime && !o.IncludeExpenses && o.FixedFee == null && o.Number == d.InvoiceNumber, $"{o.DueDays} {o.TaxPercent} {o.Number}");
        o.CustomLines.Add(new InvoiceLine { Description = "Water heater swap", Hours = 1, Rate = 450m, Amount = 450m });
        o.CustomLines.Add(new InvoiceLine { Description = "Parts", Hours = 2, Rate = 12.5m, Amount = 25m });
        var dr = InvoiceService.Build(null, o, c);
        var inv = dr.Invoice;
        Check("no project: invoice has no project and carries the client", inv.ProjectId == "" && inv.ProjectName == "" && inv.ClientId == "c1" && inv.ClientName == c.Name && inv.ClientEmail == c.Email && inv.Currency == "EUR", $"{inv.ProjectId}|{inv.ClientId}|{inv.Currency}");
        Check("no project: only the manual lines, no time or expenses", inv.Lines.Count == 2 && inv.Lines.All(l => l.Kind == "Custom") && dr.Sessions.Count == 0 && dr.Expenses.Count == 0 && inv.SessionIds.Count == 0);
        Check("no project: totals include the client's tax", inv.Subtotal == 475m && inv.TaxAmount == 38m && inv.Total == 513m, $"{inv.Subtotal} {inv.TaxAmount} {inv.Total}");
        Check("no project: due date follows the client's terms", Math.Abs((inv.DueUtc - inv.IssuedUtc).TotalDays - 30) < 0.01);
        Check("no project: building changes nothing", d.Invoices.Count == 0 && d.InvoiceCounter == 1);
        var issued = InvoiceService.Issue(dr, null);
        Check("no project: issues, stores, bumps the counter and leaves project time alone", d.Invoices.Count == 1 && issued.Status == "Issued" && d.InvoiceCounter == 2 && d.Sessions.All(x => x.InvoiceId == null));

        var empty = InvoiceService.Build(null, InvoiceService.DefaultsFor(c), c);
        Check("no project: with no lines it is rejected as nothing to invoice", Throws(() => InvoiceService.Issue(empty, null)));
        var fee = InvoiceService.DefaultsFor(c); fee.FixedFee = 100m; fee.IncludeTime = true; fee.IncludeExpenses = true; fee.CustomLines.Add(new InvoiceLine { Description = "x", Amount = 5m });
        var fd = InvoiceService.Build(null, fee, c);
        Check("no project: time, expense and fixed-fee options are ignored", fd.Invoice.Lines.Count == 1 && fd.Invoice.Lines[0].Kind == "Custom");
        Check("no project: a client is required", Throws(() => InvoiceService.Build(null, InvoiceService.DefaultsFor(c), null)));
        var q = InvoiceService.DefaultsFor(c, "Quote"); q.CustomLines.Add(new InvoiceLine { Description = "Estimate", Amount = 90m });
        var qd = InvoiceService.Build(null, q, c);
        Check("no project: a quote works too", qd.Invoice.Kind == "Quote" && qd.Invoice.ProjectId == "" && qd.Invoice.Number.StartsWith("QUO-") && qd.Invoice.Lines.Count == 1, qd.Invoice.Number);
    }

    static void NoProjectMcpTests()
    {
        var d = GapWorkspace();
        d.Settings.AllowAiChanges = true;
        d.Clients.Add(new Client { Id = "c1", Name = "Dana's Plumbing", Email = "dana@x.test", Currency = "USD" });
        int n0 = d.Invoices.Count;
        var r = Tool("create_invoice", "{\"client\":\"Dana's Plumbing\",\"amount\":320,\"description\":\"Faucet repair\"}");
        var inv = d.Invoices.LastOrDefault();
        Check("mcp create_invoice: a client with no project gets a flat-line invoice", !r.IsError && d.Invoices.Count == n0 + 1 && inv != null && inv.ProjectId == "" && inv.ClientId == "c1"
              && inv.Lines.Count == 1 && inv.Lines[0].Description == "Faucet repair" && inv.Subtotal == 320m && File.Exists(inv.FilePath), r.Text);
        Check("mcp create_invoice: the no-project result still has number, total and the ready email", (string?)r.Structured?["number"] == inv?.Number && (decimal?)r.Structured?["total"] == 320m && (string?)r.Structured?["email"]?["to"] == "dana@x.test");
        Check("mcp create_invoice: no project needs a description", Tool("create_invoice", "{\"client\":\"Dana's Plumbing\",\"amount\":10}").IsError);
        Check("mcp create_invoice: no project needs an amount", Tool("create_invoice", "{\"client\":\"Dana's Plumbing\",\"description\":\"x\"}").IsError);
        Check("mcp create_invoice: neither project nor client is an error, and so is an unknown client", Tool("create_invoice", "{\"amount\":10,\"description\":\"x\"}").IsError && Tool("create_invoice", "{\"client\":\"Nobody\",\"amount\":10,\"description\":\"x\"}").IsError && d.Invoices.Count == n0 + 1);
    }

    // ---------- 2. per-line quantity and unit ----------
    static void LineUnitTests()
    {
        var d = GapWorkspace();
        Invoice Inv(params InvoiceLine[] ls) { var i = new Invoice(); i.Lines.AddRange(ls); return i; }
        var time = new InvoiceLine { Kind = "Time", Description = "Work", Hours = 1.5m, Rate = 100m, Amount = 150m };
        var exp = new InvoiceLine { Kind = "Expense", Description = "Parts", Amount = 20m };
        var hrsCustom = new InvoiceLine { Kind = "Custom", Description = "Labour", Hours = 2m, Rate = 50m, Amount = 100m };
        var sqft = new InvoiceLine { Kind = "Custom", Description = "Tile", Hours = 12m, Rate = 5m, Amount = 60m, Unit = "sq ft" };

        Check("units: a legacy invoice (no units) keeps the HOURS header", InvoiceService.QtyHeader(Inv(time, exp, hrsCustom)) == "HOURS");
        Check("units: an expense-only invoice keeps HOURS", InvoiceService.QtyHeader(Inv(exp)) == "HOURS");
        Check("units: hours-type spellings keep HOURS", new[] { "h", "HR", "hrs", "Hours", " hour " }.All(u => InvoiceService.QtyHeader(Inv(new InvoiceLine { Kind = "Custom", Hours = 1, Unit = u })) == "HOURS"));
        Check("units: a non-hours unit turns the header into QTY", InvoiceService.QtyHeader(Inv(time, sqft)) == "QTY");
        Check("units: a unit on a Time or Expense line is ignored", InvoiceService.QtyHeader(Inv(new InvoiceLine { Kind = "Time", Hours = 1, Unit = "each" }, exp)) == "HOURS");
        Check("units: legacy time cell reads 1.50", InvoiceService.QtyCell(Inv(time), time) == "1.50");
        Check("units: expenses have no quantity cell", InvoiceService.QtyCell(Inv(exp), exp) == "");
        Check("units: legacy custom cell reads 2", InvoiceService.QtyCell(Inv(hrsCustom), hrsCustom) == "2");
        Check("units: custom cell shows quantity and unit", InvoiceService.QtyCell(Inv(sqft), sqft) == "12 sq ft", InvoiceService.QtyCell(Inv(sqft), sqft));
        Check("units: under QTY an hours line reads 1.50 h", InvoiceService.QtyCell(Inv(time, sqft), time) == "1.50 h", InvoiceService.QtyCell(Inv(time, sqft), time));
        Check("units: long units are capped", InvoiceService.UnitOf(new InvoiceLine { Unit = new string('x', 40) }).Length == InvoiceService.MaxUnitLength);

        var c = new Client { Id = "c1", Name = "Dana" }; d.Clients.Add(c);
        var o = InvoiceService.DefaultsFor(c);
        o.CustomLines.Add(new InvoiceLine { Description = "Tile", Hours = 12, Rate = 5m, Amount = 60m, Unit = "sq ft" });
        var inv = InvoiceService.Build(null, o, c).Invoice;
        Check("units: Build keeps the unit", inv.Lines.Count == 1 && inv.Lines[0].Unit == "sq ft");
        Check("units: custom quantities do not count as hours", inv.TotalHours == 0m, inv.TotalHours.ToString());
        var old = System.Text.Json.JsonSerializer.Deserialize<InvoiceLine>("{\"Description\":\"x\",\"Hours\":1,\"Kind\":\"Custom\"}")!;
        Check("units: an old saved line loads with no unit", old.Unit == "");
    }

    // ---------- 3. client phone / contact, project job site and status ----------
    static void ContactJobSiteTests()
    {
        var d = GapWorkspace();
        d.Settings.AllowAiChanges = true;
        Check("job: new fields default to empty (old files load unchanged)", new Client().Phone == "" && new Client().ContactName == "" && new Project().JobSiteAddress == "" && new Project().JobStatus == "" && new Invoice().JobSiteAddress == "");
        Check("job status: canonical names parse in any case", JobStatuses.Parse("lead") == "Lead" && JobStatuses.Parse("SCHEDULED") == "Scheduled" && JobStatuses.Parse("in progress") == "In progress" && JobStatuses.Parse("In_Progress") == "In progress" && JobStatuses.Parse("in-progress") == "In progress" && JobStatuses.Parse(" Done ") == "Done");
        Check("job status: blank clears, nonsense is rejected", JobStatuses.Parse("") == "" && JobStatuses.Parse(null) == "" && JobStatuses.Parse("finished") == null);
        Check("job status: the list is the four stages in order", string.Join(",", JobStatuses.All) == "Lead,Scheduled,In progress,Done");

        var c = new Client { Id = "c1", Name = "Dana", Email = "d@x.test", Phone = "555-0101", ContactName = "Dana Reyes" }; d.Clients.Add(c);
        var p = new Project { Id = "p1", Name = "Bathroom", ClientId = "c1", Client = "Dana", JobSiteAddress = "  9 Oak Rd, Springfield  ", JobStatus = "Scheduled" }; d.Projects.Add(p);
        var o = InvoiceService.DefaultsFor(c); o.CustomLines.Add(new InvoiceLine { Description = "Deposit", Hours = 1, Rate = 100m, Amount = 100m });
        var inv = InvoiceService.Build(p, o).Invoice;
        Check("job site: Build snapshots the project's job site", inv.JobSiteAddress == "9 Oak Rd, Springfield", inv.JobSiteAddress);
        Check("job site: the PDF line is the trimmed address", InvoiceService.JobSiteLine(inv) == "9 Oak Rd, Springfield");
        Check("job site: an invoice without one prints nothing", InvoiceService.JobSiteLine(new Invoice()) == "" && InvoiceService.Build(null, o, c).Invoice.JobSiteAddress == "");
        var ri = new RecurringInvoice { Id = "r1", Name = "Monthly", ProjectId = "p1", DueDays = 14 }; ri.Lines.Add(new InvoiceLine { Description = "Service", Amount = 50m, Hours = 1, Rate = 50m, Kind = "Custom" });
        Check("job site: recurring invoices carry it too", RecurringService.Create(ri, new DateTime(2026, 5, 1)).JobSiteAddress == "9 Oak Rd, Springfield");

        // MCP
        var r = Tool("add_client", "{\"name\":\"Eli Roofing\",\"email\":\"eli@x.test\",\"phone\":\" 555-0199 \",\"contact_name\":\"Eli Park\"}");
        var eli = d.Clients.FirstOrDefault(x => x.Name == "Eli Roofing");
        Check("mcp add_client: stores phone and billing contact", !r.IsError && eli != null && eli.Phone == "555-0199" && eli.ContactName == "Eli Park", r.Text);
        Tool("add_client", "{\"name\":\"eli roofing\",\"phone\":\"555-7777\",\"contact_name\":\"Someone Else\"}");
        Check("mcp add_client: a repeat only fills blanks, never overwrites", eli!.Phone == "555-0199" && eli.ContactName == "Eli Park");
        d.Clients.Add(new Client { Id = "c3", Name = "Blank Co" });
        Tool("add_client", "{\"name\":\"blank co\",\"phone\":\"555-1\",\"contact_name\":\"Bo\"}");
        Check("mcp add_client: a repeat fills a blank phone and contact", d.Clients.First(x => x.Id == "c3").Phone == "555-1" && d.Clients.First(x => x.Id == "c3").ContactName == "Bo");
        Check("mcp list_clients: shows phone and contact", Tool("list_clients", "{}").Structured?["clients"]?.AsArray().Any(x => (string?)x?["phone"] == "555-0199" && (string?)x?["contact_name"] == "Eli Park") == true);

        r = Tool("add_project", "{\"name\":\"Roof\",\"client\":\"Eli Roofing\",\"job_site_address\":\"4 Elm St\",\"job_status\":\"in progress\"}");
        var roof = d.Projects.FirstOrDefault(x => x.Name == "Roof");
        Check("mcp add_project: stores job site and status", !r.IsError && roof != null && roof.JobSiteAddress == "4 Elm St" && roof.JobStatus == "In progress", r.Text);
        int before = d.Projects.Count;
        Check("mcp add_project: a bad status creates nothing", Tool("add_project", "{\"name\":\"Bad\",\"client\":\"Eli Roofing\",\"job_status\":\"finished\"}").IsError && d.Projects.Count == before);
        r = Tool("update_project", "{\"project\":\"Roof\",\"job_status\":\"Done\",\"job_site_address\":\"6 Elm St\"}");
        Check("mcp update_project: changes job status and site", !r.IsError && roof!.JobStatus == "Done" && roof.JobSiteAddress == "6 Elm St", r.Text);
        Check("mcp update_project: a bad status changes nothing", Tool("update_project", "{\"project\":\"Roof\",\"job_status\":\"nope\",\"job_site_address\":\"X\"}").IsError && roof!.JobStatus == "Done" && roof.JobSiteAddress == "6 Elm St");
        Check("mcp update_project: an empty status clears it", !Tool("update_project", "{\"project\":\"Roof\",\"job_status\":\"\"}").IsError && roof!.JobStatus == "");
        Check("mcp list_projects: rows carry job status and site", Tool("list_projects", "{}").Structured?["projects"]?.AsArray().Any(x => (string?)x?["name"] == "Bathroom" && (string?)x?["job_status"] == "Scheduled" && ((string?)x?["job_site_address"] ?? "").Trim() == "9 Oak Rd, Springfield") == true);
    }

    // ---------- 4. payment method ----------
    static void PaymentMethodTests()
    {
        var d = GapWorkspace();
        Check("method: the seven methods in order", string.Join(",", PaymentMethods.All) == "Venmo,Stripe,Square,Cash,Check,Bank transfer,Other");
        Check("method: parses any case and separators", PaymentMethods.Parse("venmo") == "Venmo" && PaymentMethods.Parse("BANK_TRANSFER") == "Bank transfer" && PaymentMethods.Parse(" bank-transfer ") == "Bank transfer" && PaymentMethods.Parse("cheque") == null && PaymentMethods.Parse("") == "" && PaymentMethods.Parse(null) == "");
        Check("method: a new payment starts unrecorded (old files load unchanged)", new Payment().Method == "");
        Check("method: older Stripe and Square payments are recognised from their note", PaymentMethods.Of(new Payment { Note = "Stripe" }) == "Stripe" && PaymentMethods.Of(new Payment { Note = "Square" }) == "Square" && PaymentMethods.Of(new Payment { Note = "deposit" }) == "" && PaymentMethods.Of(new Payment { Method = "Cash", Note = "Stripe" }) == "Cash");
        var venmo = new Invoice { PayLink = "https://venmo.com/studio-pay?txn=pay&amount=10" }; var plain = new Invoice();
        Check("method: default is Venmo for a Venmo link, else Bank transfer", PaymentMethods.DefaultFor(venmo) == "Venmo" && PaymentMethods.DefaultFor(plain) == "Bank transfer");

        // automatic methods from the integrations
        var issued = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var si = new Invoice { Number = "INV-9", Currency = "USD", Status = "Issued", IssuedUtc = issued, PayLink = "https://buy.stripe.com/test_abc" }; si.Lines.Add(new InvoiceLine { Amount = 100m, Kind = "Custom" }); InvoiceService.ApplyTotals(si);
        StripeSync.Apply(new[] { new StripePayment("cs_9", "tempo_INV-9", 40m, "USD", issued.AddDays(1)) }, new List<Invoice> { si });
        Check("method: a Stripe match records Stripe", si.Payments.Count == 1 && si.Payments[0].Method == "Stripe", si.Payments.FirstOrDefault()?.Method);
        var sq = new Invoice { Number = "INV-10", Currency = "USD", Status = "Issued", IssuedUtc = issued, SquareInvoiceId = "inv:sq1" }; sq.Lines.Add(new InvoiceLine { Amount = 100m, Kind = "Custom" }); InvoiceService.ApplyTotals(sq);
        var st = new SquareInvoiceState("inv:sq1", "PARTIALLY_PAID", 2, 3000, 10000, "USD", "", "INV-10", "L1", "x@y.test");
        SquareSync.Apply(sq, st, issued.AddDays(2));
        Check("method: a Square match records Square", sq.Payments.Count == 1 && sq.Payments[0].Method == "Square", sq.Payments.FirstOrDefault()?.Method);

        // PDF line
        var inv = new Invoice { Currency = "USD", Language = "en", TimeZoneId = "UTC" };
        var withM = new Payment { DateUtc = new DateTime(2026, 11, 5, 15, 0, 0, DateTimeKind.Utc), Amount = 300m, Method = "Venmo" };
        var legacy = new Payment { DateUtc = withM.DateUtc, Amount = 300m };
        var l1 = InvoiceService.PaymentLine(inv, withM); var l0 = InvoiceService.PaymentLine(inv, legacy);
        Check("method: the PDF payment line shows date, method and amount", l1.Contains("Venmo") && l1.Contains("300") && l1.Contains("2026") , l1);
        Check("method: a payment with no recorded method prints just date and amount", l0.Contains("300") && l0.Contains("2026") && !l0.Contains("Venmo") && !l0.Contains("Other") && !l0.Contains("·  ·"), l0);
        Check("method: the PDF line follows the invoice language", InvoiceService.PaymentLine(new Invoice { Currency = "USD", Language = "es", TimeZoneId = "UTC" }, new Payment { DateUtc = withM.DateUtc, Amount = 5m, Method = "Cash" }).Contains("Efectivo"));
        Check("method: the PDF line uses the invoice time zone", InvoiceService.PaymentLine(new Invoice { Currency = "USD", Language = "en", TimeZoneId = "Pacific Standard Time" }, new Payment { DateUtc = new DateTime(2026, 11, 5, 2, 0, 0, DateTimeKind.Utc), Amount = 5m }) != InvoiceService.PaymentLine(new Invoice { Currency = "USD", Language = "en", TimeZoneId = "UTC" }, new Payment { DateUtc = new DateTime(2026, 11, 5, 2, 0, 0, DateTimeKind.Utc), Amount = 5m }));
    }

    // ---------- 5. "Mark as unpaid" can be undone ----------
    static void UnpaidUndoTests()
    {
        var d = GapWorkspace();
        var paidAt = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        Invoice Paid()
        {
            var i = new Invoice { Number = "INV-5", Currency = "USD", Status = "Paid", PaidUtc = paidAt };
            i.Lines.Add(new InvoiceLine { Amount = 100m, Kind = "Custom" }); InvoiceService.ApplyTotals(i);
            i.Payments.Add(new Payment { Amount = 60m, DateUtc = paidAt.AddDays(-3), Method = "Cash" });
            i.Payments.Add(new Payment { Amount = 40m, DateUtc = paidAt, Method = "Venmo" });
            d.Invoices.Add(i); return i;
        }
        var inv = Paid();
        var t = TrashBin.RemovePayments(inv, inv.Payments.ToList(), reopen: true);
        Check("unpaid: all payments leave the invoice and it reopens", inv.Payments.Count == 0 && inv.Status == "Issued" && inv.PaidUtc == null, inv.Status + "/" + inv.Payments.Count);
        Check("unpaid: the payments sit in the trash as kind Payments", t.Kind == "Payments" && d.Trash.Contains(t) && t.Label.Contains("INV-5"), t.Kind + "/" + t.Label);
        Check("unpaid: undo restores both payments, the status and the paid date", TrashBin.Restore(t) && inv.Payments.Count == 2 && inv.Status == "Paid" && inv.PaidUtc == paidAt && inv.Payments.Any(p => p.Method == "Venmo") && !d.Trash.Contains(t), inv.Status + "/" + inv.Payments.Count);
        Check("unpaid: restoring again adds no duplicates", TrashBin.Restore(t) == false || inv.Payments.Count == 2, inv.Payments.Count.ToString());

        var one = Paid();
        var t1 = TrashBin.RemovePayments(one, new[] { one.Payments[1] });
        Check("unpaid: removing one payment of a paid invoice reopens it with the balance owed", one.Payments.Count == 1 && one.Status == "Issued" && one.PaidUtc == null && one.Balance == 40m, one.Status + "/" + one.Balance);
        TrashBin.Restore(t1);
        Check("unpaid: undoing one payment brings the invoice back to paid", one.Payments.Count == 2 && one.Status == "Paid" && one.PaidUtc == paidAt);

        var legacy = new Invoice { Number = "INV-6", Currency = "USD", Status = "Paid", PaidUtc = paidAt }; legacy.Lines.Add(new InvoiceLine { Amount = 100m, Kind = "Custom" }); InvoiceService.ApplyTotals(legacy); d.Invoices.Add(legacy);
        var tl = TrashBin.RemovePayments(legacy, legacy.Payments.ToList(), reopen: true);
        Check("unpaid: a paid invoice with no payment rows still reopens", legacy.Status == "Issued" && legacy.PaidUtc == null);
        TrashBin.Restore(tl);
        Check("unpaid: and undo makes it paid again", legacy.Status == "Paid" && legacy.PaidUtc == paidAt);

        var gone = Paid(); var tg = TrashBin.RemovePayments(gone, gone.Payments.ToList(), reopen: true); d.Invoices.Remove(gone);
        Check("unpaid: undo for a deleted invoice fails and keeps the item", TrashBin.Restore(tg) == false && d.Trash.Contains(tg));

        var voided = Paid(); voided.Status = "Void"; var tv = TrashBin.RemovePayments(voided, voided.Payments.ToList(), reopen: true); TrashBin.Restore(tv);
        Check("unpaid: a void invoice stays void through remove and undo", voided.Status == "Void" && voided.Payments.Count == 2);
    }

    // ---------- 6. MCP: record_payment, mark_paid, list_overdue, send_reminder ----------
    // money received outside Tempo: dated when it arrived, not when it was ticked off
    static void MarkPaidTests()
    {
        var then = new DateTime(2026, 9, 3, 12, 0, 0, DateTimeKind.Utc);
        var i = new Invoice { Number = "INV-7", Currency = "USD", Status = "Issued" };
        i.Lines.Add(new InvoiceLine { Amount = 100m, Kind = "Custom" }); InvoiceService.ApplyTotals(i);
        i.Payments.Add(new Payment { Amount = 30m, DateUtc = then.AddDays(-5), Method = "Cash" });
        InvoiceService.MarkPaid(i, then, "Check", "paid before Tempo");
        var p = i.Payments.Last();
        Check("mark paid: records only what was left, on the chosen date, method and note", i.Payments.Count == 2 && p.Amount == 70m && p.DateUtc == then && p.Method == "Check" && p.Note == "paid before Tempo", i.Payments.Count + "/" + p.Amount + "/" + p.Method);
        Check("mark paid: the invoice is paid as of that date", i.Status == "Paid" && i.PaidUtc == then && i.Balance == 0, i.Status);

        var zero = new Invoice { Number = "INV-8", Currency = "USD", Status = "Issued" };
        InvoiceService.MarkPaid(zero, then, "Other", "");
        Check("mark paid: nothing owing still closes the invoice without a zero payment", zero.Status == "Paid" && zero.PaidUtc == then && zero.Payments.Count == 0, zero.Status + "/" + zero.Payments.Count);

        // paid outside Tempo first, Stripe or Square hooked up later: the sync must not record the money a second time
        var st = new Invoice { Number = "INV-9", Currency = "USD", Status = "Issued", IssuedUtc = then.AddDays(-10), PayLink = "https://buy.stripe.com/test_abc" };
        st.Lines.Add(new InvoiceLine { Amount = 100m, Kind = "Custom" }); InvoiceService.ApplyTotals(st);
        InvoiceService.MarkPaid(st, then, "Cash", "");
        var hits = StripeSync.Apply(new[] { new StripePayment("cs_1", StripeSync.ReferenceFor("INV-9"), 100m, "USD", then) }, new List<Invoice> { st });
        Check("mark paid: a later Stripe sync adds nothing", hits.Count == 0 && st.Payments.Count == 1, st.Payments.Count.ToString());
        st.SquareInvoiceId = "sq1";
        var took = SquareSync.Apply(st, new SquareInvoiceState("sq1", "PAID", 1, 10000, 0, "USD", "", "INV-9"), then);
        Check("mark paid: a later Square sync adds nothing", !took && st.Payments.Count == 1, st.Payments.Count.ToString());
    }

    static void McpPaymentTests()
    {
        var d = GapWorkspace();
        d.Settings.AllowAiChanges = true;
        var now = DateTime.UtcNow;
        Invoice Mk(string num, decimal total, int dueInDays, string cur = "USD", string kind = "Invoice")
        {
            var i = new Invoice { Number = num, Kind = kind, Currency = cur, Status = "Issued", IssuedUtc = now.AddDays(-20), DueUtc = now.AddDays(dueInDays), ClientName = "Dana", ClientEmail = "dana@x.test", Language = "en", TimeZoneId = State.Tz.Id };
            i.Lines.Add(new InvoiceLine { Amount = total, Kind = "Custom", Description = "Job" }); InvoiceService.ApplyTotals(i);
            d.Invoices.Add(i); return i;
        }
        var a = Mk("INV-A", 100m, -5);
        var r = Tool("record_payment", "{\"invoice_number\":\"inv-a\",\"amount\":40,\"method\":\"cash\",\"date\":\"2026-11-10\",\"note\":\"deposit\"}");
        Check("mcp record_payment: a partial payment lands with method, date and note", !r.IsError && a.Payments.Count == 1 && a.Payments[0].Method == "Cash" && a.Payments[0].Amount == 40m && a.Payments[0].Note == "deposit"
              && State.ToLocal(a.Payments[0].DateUtc).Date == new DateTime(2026, 11, 10) && a.Status == "Issued" && a.Balance == 60m, r.Text);
        Check("mcp record_payment: the result reports the balance and status", (decimal?)r.Structured?["balance"] == 60m && (string?)r.Structured?["status"] == "Issued", r.Text);
        var r2 = Tool("record_payment", "{\"invoice_number\":\"INV-A\",\"amount\":60}");
        Check("mcp record_payment: paying the rest marks it paid, default method applies", !r2.IsError && a.Status == "Paid" && a.PaidUtc != null && a.Balance == 0m && a.Payments[1].Method == PaymentMethods.DefaultFor(a), r2.Text);
        Check("mcp record_payment: a paid invoice takes no more", Tool("record_payment", "{\"invoice_number\":\"INV-A\",\"amount\":1}").IsError);

        var b = Mk("INV-B", 100m, 10);
        int before = b.Payments.Count;
        Check("mcp record_payment: more than the balance is refused", Tool("record_payment", "{\"invoice_number\":\"INV-B\",\"amount\":100.01}").IsError && b.Payments.Count == before);
        Check("mcp record_payment: zero, negative and missing amounts are refused", Tool("record_payment", "{\"invoice_number\":\"INV-B\",\"amount\":0}").IsError && Tool("record_payment", "{\"invoice_number\":\"INV-B\",\"amount\":-5}").IsError && Tool("record_payment", "{\"invoice_number\":\"INV-B\"}").IsError);
        Check("mcp record_payment: an unknown method and a bad date are refused", Tool("record_payment", "{\"invoice_number\":\"INV-B\",\"amount\":5,\"method\":\"bitcoin\"}").IsError && Tool("record_payment", "{\"invoice_number\":\"INV-B\",\"amount\":5,\"date\":\"11/10/2026\"}").IsError && b.Payments.Count == before);
        Check("mcp record_payment: an unknown number is refused", Tool("record_payment", "{\"invoice_number\":\"INV-ZZ\",\"amount\":5}").IsError);
        var q = Mk("Q-1", 50m, 10, kind: "Quote"); var v = Mk("INV-V", 50m, 10); v.Status = "Void";
        Check("mcp record_payment: quotes and void invoices are refused", Tool("record_payment", "{\"invoice_number\":\"Q-1\",\"amount\":5}").IsError && Tool("record_payment", "{\"invoice_number\":\"INV-V\",\"amount\":5}").IsError && q.Payments.Count == 0 && v.Payments.Count == 0);

        var c = Mk("INV-C", 200m, -1); c.Payments.Add(new Payment { Amount = 50m, DateUtc = now.AddDays(-2), Method = "Cash" });
        var m = Tool("mark_paid", "{\"invoice_number\":\"INV-C\",\"method\":\"check\"}");
        Check("mcp mark_paid: pays exactly what is left with the given method", !m.IsError && c.Status == "Paid" && c.PaidUtc != null && c.AmountPaid == 200m && c.Payments.Count == 2 && c.Payments[1].Amount == 150m && c.Payments[1].Method == "Check", m.Text);
        Check("mcp mark_paid: an already paid invoice is refused", Tool("mark_paid", "{\"invoice_number\":\"INV-C\"}").IsError);
        var sq = Mk("INV-SQ", 80m, 5); sq.SquareInvoiceId = "inv:sq9"; sq.SquareStatus = "UNPAID";
        var ms = Tool("mark_paid", "{\"invoice_number\":\"INV-SQ\"}");
        Check("mcp mark_paid: warns when the invoice is still open in Square", !ms.IsError && ms.Text.Contains("Square"), ms.Text);

        d.Settings.AllowAiChanges = false;
        var e = Mk("INV-E", 10m, 5);
        Check("mcp payments: both writes are refused while AI changes are off", Tool("record_payment", "{\"invoice_number\":\"INV-E\",\"amount\":5}").IsError && Tool("mark_paid", "{\"invoice_number\":\"INV-E\"}").IsError && e.Payments.Count == 0 && e.Status == "Issued");

        // list_overdue uses the single Receivables definition
        d.Invoices.Clear();
        var late = Mk("INV-L", 100m, -3); var today = Mk("INV-T", 70m, 0); var future = Mk("INV-F", 30m, 9); var part = Mk("INV-P", 90m, -10); part.Payments.Add(new Payment { Amount = 30m, DateUtc = now.AddDays(-4) });
        var eur = Mk("INV-EUR", 55m, -2, "EUR"); var paid = Mk("INV-PD", 40m, -9); paid.Status = "Paid"; var quote = Mk("Q-2", 40m, -9, kind: "Quote");
        var lo = Tool("list_overdue");
        var nums = (lo.Structured?["invoices"] as System.Text.Json.Nodes.JsonArray)?.Select(x => (string?)x!["number"]).ToList() ?? new();
        var expect = d.Invoices.Where(i => Receivables.IsOverdue(i, now, State.Tz)).Select(i => i.Number).OrderBy(x => x).ToList();
        Check("mcp list_overdue: lists exactly what Receivables calls overdue (works with AI changes off)", !lo.IsError && nums.OrderBy(x => x).SequenceEqual(expect) && nums.Contains("INV-L") && nums.Contains("INV-P") && nums.Contains("INV-EUR") && !nums.Contains("INV-F") && !nums.Contains("INV-PD") && !nums.Contains("Q-2"), string.Join(",", nums) + " | " + string.Join(",", expect));
        var rowP = (lo.Structured?["invoices"] as System.Text.Json.Nodes.JsonArray)?.FirstOrDefault(x => (string?)x!["number"] == "INV-P");
        Check("mcp list_overdue: a part-paid invoice shows its balance and days overdue", (decimal?)rowP?["balance"] == 60m && (int?)rowP?["days_overdue"] >= 9, rowP?.ToJsonString());
        var tot = lo.Structured?["totals"] as System.Text.Json.Nodes.JsonArray;
        var usd = tot?.FirstOrDefault(x => (string?)x!["currency"] == "USD");
        Check("mcp list_overdue: totals per currency match Receivables", tot?.Count == 2 && (decimal?)usd?["overdue"] == Receivables.Totals(d.Invoices, now, State.Tz).First(x => x.Currency == "USD").Overdue, tot?.ToJsonString());

        // send_reminder composes only
        d.Settings.AllowAiChanges = false;
        int sentBefore = late.RemindersSent; var lateJson = System.Text.Json.JsonSerializer.Serialize(late);
        var sr = Tool("send_reminder", "{\"invoice_number\":\"INV-L\"}");
        var (to, subj, body) = InvoiceEmail.Compose(late, true, now);
        Check("mcp send_reminder: returns the reminder text, sent=false, and works with AI changes off", !sr.IsError && (string?)sr.Structured?["to"] == to && (string?)sr.Structured?["subject"] == subj && ((string?)sr.Structured?["body"] ?? "").Length > 0 && sr.Structured?["sent"]?.GetValue<bool>() == false, sr.Text);
        Check("mcp send_reminder: changes nothing and writes no PDF", late.RemindersSent == sentBefore && System.Text.Json.JsonSerializer.Serialize(late) == lateJson && !File.Exists(InvoiceService.EmailPdfPath(late)));
        Check("mcp send_reminder: refused for a paid invoice, a quote and an unknown number", Tool("send_reminder", "{\"invoice_number\":\"INV-PD\"}").IsError && Tool("send_reminder", "{\"invoice_number\":\"Q-2\"}").IsError && Tool("send_reminder", "{\"invoice_number\":\"nope\"}").IsError);
    }

    // ---------- 7. Venmo Business hint ----------
    static void VenmoHintTests()
    {
        var langs = new[] { "es", "fr", "de", "pt", "it", "ja", "zh", "ko" };
        Check("venmo hint: translated into all eight other languages", langs.All(l => Loc.For(l, Venmo.BusinessHint) != Venmo.BusinessHint), string.Join(",", langs.Where(l => Loc.For(l, Venmo.BusinessHint) == Venmo.BusinessHint)));
        Check("venmo hint: says Business profile in English and in every translation", Venmo.BusinessHint.Contains("Business") && langs.All(l => Loc.For(l, Venmo.BusinessHint).Contains("Business")));
    }

    // ---------- 8. Invoices page Outstanding per currency ----------
    static void OutstandingTests()
    {
        var now = DateTime.UtcNow; var tz = TimeZoneInfo.Utc;
        Invoice Mk(decimal total, string cur, string status = "Issued", string kind = "Invoice") { var i = new Invoice { Kind = kind, Currency = cur, Status = status, DueUtc = now.AddDays(5) }; i.Lines.Add(new InvoiceLine { Amount = total, Kind = "Custom" }); InvoiceService.ApplyTotals(i); return i; }
        var list = new List<Invoice> { Mk(100m, "USD"), Mk(50m, "USD"), Mk(40m, "EUR"), Mk(999m, "USD", "Paid"), Mk(999m, "USD", "Void"), Mk(999m, "USD", kind: "Quote") };
        var text = Receivables.OutstandingText(Receivables.Totals(list, now, tz));
        Check("outstanding: one amount per currency, never mixed", text == Fmt.Money(40m, "EUR") + "  ·  " + Fmt.Money(150m, "USD"), text);
        Check("outstanding: nothing owed gives an empty string", Receivables.OutstandingText(Receivables.Totals(list.Where(i => i.Status != "Issued" || i.Kind != "Invoice"), now, tz)) == "");
        var part = Mk(100m, "USD"); part.Payments.Add(new Payment { Amount = 30m, DateUtc = now });
        Check("outstanding: a part-paid invoice counts what is left", Receivables.OutstandingText(Receivables.Totals(new[] { part }, now, tz)) == Fmt.Money(70m, "USD"));
    }

    // ---------- 9. a Square draft is not "sent" ----------
    static void SquareDraftTests()
    {
        var due = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        Invoice Sq(string status, DateTime? sentUtc = null) => new() { Number = "INV-SQ", ClientName = "Acme", ClientEmail = "ap@acme.example", Kind = "Invoice", Status = "Issued", Total = 100m, DueUtc = due, SentUtc = sentUtc, TimeZoneId = "UTC", SquareInvoiceId = "sq-1", SquareStatus = status };
        Check("square draft: a draft that was never sent is not sent", !PaymentReminders.Sent(Sq("DRAFT")));
        Check("square draft: a published Square invoice is sent", new[] { "UNPAID", "SCHEDULED", "PAYMENT_PENDING", "PARTIALLY_PAID" }.All(st => PaymentReminders.Sent(Sq(st))));
        Check("square draft: an invoice with no status data still counts as sent (older files)", PaymentReminders.Sent(Sq("")));
        Check("square draft: emailed by hand and left as a Square draft is still sent", PaymentReminders.Sent(Sq("DRAFT", due.AddDays(-10))));
        var sqOn = new AppSettings { PaymentReminders = true, SquareReminders = true };
        var utc = TimeZoneInfo.Utc;
        Check("square draft: Square reminders do not cover a draft, so Tempo's still do", PaymentReminders.Applies(Sq("DRAFT", due.AddDays(-10)), sqOn) && !PaymentReminders.Applies(Sq("UNPAID", due.AddDays(-10)), sqOn));
        Check("square draft: a never-sent draft gets no reminder at all", PaymentReminders.Due(Sq("DRAFT"), new AppSettings { PaymentReminders = true }, due.AddHours(-3), utc) == null);
    }
}
