using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Tempo;

public class SettingsPage : PageBase
{
    public override bool RebuildOnChange => false;   // fields save themselves; rebuilding would steal focus
    TextBlock? zoneClock;

    public override void Build()
    {
        var d = State.Data; var s = d.Settings; var b = d.Billing;
        var root = new StackPanel();
        root.Children.Add(Ui.Header("Settings", "Make Tempo fit how you work, bill and travel."));

        // ---------- Appearance ----------
        var theme = Ui.Combo(new[] { "System", "Light", "Dark" }, s.Theme);
        theme.SelectionChanged += (_, _) => { s.Theme = (string)theme.SelectedItem; State.Save(); App.ApplyTheme(); State.Notify(); };
        var material = Ui.Combo(Backdrop.Supported ? new[] { "Mica", "Acrylic", "Solid" } : new[] { "Solid" }, Backdrop.Supported ? s.Backdrop : "Solid");
        material.SelectionChanged += (_, _) => { s.Backdrop = (string)material.SelectedItem; State.Save(); foreach (Window w in Application.Current.Windows) Backdrop.Apply(w); };
        var a = new StackPanel();
        a.Children.Add(Section("Appearance", "Glass material follows Windows 11. Older Windows falls back to a solid look."));
        var langs = Loc.Available(); if (!langs.Contains(Loc.CurrentLang)) langs.Add(Loc.CurrentLang);   // a language picked with --lang stays selectable
        var lang = Ui.Combo(langs, Loc.CurrentLang);
        lang.SelectionChanged += (_, _) =>
        {
            if (lang.SelectedItem is Loc.Lang l && l.Code != Loc.Current)
            {
                s.Language = l.Code; Loc.Set(l.Code); State.Save();
                MainWindow.Instance.RefreshLanguage();
            }
        };
        a.Children.Add(Pair(Ui.Field("THEME", theme), Ui.Field("WINDOW MATERIAL", material)));
        a.Children.Add(Ui.Field("LANGUAGE", lang, 0));
        root.Children.Add(Block(a));

        // ---------- Time & region ----------
        var zones = TimeZoneInfo.GetSystemTimeZones().ToList();
        var zone = Ui.Combo(zones, zones.FirstOrDefault(z => z.Id == s.TimeZoneId) ?? TimeZoneInfo.Local, "DisplayName");
        zoneClock = Ui.Text("", 12.5, "MutedBrush");
        zone.SelectionChanged += (_, _) =>
        {
            if (zone.SelectedItem is TimeZoneInfo z) { s.TimeZoneId = z.Id; State.Save(); Tick(); State.Toast(Loc.F("Time zone updated. New and existing entries now display in {0}", z.StandardName)); }
        };
        var hour = Ui.Combo(new[] { "12-hour", "24-hour" }, s.Use24Hour ? "24-hour" : "12-hour");
        hour.SelectionChanged += (_, _) => { s.Use24Hour = (string)hour.SelectedItem == "24-hour"; State.Save(); };
        var week = Ui.Combo(new[] { "Monday", "Sunday", "Saturday" }, s.WeekStart);
        week.SelectionChanged += (_, _) => { s.WeekStart = (string)week.SelectedItem; State.Save(); };
        var goal = Ui.Input(Fmt.Dec((decimal)s.WeeklyGoalHours), "30");
        goal.LostFocus += (_, _) => { if (Ui.TryDec(goal.Text, out var g) && g is > 0 and <= 168) { s.WeeklyGoalHours = (double)g; State.Save(); } else goal.Text = Fmt.Dec((decimal)s.WeeklyGoalHours); };
        var t = new StackPanel();
        t.Children.Add(Section("Time & region", "Entries are stored in UTC, so changing zone never corrupts history. Invoices record the zone they were issued in."));
        t.Children.Add(Ui.Field("TIME ZONE", zone, 4));
        t.Children.Add(zoneClock.WithMargin(2, 0, 0, 14));
        t.Children.Add(Pair(Ui.Field("CLOCK", hour), Ui.Field("WEEK STARTS ON", week)));
        var dgoal = Ui.Input(s.DailyGoalHours > 0 ? Fmt.Dec((decimal)s.DailyGoalHours) : "", "Off");
        dgoal.LostFocus += (_, _) =>
        {
            if (dgoal.Text.Trim().Length == 0) { s.DailyGoalHours = 0; State.Save(); return; }
            if (Ui.TryDec(dgoal.Text, out var g) && g is > 0 and <= 24) { s.DailyGoalHours = (double)g; State.Save(); }
            else dgoal.Text = s.DailyGoalHours > 0 ? Fmt.Dec((decimal)s.DailyGoalHours) : "";
        };
        t.Children.Add(Pair(Ui.Field("WEEKLY GOAL (HOURS)", goal, 0), Ui.Field("DAILY GOAL (HOURS)", dgoal, 0)));
        root.Children.Add(Block(t));

        // ---------- Billing defaults ----------
        var cur = Ui.Combo(Fmt.Currencies.ToList(), s.CurrencyCode);
        cur.SelectionChanged += (_, _) => { s.CurrencyCode = (string)cur.SelectedItem; State.Save(); };
        var round = Ui.Combo(new[] { "Exact time", "Up to 6 minutes", "Up to 15 minutes", "Up to 30 minutes" },
            s.RoundingMinutes switch { 6 => "Up to 6 minutes", 15 => "Up to 15 minutes", 30 => "Up to 30 minutes", _ => "Exact time" });
        round.SelectionChanged += (_, _) => { s.RoundingMinutes = (string)round.SelectedItem switch { "Up to 6 minutes" => 6, "Up to 15 minutes" => 15, "Up to 30 minutes" => 30, _ => 0 }; State.Save(); };
        var terms = Ui.Input(s.PaymentTermsDays.ToString(), "14");
        terms.LostFocus += (_, _) => { if (int.TryParse(terms.Text, out var n) && n is >= 0 and <= 365) { s.PaymentTermsDays = n; State.Save(); } else terms.Text = s.PaymentTermsDays.ToString(); };
        var taxL = Ui.Input(s.TaxLabel, "Tax / VAT / GST");
        taxL.LostFocus += (_, _) => { s.TaxLabel = string.IsNullOrWhiteSpace(taxL.Text) ? "Tax" : taxL.Text.Trim(); State.Save(); };
        var taxP = Ui.Input(Fmt.Dec(s.DefaultTaxPercent), "0");
        taxP.LostFocus += (_, _) => { if (Ui.TryDec(taxP.Text, out var n) && n is >= 0 and <= 100) { s.DefaultTaxPercent = n; State.Save(); } else taxP.Text = Fmt.Dec(s.DefaultTaxPercent); };
        var bd = new StackPanel();
        bd.Children.Add(Section("Billing defaults", "Used when you create a new invoice. You can still change them per invoice."));
        bd.Children.Add(Pair(Ui.Field("CURRENCY", cur), Ui.Field("ROUND BILLED TIME", round)));
        bd.Children.Add(Pair(Ui.Field("PAYMENT TERMS (DAYS)", terms), Ui.Field("DEFAULT TAX %", taxP)));
        bd.Children.Add(Ui.Field("TAX LABEL", taxL));
        var tpl = Ui.Combo(new[] { "Classic", "Minimal", "Bold" }, s.InvoiceTemplate);
        tpl.SelectionChanged += (_, _) => { s.InvoiceTemplate = (string)tpl.SelectedItem; State.Save(); };
        var lateP = Ui.Input(Fmt.Dec(s.LateFeePercent), "0");
        lateP.LostFocus += (_, _) => { if (Ui.TryDec(lateP.Text, out var n) && n is >= 0 and <= 100) { s.LateFeePercent = n; State.Save(); } else lateP.Text = Fmt.Dec(s.LateFeePercent); };
        var grace = Ui.Input(s.LateFeeGraceDays.ToString(), "0");
        grace.LostFocus += (_, _) => { if (int.TryParse(grace.Text, out var n) && n is >= 0 and <= 365) { s.LateFeeGraceDays = n; State.Save(); } else grace.Text = s.LateFeeGraceDays.ToString(); };
        var payL = Ui.Input(s.DefaultPayLink, "https://…");
        payL.LostFocus += (_, _) =>
        {
            if (!SafeOpen.IsPayLink(payL.Text.Trim())) { payL.Text = s.DefaultPayLink; State.Toast("Pay links must start with https://", true); return; }
            s.DefaultPayLink = payL.Text.Trim(); State.Save();
        };
        bd.Children.Add(Pair(Ui.Field("DEFAULT TEMPLATE", tpl), Ui.Field("DEFAULT PAY LINK", payL)));
        var autoFee = Ui.Check("Apply late fees automatically", s.AutoLateFees);
        autoFee.Checked += (_, _) => { s.AutoLateFees = true; State.Save(); };
        autoFee.Unchecked += (_, _) => { s.AutoLateFees = false; State.Save(); };
        bd.Children.Add(autoFee);
        bd.Children.Add(Ui.Text("Adds the late fee set below once to each unpaid invoice after its grace period. Undo is offered each time.", 12, "MutedBrush", wrap: true).WithMargin(26, 2, 0, 2));
        var autoFeeHint = Ui.Text("Set a late fee % below to turn this on.", 12, "FaintBrush", wrap: true).WithMargin(26, 0, 0, 6);
        bd.Children.Add(autoFeeHint);
        // the checkbox does nothing while the late fee is 0, so it stays off-limits until a percent is set (follows the field live)
        void SyncAutoFee() { bool has = Ui.TryDec(lateP.Text, out var pct) && pct > 0; autoFee.IsEnabled = has; autoFeeHint.Visibility = has ? Visibility.Collapsed : Visibility.Visible; }
        lateP.TextChanged += (_, _) => SyncAutoFee();
        SyncAutoFee();
        BuildVenmo(bd, s);
        BuildReminders(bd, s);
        AutoSendUi.Build(bd, s);
        bd.Children.Add(Pair(Ui.Field("LATE FEE (%)", lateP), Ui.Field("GRACE PERIOD (DAYS)", grace)));
        var costR = Ui.Input(s.DefaultCostRate > 0 ? Fmt.Dec(s.DefaultCostRate) : "", "0");
        costR.LostFocus += (_, _) =>
        {
            if (costR.Text.Trim().Length == 0) { s.DefaultCostRate = 0; State.Save(); return; }
            if (Ui.TryDec(costR.Text, out var n) && n >= 0) { s.DefaultCostRate = Math.Round(n, 2); State.Save(); } else costR.Text = s.DefaultCostRate > 0 ? Fmt.Dec(s.DefaultCostRate) : "";
        };
        var ratesBox = Ui.Input(Money.FormatRates(s.ExchangeRates), "EUR = 1.08");
        ratesBox.AcceptsReturn = true; ratesBox.MinHeight = 70; ratesBox.TextWrapping = TextWrapping.Wrap; ratesBox.VerticalContentAlignment = VerticalAlignment.Top;
        ratesBox.LostFocus += (_, _) =>
        {
            var (rates, badLines) = Money.ParseRates(ratesBox.Text);
            s.ExchangeRates = rates; State.Save();
            if (badLines.Count > 0) State.Toast(Loc.F("Couldn't read: {0}. Use one line per currency, like EUR = 1.08.", string.Join(", ", badLines.Take(3))), true);
            ratesBox.Text = Money.FormatRates(rates);
        };
        bd.Children.Add(Pair(Ui.Field(Loc.F("COST PER HOUR ({0})", s.CurrencyCode), costR, 0), Ui.Field(Loc.F("EXCHANGE RATES (1 UNIT = ? {0})", s.CurrencyCode), ratesBox, 0)));
        bd.Children.Add(Ui.Text("Cost per hour is what an hour of work costs you (your pay, rent, software). Reports use it to show profit. Exchange rates turn other clients' currencies into yours in reports.", 12, "FaintBrush", wrap: true).WithMargin(0, 8, 0, 0));
        root.Children.Add(Block(bd));

        // ---------- Billing profile ----------
        var name = Ui.Input(b.Name, "Your name or studio");
        var email = Ui.Input(b.Email, "you@studio.com");
        var addr = Ui.Input(b.Address, "Street, city, postcode"); addr.AcceptsReturn = true; addr.MinHeight = 64; addr.TextWrapping = TextWrapping.Wrap; addr.VerticalContentAlignment = VerticalAlignment.Top;
        var taxId = Ui.Input(b.TaxId, "VAT / EIN (optional)");
        var pay = Ui.Input(b.PaymentInstructions, "Bank transfer details, PayPal link, etc."); pay.AcceptsReturn = true; pay.MinHeight = 80; pay.TextWrapping = TextWrapping.Wrap; pay.VerticalContentAlignment = VerticalAlignment.Top;
        var note = Ui.Input(b.Note, "Thank you for your business.");
        name.LostFocus += (_, _) => { b.Name = name.Text.Trim(); State.Save(); };
        email.LostFocus += (_, _) => { b.Email = email.Text.Trim(); State.Save(); };
        addr.LostFocus += (_, _) => { b.Address = addr.Text.Trim(); State.Save(); };
        taxId.LostFocus += (_, _) => { b.TaxId = taxId.Text.Trim(); State.Save(); };
        pay.LostFocus += (_, _) => { b.PaymentInstructions = pay.Text.Trim(); State.Save(); };
        note.LostFocus += (_, _) => { b.Note = note.Text.Trim(); State.Save(); };

        var logoLbl = Ui.Text(string.IsNullOrEmpty(b.LogoPath) ? Loc.T("No logo") : Path.GetFileName(b.LogoPath), 13, "MutedBrush");
        var logoRow = new StackPanel { Orientation = Orientation.Horizontal };
        logoRow.Children.Add(Ui.Btn("Choose logo…", () => PickLogo(b, logoLbl), "GlassButton"));
        logoRow.Children.Add(Ui.Btn("Remove", () => { b.LogoPath = ""; State.Save(); logoLbl.Text = Loc.T("No logo"); }, "GhostButton").WithMargin(8, 0, 0, 0));
        logoRow.Children.Add(logoLbl.WithMargin(12, 0, 0, 0));
        logoLbl.VerticalAlignment = VerticalAlignment.Center;

        var bp = new StackPanel();
        bp.Children.Add(Section("Billing profile", "Appears on every invoice as the sender."));
        bp.Children.Add(Pair(Ui.Field("NAME OR STUDIO", name), Ui.Field("EMAIL", email)));
        bp.Children.Add(Ui.Field("ADDRESS", addr));
        bp.Children.Add(Pair(Ui.Field("TAX / VAT ID", taxId), Ui.Field("FOOTER NOTE", note)));
        bp.Children.Add(Ui.Field("PAYMENT INSTRUCTIONS", pay));
        bp.Children.Add(Ui.Field("LOGO (PNG OR JPG)", logoRow, 0));
        root.Children.Add(Block(bp));

        // ---------- Behaviour ----------
        var idle = Ui.Combo(new[] { "Off", "5 minutes", "10 minutes", "15 minutes", "30 minutes" },
            s.IdleMinutes switch { 5 => "5 minutes", 10 => "10 minutes", 15 => "15 minutes", 30 => "30 minutes", _ => "Off" });
        idle.SelectionChanged += (_, _) => { s.IdleMinutes = (string)idle.SelectedItem switch { "5 minutes" => 5, "10 minutes" => 10, "15 minutes" => 15, "30 minutes" => 30, _ => 0 }; State.Save(); };
        var tray = Ui.Combo(new[] { "Quit Tempo", "Keep running in the tray" }, s.CloseToTray ? "Keep running in the tray" : "Quit Tempo");
        tray.SelectionChanged += (_, _) => { s.CloseToTray = (string)tray.SelectedItem != "Quit Tempo"; State.Save(); };
        var bh = new StackPanel();
        bh.Children.Add(Section("Behaviour", "Tempo lives in the notification area so the timer is one click away."));
        bh.Children.Add(Pair(Ui.Field("ASK ME AFTER BEING IDLE FOR", idle), Ui.Field("WHEN I CLOSE THE WINDOW", tray)));
        bh.Children.Add(Ui.Text("Idle detection only measures the time since your last keypress or mouse move. It never records what you do.", 12, "FaintBrush", wrap: true));
        root.Children.Add(Block(bh));

        // ---------- Data ----------
        var dp = new StackPanel();
        dp.Children.Add(Section("Your data", Loc.F("{0} projects · {1} entries · {2} invoices. Nothing is ever deleted automatically.", d.Projects.Count, d.Sessions.Count, d.Invoices.Count)));
        dp.Children.Add(Ui.Text(State.DataPath, 12, "FaintBrush").WithMargin(0, 0, 0, 12));
        var row = new WrapPanel();
        row.Children.Add(Ui.Btn("Open data folder", () => { try { Process.Start(new ProcessStartInfo(State.Dir) { UseShellExecute = true }); } catch { } }, "GlassButton").WithMargin(0, 0, 8, 8));
        row.Children.Add(Ui.Btn("Export backup…", ExportBackup, "GlassButton", Icons.Download).WithMargin(0, 0, 8, 8));
        row.Children.Add(Ui.Btn("Restore backup…", RestoreBackup, "GlassButton").WithMargin(0, 0, 8, 8));
        dp.Children.Add(row);
        root.Children.Add(Block(dp));

        // ---------- Shortcuts & reminders ----------
        var hk = Ui.Combo(HotkeyService.Choices, HotkeyService.Choices.Contains(s.Hotkey) ? s.Hotkey : "Off");
        hk.SelectionChanged += (_, _) =>
        {
            var prev = s.Hotkey; s.Hotkey = (string)hk.SelectedItem;
            if (!MainWindow.Instance.ApplyHotkey()) { s.Hotkey = prev; MainWindow.Instance.ApplyHotkey(false); }
            State.Save();
        };
        var remindOpts = new[] { "Off", "Every 15 minutes", "Every 30 minutes", "Every 60 minutes" };
        var remind = Ui.Combo(remindOpts, s.ReminderMinutes switch { 15 => remindOpts[1], 30 => remindOpts[2], 60 => remindOpts[3], _ => "Off" });
        remind.SelectionChanged += (_, _) => { s.ReminderMinutes = Array.IndexOf(remindOpts, (string)remind.SelectedItem) switch { 1 => 15, 2 => 30, 3 => 60, _ => 0 }; State.Save(); };
        var eod = Ui.Input(s.EndOfDayTime, "e.g. 18:00 (24-hour)");
        eod.LostFocus += (_, _) =>
        {
            var v = eod.Text.Trim();
            if (v.Length == 0 || TimeSpan.TryParse(v, out var tv) && tv < TimeSpan.FromDays(1)) { s.EndOfDayTime = v; State.Save(); }
            else { eod.Text = s.EndOfDayTime; State.Toast("Use a time like 18:00.", true); }
        };
        var startup = Ui.Check("Start Tempo when I sign in to Windows (in the tray)", StartupService.Enabled);
        startup.Click += (_, _) => { if (!StartupService.Set(startup.IsChecked == true)) { State.Toast("Windows didn't allow that change.", true); startup.IsChecked = StartupService.Enabled; } };
        var sr = new StackPanel();
        sr.Children.Add(Section("Shortcuts & reminders", "So you never lose billable time to a forgotten timer."));
        sr.Children.Add(Pair(Ui.Field("GLOBAL SHORTCUT", hk), Ui.Field("REMIND ME TO TRACK", remind)));
        sr.Children.Add(Pair(Ui.Field("END-OF-DAY CHECK", eod), new Border()));
        sr.Children.Add(Ui.Text("The global shortcut starts or pauses the timer from any app. The end-of-day check warns you once if a timer is still running at that time.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 12));
        sr.Children.Add(startup);
        root.Children.Add(Block(sr));

        // ---------- Focus & activity ----------
        var fMin = Ui.Combo(new[] { 15, 20, 25, 30, 45, 50, 60, 90 }.Select(n => Loc.F("{0} minutes", n)).ToList(), Loc.F("{0} minutes", s.FocusMinutes));
        var fVals = new[] { 15, 20, 25, 30, 45, 50, 60, 90 };
        if (fMin.SelectedIndex < 0) fMin.SelectedIndex = 2;
        fMin.SelectionChanged += (_, _) => { s.FocusMinutes = fVals[Math.Max(0, fMin.SelectedIndex)]; State.Save(); };
        var bVals = new[] { 3, 5, 10, 15, 20 };
        var bMin = Ui.Combo(bVals.Select(n => Loc.F("{0} minutes", n)).ToList(), Loc.F("{0} minutes", s.BreakMinutes));
        if (bMin.SelectedIndex < 0) bMin.SelectedIndex = 1;
        bMin.SelectionChanged += (_, _) => { s.BreakMinutes = bVals[Math.Max(0, bMin.SelectedIndex)]; State.Save(); };
        var track = Ui.Check("Track which app I'm using, to suggest entries I forgot", s.TrackActivity);
        var titles = Ui.Check("Include window titles (e.g. document names)", s.ActivityTitles);
        titles.IsEnabled = s.TrackActivity;
        Panel? rulesForm = null;
        track.Click += (_, _) =>
        {
            s.TrackActivity = track.IsChecked == true; titles.IsEnabled = s.TrackActivity;
            if (rulesForm != null) rulesForm.IsEnabled = s.TrackActivity;
            if (!s.TrackActivity) ActivityRecorder.Clear();   // turning it off also forgets what was recorded
            State.Save();
        };
        titles.Click += (_, _) => { s.ActivityTitles = titles.IsChecked == true; if (!s.ActivityTitles) ActivityStore.StripTitles(ActivityRecorder.Dir); State.Save(); };
        var fa = new StackPanel();
        fa.Children.Add(Section("Focus & activity", "Focus rounds remind you to take breaks. Activity tracking is off unless you turn it on."));
        fa.Children.Add(Pair(Ui.Field("FOCUS ROUND", fMin), Ui.Field("BREAK", bMin)));
        fa.Children.Add(track.WithMargin(0, 0, 0, 6));
        fa.Children.Add(titles.WithMargin(26, 0, 0, 8));
        fa.Children.Add(Ui.Text(Loc.F("Every 30 seconds Tempo notes the app in front. It never records keystrokes or screenshots, the notes stay on this PC, and they're deleted after {0} days. Turning this off deletes them straight away.", s.ActivityKeepDays), 12, "FaintBrush", wrap: true));
        rulesForm = BuildAppRules(fa, s);
        rulesForm.IsEnabled = s.TrackActivity;
        root.Children.Add(Block(fa));

        // ---------- Sync & team ----------
        var sy = new StackPanel();
        sy.Children.Add(Section("Sync & team", "Use Tempo on several PCs, or share projects with a teammate, through a folder you both sync (OneDrive, Dropbox, Google Drive or a network share). No account or server needed."));
        var me = Ui.Input(s.MemberName, "e.g. Sam");
        me.LostFocus += (_, _) => { s.MemberName = me.Text.Trim(); State.Save(); };
        var syncText = Ui.Text(string.IsNullOrEmpty(s.SyncFolder) ? Loc.T("Off: no folder chosen") : s.SyncFolder, 13, "MutedBrush");
        syncText.TextTrimming = TextTrimming.CharacterEllipsis;
        var syRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        syRow.Children.Add(Ui.Btn("Choose folder…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Choose a sync folder") };
            if (dlg.ShowDialog() != true) return;
            if (BackupFolderClash(dlg.FolderName)) { State.Toast("Use a different folder from your backups.", true); return; }
            s.SyncFolder = dlg.FolderName; State.Save();
            var r = SyncService.Run();
            State.Toast(r != null ? Loc.F("Synced: {0} changes received", r.Received + r.Removed) : "That folder can't be written to.", r == null);
            Build();
        }, "GlassButton", Icons.Folder).WithMargin(0, 0, 8, 8));
        if (!string.IsNullOrEmpty(s.SyncFolder))
        {
            syRow.Children.Add(Ui.Btn("Sync now", () => { var r = SyncService.Run(); State.Toast(r != null ? Loc.F("Synced: {0} changes received", r.Received + r.Removed) : "That folder can't be written to.", r == null); Build(); }, "GlassButton", Icons.Undo).WithMargin(0, 0, 8, 8));
            syRow.Children.Add(Ui.Btn("Turn off", () => { s.SyncFolder = ""; State.Save(); Build(); }, "GlassButton").WithMargin(0, 0, 8, 8));
        }
        // folder status and its buttons sit together; the name only matters once a folder is chosen
        var folderCol = new StackPanel();
        folderCol.Children.Add(Ui.Field("SYNC FOLDER", syncText, 0));
        folderCol.Children.Add(syRow);
        var nameCol = new StackPanel();
        nameCol.Children.Add(Ui.Field("YOUR NAME ON SHARED ENTRIES", me, 4));
        nameCol.Children.Add(Ui.Text("Shown on entries you track, so teammates can tell who did what.", 12, "FaintBrush", wrap: true));
        sy.Children.Add(Pair(folderCol, nameCol));
        if (SyncService.BlockedRemovals > 0)
        {
            sy.Children.Add(Ui.Text(Loc.F("Another device deleted {0} items. That's a lot at once, so nothing was removed here yet.", SyncService.BlockedRemovals), 13, "WarnBrush", wrap: true).WithMargin(0, 4, 0, 6));
            sy.Children.Add(Ui.Btn("Apply those deletions", () => { SyncService.AllowMassDeleteOnce = true; var r = SyncService.Run(); State.Toast(Loc.F("Synced: {0} changes received", (r?.Received ?? 0) + (r?.Removed ?? 0))); Build(); }, "DangerButton").HorizontalLeft().WithMargin(0, 0, 0, 8));
        }
        if (SyncService.LastRunUtc is DateTime lr) sy.Children.Add(Ui.Text(Loc.F("Last synced: {0}", Fmt.Time(State.ToLocal(lr))), 12, "FaintBrush"));
        sy.Children.Add(Ui.Text("Each PC writes its own file into the folder and reads the others, every 2 minutes. If the same entry is changed in two places, the newest change wins. Settings, your billing profile and a running timer stay on each PC.", 12, "FaintBrush", wrap: true).WithMargin(0, 6, 0, 0));
        root.Children.Add(Block(sy));

        // ---------- Integrations (bring your own key) ----------
        root.Children.Add(IntegrationsUi.SettingsCard(Build, Block, Section));

        // ---------- AI assistants ----------
        var ai = new StackPanel();
        ai.Children.Add(Section("AI assistants", "Let an AI assistant such as Claude read your projects, clients and invoices. Tempo itself sends nothing anywhere, but the company behind the assistant will see whatever the assistant reads."));
        var aiAllow = Ui.Check(McpTools.SwitchLabel, s.AllowAiChanges);
        aiAllow.Click += (_, _) => { s.AllowAiChanges = aiAllow.IsChecked == true; State.Save(); };
        ai.Children.Add(aiAllow);
        System.Windows.Automation.AutomationProperties.SetHelpText(aiAllow, Loc.T("Off by default. Assistants can never delete anything, and an invoice is never emailed unless you press Send yourself in your mail program."));
        ai.Children.Add(Ui.Text("Off by default. Assistants can never delete anything, and an invoice is never emailed unless you press Send yourself in your mail program.", 12, "MutedBrush", wrap: true).WithMargin(30, 2, 0, 12));
        var exePath = Environment.ProcessPath ?? "";
        void CopyBlock(string label, string text, string copyName)
        {
            ai.Children.Add(Ui.Text(Loc.T(label), 12, "MutedBrush", FontWeights.SemiBold).WithMargin(0, 6, 0, 4));
            var box = Ui.Input(text);
            box.IsReadOnly = true; box.TextWrapping = TextWrapping.Wrap; box.FontFamily = new System.Windows.Media.FontFamily("Consolas"); box.FontSize = 12;
            box.VerticalContentAlignment = VerticalAlignment.Top;
            System.Windows.Automation.AutomationProperties.SetName(box, Loc.T(label));
            ai.Children.Add(box);
            ai.Children.Add(Ui.Btn("Copy", () =>
            {
                try { System.Windows.Clipboard.SetText(text); State.Toast(Loc.T("Copied")); }
                catch { State.Toast("Couldn't copy. Click the text, press Ctrl+A, then Ctrl+C.", true); }
            }, "GlassButton", tip: copyName).HorizontalLeft().WithMargin(0, 6, 0, 8));
        }
        CopyBlock("Claude Code: run this once in a terminal", McpSetup.ClaudeCodeCommand(exePath), "Copy the Claude Code command");
        CopyBlock("Claude Desktop: add this to claude_desktop_config.json", McpSetup.ClaudeDesktopJson(exePath), "Copy the Claude Desktop settings");
        ai.Children.Add(Ui.Text("These point at this copy of Tempo. If you move Tempo.exe, copy them again.", 12, "MutedBrush", wrap: true).WithMargin(0, 0, 0, 8));
        ai.Children.Add(Ui.Btn("Open the setup guide", () =>
        {
            try { Process.Start(new ProcessStartInfo(McpSetup.GuideUrl) { UseShellExecute = true }); }
            catch { State.Toast(Loc.F("Couldn't open the browser. The guide is at {0}", McpSetup.GuideUrl), true); }
        }, "GlassButton", Icons.Link).HorizontalLeft());   // fixed https address
        root.Children.Add(Block(ai));

        // ---------- Calendar subscriptions ----------
        var cs = new StackPanel();
        cs.Children.Add(Section("Calendar subscriptions", "Show your meetings on the Day tab so you can turn them into entries. Tempo only reads the calendar, every 30 minutes."));
        foreach (var feed in s.CalendarFeeds.ToList())
        {
            var g = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var fd = feed;
            var del = Ui.IconBtn(Icons.Trash, "Remove calendar", () =>
            {
                s.CalendarFeeds.Remove(fd); State.Save();
                try { System.IO.File.Delete(CalendarFeeds.CacheFile(State.Dir, fd)); } catch { }
                Build();
            }, true);
            DockPanel.SetDock(del, Dock.Right); g.Children.Add(del);
            var nm = Ui.Text(fd.Name, 13.5, "TextBrush", FontWeights.SemiBold); nm.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(nm);
            cs.Children.Add(g);
        }
        if (s.CalendarFeeds.Count == 0) cs.Children.Add(Ui.Text("No calendars yet.", 13, "FaintBrush").WithMargin(0, 0, 0, 8));
        cs.Children.Add(Ui.Btn("Add calendar…", AddCalendar, "GlassButton", Icons.Calendar).HorizontalLeft().WithMargin(0, 8, 0, 0));
        root.Children.Add(Block(cs));

        // ---------- Automatic backups ----------
        var bk = new StackPanel();
        bk.Children.Add(Section("Automatic backups", "Once a day, Tempo copies your data into a folder you choose, such as a OneDrive or Dropbox folder."));
        var folderText = Ui.Text(string.IsNullOrEmpty(s.BackupFolder) ? Loc.T("Off: no folder chosen") : s.BackupFolder, 13, "MutedBrush");
        folderText.TextTrimming = TextTrimming.CharacterEllipsis;
        var folderRow = new WrapPanel();
        folderRow.Children.Add(Ui.Btn("Choose folder…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Choose a backup folder") };
            if (dlg.ShowDialog() != true) return;
            s.BackupFolder = dlg.FolderName; State.Save();
            var f = BackupService.RunNow();
            State.Toast(f != null ? "Backup saved" : "That folder can't be written to.", f == null);
            Build();
        }, "GlassButton", Icons.Folder).WithMargin(0, 0, 8, 8));
        if (!string.IsNullOrEmpty(s.BackupFolder))
        {
            folderRow.Children.Add(Ui.Btn("Back up now", () => { var f = BackupService.RunNow(); State.Toast(f != null ? "Backup saved" : "That folder can't be written to.", f == null); Build(); }, "GlassButton", Icons.Download).WithMargin(0, 0, 8, 8));
            folderRow.Children.Add(Ui.Btn("Turn off", () => { s.BackupFolder = ""; State.Save(); Build(); }, "GlassButton").WithMargin(0, 0, 8, 8));
        }
        var keepOpts = BackupService.KeepChoices.Select(n => Loc.F("{0} backups", n)).ToList();
        var keep = Ui.Combo(keepOpts, keepOpts[Math.Max(0, Array.IndexOf(BackupService.KeepChoices, s.BackupKeep))]);
        keep.IsEnabled = !string.IsNullOrEmpty(s.BackupFolder);
        keep.SelectionChanged += (_, _) => { s.BackupKeep = BackupService.KeepChoices[Math.Max(0, keep.SelectedIndex)]; State.Save(); };
        bk.Children.Add(Ui.Field("BACKUP FOLDER", folderText, 8));
        bk.Children.Add(folderRow);
        bk.Children.Add(Pair(Ui.Field("KEEP THE LAST", keep), new Border()));
        if (BackupService.LastBackupUtc is DateTime lb) bk.Children.Add(Ui.Text(Loc.F("Last backup: {0}", Fmt.Time(State.ToLocal(lb))), 12, "FaintBrush"));
        root.Children.Add(Block(bk));

        // ---------- Recently deleted ----------
        var tr = new StackPanel();
        tr.Children.Add(Section("Recently deleted", "Anything you delete waits here so you can bring it back. Nothing is removed for good until you empty this list."));
        if (d.Trash.Count == 0) tr.Children.Add(Ui.Text("Nothing deleted recently.", 13, "FaintBrush"));
        foreach (var ti in d.Trash.OrderByDescending(x => x.DeletedUtc).Take(40).ToList())
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var kind = Ui.Pill(ti.Kind == "Session" ? "Time entry" : ti.Kind, "MutedBrush", "FieldBrush"); kind.Margin = new Thickness(0, 0, 12, 0);
            g.Children.Add(kind);
            var lab = Ui.Text(ti.Label, 13.5, "TextBrush"); lab.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(lab, 1); g.Children.Add(lab);
            var acts = new StackPanel { Orientation = Orientation.Horizontal };
            var item = ti;
            acts.Children.Add(Ui.Btn("Restore", () => { if (TrashBin.Restore(item)) { State.Toast("Restored"); Build(); } }, "GlassButton", Icons.Undo));
            acts.Children.Add(Ui.IconBtn(Icons.Trash, "Delete forever", () => { TrashBin.Purge(item); Build(); }, true));
            Grid.SetColumn(acts, 2); g.Children.Add(acts);
            tr.Children.Add(g);
        }
        if (d.Trash.Count > 0) tr.Children.Add(Ui.Btn("Empty list", () => { TrashBin.Empty(); Build(); }, "DangerButton").HorizontalLeft().WithMargin(0, 12, 0, 0));
        root.Children.Add(Block(tr));

        // ---------- About ----------
        var ab = new StackPanel();
        var ver = typeof(SettingsPage).Assembly.GetName().Version?.ToString(3) ?? "";
        ab.Children.Add(Section("About", Loc.F("Tempo {0}. A free, open-source studio time tracker for Windows 11.", ver)));
        ab.Children.Add(Ui.Text("Everything, including the invoice PDF writer, is built in. Tempo has no third-party code and contacts the internet only for features you turn on or buttons you click.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 12));
        var upd = Ui.Check("Check GitHub for new versions every few hours", s.CheckUpdates);
        var auto = Ui.Check("Install updates automatically", s.AutoInstallUpdates); auto.Margin = new Thickness(26, 6, 0, 0); auto.IsEnabled = s.CheckUpdates;
        auto.Click += (_, _) => { s.AutoInstallUpdates = auto.IsChecked == true; State.Save(); };
        upd.Click += (_, _) => { s.CheckUpdates = upd.IsChecked == true; auto.IsEnabled = s.CheckUpdates; State.Save(); if (s.CheckUpdates) MainWindow.Instance.CheckForUpdate(); };
        ab.Children.Add(upd);
        ab.Children.Add(auto);
        ab.Children.Add(Ui.Text("Updates come from this project's GitHub releases and are checked against the release checksum (and the signature, when your copy is signed). They install on their own while no timer is running and you are away from the keyboard.", 12, "FaintBrush", wrap: true).WithMargin(26, 2, 0, 12));
        var status = Ui.Text("If there is a newer version, Tempo installs it right away and restarts.", 12, "MutedBrush", wrap: true);
        System.Windows.Automation.AutomationProperties.SetAutomationId(status, "UpdateStatus");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        string releaseUrl = "";
        var view = Ui.Btn("View release", () => MainWindow.OpenReleasePage(releaseUrl), "GlassButton");
        System.Windows.Automation.AutomationProperties.SetAutomationId(view, "ViewRelease");
        view.Visibility = Visibility.Collapsed; view.Margin = new Thickness(0, 0, 0, 18);
        Button? now = null;
        now = Ui.Btn("Check for updates and install", async () =>
        {
            // Disabling a focused button drops keyboard focus; give it back afterwards.
            var focused = now!.IsKeyboardFocused;
            now.IsEnabled = false;
            try
            {
                await MainWindow.Instance.UpdateNowAsync((message, url) =>
                {
                    status.Text = message; releaseUrl = url ?? "";
                    view.Visibility = url == null ? Visibility.Collapsed : Visibility.Visible;
                    System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
                });
            }
            finally
            {
                now.IsEnabled = true;
                // Only if focus is nowhere or fell back to a container of the button: never pull it from where the user moved it.
                var at = Keyboard.FocusedElement;
                if (focused && (at is null || at is System.Windows.Media.Visual v && v.IsAncestorOf(now))) now.Focus();
            }
        }, "GlassButton", Icons.Download);
        System.Windows.Automation.AutomationProperties.SetAutomationId(now, "CheckNow");
        ab.Children.Add(now.HorizontalLeft());
        status.Margin = new Thickness(0, 6, 0, 12);   // the same 12 to "Report a problem" when no release page is offered
        ab.Children.Add(status);
        ab.Children.Add(view.HorizontalLeft());
        ab.Children.Add(Ui.Btn("Report a problem…", App.ReportProblem, "GlassButton", Icons.Bell).HorizontalLeft());
        root.Children.Add(Block(ab));

        // ---------- Shortcuts ----------
        var sc = new StackPanel();
        sc.Children.Add(Section("Keyboard shortcuts", ""));
        foreach (var (k, v) in new[] { ("Ctrl + Space", "Start / pause the timer"), (s.Hotkey == "Off" ? "—" : s.Hotkey.Replace("+", " + "), "Start / pause from any app"), ("Ctrl + K", "Search or jump to…"), ("Ctrl + 1 … 7", "Jump between pages"), ("Ctrl + M", "Switch between full and mini view"), ("Enter / Esc", "Confirm / cancel dialogs") })
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(Ui.Text(k, 13, "TextBrush", FontWeights.SemiBold));
            var vt = Ui.Text(Loc.T(v), 13, "MutedBrush"); Grid.SetColumn(vt, 1); g.Children.Add(vt);
            sc.Children.Add(g);
        }
        root.Children.Add(Block(sc));

        Content = root;
        Tick();
    }

    public override void Tick()
    {
        if (zoneClock == null) return;
        zoneClock.Text = Loc.F("Current time there: {0}  ·  UTC{1}", Fmt.Time(State.NowLocal), State.OffsetText(DateTime.UtcNow));
    }

    /// <summary>Backups prune tempo-backup-*.json and sync writes tempo-sync-*.json; sharing a folder is harmless but confusing, so keep them apart.</summary>
    static bool BackupFolderClash(string folder) =>
        !string.IsNullOrEmpty(State.Data.Settings.BackupFolder) && System.IO.Path.GetFullPath(folder).TrimEnd('\\').Equals(System.IO.Path.GetFullPath(State.Data.Settings.BackupFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    void AddCalendar()
    {
        var name = Ui.Input("", "e.g. Work calendar");
        var url = Ui.Input("", "https://… or webcal://…");
        var body = new StackPanel();
        body.Children.Add(Ui.Text("In Google Calendar: Settings → your calendar → Secret address in iCal format. In Outlook: Settings → Calendar → Shared calendars → Publish, then copy the ICS link. In iCloud: share the calendar as a public link.", 13, "MutedBrush", wrap: true).WithMargin(0, 0, 0, 12));
        body.Children.Add(Ui.Field("NAME", name));
        body.Children.Add(Ui.Field("CALENDAR ADDRESS", url, 6));
        body.Children.Add(Ui.Text("Treat this address like a password: anyone who has it can see your calendar. Tempo keeps it on this PC only.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 8));
        var err = Dialogs.ErrorLabel(); body.Children.Add(err);
        Dialogs.Show("Add calendar", body, "Add calendar", () =>
        {
            if (CalendarFeeds.Normalize(url.Text) is not string u) { Dialogs.SetError(err, "Paste an address that starts with https:// or webcal://.", url); return false; }
            State.Data.Settings.CalendarFeeds.Add(new CalendarFeed { Name = string.IsNullOrWhiteSpace(name.Text) ? Loc.T("Calendar") : name.Text.Trim(), Url = u });
            State.Save();
            MainWindow.Instance.RefreshCalendars(true);
            Build();
            return true;
        }, 520);
    }

    /// <summary>Venmo username (no payment details are stored, only the public handle), its QR code and the "default pay link is Venmo" choice.</summary>
    static void BuildVenmo(StackPanel bd, AppSettings s)
    {
        var venmo = Ui.Input(s.VenmoUsername, "username");
        var venmoErr = Dialogs.ErrorLabel(); venmoErr.Margin = new Thickness(0, -8, 0, 8);
        var venmoQr = Ui.Btn("Save Venmo QR code", () =>
        {
            var link = Venmo.ProfileLink(s.VenmoUsername);
            if (link == null) { State.Toast("Add a valid Venmo username first.", true); return; }
            var m = QrCode.Encode(link);
            if (m == null) { State.Toast("Add a valid Venmo username first.", true); return; }
            if (QrImage.SavePng(m, "venmo-" + Venmo.Normalize(s.VenmoUsername) + ".png", Loc.T("Save Venmo QR code"))) State.Toast("QR code saved");
        }, "GlassButton", Icons.Qr);
        venmoQr.IsEnabled = Venmo.IsValidUsername(s.VenmoUsername);
        var venmoDefault = Ui.Check("Make the default pay link a Venmo link for each invoice total (USD invoices)", s.DefaultPayLinkVenmo);
        venmoDefault.IsEnabled = venmoQr.IsEnabled;
        venmoDefault.Checked += (_, _) => { s.DefaultPayLinkVenmo = true; State.Save(); };
        venmoDefault.Unchecked += (_, _) => { s.DefaultPayLinkVenmo = false; State.Save(); };
        venmo.LostFocus += (_, _) =>
        {
            var name = Venmo.Normalize(venmo.Text);
            if (name.Length > 0 && !Venmo.IsValidUsername(name)) { Dialogs.SetError(venmoErr, "Use 5 to 30 letters, numbers, - or _."); return; }
            Dialogs.SetError(venmoErr, null);
            venmo.Text = name; s.VenmoUsername = name;
            if (name.Length == 0) { s.DefaultPayLinkVenmo = false; venmoDefault.IsChecked = false; }
            venmoQr.IsEnabled = venmoDefault.IsEnabled = name.Length > 0;
            State.Save();
        };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        venmoQr.Margin = new Thickness(14, 0, 0, 0); venmoQr.VerticalAlignment = VerticalAlignment.Bottom; venmoQr.Height = 36;
        Grid.SetColumn(venmoQr, 1); row.Children.Add(Ui.Field("VENMO USERNAME (OPTIONAL)", venmo, 8)); row.Children.Add(venmoQr);
        bd.Children.Add(row);
        bd.Children.Add(venmoErr);
        bd.Children.Add(venmoDefault.WithMargin(0, 0, 0, 6));
        bd.Children.Add(Ui.Text(Venmo.BusinessHint, 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 6));
        bd.Children.Add(Ui.Text("Only your public Venmo username is saved. Venmo can't tell Tempo when you're paid, so mark invoices paid yourself.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 14));
    }

    /// <summary>Automatic payment reminders: Tempo shows a notification and prepares the email; you press send. Nothing is sent on its own.</summary>
    /// <summary>Passive-tracking rules: "this app for N minutes, no timer running: offer to start the timer on project P". Only offers; works only with activity tracking on.</summary>
    StackPanel BuildAppRules(StackPanel fa, AppSettings s)
    {
        fa.Children.Add(Ui.Text("App rules", 14, "TextBrush", FontWeights.SemiBold).WithMargin(0, 14, 0, 4));
        fa.Children.Add(Ui.Text(Loc.T(AppRules.NeedsTrackingNote), 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 8));
        if (s.AppRules.Count == 0) fa.Children.Add(Ui.Text("No rules yet.", 12, "FaintBrush").WithMargin(0, 0, 0, 8));
        foreach (var r in s.AppRules.ToList())
        {
            var proj = State.Data.Projects.FirstOrDefault(p => p.Id == r.ProjectId);
            var what = r.TitleContains.Trim().Length > 0 ? $"{r.App} ({r.TitleContains})" : r.App;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var line = Ui.Text(Loc.F("{0} for {1} min: offer {2}", what, r.Minutes, proj?.Name ?? Loc.T("(project removed)")), 13, "TextBrush", wrap: true);
            row.Children.Add(line);
            var rm = Ui.IconBtn(Icons.Trash, "Remove rule", () =>
            {
                int at = s.AppRules.IndexOf(r);
                s.AppRules.Remove(r); State.Save(); Build();
                State.ToastAction("Rule removed", "Undo", () => { if (!s.AppRules.Contains(r)) s.AppRules.Insert(Math.Min(at, s.AppRules.Count), r); State.Save(); Build(); });
            }, danger: true);
            Grid.SetColumn(rm, 1); row.Children.Add(rm);
            fa.Children.Add(row);
        }
        var app = Ui.Input("", "e.g. figma");
        var title = Ui.Input("", "optional");
        var mins = Ui.Input("10", "10");
        var projects = State.Data.Projects.Where(p => !p.Archived).OrderBy(p => p.Name).ToList();
        var proj2 = Ui.Combo(projects, projects.FirstOrDefault(), "Name");
        var form = new StackPanel();   // greyed out while activity tracking is off: the rules cannot fire without it
        form.Children.Add(Pair(Ui.Field("APP (PROCESS NAME)", app), Ui.Field("TITLE CONTAINS", title)));
        form.Children.Add(Pair(Ui.Field("MINUTES IN FRONT", mins), Ui.Field("OFFER THIS PROJECT", proj2)));
        form.Children.Add(Ui.Btn("Add rule", () =>
        {
            if (app.Text.Trim().Length == 0 || proj2.SelectedItem is not Project p) { State.Toast("Enter an app name and pick a project.", true); (app.Text.Trim().Length == 0 ? app : (FrameworkElement)proj2).Focus(); return; }
            if (!int.TryParse(mins.Text.Trim(), out var n) || n is < 1 or > 480) { State.Toast("Minutes should be between 1 and 480.", true); mins.Focus(); mins.SelectAll(); return; }
            s.AppRules.Add(new AppRule { App = app.Text.Trim(), TitleContains = title.Text.Trim(), Minutes = n, ProjectId = p.Id });
            State.Save(); Build();
        }, "GlassButton", Icons.Plus).WithMargin(0, 4, 0, 0).HorizontalLeft());
        fa.Children.Add(form);
        return form;
    }

    static void BuildReminders(StackPanel bd, AppSettings s)
    {
        bd.Children.Add(Ui.Text("Payment reminders", 14, "TextBrush", FontWeights.SemiBold).WithMargin(0, 6, 0, 4));
        var on = Ui.Check("Remind me about unpaid invoices", s.PaymentReminders);
        var due = Ui.Check("Remind me on the due date", s.ReminderOnDueDate);
        var before = Ui.Input(s.ReminderDaysBefore.ToString(), "3");
        var every = Ui.Input(s.ReminderEveryDaysOverdue.ToString(), "7");
        var max = Ui.Input(s.ReminderMax.ToString(), "5");
        var square = Ui.Check("Let Square email reminders to clients", s.SquareReminders);
        square.Checked += (_, _) => { s.SquareReminders = true; State.Save(); };
        square.Unchecked += (_, _) => { s.SquareReminders = false; State.Save(); };
        var fields = new StackPanel();
        void Enable() => fields.IsEnabled = on.IsChecked == true;
        on.Checked += (_, _) => { s.PaymentReminders = true; State.Save(); Enable(); };
        on.Unchecked += (_, _) => { s.PaymentReminders = false; State.Save(); Enable(); };
        due.Checked += (_, _) => { s.ReminderOnDueDate = true; State.Save(); };
        due.Unchecked += (_, _) => { s.ReminderOnDueDate = false; State.Save(); };
        void Int(TextBox box, int lo, int hi, Func<int> get, Action<int> set)
            => box.LostFocus += (_, _) => { if (int.TryParse(box.Text.Trim(), out var n) && n >= lo && n <= hi) { set(n); State.Save(); } else box.Text = get().ToString(); };
        Int(before, 0, 30, () => s.ReminderDaysBefore, n => s.ReminderDaysBefore = n);
        Int(every, 0, 60, () => s.ReminderEveryDaysOverdue, n => s.ReminderEveryDaysOverdue = n);
        Int(max, 1, 20, () => s.ReminderMax, n => s.ReminderMax = n);
        bd.Children.Add(on.WithMargin(0, 0, 0, 10));
        fields.Children.Add(due.WithMargin(0, 0, 0, 10));
        fields.Children.Add(Pair(Ui.Field("DAYS BEFORE DUE (0 = NONE)", before), Ui.Field("WHEN OVERDUE, EVERY (DAYS, 0 = NONE)", every)));
        fields.Children.Add(Pair(Ui.Field("STOP AFTER THIS MANY REMINDERS", max), new Border()));
        fields.Children.Add(Ui.Text("Counts reminder emails you actually start from Tempo. A cancelled email or a client with no address does not count. After the last one, Tempo stops reminding about that invoice.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 10));
        fields.Children.Add(square.WithMargin(0, 0, 0, 4));
        fields.Children.Add(Ui.Text("Off by default. When on, invoices you send with Square carry Square's own reminder emails to the client, and Tempo no longer reminds you about those invoices.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 10));
        bd.Children.Add(fields);
        bd.Children.Add(Ui.Text("Reminders start once an invoice is sent. Tempo lists what is due on the Invoices page and opens a ready email. Nothing is sent until you press send.", 12, "FaintBrush", wrap: true).WithMargin(0, 0, 0, 14));
        Enable();
    }

    static Border Block(UIElement c) { var b = Ui.Card(c); b.Margin = new Thickness(0, 0, 0, 18); return b; }

    static StackPanel Section(string title, string sub)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        sp.Children.Add(Ui.Text(Loc.T(title), 18, "TextBrush", FontWeights.SemiBold));
        if (sub.Length > 0) sp.Children.Add(Ui.Text(Loc.T(sub), 13, "MutedBrush", wrap: true).WithMargin(0, 2, 0, 0));
        return sp;
    }

    static Grid Pair(FrameworkElement a, FrameworkElement b)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(b, 2); g.Children.Add(a); g.Children.Add(b);
        return g;
    }

    static void PickLogo(BillingProfile b, TextBlock label)
    {
        var dlg = new OpenFileDialog { Title = Loc.T("Choose a logo"), Filter = Loc.T("Images") + " (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var bmp = new BitmapImage(); bmp.BeginInit(); bmp.UriSource = new Uri(dlg.FileName); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.EndInit();   // validates it's a real image
            var dest = Path.Combine(State.Dir, "logo" + Path.GetExtension(dlg.FileName).ToLowerInvariant());
            File.Copy(dlg.FileName, dest, true);
            b.LogoPath = dest; State.Save(); label.Text = Path.GetFileName(dlg.FileName);
        }
        catch { State.Toast("That file couldn't be used as a logo.", true); }
    }

    static void ExportBackup()
    {
        State.Save();
        var dlg = new SaveFileDialog { Title = Loc.T("Export backup"), Filter = Loc.T("Tempo backup") + " (*.json)|*.json", FileName = $"tempo-backup-{DateTime.Now:yyyy-MM-dd}.json" };
        if (dlg.ShowDialog() != true) return;
        try { File.Copy(State.DataPath, dlg.FileName, true); State.Toast("Backup saved"); }
        catch (Exception ex) { State.Toast(Loc.T("Backup failed: ") + ex.Message, true); }
    }

    static void RestoreBackup()
    {
        var dlg = new OpenFileDialog { Title = Loc.T("Restore backup"), Filter = Loc.T("Tempo data") + " (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        Workspace? ws;
        try { ws = JsonSerializer.Deserialize<Workspace>(File.ReadAllText(dlg.FileName), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
        catch { State.Toast("That file isn't a valid Tempo backup.", true); return; }
        if (ws == null) { State.Toast("That file isn't a valid Tempo backup.", true); return; }
        if (!Dialogs.Confirm("Restore backup", Loc.F("Replace your current data with this backup ({0} projects, {1} entries)? Your current data is saved as a .bak copy first.", ws.Projects?.Count ?? 0, ws.Sessions?.Count ?? 0), "Restore", true)) return;
        State.Save();
        try { File.Copy(State.DataPath, State.DataPath + ".before-restore", true); } catch { }
        ws.Settings ??= new AppSettings();
        AutoSendSettings.KeepLocal(State.Data.Settings, ws.Settings);   // automatic sending, mail server and device id belong to this computer, never to a backup
        State.Data = ws; State.Normalize(); App.ApplyTheme();
        State.Notify(); MainWindow.Instance.Navigate("Overview"); State.Toast("Backup restored");
    }
}
