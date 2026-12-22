namespace Tempo;

/// <summary>Placeholder records for tests and screenshots (`Tempo.exe --demo` with TEMPO_DATA_DIR set), generated at run time. Only labels like "Client A": no names that could belong to anyone. Compiled only into Debug builds.</summary>
public static class TestData
{
    public static void Seed()
    {
#if DEBUG
        SeedSample();
#endif
    }

#if DEBUG
    static void SeedSample()
    {
        var d = State.Data;
        if (d.Projects.Count > 0) return;
        var rnd = new Random(7);
        d.Billing = new BillingProfile { Name = "Test Studio", Email = "studio@example.com", Address = "Address line 1\nAddress line 2", PaymentInstructions = "Test payment instructions. Ref: invoice number", Note = "Thank you for your business." };
        d.Projects.AddRange(new[]
        {
            new Project { Id = "p1", Name = "Project 1", Client = "Client A", HourlyRate = 95, Color = "blue", ClientEmail = "client-a@example.com", BudgetType = "Hours", BudgetValue = 10 },
            new Project { Id = "p2", Name = "Project 2", Client = "Client B", HourlyRate = 82.5m, Color = "mint", BudgetType = "Fixed", BudgetValue = 4500 },
            new Project { Id = "p3", Name = "Project 3", Client = "Client C", HourlyRate = 70, Color = "teal", BudgetType = "Amount", BudgetValue = 900 },
            new Project { Id = "p4", Name = "Project 4", Client = "Client D", HourlyRate = 110, Color = "violet" },
        });
        string[] tasks = { "Task 1", "Client call", "Task 3", "Task 4", "Task 5", "Task 6", "Task 7", "Task 8" };
        var today = State.TodayLocal;
        for (int day = 0; day < 16; day++)
        {
            if (today.AddDays(-day).DayOfWeek is DayOfWeek.Sunday) continue;
            int n = rnd.Next(1, 4);
            var t = today.AddDays(-day).AddHours(9 + rnd.Next(0, 2));
            for (int i = 0; i < n; i++)
            {
                var p = d.Projects[rnd.Next(d.Projects.Count)];
                long ms = (long)(rnd.Next(25, 150) * 60_000);
                var start = State.ToUtc(t);
                if (start > DateTime.UtcNow.AddMinutes(-ms / 60000 - 5)) { t = t.AddHours(1); continue; }
                d.Sessions.Add(new Session { ProjectId = p.Id, Task = tasks[rnd.Next(tasks.Length)], StartedAtUtc = start, EndedAtUtc = start.AddMilliseconds(ms), DurationMilliseconds = ms, HourlyRate = p.HourlyRate });
                t = t.AddMinutes(ms / 60000 + 20 + rnd.Next(0, 40));
            }
        }
        // one paid + one outstanding historic invoice
        foreach (var (num, pid, status, daysAgo) in new[] { ("INV-2026-001", "p1", "Paid", 38), ("INV-2026-002", "p3", "Issued", 21) })
        {
            var p = d.Projects.First(x => x.Id == pid);
            var inv = new Invoice
            {
                Number = num, ProjectId = p.Id, ProjectName = p.Name, ClientName = p.Client, Status = status, IssuedUtc = DateTime.UtcNow.AddDays(-daysAgo), DueUtc = DateTime.UtcNow.AddDays(-daysAgo + 14),
                PeriodFrom = DateTime.Today.AddDays(-daysAgo - 30), PeriodTo = DateTime.Today.AddDays(-daysAgo), TimeZoneId = State.Tz.Id, Currency = d.Settings.CurrencyCode,
                Lines = { new InvoiceLine { Description = "Work", Hours = 14.5m, Rate = p.HourlyRate, Amount = Math.Round(14.5m * p.HourlyRate, 2) } },
                StudioName = d.Billing.Name, StudioEmail = d.Billing.Email, Note = d.Billing.Note, PaidUtc = status == "Paid" ? DateTime.UtcNow.AddDays(-daysAgo + 9) : null
            };
            InvoiceService.ApplyTotals(inv);
            d.Invoices.Add(inv);
        }
        // deadlines and milestones (relative to today, so the screenshots always show a mix of overdue, soon and later)
        d.Projects[0].DueDate = today.AddDays(2); d.Projects[0].Notes = "Test notes for this project.";
        d.Projects[0].Milestones.AddRange(new[]
        {
            new Milestone { Title = "Milestone 1", DueDate = today.AddDays(-5), Done = true, DoneUtc = DateTime.UtcNow.AddDays(-5) },
            new Milestone { Title = "Milestone 2", DueDate = today.AddDays(-1) },
            new Milestone { Title = "Milestone 3", DueDate = today.AddDays(2) },
        });
        d.Projects[1].DueDate = today.AddDays(24);
        d.Projects[1].Milestones.AddRange(new[]
        {
            new Milestone { Title = "Milestone 1", DueDate = today.AddDays(-9), Done = true, DoneUtc = DateTime.UtcNow.AddDays(-9) },
            new Milestone { Title = "Milestone 2", DueDate = today.AddDays(6) },
            new Milestone { Title = "Milestone 3", DueDate = today.AddDays(24) },
        });
        d.Projects[2].DueDate = today.AddDays(12);
        d.Projects[3].Milestones.Add(new Milestone { Title = "Milestone 1", DueDate = today.AddDays(1) });
        d.Expenses.Add(new Expense { ProjectId = "p1", Date = today.AddDays(-4), Description = "Expense 1", Amount = 49m });
        d.Expenses.Add(new Expense { ProjectId = "p4", Date = today.AddDays(-2), Description = "Expense 2", Amount = 86.50m });
        // today: one overlap and a gap, so the Day view has something to show
        Session Today(string pid, string task, double fromH, double toH, decimal rate) => new()
        {
            ProjectId = pid, Task = task, StartedAtUtc = State.ToUtc(today.AddHours(fromH)), EndedAtUtc = State.ToUtc(today.AddHours(toH)),
            DurationMilliseconds = (long)((toH - fromH) * 3_600_000), HourlyRate = rate, Source = "manual",
        };
        d.Sessions.Add(Today("p2", "Client call", 10.25, 11, 95));
        d.Sessions.Add(Today("p1", "Task 9", 13, 14.5, 120));
        foreach (var s in d.Sessions.Where(x => x.Task == "Client call")) s.Billable = false;
        d.Invoices[1].Payments.Add(new Payment { DateUtc = DateTime.UtcNow.AddDays(-10), Amount = 300m, Note = "Deposit" });
        d.Invoices[1].PayLink = "https://pay.example.com/invoice/INV-2026-002";
        d.Invoices[1].SentUtc = DateTime.UtcNow.AddDays(-20);   // sent, a week past due: the Reminders due card shows it
        d.Settings.PaymentReminders = true;
        var soon = new Invoice
        {
            Number = "INV-2026-003", ProjectId = "p2", ProjectName = d.Projects.First(x => x.Id == "p2").Name, ClientName = d.Projects.First(x => x.Id == "p2").Client, Status = "Issued",
            IssuedUtc = DateTime.UtcNow.AddDays(-12), DueUtc = DateTime.UtcNow.AddDays(2), SentUtc = DateTime.UtcNow.AddDays(-11), TimeZoneId = State.Tz.Id, Currency = d.Settings.CurrencyCode,
            Lines = { new InvoiceLine { Description = "Work, milestone 2", Hours = 10m, Rate = 95m, Amount = 950m } },
            StudioName = d.Billing.Name, StudioEmail = d.Billing.Email, Note = d.Billing.Note,
        };
        InvoiceService.ApplyTotals(soon);
        d.Invoices.Add(soon);
        d.Settings.VenmoUsername = "test-user";   // shows the Use Venmo button and the Venmo fields in Settings
        d.Invoices.Add(new Invoice
        {
            Kind = "Quote", Number = "QUO-2026-001", ProjectId = "p4", ProjectName = "Project 4", ClientName = "Client D", Status = "Sent", IssuedUtc = DateTime.UtcNow.AddDays(-3), DueUtc = DateTime.UtcNow.AddDays(27),
            TimeZoneId = State.Tz.Id, Currency = "USD", StudioName = d.Billing.Name, StudioEmail = d.Billing.Email,
            Lines = { new InvoiceLine { Description = "Flat fee item", Hours = 1, Rate = 2400, Amount = 2400, Kind = "Custom" } }
        });
        InvoiceService.ApplyTotals(d.Invoices[^1]);
        d.Recurring.Add(new RecurringInvoice { Name = "Monthly retainer", ProjectId = "p2", Frequency = "Monthly", NextRun = today.AddDays(12), Lines = { new InvoiceLine { Description = "Monthly item", Hours = 1, Rate = 450, Amount = 450, Kind = "Custom" } } });
        State.Normalize();
        d.InvoiceCounter = 4;
        d.InvoiceNumber = State.NextInvoiceNumber();
        State.Save();
    }
#endif
}
