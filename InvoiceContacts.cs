namespace Tempo;

/// <summary>Which email address an invoice uses, and keeping unpaid invoices in step with the client.</summary>
public static class InvoiceContacts
{
    /// <summary>The invoice's own address wins; otherwise the client's (by id, else through the project).</summary>
    public static string EmailFor(Invoice inv, Workspace d)
    {
        if (!string.IsNullOrWhiteSpace(inv.ClientEmail)) return inv.ClientEmail.Trim();
        var cid = inv.ClientId;
        if (string.IsNullOrEmpty(cid) && !string.IsNullOrEmpty(inv.ProjectId)) cid = d.Projects.FirstOrDefault(p => p.Id == inv.ProjectId)?.ClientId ?? "";
        var c = string.IsNullOrEmpty(cid) ? null : d.Clients.FirstOrDefault(x => x.Id == cid);
        return c?.Email?.Trim() ?? "";
    }

    /// <summary>A client's email changed: copy it to that client's unpaid issued invoices. Returns how many changed.</summary>
    public static int Propagate(Workspace d, string clientId, string email)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(clientId)) return 0;
        email = email.Trim(); int n = 0;
        foreach (var i in d.Invoices)
        {
            var cid = !string.IsNullOrEmpty(i.ClientId) ? i.ClientId : d.Projects.FirstOrDefault(p => p.Id == i.ProjectId)?.ClientId ?? "";
            if (cid != clientId || i.Kind != "Invoice" || i.Status != "Issued" || i.Balance <= 0 || i.ClientEmail == email) continue;
            i.ClientEmail = email; n++;
        }
        return n;
    }
}
