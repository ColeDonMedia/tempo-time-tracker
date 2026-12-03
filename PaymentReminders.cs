namespace Tempo;

public enum ReminderKind { Upcoming, DueToday, Overdue }

/// <summary>A payment reminder that is due now. <see cref="Days"/> is days until the due date (Upcoming) or days past it (Overdue).</summary>
public sealed record ReminderDue(ReminderKind Kind, int Days);
public sealed record ReminderNote(Invoice Invoice, ReminderDue Due);

/// <summary>
/// Automatic payment reminders, free of UI so they can be tested. Tempo nudges you (it never emails on its own): the schedule says
/// when an invoice is due a nudge; the nudge opens the ready reminder email. All dates are the user's local dates.
/// </summary>
public static class PaymentReminders
{
    public static bool Applies(Invoice inv) => inv.Kind == "Invoice" && inv.Status == "Issued" && inv.Balance > 0;

    static DateTime LocalDate(DateTime utc, TimeZoneInfo tz) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz).Date;

    /// <summary>The reminder that is due right now for this invoice, or null. It stays due until the reminder email is composed or the step is snoozed; a notice alone never consumes it.</summary>
    public static ReminderDue? Due(Invoice inv, AppSettings s, DateTime nowUtc, TimeZoneInfo tz, ReminderLocal? local = null)
    {
        if (!s.PaymentReminders || s.ReminderMax <= 0 || !Applies(inv, s) || inv.RemindersSent >= s.ReminderMax) return null;
        var today = LocalDate(nowUtc, tz);
        var due = LocalDate(inv.DueUtc, tz);
        DateTime? touch = null;   // the last time an email was composed or the step was snoozed, as a local date
        if (inv.LastReminderUtc is DateTime a) touch = LocalDate(a, tz);
        if (local?.SnoozedUtc(inv.Id) is DateTime z && (touch == null || LocalDate(z, tz) > touch)) touch = LocalDate(z, tz);
        DateTime? sent = inv.SentUtc is DateTime su ? LocalDate(su, tz) : null;
        if (sent != null && inv.RemindersSent == 0 && today < sent.Value.AddDays(1)) return null;   // never on the day it was sent
        int off = (today - due).Days;

        if (off < 0)
        {
            int before = Math.Clamp(s.ReminderDaysBefore, 0, 365);
            if (before > 0 && -off <= before && (touch == null || touch < due.AddDays(-before)) && (sent == null || sent < due.AddDays(-before))) return new ReminderDue(ReminderKind.Upcoming, -off);
            return null;
        }
        if (off == 0) return s.ReminderOnDueDate && (touch == null || touch < due) ? new ReminderDue(ReminderKind.DueToday, 0) : null;

        int every = Math.Clamp(s.ReminderEveryDaysOverdue, 0, 365);
        if (every == 0) return null;
        var from = touch is DateTime t && t >= due ? t : due;   // the cadence counts from the last nudge or email, so a manual reminder resets it
        return today >= from.AddDays(every) ? new ReminderDue(ReminderKind.Overdue, off) : null;
    }

    /// <summary>The local date of the next reminder (today when one is due now), or null when none is coming.</summary>
    public static DateTime? NextDate(Invoice inv, AppSettings s, DateTime nowUtc, TimeZoneInfo tz, ReminderLocal? local = null)
    {
        if (!s.PaymentReminders || !Applies(inv, s)) return null;
        var today = LocalDate(nowUtc, tz);
        if (Due(inv, s, nowUtc, tz, local) != null) return today;
        for (int d = 1; d <= 400; d++)
        {
            var day = today.AddDays(d);
            if (Due(inv, s, TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.AddHours(12), DateTimeKind.Unspecified), tz), tz, local) != null) return day;
        }
        return null;
    }

    /// <summary>
    /// The same schedule as days from the due date (negative = before), for the reminders Tempo asks Square to send itself.
    /// Square accepts a limited range, so it stays inside -30..60 days and at most 5 reminders.
    /// </summary>
    public static List<int> Schedule(AppSettings s)
    {
        var list = new List<int>();
        if (!s.PaymentReminders || s.ReminderMax <= 0) return list;
        int before = Math.Clamp(s.ReminderDaysBefore, 0, 365), every = Math.Clamp(s.ReminderEveryDaysOverdue, 0, 365);
        if (before > 0) list.Add(-before);
        if (s.ReminderOnDueDate) list.Add(0);
        if (every > 0) for (int k = 1; k <= 400 && list.Count < s.ReminderMax; k++) list.Add(every * k);
        return list.Take(s.ReminderMax).Where(d => d is >= -30 and <= 60).Take(5).ToList();
    }

    /// <summary>Every unpaid invoice that has a reminder due right now.</summary>
    public static List<ReminderNote> Pending(IEnumerable<Invoice> invoices, AppSettings s, DateTime nowUtc, TimeZoneInfo tz, ReminderLocal? local = null)
    {
        var list = new List<ReminderNote>();
        foreach (var inv in invoices) if (Due(inv, s, nowUtc, tz, local) is ReminderDue d) list.Add(new ReminderNote(inv, d));
        return list;
    }

    /// <summary>The notification text for one invoice, in the app language. Says so when there is no email address to send to.</summary>
    public static string Message(ReminderNote n)
    {
        var inv = n.Invoice;
        var text = n.Due.Kind switch
        {
            ReminderKind.Upcoming => Loc.N(n.Due.Days, "{1} for {2} is due in {0} day", "{1} for {2} is due in {0} days", inv.Number, inv.ClientName),
            ReminderKind.DueToday => Loc.F("{0} for {1} is due today", inv.Number, inv.ClientName),
            _ => Loc.N(n.Due.Days, "{1} for {2} is {0} day overdue", "{1} for {2} is {0} days overdue", inv.Number, inv.ClientName),
        };
        return string.IsNullOrWhiteSpace(InvoiceContacts.EmailFor(inv, State.Data)) ? Loc.F("{0}. Add the client's email address to send a reminder.", text) : text;
    }

    /// <summary>One line for several invoices at once.</summary>
    public static string Summary(int count) => Loc.N(count, "{0} invoice needs a payment reminder", "{0} invoices need a payment reminder");


    /// <summary>Reminders only start once a person sent the invoice (SentUtc), a reminder already went out, or it was published with Square (a Square draft does not count).</summary>
    public static bool Sent(Invoice inv) => inv.SentUtc != null || inv.RemindersSent > 0 || SquarePublished(inv);

    /// <summary>The invoice is in Square and was published there. A Square draft has not reached the client, so it is neither sent nor covered by Square's reminders.</summary>
    static bool SquarePublished(Invoice inv) => inv.SquareInvoiceId != "" && inv.SquareStatus != "DRAFT";

    /// <summary>Whether Tempo's own reminders cover this invoice: unpaid, sent, and not left to Square when Square sends its own.</summary>
    public static bool Applies(Invoice inv, AppSettings s) =>
        Applies(inv) && Sent(inv) && !(s.SquareReminders && SquarePublished(inv));

    /// <summary>Of the reminders that are due, the ones worth a popup now: at most one notice per invoice per local day on this device.</summary>
    public static List<ReminderNote> Notices(IEnumerable<ReminderNote> due, ReminderLocal local, DateTime nowUtc, TimeZoneInfo tz) =>
        due.Where(n => local.NoticeAllowed(n.Invoice.Id, nowUtc, tz)).ToList();

    /// <summary>
    /// When the first reminder check may run after startup: once the first sync and the Stripe/Square check are done (a wait only counts when that
    /// feature is set up), but never before a few seconds, and always after 90 seconds so a stuck sync cannot hold reminders back forever.
    /// </summary>
    public static bool ReadyToCheck(bool syncConfigured, bool syncDone, bool paymentsConfigured, bool paymentsDone, TimeSpan sinceStart)
    {
        if (sinceStart >= TimeSpan.FromSeconds(90)) return true;
        if (sinceStart < TimeSpan.FromSeconds(10)) return false;
        return (!syncConfigured || syncDone) && (!paymentsConfigured || paymentsDone);
    }
}
