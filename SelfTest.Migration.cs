using System.IO;

namespace Tempo;

// A data file written by the last pushed build (before line units, job sites, payment methods and client phone existed) must load unchanged,
// read with the old defaults, and survive a save by this build. The snippet below is trimmed from a real --demo file of that build (fictional data).
public static partial class SelfTest
{
    const string OldFormatJson = """
    {
      "Projects": [ { "Id": "p1", "Name": "Brand identity refresh", "Client": "Brightmark", "ClientEmail": "ap@brightmark.example", "ClientAddress": "", "HourlyRate": 95, "Color": "blue", "Archived": false, "ClientId": "afc9933cd9a54b9ca483ef44616fae83", "Billable": true, "BudgetType": "Hours", "BudgetValue": 10, "BudgetPeriod": "Total", "AlertedWarn": false, "AlertedOver": false, "AlertPeriodKey": "", "CostRate": 0 } ],
      "Clients": [ { "Id": "afc9933cd9a54b9ca483ef44616fae83", "Name": "Brightmark", "Email": "ap@brightmark.example", "Address": "", "TaxId": "", "Notes": "", "DefaultRate": null, "Currency": "", "PaymentTermsDays": null, "TaxPercent": null, "ReverseCharge": false, "Archived": false } ],
      "Invoices": [ {
        "Id": "bd016edbe9f243238b27b8e61182482e", "Number": "INV-2026-002", "ProjectId": "p1", "ProjectName": "Brand identity refresh", "ClientName": "Brightmark", "ClientEmail": "", "ClientAddress": "", "PoNumber": "",
        "IssuedUtc": "2026-11-12T04:11:24.5929879Z", "DueUtc": "2026-11-26T04:11:24.5929887Z", "PeriodFrom": "2026-10-12T00:00:00-06:00", "PeriodTo": "2026-11-11T00:00:00-07:00", "TimeZoneId": "UTC", "Currency": "USD",
        "Lines": [ { "Description": "Design & revisions", "Hours": 14.5, "Rate": 70, "Amount": 1015.0, "Kind": "Time" }, { "Description": "Investor deck", "Hours": 1, "Rate": 2400, "Amount": 2400.0, "Kind": "Custom" } ],
        "TotalHours": 14.5, "Subtotal": 3415.0, "DiscountPercent": 0, "DiscountAmount": 0.0, "TaxLabel": "Tax", "TaxPercent": 0, "TaxAmount": 0.0, "Total": 3415.0, "Status": "Issued", "PaidUtc": null, "Kind": "Invoice", "Template": "Classic",
        "Payments": [ { "Id": "bab83c922894406db8c8259e6cedaac5", "DateUtc": "2026-11-23T04:11:24.593718Z", "Amount": 300, "Note": "Deposit", "Reference": "" },
                      { "Id": "cab83c922894406db8c8259e6cedaac6", "DateUtc": "2026-11-24T04:11:24.593718Z", "Amount": 100, "Note": "Stripe", "Reference": "cs_test_1" } ],
        "LateFeeAmount": 0, "PayLink": "", "Taxes": [], "ReverseCharge": false, "RemindersSent": 0
      } ],
      "Settings": {}, "Billing": {}, "Timer": {}
    }
    """;

    static void OldFormatTests()
    {
        var keep = State.Data; var keepLang = Loc.Current;
        Loc.Set("en");
        var path = State.DataPath;
        try
        {
            Directory.CreateDirectory(State.Dir);
            File.WriteAllText(path, OldFormatJson);
            State.LoadNotice = null;
            State.Data = new Workspace();
            State.Load();
            var d = State.Data;
            Check("old file: loads without a damage notice", State.LoadNotice == null, State.LoadNotice);
            Check("old file: counts are intact", d.Clients.Count == 1 && d.Projects.Count == 1 && d.Invoices.Count == 1 && d.Invoices[0].Lines.Count == 2 && d.Invoices[0].Payments.Count == 2);
            var inv = d.Invoices[0];
            Check("old file: lines default to the hourly unit", inv.Lines.All(l => l.Unit == "" && !InvoiceService.HasOwnUnit(l)));
            Check("old file: the PDF header stays HOURS", InvoiceService.QtyHeader(inv) == "HOURS");
            Check("old file: quantity cells read as before", InvoiceService.QtyCell(inv, inv.Lines[0]) == "14.50" && InvoiceService.QtyCell(inv, inv.Lines[1]) == "1");
            Check("old file: payments have no method, except a Stripe note", inv.Payments[0].Method == "" && PaymentMethods.Of(inv.Payments[0]) == "" && PaymentMethods.Of(inv.Payments[1]) == "Stripe");
            Check("old file: payment lines print without a method", !InvoiceService.PaymentLine(inv, inv.Payments[0]).Contains("  ·  Deposit") && InvoiceService.PaymentLine(inv, inv.Payments[0]).Split('·').Length == 2, InvoiceService.PaymentLine(inv, inv.Payments[0]));
            Check("old file: no job site, status, phone or contact", inv.JobSiteAddress == "" && InvoiceService.JobSiteLine(inv) == "" && d.Projects[0].JobSiteAddress == "" && d.Projects[0].JobStatus == "" && d.Clients[0].Phone == "" && d.Clients[0].ContactName == "");
            Check("old file: balance and status unchanged", inv.Status == "Issued" && inv.AmountPaid == 400m && inv.Balance == inv.GrandTotal - 400m);

            Check("old file: this build saves it", State.Save());
            State.Data = new Workspace();
            State.Load();
            var again = State.Data.Invoices.FirstOrDefault();
            Check("old file: it still loads after this build saved it", State.LoadNotice == null && again != null && again.Lines.Count == 2 && again.Payments.Count == 2 && again.Payments[1].Reference == "cs_test_1" && again.Lines[0].Unit == "");
        }
        finally { State.Data = keep; Loc.Set(keepLang); try { File.Delete(path); File.Delete(path + ".bak"); } catch { } }
    }
}

public static partial class SelfTest
{
    // ---------- "Payment removed" undo inside the Record payment dialog ----------
    static void PaymentRemovalUndoTests()
    {
        var keep = State.Data; var keepLang = Loc.Current;
        try
        {
            var d = GapWorkspace();
            var paidAt = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
            Invoice Paid()
            {
                var i = new Invoice { Number = "INV-9", Currency = "USD", Status = "Paid", PaidUtc = paidAt };
                i.Lines.Add(new InvoiceLine { Amount = 100m, Kind = "Custom" }); InvoiceService.ApplyTotals(i);
                i.Payments.Add(new Payment { Amount = 60m, DateUtc = paidAt.AddDays(-3), Method = "Cash" });
                i.Payments.Add(new Payment { Amount = 40m, DateUtc = paidAt, Method = "Venmo" });
                d.Invoices.Add(i); return i;
            }
            var inv = Paid(); var r = new PaymentRemovals();
            Check("removals: nothing to undo at first", r.Count == 0 && !r.CanUndo && !r.UndoLast() && r.UndoAll() == 0);
            var t1 = r.Remove(inv, inv.Payments[1]);
            Check("removals: removing a payment trashes it and the dialog can undo", t1.Kind == "Payments" && d.Trash.Contains(t1) && r.Count == 1 && r.CanUndo && inv.Payments.Count == 1 && inv.Status == "Issued" && inv.Balance == 40m, inv.Status + "/" + r.Count);
            var t2 = r.Remove(inv, inv.Payments[0]);
            Check("removals: two removals are both pending", r.Count == 2 && inv.Payments.Count == 0);
            Check("removals: undo puts back the latest only", r.UndoLast() && inv.Payments.Count == 1 && inv.Payments[0].Method == "Cash" && r.Count == 1 && !d.Trash.Contains(t2) && d.Trash.Contains(t1), inv.Payments.Count + "/" + r.Count);
            Check("removals: undoing the first one too restores the paid status", r.UndoLast() && inv.Payments.Count == 2 && inv.Status == "Paid" && inv.PaidUtc == paidAt && r.Count == 0, inv.Status);

            var inv2 = Paid(); var r2 = new PaymentRemovals();
            r2.Remove(inv2, inv2.Payments[1]); r2.Remove(inv2, inv2.Payments[0]);
            Check("removals: undo all restores everything in order", r2.UndoAll() == 2 && inv2.Payments.Count == 2 && inv2.Status == "Paid" && r2.Count == 0 && !r2.CanUndo, inv2.Status + "/" + inv2.Payments.Count);

            var inv3 = Paid(); var r3 = new PaymentRemovals();
            var t3 = r3.Remove(inv3, inv3.Payments[0]); d.Invoices.Remove(inv3);
            Check("removals: a deleted invoice makes undo fail without leaving it pending", !r3.UndoLast() && r3.Count == 0 && d.Trash.Contains(t3));
        }
        finally { State.Data = keep; Loc.Set(keepLang); }
    }
}
