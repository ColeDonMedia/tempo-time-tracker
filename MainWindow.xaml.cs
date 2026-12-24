using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Tempo;

public partial class MainWindow : Window
{
    public static MainWindow Instance { get; private set; } = null!;
    public Grid RootGridPublic => RootGrid;

    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Dictionary<string, RadioButton> nav = new();
    PageBase? current;
    string currentKey = "";
    bool navigating, longWarned, prompting;
    DateTime? idleSince;
    TrayService? tray;
    MiniWindow? mini;

    static readonly (string Key, string Title, string Icon)[] Pages =
    {
        ("Overview", "Overview", Icons.Home),
        ("Projects", "Projects", Icons.Folder),
        ("Clients", "Clients", Icons.Users),
        ("Entries", "Time entries", Icons.Clock),
        ("Invoices", "Invoices", Icons.Doc),
        ("Reports", "Reports", Icons.Chart),
        ("Settings", "Settings", Icons.Sliders),
    };

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;
        Icon = Ui.LogoBitmap(64);
        LogoHost.Content = Ui.Logo(40);
        SourceInitialized += (_, _) => Backdrop.Apply(this);
        StateChanged += (_, _) =>
        {
            MaxGlyph.Data = Geometry.Parse(WindowState == WindowState.Maximized ? "M2.5,2.5 V0.5 H9.5 V7.5 H7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z" : "M0.5,0.5 H9.5 V9.5 H0.5 Z");
            MaxBtn.ToolTip = Loc.T(WindowState == WindowState.Maximized ? "Restore down" : "Maximize");
            var b = SystemParameters.WindowResizeBorderThickness;
            RootGrid.Margin = WindowState == WindowState.Maximized ? new Thickness(b.Left + 2, b.Top + 2, b.Right + 2, b.Bottom + 2) : new Thickness(0);
        };

        int i = 1;
        foreach (var (key, title, icon) in Pages)
        {
            var rb = new RadioButton { Content = Loc.T(title), Tag = icon, Style = (Style)FindResource("NavButton"), GroupName = "nav", ToolTip = $"{Loc.T(title)} (Ctrl+{i})" };
            var k = key;
            rb.Checked += (_, _) => { if (!navigating) Navigate(k); };
            Nav.Children.Add(rb);
            nav[key] = rb;
            i++;
        }

        Topmost = State.Data.Settings.MainPinned;
        BuildViewRow();
        BuildSearchButton();
        ApplyChrome();
        State.Changed += OnChanged;
        State.ToastRequested += ShowToast;
        State.ToastActionRequested += ShowToastAction;
        tick.Tick += (_, _) => OnTick();
        tick.Start();
        PreviewKeyDown += OnKey;
        tray = new TrayService(this);
        hotkey = new HotkeyService();
        hotkey.Pressed += () => Dispatcher.BeginInvoke(new Action(ToggleTimerGlobal));
        ApplyHotkey(false);
        Closing += (_, e) =>
        {
            State.Checkpoint(DateTime.UtcNow);
            State.Save();
            if (State.Data.Settings.CloseToTray && !tray!.Quitting) { e.Cancel = true; Hide(); return; }
            BackupService.RunNow();
            SyncService.Run();   // publish the last changes before quitting
        };
        Closed += (_, _) => { mini?.Shutdown(); tray?.Dispose(); hotkey?.Dispose(); };
        Navigate("Overview");
        UpdateMini();
        Dispatcher.BeginInvoke(new Action(RunRecurring), DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(new Action(() => { lastBackupCheck = DateTime.UtcNow; BackupService.RunIfDue(); }), DispatcherPriority.ApplicationIdle);
        Dispatcher.BeginInvoke(new Action(CheckForUpdate), DispatcherPriority.ApplicationIdle);
        Dispatcher.BeginInvoke(new Action(() => ActivityStore.Prune(ActivityRecorder.Dir, Math.Max(1, State.Data.Settings.ActivityKeepDays), DateTime.UtcNow)), DispatcherPriority.ApplicationIdle);
    }

    DateTime lastUpdateCheck = DateTime.MinValue;

    /// <summary>Only when the user turned it on in Settings: every 4 hours, ask for a newer release. With auto-install on, download + verify it and apply it at a quiet moment.</summary>
    public async void CheckForUpdate()
    {
        if (!State.Data.Settings.CheckUpdates || (DateTime.UtcNow - lastUpdateCheck).TotalHours < 4) return;
        lastUpdateCheck = DateTime.UtcNow;
        if (await UpdateService.CheckAsync() is not { } rel) return;
        var ver = rel.Tag.TrimStart('v');
        if (UpdateService.Pending?.Tag == rel.Tag) return;   // already downloaded and waiting for a quiet moment
        if (!CanSelfUpdate(rel.Assets)) { ShowToastAction(Loc.F("Tempo {0} is available.", ver), Loc.T("View release"), () => OpenRelease(rel.Url)); return; }
        if (!State.Data.Settings.AutoInstallUpdates)
        {
            ShowToastAction(Loc.F("Tempo {0} is available.", ver), Loc.T("Install update"), () => InstallUpdate(rel.Tag, rel.Assets, rel.Url, auto: false));
            return;
        }
        InstallUpdate(rel.Tag, rel.Assets, rel.Url, auto: true);
    }

    /// <summary>Hands a web page to the browser; a seam so tests never launch one.</summary>
    public static Action<string> OpenUrl = url =>
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    };

    static void OpenRelease(string url)
    {
        if (UpdateService.IsTrustedUrl(url)) OpenUrl(url);
    }

    static bool CanSelfUpdate(ReleaseAssets a) => UpdateService.IsInstalled ? a.InstallerUrl != null : a.ExeUrl != null;

    Task<bool>? downloading;

    /// <summary>
    /// Downloads and verifies an update, which then waits in <see cref="UpdateService.Pending"/>. A download already running is
    /// joined instead: the automatic check and the Settings button write the same file.
    /// </summary>
    Task<bool> FetchUpdate(string tag, ReleaseAssets assets, string releaseUrl)
    {
        if (downloading is { IsCompleted: false }) return downloading;
        return downloading = Run();
        async Task<bool> Run()
        {
            if (await UpdateService.Download(assets) is not { } dl) return false;
            UpdateService.Pending = new UpdateService.PendingUpdate(tag, dl.File, !UpdateService.IsInstalled, releaseUrl, dl.Sha256);
            return true;
        }
    }

    /// <summary>
    /// Settings → About: check now and install what's there at once, whether or not automatic checks are on.
    /// <paramref name="say"/> gets each step, with the release page when the user has to fetch it themselves. Nothing opens by itself.
    /// </summary>
    public async Task UpdateNowAsync(Action<string, string?> say)
    {
        say(Loc.T("Checking for updates…"), null);
        var (reached, newer) = await UpdateService.CheckNowAsync();
        if (!reached) { say(Loc.T("Couldn't check for updates. Check your internet connection and try again."), null); return; }
        if (newer is not { } rel) { say(Loc.F("You have the latest version ({0}).", UpdateService.CurrentVersion), null); return; }
        if (UpdateService.Pending?.Tag != rel.Tag)
        {
            if (!CanSelfUpdate(rel.Assets)) { say(Loc.F("Tempo {0} is available.", rel.Tag.TrimStart('v')), rel.Url); return; }
            say(Loc.T("Downloading the update…"), null);
            if (!await FetchUpdate(rel.Tag, rel.Assets, rel.Url)) { say(Loc.T("The update couldn't be downloaded or didn't pass its checksum."), rel.Url); return; }
        }
        await DialogsClosed();
        say(Loc.T("Updating Tempo…"), null);
        if (!ApplyPending()) say(Loc.T("Couldn't update automatically."), rel.Url);
    }

    public static void OpenReleasePage(string url) => OpenRelease(url);

    /// <summary>Downloads and verifies the update. On the user's click it is applied at once; automatically, once it is a quiet moment (see OnTick / app exit).</summary>
    async void InstallUpdate(string tag, ReleaseAssets assets, string releaseUrl, bool auto)
    {
        if (!auto) ShowToast("Downloading the update…");
        if (!await FetchUpdate(tag, assets, releaseUrl))
        {
            // Unattended: never open the browser by itself, just offer the release page.
            if (auto) { ShowToastAction(Loc.T("Couldn't update automatically."), Loc.T("View release"), () => OpenRelease(releaseUrl)); return; }
            ShowToast("The update couldn't be downloaded or didn't pass its checksum. Opening the release page instead.", true);
            OpenRelease(releaseUrl); return;
        }
        if (auto) TryApplyPending(); else { await DialogsClosed(); ApplyOrOpenRelease(); }
    }

    /// <summary>Called from OnTick: apply a waiting update once nothing would be interrupted.</summary>
    bool DialogOpen => Application.Current.Windows.OfType<Window>().Any(w => w != this && w is not MiniWindow && w.IsVisible);

    /// <summary>Installing quits without asking, so an install the user started waits for any dialog they opened during the download.</summary>
    async Task DialogsClosed()
    {
        while (DialogOpen) await Task.Delay(500);
    }

    void TryApplyPending()
    {
        if (UpdateService.Pending == null) return;
        if (UpdateService.ShouldAutoInstall(State.Data.Settings, State.Running, DialogOpen, Idle.IdleFor.TotalMinutes)) { ShowToast("Updating Tempo…"); ApplyOrOpenRelease(); }
    }

    /// <summary>Installs the waiting update and quits. False when it couldn't be applied: the caller tells the user.</summary>
    bool ApplyPending()
    {
        if (UpdateService.Pending is not { } p) return true;
        UpdateService.Pending = null;
        State.Save();
        BackupService.RunNow();
        SyncService.Run();
        if (!UpdateService.Apply(p, restart: true)) return false;
        tray!.Quit();
        return true;
    }

    void ApplyOrOpenRelease()
    {
        if (UpdateService.Pending is not { } p || ApplyPending()) return;
        ShowToast("The update couldn't be applied. Opening the release page instead.", true); OpenRelease(p.ReleaseUrl);
    }

    HotkeyService? hotkey;
    DateTime lastSync = DateTime.MinValue;   // first tick syncs straight away
    bool massDeleteWarned;
    DateTime lastCalendar = DateTime.MinValue;
    DateTime lastStripe = DateTime.MinValue;

    DateTime lastSquare = DateTime.MinValue;

    readonly DateTime startedUtc = DateTime.UtcNow;
    bool syncDone, stripeDone, squareDone;

    async void CheckStripe()
    {
        try { var changed = await IntegrationClient.CheckStripeAsync(); if (changed.Count > 0) IntegrationsUi.AnnounceStripe(changed); }
        finally { stripeDone = true; }
    }

    async void CheckSquare()
    {
        try { var changed = await IntegrationClient.CheckSquareAsync(); if (changed.Count > 0) IntegrationsUi.AnnounceSquare(changed); }
        finally { squareDone = true; }
    }

    /// <summary>Downloads subscribed calendars in the background, then refreshes the Day view if it's open.</summary>
    public async void RefreshCalendars(bool force = false)
    {
        var feeds = State.Data.Settings.CalendarFeeds.ToList();
        await CalendarFeeds.RefreshAsync(State.Dir, feeds, force);
        if (currentKey == "Entries") current?.Build();
    }
    Button? searchBtn;
    DateTime lastBackupCheck = DateTime.UtcNow;
    DateTime? notTrackingSince, lastReminder, lastEndOfDayWarned;

    /// <summary>Registers the global start/pause shortcut from Settings. Returns false if another app owns it.</summary>
    public bool ApplyHotkey(bool tell = true)
    {
        if (hotkey == null) return false;
        var ok = hotkey.Apply(State.Data.Settings.Hotkey);
        if (!ok && tell) ShowToast("That shortcut is already used by another app.", true);
        return ok;
    }

    /// <summary>The global shortcut: pause if running, else resume (or restart on the last project), else open Tempo.</summary>
    void ToggleTimerGlobal()
    {
        if (State.Running) { State.PauseTimer(); Notify("Timer paused"); return; }
        var p = State.Proj(State.Data.Timer.ProjectId)
                ?? State.Data.Sessions.OrderByDescending(s => s.EndedAtUtc).Select(s => State.Proj(s.ProjectId)).FirstOrDefault(x => x is { Archived: false });
        if (p != null)
        {
            State.StartTimer(p.Id, State.HasTimer ? State.Data.Timer.Task : "");
            Notify(Loc.F("Now tracking {0}", p.Name));
            return;
        }
        ShowFull(); Navigate("Overview");
    }

    /// <summary>A toast when Tempo is on screen, a Windows notification when it's hidden in the tray or mini view.</summary>
    void Notify(string text)
    {
        if (IsActive) ShowToast(text);
        else tray?.Balloon("Tempo", Loc.T(text));
    }

    void CheckReminders()
    {
        var s = State.Data.Settings;
        var nowUtc = DateTime.UtcNow;
        if (State.Running) notTrackingSince = null;
        else notTrackingSince ??= nowUtc;
        if (Reminders.ShouldRemind(State.Running, Idle.IdleFor, notTrackingSince, lastReminder, s.ReminderMinutes, nowUtc))
        {
            lastReminder = nowUtc;
            Notify("You're not tracking time. Want to start the timer?");
        }
        var nowLocal = State.ToLocal(nowUtc);
        if (Reminders.ShouldWarnEndOfDay(State.Running, s.EndOfDayTime, nowLocal, lastEndOfDayWarned))
        {
            lastEndOfDayWarned = nowLocal.Date;
            Notify("Your timer is still running. Did you forget to stop it?");
        }
    }

    DateTime lastPaymentReminders = DateTime.MinValue, lastAutoSend = DateTime.MinValue, lastLateFees = DateTime.MinValue;

    DateTime lastAppRules = DateTime.MinValue;
    readonly Dictionary<string, DateTime> appRuleSnooze = new();

    /// <summary>App rules (Settings, opt-in activity tracking): when a rule's app has been in front long enough and no timer exists, offer to start the timer. Never starts it by itself.</summary>
    void CheckAppRules()
    {
        lastAppRules = DateTime.UtcNow;
        var s = State.Data.Settings;
        if (!s.TrackActivity || s.AppRules.Count == 0 || State.HasTimer) return;
        var now = DateTime.UtcNow;
        var look = TimeSpan.FromMinutes(s.AppRules.Max(r => Math.Max(1, r.Minutes)) + 5);
        var samples = ActivityStore.Load(ActivityRecorder.Dir, now - look, now + TimeSpan.FromMinutes(1));
        var hit = AppRules.Evaluate(samples, s.AppRules, s.TrackActivity, State.HasTimer, now, ActivityRecorder.Every, appRuleSnooze,
            id => State.Data.Projects.Any(p => p.Id == id && !p.Archived));
        if (hit == null) return;
        AppRules.Snooze(appRuleSnooze, hit, now);
        var proj = State.Data.Projects.First(p => p.Id == hit.ProjectId);
        string id = proj.Id;
        var text = Loc.F("You've had {0} open for {1} minutes. Start the timer on {2}?", hit.App, hit.Minutes, proj.Name);
        Action start = () => { if (!State.HasTimer && State.Data.Projects.Any(p => p.Id == id)) State.StartTimer(id, ""); };
        if (IsActive) ShowToastAction(text, Loc.T("Start timer"), start);
        else tray?.Balloon("Tempo", text, start);
    }

    /// <summary>"Apply late fees automatically" (off by default): adds the fee to invoices past their grace period, once each, and says so with an Undo.</summary>
    void CheckLateFees()
    {
        if (IsActive && ActionToastShowing) return;   // never replace a toast the person may be about to click: try again on the next tick
        lastLateFees = DateTime.UtcNow;
        var s = State.Data.Settings;
        if (!s.AutoLateFees) return;
        var done = LateFees.ApplyDue(State.Data.Invoices, s, DateTime.UtcNow);
        if (done.Count == 0) return;
        State.Notify();
        var text = done.Count == 1
            ? Loc.F("Late fee of {0} added to {1}", Fmt.Money(done[0].LateFeeAmount, done[0].Currency), done[0].Number)
            : Loc.F("Late fees added to {0} invoices", done.Count);
        Action undo = () => { LateFees.Undo(done); State.Notify(); State.Toast("Late fee removed"); };
        if (IsActive) ShowToastAction(text, Loc.T("Undo"), undo);
        else tray?.Balloon("Tempo", text, undo);   // hidden in the tray: say so, and clicking the notice undoes it
        if (currentKey is "Overview" or "Invoices") current?.Build();
    }

    /// <summary>
    /// Automatic payment reminders: a toast (window open) or a tray notification (hidden) per due invoice, and one summary when several are due.
    /// Clicking it opens the ready reminder email, which the person sends. Nothing is emailed from here.
    /// </summary>
    void CheckPaymentReminders()
    {
        lastPaymentReminders = DateTime.UtcNow;
        var s = State.Data.Settings;
        if (!s.PaymentReminders) return;
        var now = DateTime.UtcNow;
        var local = ReminderLocal.Current;
        local.Prune(State.Data.Invoices.Select(i => i.Id));
        var due = PaymentReminders.Pending(State.Data.Invoices, s, now, State.Tz, local);
        var fresh = PaymentReminders.Notices(due, local, now, State.Tz);
        if (fresh.Count == 0) { ReminderLocal.SaveCurrent(); return; }
        foreach (var n in fresh) local.MarkNoticed(n.Invoice.Id, now);
        ReminderLocal.SaveCurrent();   // a local file: nothing synced changes from here
        string text, label; Action open;
        if (fresh.Count == 1)
        {
            var n = fresh[0]; text = PaymentReminders.Message(n);
            string id = n.Invoice.Id;
            label = Loc.T("Show reminder");
            // the invoice may have been paid, snoozed or changed since the notice: look it up again before acting
            open = () =>
            {
                ShowFull();
                var inv = State.Data.Invoices.FirstOrDefault(i => i.Id == id);
                if (inv == null || !PaymentReminders.Applies(inv, State.Data.Settings)) { ShowToast("This invoice no longer needs a reminder."); return; }
                InvoicesPage.SetTab("Invoices"); Navigate("Invoices");
            };
        }
        else
        {
            text = PaymentReminders.Summary(fresh.Count); label = Loc.T("Open Invoices");
            open = () => { ShowFull(); InvoicesPage.SetTab("Invoices"); Navigate("Invoices"); };
        }
        if (IsActive) ShowToastAction(text, label, open);
        else tray?.Balloon("Tempo", text, open);
        if (currentKey is "Overview" or "Invoices") current?.Build();
    }

    /// <summary>The first reminder check waits for the first sync and payment check (so a payment made elsewhere is seen first), or about 90 seconds.</summary>
    bool PaymentRemindersReady()
    {
        if (lastPaymentReminders != DateTime.MinValue) return true;
        var s = State.Data.Settings;
        bool pay = SecretStore.Has(State.Dir, IntegrationClient.Stripe) || SecretStore.Has(State.Dir, IntegrationClient.Square);
        return PaymentReminders.ReadyToCheck(!string.IsNullOrEmpty(s.SyncFolder), syncDone, pay, stripeDone || squareDone, DateTime.UtcNow - startedUtc);
    }

    DateTime lastRecurringCheck = DateTime.MinValue;
    DateTime lastInbox = DateTime.MinValue;
    void RunRecurring()
    {
        lastRecurringCheck = DateTime.UtcNow;
        var n = RecurringService.RunDue();
        if (n > 0) ShowToast(Loc.F("{0} recurring invoice(s) created. Open Invoices to export them.", n));
    }

    void Min_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    void Max_Click(object sender, RoutedEventArgs e) { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); }
    void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    void ApplyChrome()
    {
        MinBtn.ToolTip = Loc.T("Minimize");
        MaxBtn.ToolTip = Loc.T(WindowState == WindowState.Maximized ? "Restore down" : "Maximize");
        CloseBtn.ToolTip = Loc.T("Close");
        Tagline.Text = Loc.T("Studio time tracker");
        WorkspaceLabel.Text = Loc.T("WORKSPACE");
        MiniTimer.ToolTip = Loc.T("Open timer");
        int i = 1;
        foreach (var (key, title, _) in Pages)
        {
            nav[key].Content = Loc.T(title);
            nav[key].ToolTip = $"{Loc.T(title)} (Ctrl+{i})";
            i++;
        }
    }

    /// <summary>Re-applies the current language to the whole window without restarting.</summary>
    Grid? viewRow;

    /// <summary>Mini timer and pin, rebuilt on a language switch so their words follow it.</summary>
    void BuildViewRow()
    {
        if (viewRow != null) SidebarDock.Children.Remove(viewRow);
        var miniBtn = Ui.Btn("Mini timer", ShowMini, "GlassButton", Icons.Mini, "Mini timer (Ctrl+M)");
        var pinBtn = Ui.Btn("", () => { }, "GlassButton", Icons.Pin, "Keep on top");
        pinBtn.Padding = new Thickness(11, 9, 11, 9);
        pinBtn.Margin = new Thickness(8, 0, 0, 0);
        void PaintPin() => pinBtn.Content = Ui.Icon(Icons.Pin, 16, Topmost ? "AccentBrush" : "MutedBrush");
        PaintPin();
        pinBtn.Click += (_, _) => { Topmost = !Topmost; State.Data.Settings.MainPinned = Topmost; State.Save(); PaintPin(); };
        viewRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        viewRow.ColumnDefinitions.Add(new ColumnDefinition());
        viewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        viewRow.Children.Add(miniBtn);
        Grid.SetColumn(pinBtn, 1); viewRow.Children.Add(pinBtn);
        DockPanel.SetDock(viewRow, Dock.Bottom);
        SidebarDock.Children.Insert(SidebarDock.Children.Count - 1, viewRow);
    }

    void BuildSearchButton()
    {
        if (searchBtn != null) SidebarDock.Children.Remove(searchBtn);
        searchBtn = Ui.Btn("Search…", CommandPalette.Open, "GlassButton", Icons.Search, "Search or jump to…");
        searchBtn.ToolTip += " (Ctrl+K)";
        searchBtn.HorizontalContentAlignment = HorizontalAlignment.Left;
        searchBtn.Margin = new Thickness(0, 0, 0, 18);
        DockPanel.SetDock(searchBtn, Dock.Top);
        SidebarDock.Children.Insert(1, searchBtn);
    }

    public void RefreshLanguage()
    {
        BuildSearchButton();
        BuildViewRow();
        ApplyChrome();
        UpdateMini();
        Navigate(currentKey == "" ? "Overview" : currentKey);
    }

    public void Navigate(string key)
    {
        PageBase page = key switch
        {
            "Projects" => new ProjectsPage(),
            "Clients" => new ClientsPage(),
            "Entries" => new EntriesPage(),
            "Invoices" => new InvoicesPage(),
            "Reports" => new ReportsPage(),
            "Settings" => new SettingsPage(),
            _ => new OverviewPage(),
        };
        page.Build();
        current = page; currentKey = key;
        navigating = true; nav[key].IsChecked = true; navigating = false;
        PageHost.Content = page;
        Scroller.ScrollToTop();

        if (!SystemParameters.ClientAreaAnimation) { PageHost.Opacity = 1; PageHost.RenderTransform = null; return; }   // Windows "Animation effects" off
        PageHost.Opacity = 0;
        var slide = new TranslateTransform(0, 12);
        PageHost.RenderTransform = slide;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
    }

    /// <summary>Switch to the small always-on-top timer (the full window is hidden, nothing is lost).</summary>
    public void ShowMini()
    {
        mini ??= new MiniWindow();
        mini.Prepare();
        Hide();
        mini.Show();
        mini.Activate();
    }

    /// <summary>Back to the full window.</summary>
    public void ShowFull()
    {
        if (mini is { IsVisible: true }) { mini.SavePosition(); mini.Hide(); }
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void OpenInvoiceFor(string projectId)
    {
        InvoicesPage.SetTab("Invoices");
        Navigate("Invoices");
        (current as InvoicesPage)?.SelectProject(projectId);
    }

    void OnChanged()
    {
        UpdateMini();
        if (current is { RebuildOnChange: true } p)
        {
            var off = Scroller.VerticalOffset;
            p.Build();
            Dispatcher.BeginInvoke(() => Scroller.ScrollToVerticalOffset(off), DispatcherPriority.Loaded);
        }
    }

    void OnTick()
    {
        State.Checkpoint(DateTime.UtcNow);   // the running timer's entry stays current, so nothing waits for Stop
        current?.Tick();
        UpdateMini();
        tray?.Update();
        CheckIdle();
        if ((DateTime.UtcNow - lastRecurringCheck).TotalMinutes >= 60) RunRecurring();
        if (State.Data.Settings.CheckUpdates && (DateTime.UtcNow - lastUpdateCheck).TotalHours >= 4) CheckForUpdate();
        TryApplyPending();
        if ((DateTime.UtcNow - lastInbox).TotalMilliseconds >= 900) { lastInbox = DateTime.UtcNow; PollAssistantInbox(); }
        if ((DateTime.UtcNow - lastBackupCheck).TotalHours >= 6) { lastBackupCheck = DateTime.UtcNow; BackupService.RunIfDue(); }
        if (DateTime.UtcNow.Second % 15 == 0) CheckReminders();
        if ((DateTime.UtcNow - lastPaymentReminders).TotalMinutes >= 5 && PaymentRemindersReady()) CheckPaymentReminders();   // first check waits for the first sync and Stripe/Square check
        if ((DateTime.UtcNow - lastLateFees).TotalMinutes >= 5 && PaymentRemindersReady()) CheckLateFees();
        if ((DateTime.UtcNow - lastAutoSend).TotalSeconds >= 60 && State.Data.Settings.AutoSendReminders && PaymentRemindersReady()) { lastAutoSend = DateTime.UtcNow; _ = AutoSendHost.TickAsync(); }   // only this computer, only when switched on (the engine re-checks)
        if (FocusMode.Tick() is string focusMsg) Notify(focusMsg);
        if (!string.IsNullOrEmpty(State.Data.Settings.SyncFolder) && (DateTime.UtcNow - lastSync).TotalMinutes >= 2) { lastSync = DateTime.UtcNow; var syncRun = SyncService.Run(); syncDone = true; if (syncRun is { BlockedRemovals: > 0 } blockedRun && !massDeleteWarned) { massDeleteWarned = true; Notify(Loc.F("Another device deleted {0} items. Open Settings → Sync to review before anything is removed here.", blockedRun.BlockedRemovals)); } }
        if ((DateTime.UtcNow - lastStripe).TotalMinutes >= 15 && SecretStore.Has(State.Dir, IntegrationClient.Stripe)) { lastStripe = DateTime.UtcNow; CheckStripe(); }
        if ((DateTime.UtcNow - lastSquare).TotalMinutes >= 15 && SecretStore.Has(State.Dir, IntegrationClient.Square)) { lastSquare = DateTime.UtcNow; CheckSquare(); }
        if (State.Data.Settings.CalendarFeeds.Count > 0 && (DateTime.UtcNow - lastCalendar).TotalMinutes >= 30) { lastCalendar = DateTime.UtcNow; RefreshCalendars(); }
        ActivityRecorder.Tick();
        if ((DateTime.UtcNow - lastAppRules).TotalSeconds >= 60) CheckAppRules();
        if (State.Running && State.ElapsedMs > 8 * 3600_000L && !longWarned)
        {
            longWarned = true;
            ShowToast("Your timer has been running for over 8 hours. Still working?", true);
        }
        if (!State.Running) longWarned = false;
    }

    /// <summary>Runs changes an AI assistant (Tempo.exe --mcp) left in the inbox, on the live data, and says what happened.</summary>
    void PollAssistantInbox()
    {
        var done = new List<ToolOutcome>();
        McpInbox.Process(State.Dir, DateTime.UtcNow, McpTools.Call, done.Add);
        if (McpInbox.Summarize(done) is { } notice) ShowAssistantNotice(notice);   // one notice per pass, however many changes
    }

    string? pendingNotice;
    System.Windows.Threading.DispatcherTimer? noticeTimer;

    /// <summary>What an assistant changed is never dropped: a balloon when the window is not in front, otherwise a toast that waits its turn behind an Undo toast.</summary>
    void ShowAssistantNotice(string text)
    {
        if (!IsActive || !IsVisible || WindowState == WindowState.Minimized) { tray?.Balloon("Tempo", text); return; }
        if (toastAction != null && ToastBorder.Opacity > 0)
        {
            pendingNotice = pendingNotice == null ? text : pendingNotice + " " + text;   // two passes behind one Undo toast: keep both
            noticeTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
            noticeTimer.Tick -= FlushNotice; noticeTimer.Tick += FlushNotice; noticeTimer.Start();
            return;
        }
        ShowToastCore(text, false);
    }

    void FlushNotice(object? sender, EventArgs e)
    {
        if (toastAction != null && ToastBorder.Opacity > 0) return;
        noticeTimer?.Stop();
        if (pendingNotice is { } t) { pendingNotice = null; if (IsActive && IsVisible) ShowToastCore(t, false); else tray?.Balloon("Tempo", t); }
    }

    void UpdateMini()
    {
        if (!State.HasTimer || currentKey == "Overview") { MiniTimer.Visibility = Visibility.Collapsed; return; }
        MiniTimer.Visibility = Visibility.Visible;
        MiniClock.Text = Fmt.Clock(State.ElapsedMs);
        MiniState.Text = Loc.T(State.Running ? "TIMER RUNNING" : "TIMER PAUSED");
        MiniDot.Opacity = State.Running ? 1 : 0.4;
        var p = State.Proj(State.Data.Timer.ProjectId);
        MiniProject.Text = p?.Name ?? "";
    }

    void MiniTimer_Click(object sender, MouseButtonEventArgs e) => Navigate("Overview");

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.K) { e.Handled = true; CommandPalette.Open(); }
        else if (e.Key == Key.M) { e.Handled = true; ShowMini(); }
        else if (e.Key == Key.Space)
        {
            e.Handled = true;
            ToggleTimerShortcut();
        }
        else if (e.Key >= Key.D1 && e.Key < Key.D1 + Pages.Length)
        {
            e.Handled = true;
            Navigate(Pages[e.Key - Key.D1].Key);
        }
    }

    public void ToggleTimerShortcut()
    {
        if (State.Running) { State.PauseTimer(); ShowToast("Timer paused"); return; }
        var p = State.Proj(State.Data.Timer.ProjectId);
        if (State.HasTimer && p != null) { State.StartTimer(p.Id, State.Data.Timer.Task); ShowToast("Timer resumed"); return; }
        Navigate("Overview");
        ShowToast("Pick a project, then press Start (Ctrl+Space toggles after that).");
    }

    void CheckIdle()
    {
        var mins = State.Data.Settings.IdleMinutes;
        if (mins <= 0 || !State.Running || prompting) { if (!State.Running) idleSince = null; return; }
        var idle = Idle.IdleFor;
        if (idleSince == null && idle >= TimeSpan.FromMinutes(mins)) idleSince = DateTime.UtcNow - idle;
        else if (idleSince != null && idle < TimeSpan.FromSeconds(3))
        {
            var since = idleSince.Value; idleSince = null;
            PromptIdle(since);
        }
    }

    void PromptIdle(DateTime sinceUtc)
    {
        prompting = true;
        try
        {
            
            var away = DateTime.UtcNow - sinceUtc;
            var opts = new[] { "Keep the time", "Remove idle time and keep going", "Remove idle time and stop the timer" };
            var pick = Ui.Combo(opts, opts[1]);
            var body = new StackPanel();
            body.Children.Add(Ui.Text(Loc.F("You were away for {0} (since {1}). Your timer kept running.", Fmt.Hm((long)away.TotalMilliseconds), Fmt.Time(State.ToLocal(sinceUtc))), 14, "MutedBrush", wrap: true).WithMargin(0, 0, 0, 14));
            body.Children.Add(Ui.Field("WHAT SHOULD TEMPO DO?", pick, 6));
            Dialogs.Show("Welcome back", body, "Apply", () =>
            {
                var i = Array.IndexOf(opts, (string)pick.SelectedItem);
                if (i > 0) { State.RemoveIdle(sinceUtc, i == 2); ShowToast(i == 2 ? "Idle time removed and timer saved" : "Idle time removed"); }
                return true;
            }, 460);
        }
        finally { prompting = false; }
    }

    Action? toastAction;
    bool ActionToastShowing => toastAction != null && ToastBorder.Opacity > 0;

    void ToastAction_Click(object sender, RoutedEventArgs e)
    {
        var a = toastAction; toastAction = null;
        ToastBorder.BeginAnimation(OpacityProperty, null); ToastBorder.Opacity = 0; ToastBorder.IsHitTestVisible = false;
        a?.Invoke();
    }

    /// <summary>A toast with one button (used for Undo). It stays a little longer so there is time to click it.</summary>
    public void ShowToastAction(string message, string label, Action action)
    {
        toastAction = action;
        ToastText.Text = message;
        ToastAction.Content = label;
        Announce();
        ToastAction.Visibility = Visibility.Visible;
        ToastBorder.IsHitTestVisible = true;
        ToastDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "GoodBrush");
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(6500))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(6900))));
        a.Completed += (_, _) => { if (ToastBorder.Opacity == 0) { ToastBorder.IsHitTestVisible = false; toastAction = null; } };
        ToastBorder.BeginAnimation(OpacityProperty, a);
    }

    /// <summary>Lets screen readers (Narrator, NVDA) read toasts out loud as they appear.</summary>
    void Announce()
    {
        System.Windows.Automation.AutomationProperties.SetLiveSetting(ToastText, System.Windows.Automation.AutomationLiveSetting.Polite);
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(ToastText) ?? System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(ToastText);
        peer?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    public void ShowToast(string message, bool error = false)
    {
        // a plain toast never wipes an action toast that is still on screen (errors still do)
        if (!error && toastAction != null && ToastBorder.Opacity > 0) return;
        ShowToastCore(message, error);
    }

    void ShowToastCore(string message, bool error)
    {
        ToastAction.Visibility = Visibility.Collapsed; ToastBorder.IsHitTestVisible = false; toastAction = null;
        ToastText.Text = Loc.T(message);
        Announce();
        ToastDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, error ? "WarnBrush" : "GoodBrush");
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(error ? 5200 : 3000))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(error ? 5600 : 3400))));
        ToastBorder.BeginAnimation(OpacityProperty, a);
    }
}
