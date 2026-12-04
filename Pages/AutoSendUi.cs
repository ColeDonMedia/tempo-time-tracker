using System.Windows;
using System.Windows.Controls;

namespace Tempo;

/// <summary>Settings block and shared status text for the optional automatic payment reminder emails.</summary>
internal static class AutoSendUi
{
    public static string When(DateTime utc)
    {
        var l = State.ToLocal(utc);
        return Fmt.Date(l) + " " + Fmt.Time(l);
    }

    public static string GateText(SkipReason g) => g switch
    {
        SkipReason.None => Loc.T("Ready"),
        SkipReason.Off => Loc.T("Automatic sending is off"),
        SkipReason.WrongDevice => Loc.T("Another computer is the sender"),
        SkipReason.BadConfig => Loc.T("Finish the mail server settings"),
        SkipReason.NotApproved => Loc.T("Waiting for your approval"),
        SkipReason.Backoff => Loc.T("Waiting to retry after an error"),
        SkipReason.NotWorkday or SkipReason.OutsideHours => Loc.T("Waiting for the send window"),
        SkipReason.DailyCap => Loc.T("Daily limit reached"),
        SkipReason.PaymentsStale => Loc.T("Waiting for a recent payment check"),
        _ => Loc.T("Ready"),
    };

    /// <summary>The "Automatic reminders" status lines: state, last sent, next send, last error.</summary>
    public static StackPanel StatusLines(AutoStatus st)
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text(Loc.F("Status: {0}", GateText(st.Enabled ? st.Gate : SkipReason.Off)), 13, "TextBrush", wrap: true));
        sp.Children.Add(Ui.Text(Loc.F("Last sent: {0}", st.LastSentUtc is DateTime l ? When(l) : Loc.T("never")), 12, "MutedBrush", wrap: true));
        sp.Children.Add(Ui.Text(Loc.F("Next send: {0}", st.NextUtc is DateTime n ? When(n) : Loc.T("nothing queued")), 12, "MutedBrush", wrap: true));
        if (st.LastError.Length > 0) sp.Children.Add(Ui.Text(Loc.F("Last error: {0}", st.LastError), 12, "DangerBrush", wrap: true));
        return sp;
    }

    public static void Build(StackPanel bd, AppSettings s)
    {
        var eng = AutoSendHost.Engine; var local = AutoSendHost.Local;
        bd.Children.Add(Ui.Text("Automatic reminder emails", 14, "TextBrush", FontWeights.SemiBold).WithMargin(0, 6, 0, 4));
        bd.Children.Add(Ui.Text("Off by default. When on, Tempo emails the reminder and the invoice PDF to your client by itself, from your own mail account, while Tempo is open. Nothing is sent while Tempo is closed.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 8));
        var on = Ui.Check("Send payment reminders automatically from this computer", s.AutoSendReminders);
        bd.Children.Add(on.WithMargin(0, 0, 0, 6));
        var sender = Ui.Text("", 12, "MutedBrush", wrap: true);
        bd.Children.Add(sender.WithMargin(0, 0, 0, 10));

        var host = Ui.Input(s.SmtpHost, "smtp.example.com");
        var port = Ui.Input(s.SmtpPort.ToString(), "587");
        var user = Ui.Input(s.SmtpUser, "name@example.com");
        var (pwBox, pwd) = IntegrationsUi.Secret("PASSWORD");
        var pwState = Ui.Text("", 12, "FaintBrush", wrap: true);
        var from = Ui.Input(s.SmtpFromAddress, "name@example.com");
        var fromName = Ui.Input(s.SmtpFromName, "Your studio");
        var fromH = Ui.Input(s.AutoSendFromHour.ToString(), "8");
        var toH = Ui.Input(s.AutoSendToHour.ToString(), "18");
        var cap = Ui.Input(s.AutoSendDailyCap.ToString(), "10");
        var weekdays = Ui.Check("Only on weekdays", s.AutoSendWeekdaysOnly);
        var dyn = new StackPanel();

        void ResetApproval() { if (s.AutoSendApprovedUtc != null) { s.AutoSendApprovedUtc = null; State.Save(); } }
        void Refresh()
        {
            var role = eng.Sender();
            sender.Text = s.AutoSendReminders
                ? (role == SenderState.Mine ? Loc.T("This computer is the sender. Other computers never send automatically.")
                    : role == SenderState.Other ? Loc.T("Another computer is set as the sender. Switch this on here to make this computer the sender instead.")
                    : Loc.T("No computer is the sender yet. Switch this off and on again to make this computer the sender."))
                : Loc.T("Switch this on to make this computer the only sender.");
            pwState.Text = SmtpSecret.Has(State.Dir, s.SmtpHost, s.SmtpUser)
                ? Loc.T("A password is saved on this computer (encrypted). Type a new one to replace it.")
                : SecretStore.Has(State.Dir, AutoReminders.PasswordKey) ? Loc.T("A password is saved, but for a different server or user name. Type it again for these settings.")
                : Loc.T("No password saved. Leave this empty if your server needs none.");
            dyn.Children.Clear();
            if (local.AuthFailedUtc is DateTime af)
                dyn.Children.Add(Ui.Text(Loc.F("Automatic sending was switched off on {0}: the mail server refused the login or the settings. Check them, then switch it on again.", When(af)), 12, "DangerBrush", wrap: true).WithMargin(0, 0, 0, 8));
            if (s.AutoSendApprovedUtc == null)
            {
                var pv = eng.Preview();
                dyn.Children.Add(Ui.Text("Approval needed: nothing is sent until you approve the first email.", 12, "TextBrush", FontWeights.SemiBold, wrap: true).WithMargin(0, 0, 0, 4));
                if (pv == null) dyn.Children.Add(Ui.Text("No reminder is due right now. The first one is shown here when it is.", 12, "MutedBrush", wrap: true).WithMargin(0, 0, 0, 8));
                else
                {
                    var body = pv.Body.Length > 600 ? pv.Body[..600] + "…" : pv.Body;
                    var card = new StackPanel();
                    card.Children.Add(Ui.Text(Loc.F("To: {0}", pv.To.Address), 12, "TextBrush", wrap: true));
                    card.Children.Add(Ui.Text(Loc.F("Subject: {0}", pv.Subject), 12, "TextBrush", wrap: true).WithMargin(0, 2, 0, 6));
                    card.Children.Add(Ui.Text(body, 12, "MutedBrush", wrap: true));
                    dyn.Children.Add(Ui.Card(card, 12).WithMargin(0, 0, 0, 8));
                }
                var approve = Ui.Btn("Approve automatic sending", () =>
                {
                    if (eng.Approve()) State.Toast("Automatic sending approved"); else State.Toast("Nothing is due right now, so there is nothing to approve.", true);
                    Refresh();
                }, "PrimaryButton", null, pv == null ? "Nothing is due yet, so there is nothing to approve. The first reminder is shown here when it is." : null);
                approve.IsEnabled = pv != null;   // only a real queued reminder, shown above, can be approved
                dyn.Children.Add(approve.HorizontalLeft().WithMargin(0, 0, 0, 10));
            }
            else dyn.Children.Add(Ui.Text(Loc.F("Approved on {0}.", When(s.AutoSendApprovedUtc.Value)), 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 8));
            dyn.Children.Add(StatusLines(eng.Status()).WithMargin(0, 0, 0, 4));
        }

        bool quiet = false;
        on.Checked += (_, _) =>
        {
            if (quiet) return;
            if (string.IsNullOrEmpty(s.DeviceId)) s.DeviceId = Guid.NewGuid().ToString("N")[..12];
            // taking the role from another computer is deliberate: say so first
            if (eng.Sender() == SenderState.Other && !Dialogs.Confirm("Make this computer the sender?", Loc.T("Another computer is the sender now. If you continue, it stops sending and this computer sends the reminders instead."), "Make this the sender"))
            { quiet = true; on.IsChecked = false; quiet = false; return; }
            s.AutoSendReminders = true; local.AuthFailedUtc = null;
            eng.ClaimSender();
            try { local.Save(State.Dir); } catch { }
            State.Save(); Refresh();
        };
        on.Unchecked += (_, _) => { if (quiet) return; s.AutoSendReminders = false; State.Save(); Refresh(); };

        void Text(TextBox box, Func<string> get, Action<string> set, bool resetsApproval = false)
            => box.LostFocus += (_, _) =>
            {
                var v = new string(box.Text.Where(c => !char.IsControl(c)).ToArray()).Trim(); box.Text = v;
                if (v == get()) return;
                set(v); if (resetsApproval) ResetApproval(); State.Save(); Refresh();
            };
        void Int(TextBox box, int lo, int hi, Func<int> get, Action<int> set, bool resetsApproval = false)
            => box.LostFocus += (_, _) =>
            {
                if (int.TryParse(box.Text.Trim(), out var n) && n >= lo && n <= hi) { if (n != get()) { set(n); if (resetsApproval) ResetApproval(); State.Save(); Refresh(); } }
                else box.Text = get().ToString();
            };
        Text(host, () => s.SmtpHost, v => s.SmtpHost = v, true);
        Int(port, 1, 65535, () => s.SmtpPort, n => s.SmtpPort = n, true);
        Text(user, () => s.SmtpUser, v => s.SmtpUser = v, true);
        Text(from, () => s.SmtpFromAddress, v => s.SmtpFromAddress = v, true);
        Text(fromName, () => s.SmtpFromName, v => s.SmtpFromName = v);
        Int(fromH, 0, 23, () => s.AutoSendFromHour, n => s.AutoSendFromHour = n);
        Int(toH, 1, 24, () => s.AutoSendToHour, n => s.AutoSendToHour = n);
        Int(cap, 0, 200, () => s.AutoSendDailyCap, n => s.AutoSendDailyCap = n);
        weekdays.Checked += (_, _) => { s.AutoSendWeekdaysOnly = true; State.Save(); Refresh(); };
        weekdays.Unchecked += (_, _) => { s.AutoSendWeekdaysOnly = false; State.Save(); Refresh(); };
        pwd.LostFocus += (_, _) =>
        {
            if (pwd.Password.Length == 0) return;
            try { SmtpSecret.Save(State.Dir, s.SmtpHost, s.SmtpUser, pwd.Password); ResetApproval(); } catch { State.Toast("Could not save the password.", true); }
            pwd.Clear(); Refresh();
        };

        bd.Children.Add(Pair(Ui.Field("SMTP SERVER", host), Ui.Field("PORT", port)));
        bd.Children.Add(Ui.Text("Encrypted with STARTTLS, always. Tempo never sends a password without encryption.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 10));
        bd.Children.Add(Pair(Ui.Field("USER NAME", user), Ui.Field("PASSWORD", pwBox, 4)));
        bd.Children.Add(pwState.WithMargin(0, 0, 0, 4));
        bd.Children.Add(Ui.Btn("Remove saved password", () => { try { SmtpSecret.Save(State.Dir, s.SmtpHost, s.SmtpUser, null); } catch { } Refresh(); }).HorizontalLeft().WithMargin(0, 0, 0, 12));
        bd.Children.Add(Pair(Ui.Field("FROM ADDRESS", from), Ui.Field("FROM NAME", fromName)));
        bd.Children.Add(Pair(Ui.Field("SEND FROM (HOUR, 0-23)", fromH), Ui.Field("SEND UNTIL (HOUR, 1-24)", toH)));
        bd.Children.Add(Pair(Ui.Field("MAXIMUM PER DAY", cap), new Border()));
        bd.Children.Add(weekdays.WithMargin(0, 0, 0, 8));
        bd.Children.Add(Ui.Text("Gmail and Microsoft 365 need an app password (created in your account's security settings), not your normal password. The password is stored encrypted on this computer only, never in your data file or the synced folder.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 10));

        Button? test = null;
        test = Ui.Btn("Send test email", () =>
        {
            test!.IsEnabled = false;
            _ = SendTest(test);
        });
        bd.Children.Add(test.HorizontalLeft().WithMargin(0, 0, 0, 4));
        bd.Children.Add(Ui.Text("Sends one short message to your own from-address, nobody else.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 12));
        bd.Children.Add(dyn.WithMargin(0, 0, 0, 14));
        Refresh();

        async Task SendTest(Button b)
        {
            try
            {
                var r = await AutoSendHost.SendTestAsync();
                if (r.Outcome == SendOutcome.Accepted) State.Toast(Loc.F("Test email sent to {0}", s.SmtpFromAddress));
                else State.Toast(Loc.F("Test email failed: {0}", string.IsNullOrEmpty(r.Detail) ? r.Outcome.ToString() : Loc.T(r.Detail)), true);
            }
            finally { b.IsEnabled = true; Refresh(); }
        }
    }

    static Grid Pair(FrameworkElement a, FrameworkElement b)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(b, 2); g.Children.Add(a); g.Children.Add(b);
        return g;
    }
}
