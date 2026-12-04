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

    /// <summary>The address the invoice would be emailed to when an AI assistant set it on the client, else null (the user typed it, or there is none).</summary>
    public static string? AssistantAddress(Invoice inv, Workspace d)
    {
        var c = ClientOf(inv, d);
        if (c == null || c.EmailSetBy != McpLimits.Assistant) return null;
        var to = EmailFor(inv, d);
        return to.Length > 0 && string.Equals(to, (c.Email ?? "").Trim(), StringComparison.OrdinalIgnoreCase) ? to : null;
    }

    internal static Client? ClientOf(Invoice inv, Workspace d)
    {
        var cid = inv.ClientId;
        if (string.IsNullOrEmpty(cid) && !string.IsNullOrEmpty(inv.ProjectId)) cid = d.Projects.FirstOrDefault(p => p.Id == inv.ProjectId)?.ClientId ?? "";
        return string.IsNullOrEmpty(cid) ? null : d.Clients.FirstOrDefault(x => x.Id == cid);
    }

    /// <summary>The user typed the client's email in Tempo: change it and drop the "set by an assistant" mark when it really changed.</summary>
    public static void SetEmailByUser(Client c, string email)
    {
        if (!string.Equals(c.Email, email, StringComparison.Ordinal)) { c.Email = email; c.EmailSetBy = ""; }
    }

    /// <summary>The user accepted the address: it no longer needs asking about.</summary>
    public static void ConfirmAssistantAddress(Invoice inv, Workspace d)
    {
        if (ClientOf(inv, d) is { } c) c.EmailSetBy = "";
    }
}
