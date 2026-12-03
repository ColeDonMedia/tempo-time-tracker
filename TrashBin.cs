using System.Text.Json;

namespace Tempo;

/// <summary>Soft delete: removed items are kept as JSON so they can be restored (undo toast or Settings → Recently deleted).</summary>
public static class TrashBin
{
    static readonly JsonSerializerOptions J = new() { PropertyNameCaseInsensitive = true };

    public static TrashItem Add(string kind, object payload, string label)
    {
        var t = new TrashItem { Kind = kind, Label = label, DeletedUtc = DateTime.UtcNow, Json = JsonSerializer.Serialize(payload, payload.GetType(), J) };
        State.Data.Trash.Add(t);
        return t;
    }

    static T? Read<T>(TrashItem t) => JsonSerializer.Deserialize<T>(t.Json, J);

    public static bool Restore(TrashItem t)
    {
        try
        {
            var d = State.Data;
            switch (t.Kind)
            {
                case "Session":
                    if (Read<Session>(t) is { } s && d.Sessions.All(x => x.Id != s.Id)) d.Sessions.Add(s);
                    break;
                case "Expense":
                    if (Read<Expense>(t) is { } e && d.Expenses.All(x => x.Id != e.Id)) d.Expenses.Add(e);
                    break;
                case "Client":
                    if (Read<Client>(t) is { } c && d.Clients.All(x => x.Id != c.Id)) d.Clients.Add(c);
                    break;
                case "Project":
                    if (Read<ProjectBundle>(t) is { } b)
                    {
                        if (d.Projects.All(x => x.Id != b.Project.Id)) d.Projects.Add(b.Project);
                        foreach (var s2 in b.Sessions) if (d.Sessions.All(x => x.Id != s2.Id)) d.Sessions.Add(s2);
                        foreach (var e2 in b.Expenses) if (d.Expenses.All(x => x.Id != e2.Id)) d.Expenses.Add(e2);
                    }
                    break;
                case "Invoice":
                    if (Read<Invoice>(t) is { } inv && d.Invoices.All(x => x.Id != inv.Id))
                    {
                        d.Invoices.Add(inv);
                        if (inv.Status != "Void")
                        {
                            foreach (var sid in inv.SessionIds) if (d.Sessions.FirstOrDefault(x => x.Id == sid) is { InvoiceId: null } sess) sess.InvoiceId = inv.Id;
                            foreach (var eid in inv.ExpenseIds) if (d.Expenses.FirstOrDefault(x => x.Id == eid) is { InvoiceId: null } ex) ex.InvoiceId = inv.Id;
                        }
                    }
                    break;
                case "Recurring":
                    if (Read<RecurringInvoice>(t) is { } rr && d.Recurring.All(x => x.Id != rr.Id)) d.Recurring.Add(rr);
                    break;
                case "Payments":
                    if (Read<PaymentsBundle>(t) is not { } pb || d.Invoices.FirstOrDefault(x => x.Id == pb.InvoiceId) is not { } pi) return false;
                    foreach (var p in pb.Payments) if (pi.Payments.All(x => x.Id != p.Id)) pi.Payments.Add(p);
                    if (pi.Status == "Issued" && pb.PrevStatus == "Paid" && (pi.Balance <= 0 || (pb.Payments.Count == 0 && pi.Payments.Count == 0))) { pi.Status = "Paid"; pi.PaidUtc = pb.PrevPaidUtc; }   // Paid only while nothing is owed; a legacy Paid invoice with no payment rows has no balance to derive from
                    break;
                default: return false;
            }
            d.Trash.Remove(t);
            State.Normalize();
            State.Notify();
            return true;
        }
        catch { return false; }
    }

    /// <summary>Takes payments off an invoice into the trash so "Mark as unpaid" and "Remove payment" can be undone.</summary>
    public static TrashItem RemovePayments(Invoice inv, IEnumerable<Payment> which, bool reopen = false)
    {
        var gone = which.ToList();
        var bundle = new PaymentsBundle { InvoiceId = inv.Id, Payments = gone, PrevStatus = inv.Status, PrevPaidUtc = inv.PaidUtc };
        foreach (var p in gone) inv.Payments.Remove(p);
        if (inv.Status == "Paid" && (reopen || inv.Balance > 0)) { inv.Status = "Issued"; inv.PaidUtc = null; }
        return Add("Payments", bundle, inv.Number);
    }

    public static void Purge(TrashItem t) { State.Data.Trash.Remove(t); State.Notify(); }
    public static void Empty() { State.Data.Trash.Clear(); State.Notify(); }
}

/// <summary>What "Mark as unpaid" took off an invoice, so Undo can put it back.</summary>
public class PaymentsBundle
{
    public string InvoiceId { get; set; } = "";
    public List<Payment> Payments { get; set; } = new();
    public string PrevStatus { get; set; } = "";
    public DateTime? PrevPaidUtc { get; set; }
}
