namespace Tempo;

public enum DueLevel { Later, Soon, Overdue }

/// <summary>Project deadlines and milestones. UI-free; all dates are local calendar dates (never converted to UTC).</summary>
public static class Schedule
{
    /// <summary>Open milestones that carry a date, soonest first (list order breaks ties).</summary>
    static IEnumerable<Milestone> OpenDated(Project p) =>
        (p.Milestones ?? new()).Where(m => !m.Done && m.DueDate != null).OrderBy(m => m.DueDate!.Value.Date);

    /// <summary>The earliest of the project's due date and its open milestones' dates, or null.</summary>
    public static DateTime? NextDeadline(Project p)
    {
        DateTime? best = p.DueDate?.Date;
        var m = OpenDated(p).FirstOrDefault();
        if (m != null && (best == null || m.DueDate!.Value.Date < best)) best = m.DueDate!.Value.Date;
        return best;
    }

    /// <summary>Open milestones in the order to show them: dated ones soonest first, then undated ones in list order.</summary>
    public static List<Milestone> Open(Project p)
    {
        var all = (p.Milestones ?? new()).Where(m => !m.Done).ToList();
        return all.Where(m => m.DueDate != null).OrderBy(m => m.DueDate!.Value.Date).Concat(all.Where(m => m.DueDate == null)).ToList();
    }

    /// <summary>The open milestone to show as "next": the earliest dated one, else the first open one.</summary>
    public static Milestone? NextMilestone(Project p) => Open(p).FirstOrDefault();

    /// <summary>The milestone that sets NextDeadline, or null when the project's own due date is the same or earlier.</summary>
    public static Milestone? DeadlineMilestone(Project p)
    {
        var m = OpenDated(p).FirstOrDefault();
        if (m == null) return null;
        return p.DueDate == null || m.DueDate!.Value.Date < p.DueDate.Value.Date ? m : null;
    }

    public static (int Done, int Total) Progress(Project p)
    {
        var ms = p.Milestones ?? new();
        return (ms.Count(m => m.Done), ms.Count);
    }

    /// <summary>Active projects with a deadline: overdue first, then soonest, then by name.</summary>
    public static List<Project> DueSoon(IEnumerable<Project> projects, DateTime todayLocal, int take) =>
        projects.Where(p => !p.Archived && NextDeadline(p) != null)
                .OrderBy(p => NextDeadline(p)!.Value)
                .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(Math.Max(0, take)).ToList();

    public static DueLevel Level(DateTime dueLocalDate, DateTime todayLocal)
    {
        int days = (dueLocalDate.Date - todayLocal.Date).Days;
        return days < 0 ? DueLevel.Overdue : days <= 3 ? DueLevel.Soon : DueLevel.Later;
    }

    public static string DueText(DateTime dueLocalDate, DateTime todayLocal)
    {
        int days = (dueLocalDate.Date - todayLocal.Date).Days;
        if (days < 0) return Loc.N(-days, "Overdue by {0} day", "Overdue by {0} days");
        if (days == 0) return Loc.T("Due today");
        if (days == 1) return Loc.T("Due tomorrow");
        return Loc.F("Due in {0} days", days);
    }

    /// <summary>Theme brush keys (foreground, soft background) for a due pill.</summary>
    public static (string Fg, string Bg) Brushes(DueLevel l) => l switch
    {
        DueLevel.Overdue => ("DangerBrush", "DangerSoftBrush"),
        DueLevel.Soon => ("WarnBrush", "WarnSoftBrush"),
        _ => ("MutedBrush", "FieldBrush"),
    };

    public static void SetDone(Milestone m, bool done, DateTime nowUtc)
    {
        m.Done = done;
        m.DoneUtc = done ? nowUtc : null;
    }
}

/// <summary>Client-card helpers (UI-free).</summary>
public static class ClientTools
{
    /// <summary>The project to bill from a client's card: most unbilled, else the most recently tracked, else the first.</summary>
    public static Project? InvoiceTarget(Client c)
    {
        var d = State.Data;
        var projects = d.Projects.Where(p => p.ClientId == c.Id).ToList();
        if (projects.Count == 0) return null;
        var best = projects.Select(p => (P: p, Amt: State.UnbilledFor(p.Id))).Where(x => x.Amt > 0).OrderByDescending(x => x.Amt).Select(x => x.P).FirstOrDefault();
        if (best != null) return best;
        return projects.Select(p => (P: p, Last: d.Sessions.Where(s => s.ProjectId == p.Id).Select(s => (DateTime?)s.StartedAtUtc).Max()))
                       .OrderByDescending(x => x.Last ?? DateTime.MinValue).Select(x => x.P).First();
    }

    /// <summary>Archives or restores a client. Its projects are never touched.</summary>
    public static void SetArchived(Client c, bool archived) => c.Archived = archived;
}
