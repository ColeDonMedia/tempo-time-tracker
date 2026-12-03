namespace Tempo;

/// <summary>
/// Payments taken off an invoice during one visit to the Record payment dialog, newest last. Each goes to the trash (TrashBin.RemovePayments);
/// this keeps the order so Undo can put the latest back from inside the dialog, and anything still pending can be offered as one Undo toast once the dialog closes.
/// </summary>
public class PaymentRemovals
{
    readonly List<TrashItem> pending = new();

    public int Count => pending.Count;
    public bool CanUndo => pending.Count > 0;

    public TrashItem Remove(Invoice inv, Payment p)
    {
        var t = TrashBin.RemovePayments(inv, new[] { p });
        pending.Add(t);
        return t;
    }

    /// <summary>Puts the latest removal back. False (and the item dropped from this list) when it can't be restored, e.g. the invoice is gone.</summary>
    public bool UndoLast()
    {
        if (pending.Count == 0) return false;
        var t = pending[^1]; pending.RemoveAt(pending.Count - 1);
        return TrashBin.Restore(t);
    }

    /// <summary>Puts every pending removal back, newest first, so the invoice returns to the status it had. Returns how many came back.</summary>
    public int UndoAll()
    {
        int n = 0;
        while (pending.Count > 0) if (UndoLast()) n++;
        return n;
    }
}
