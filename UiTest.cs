using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Tempo;

/// <summary>
/// Developer check that drives the real UI (Tempo.exe --demo --uitest out.txt, with TEMPO_DATA_DIR set):
/// every page and tab in every language must build without errors, every control must have a name a screen reader
/// can announce, and no "{0}"-style placeholder may be left on screen. Dialogs are rendered, not shown.
/// </summary>
public static class UiTest
{
    static readonly StringBuilder Log = new();
    static int fails, passes;

    static void Check(string name, bool ok, string? detail = null)
    {
        Log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(ok || detail == null ? "" : "  -> " + detail)}");
        if (ok) passes++; else fails++;
    }

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>(); stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop(); yield return n;
            if (n is UIElement { IsVisible: false }) continue;
            for (int i = VisualTreeHelper.GetChildrenCount(n) - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(n, i));
        }
    }

    /// <summary>Controls a screen reader would land on that have no name to read out.</summary>
    static List<string> Unnamed(DependencyObject root)
    {
        var bad = new List<string>();
        foreach (var n in Walk(root))
        {
            if (n is not Control c || !c.IsVisible || !c.Focusable) continue;
            if (c is not (ButtonBase or ComboBox or TextBox)) continue;
            if (c.TemplatedParent is ComboBox) continue;   // the combo's own toggle part
            var peer = UIElementAutomationPeer.CreatePeerForElement(c);
            var name = peer?.GetName() ?? "";
            if (string.IsNullOrWhiteSpace(name)) bad.Add(c.GetType().Name + (c is ContentControl { Content: { } ct } ? $"({ct.GetType().Name})" : ""));
        }
        return bad;
    }

    static string AllText(DependencyObject root) => string.Join("\n", Walk(root).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));

    static List<string> LeftoverPlaceholders(DependencyObject root) =>
        Walk(root).OfType<TextBlock>().Where(t => t.IsVisible && System.Text.RegularExpressions.Regex.IsMatch(t.Text ?? "", @"\{\d\}")).Select(t => t.Text).Take(3).ToList();

    public static async void Run(MainWindow win, string path)
    {
        try
        {
            var pages = new[] { "Overview", "Projects", "Clients", "Entries", "Invoices", "Reports", "Settings" };
            foreach (var lang in Loc.AllLanguages)
            {
                Loc.Set(lang.Code); State.Data.Settings.Language = lang.Code;
                win.RefreshLanguage();
                foreach (var key in pages)
                {
                    var tabs = key switch { "Entries" => new[] { "Entries", "Day", "Timesheet", "Expenses" }, "Invoices" => new[] { "Invoices", "Quotes", "Recurring" }, _ => new[] { "" } };
                    foreach (var tab in tabs)
                    {
                        var label = $"[{lang.Code}] {key}{(tab.Length > 0 && tab != key ? " / " + tab : "")}";
                        try
                        {
                            if (key == "Entries") EntriesPage.SetTab(tab);
                            if (key == "Invoices") InvoicesPage.SetTab(tab);
                            win.Navigate(key);
                            await Task.Delay(120);
                            var root = (FrameworkElement)win.Content; root.UpdateLayout();
                            Check($"{label}: builds", true);
                            if (lang.Code == "en")
                            {
                                var bad = Unnamed(root);
                                Check($"{label}: every control has a screen-reader name", bad.Count == 0, string.Join(", ", bad.Distinct().Take(6)));
                            }
                            var ph = LeftoverPlaceholders(root);
                            Check($"{label}: no unfilled {{0}} placeholders", ph.Count == 0, string.Join(" | ", ph));
                        }
                        catch (Exception ex) { Check($"{label}: builds", false, ex.GetType().Name + ": " + ex.Message); }
                    }
                }
            }
            Loc.Set("de"); State.Data.Settings.Language = "de"; win.RefreshLanguage(); win.UpdateLayout();
            var sideNames = Walk(win).OfType<Button>().Select(System.Windows.Automation.AutomationProperties.GetName).ToList();
            Check("sidebar: the mini timer and pin buttons follow a language switch", sideNames.Contains(Loc.T("Mini timer (Ctrl+M)")) && sideNames.Contains(Loc.T("Keep on top")), string.Join(" | ", sideNames.Take(8)));
            Loc.Set("en"); State.Data.Settings.Language = "en"; win.RefreshLanguage();
            EntriesPage.SetTab("Entries"); InvoicesPage.SetTab("Invoices");

            // deadlines: the Overview lists projects that are due, and a project card shows its milestone progress
            win.Navigate("Overview"); await Task.Delay(120);
            var ovText = AllText((FrameworkElement)win.Content);
            var dueP = Schedule.DueSoon(State.Data.Projects, State.TodayLocal, 5).FirstOrDefault();
            Check("overview: Due soon card lists the soonest project", dueP != null && ovText.Contains("Due soon") && ovText.Contains(dueP.Name), ovText.Length > 0 ? "" : "no text");
            win.Navigate("Projects"); await Task.Delay(120);
            var prText = AllText((FrameworkElement)win.Content);
            Check("projects: cards show milestone progress and the due pill", System.Text.RegularExpressions.Regex.IsMatch(prText, @"\d of \d milestones") && System.Text.RegularExpressions.Regex.IsMatch(prText, @"Due (today|tomorrow|in \d+ days)|Overdue by"));

            // dialogs, rendered to files instead of shown
            Dialogs.CaptureDir = System.IO.Path.GetDirectoryName(path);
            void Dlg(string name, Action open) { try { Dialogs.CaptureTag = "uitest-" + name; open(); Check($"dialog {name}: opens", true); } catch (Exception ex) { Check($"dialog {name}: opens", false, ex.Message); } }
            Dlg("project", () => ProjectsPage.EditProject(State.Data.Projects.FirstOrDefault()));
            Dlg("new-project", () => ProjectsPage.EditProject(null));
            Dlg("client", () => ClientsPage.EditClient(State.Data.Clients.FirstOrDefault()));
            Dlg("entry", () => EntriesPage.EditEntry(State.Data.Sessions.FirstOrDefault()));
            Dlg("new-entry", () => EntriesPage.EditEntry(null));
            Dlg("split", () => EntryDialogs.Split(State.Data.Sessions.First()));
            Dlg("expense", () => ExpensesView.Edit(null));
            {
                var twice = new Invoice { Number = "INV-TWIN", Status = "Issued", Currency = "USD", Language = "en", TimeZoneId = State.Tz.Id };
                var when = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
                foreach (var at in new[] { when.AddDays(-9), when, when }) twice.Payments.Add(new Payment { DateUtc = at, Amount = 50m, Method = "Cash" });
                Check("receipt picker: the newest payment is preselected even when two read the same", InvoicesPage.ReceiptPicker(twice, Statements.PaymentsOf(twice)).SelectedIndex == 2);
                var labels = InvoicesPage.ReceiptPicker(twice, Statements.PaymentsOf(twice)).Items.Cast<string>().ToList();
                Check("receipt picker: two payments that read the same are told apart", labels.Distinct().Count() == 3 && !labels[0].Contains('('), string.Join(" | ", labels));
                var first = Ui.Input("", ""); var bad = Ui.Input("31/31", "");
                var form = new StackPanel(); form.Children.Add(first); form.Children.Add(bad);
                var host = new Window { Content = form, Left = -6000, Top = 0, Width = 300, Height = 200, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                host.Show(); first.Focus();
                Dialogs.SetError(Dialogs.ErrorLabel(), "Date should look like 2026-11-30.", bad);
                Check("dialog error: the cursor moves to the field to fix, with its text selected", System.Windows.Input.FocusManager.GetFocusedElement(host) == bad && bad.SelectedText == "31/31");
                var addLine = new Button { Content = "Add" }; var group = new StackPanel(); group.Children.Add(addLine); form.Children.Add(group);
                host.UpdateLayout();
                Dialogs.SetError(Dialogs.ErrorLabel(), "Add at least one line item.", group);
                Check("dialog error: a group of controls gets the cursor on its first one", System.Windows.Input.FocusManager.GetFocusedElement(host) == addLine);
                host.Close();
                // renamed rather than selected: choosing a project in the mini timer really switches the running timer
                var names = State.ActiveProjects.Select(x => (Project: x, x.Name)).ToList();
                foreach (var n in names) n.Project.Name = "A project with a very long name that cannot fit in the mini timer";
                var mini = new MiniWindow { Left = -6000, Top = 0, ShowInTaskbar = false };
                mini.Show(); mini.UpdateLayout();
                IEnumerable<DependencyObject> Under(DependencyObject n) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(n)).Select(i => VisualTreeHelper.GetChild(n, i)).SelectMany(c => new[] { c }.Concat(Under(c)));
                var pick = Under(mini).OfType<ComboBox>().First();
                var label = Under(pick).OfType<TextBlock>().First(); var arrow = Under(pick).OfType<System.Windows.Shapes.Path>().First();
                var labelRight = label.TransformToAncestor(pick).Transform(new Point(label.ActualWidth, 0)).X;
                var arrowLeft = arrow.TransformToAncestor(pick).Transform(new Point(0, 0)).X;
                Check("mini timer: a long project name stops short of the drop-down arrow and ends in an ellipsis", labelRight <= arrowLeft && label.TextTrimming == TextTrimming.CharacterEllipsis, $"{labelRight} vs {arrowLeft}");
                var silent = Unnamed(mini);
                Check("mini timer: every control has a name a screen reader can read", silent.Count == 0, string.Join(", ", silent));
                mini.Shutdown();
                foreach (var n in names) n.Project.Name = n.Name;
            }
            Dialogs.CaptureDir = null;

            // with a (fake) GitHub token saved: the task picker button appears and the Settings card shows "Connected".
            // Nothing is fetched: the picker only calls GitHub when it's clicked.
            var realKey = SecretStore.Get(State.Dir, IntegrationClient.GitHub);   // put back whatever was there before
            SecretStore.Set(State.Dir, IntegrationClient.GitHub, "test-token-not-real");
            // Square too (nothing is fetched until a button is clicked); one invoice pretends it was already sent
            var realSquare = SecretStore.Get(State.Dir, IntegrationClient.Square);
            SecretStore.Set(State.Dir, IntegrationClient.Square, "test-token-not-real");
            var openInvs = State.Data.Invoices.Where(i => i.Kind == "Invoice" && i.Status == "Issued" && i.AmountPaid == 0).ToList();
            var sentInv = openInvs.Skip(1).FirstOrDefault();
            if (sentInv != null) { sentInv.SquareInvoiceId = "inv:uitest"; sentInv.SquareStatus = "UNPAID"; sentInv.SquareSandbox = State.Data.Settings.SquareSandbox; }
            foreach (var key in new[] { "Overview", "Settings", "Invoices" })
            {
                try
                {
                    win.Navigate(key); await Task.Delay(150);
                    var root = (FrameworkElement)win.Content; root.UpdateLayout();
                    var bad = Unnamed(root);
                    Check($"[connected] {key}: builds, every control named", bad.Count == 0, string.Join(", ", bad.Distinct().Take(6)));
                    if (key == "Invoices")
                    {
                        var texts = AllText(root);
                        var names = string.Join("\n", Walk(root).OfType<ButtonBase>().Select(bb => UIElementAutomationPeer.CreatePeerForElement(bb)?.GetName() ?? ""));
                        Check("[connected] Invoices: open invoices offer Send with Square", openInvs.Count == 0 || names.Contains("Send with Square"));
                        Check("[connected] Invoices: a sent invoice offers Square's payment page", sentInv == null || names.Contains("Open Square's payment page"));
                        Check("[connected] Invoices: a sent invoice shows Square's status", sentInv == null || texts.Contains(IntegrationsUi.SquareStatusText("UNPAID")));
                    }
                }
                catch (Exception ex) { Check($"[connected] {key}: builds", false, ex.Message); }
            }
            if (sentInv != null) { sentInv.SquareInvoiceId = ""; sentInv.SquareStatus = ""; }
            SecretStore.Set(State.Dir, IntegrationClient.Square, realSquare);
            Dialogs.CaptureDir = System.IO.Path.GetDirectoryName(path);
            Dlg("entry-with-picker", () => EntriesPage.EditEntry(null));
            Dialogs.CaptureDir = null;
            SecretStore.Set(State.Dir, IntegrationClient.GitHub, realKey);

            // command palette opens, filters and closes
            win.Navigate("Overview");
            CommandPalette.Open();
            await Task.Delay(150);
            var paletteOpen = win.RootGridPublic.Children.OfType<Grid>().Any(g => Panel.GetZIndex(g) == 300);
            CommandPalette.Open();
            await Task.Delay(50);
            Check("command palette opens and closes", paletteOpen && win.RootGridPublic.Children.OfType<Grid>().All(g => Panel.GetZIndex(g) != 300));

            // the real, modal Record payment dialog: removing a payment offers Undo inside it, and Undo refreshes the list and balance
            var payInv = State.Data.Invoices.FirstOrDefault(i => i.Kind == "Invoice" && i.Payments.Count > 0);
            if (payInv == null) Check("record payment dialog: demo data has an invoice with a payment", false);
            else
            {
                var firstPay = payInv.Payments[0].Amount; int payCount = payInv.Payments.Count; var payStatus = payInv.Status; var payBalance = payInv.Balance;
                string step = "start"; bool ok = false; string t1 = "", t2 = "", t3 = "";
                static Button? ByName(DependencyObject root, string name) => Walk(root).OfType<Button>().FirstOrDefault(b => UIElementAutomationPeer.CreatePeerForElement(b)?.GetName() == Loc.T(name));
                static void Press(Button b) => ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
                var driver = Application.Current.Dispatcher.InvokeAsync(async () =>
                {
                    Window? dlg = null;
                    try
                    {
                        await Task.Delay(500);
                        dlg = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.Title == Loc.T("Record payment"));
                        step = "find dialog"; var root = (FrameworkElement)dlg!.Content;
                        step = "remove"; Press(ByName(root, "Remove payment")!); await Task.Delay(300);
                        t1 = AllText(root);
                        var png = new System.Windows.Media.Imaging.RenderTargetBitmap((int)dlg.ActualWidth, (int)dlg.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                        png.Render(root); var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(png));
                        using (var f = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "dialog-payment-removed.png"))) enc.Save(f);
                        step = "undo"; Press(ByName(root, "Undo")!); await Task.Delay(300);
                        t2 = AllText(root);
                        ok = true;
                    }
                    catch (Exception ex) { t3 = ex.Message; }
                    finally { if (dlg != null) dlg.DialogResult = false; }
                });
                InvoicesPage.RecordPayment(payInv);
                await driver;
                Check("record payment dialog: driven (" + step + ")", ok, t3);
                Check("record payment dialog: removing shows 'Payment removed' and an Undo button, and the balance grows", ok && t1.Contains(Loc.T("Payment removed")) && t1.Contains(Loc.T("Balance due") + ": " + Fmt.Money(payBalance + firstPay, payInv.Currency)), t1);
                Check("record payment dialog: Undo brings the payment back (list, status, balance)", ok && payInv.Payments.Count == payCount && payInv.Status == payStatus && payInv.Balance == payBalance && !t2.Contains(Loc.T("Payment removed")), t2);
            }

            // paid outside Tempo: the labeled button opens a dialog, and the date typed there is the date the invoice was paid
            var open = State.Data.Invoices.FirstOrDefault(i => i.Kind == "Invoice" && i.Status == "Issued" && i.Balance > 0);
            if (open == null) Check("mark as paid: demo data has an unpaid invoice", false);
            else
            {
                win.Navigate("Invoices");
                await Task.Delay(400);
                static IEnumerable<Button> Labeled(DependencyObject root) => Walk(root).OfType<Button>().Where(b => b.IsVisible && AllText(b) == Loc.T("Mark as paid"));
                var button = Labeled(win).FirstOrDefault();
                Check("mark as paid: each unpaid invoice has a button that says so", button != null);
                void Shot(FrameworkElement el, string file)
                {
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(el); var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using var f = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, file)); enc.Save(f);
                }
                button?.BringIntoView();
                await Task.Delay(400);
                Shot((FrameworkElement)win.Content, "invoice-history.png");
                var count = State.Data.Invoices.Count(i => i.Status == "Paid");
                var driver = Application.Current.Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(500);
                    var dlg = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.Title == Loc.T("Mark as paid"));
                    if (dlg == null) return;
                    var root = (FrameworkElement)dlg.Content;
                    Walk(root).OfType<TextBox>().First().Text = "2026-09-03";
                    Shot(root, "dialog-mark-paid.png");
                    ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(Labeled(dlg).First()).GetPattern(PatternInterface.Invoke)).Invoke();
                    await Task.Delay(300);
                    if (dlg.IsVisible) dlg.DialogResult = false;
                });
                var target = (Invoice?)null;
                var before = State.Data.Invoices.Where(i => i.Status == "Issued").ToList();
                if (button != null) ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(1500);
                await driver;
                target = before.FirstOrDefault(i => i.Status == "Paid");
                Check("mark as paid: the dialog's date becomes the paid date", target != null && State.Data.Invoices.Count(i => i.Status == "Paid") == count + 1 && target.PaidUtc is DateTime pd && State.ToLocal(pd).Date == new DateTime(2026, 9, 3), target?.PaidUtc?.ToString("u") ?? "not paid");
            }
            {
                var fetch = UpdateService.Fetch; var download = UpdateService.Download;
                const string at = "https://github.com/ColeDonMedia/tempo-time-tracker/releases/";
                string Release(string v) => $"{{\"tag_name\":\"v{v}\",\"html_url\":\"{at}tag/v{v}\",\"assets\":[" + string.Join(",", new[] { "Tempo.exe", $"Tempo-Setup-{v}.exe", "SHA256SUMS.txt" }.Select(n => $"{{\"name\":\"{n}\",\"browser_download_url\":\"{at}download/v{v}/{n}\"}}")) + "]}";
                State.Data.Settings.CheckUpdates = false;
                win.Navigate("Settings"); await Task.Delay(200);
                Button? Now() => Walk(win).OfType<Button>().FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "CheckNow");
                string Said() => Walk(win).OfType<TextBlock>().FirstOrDefault(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "UpdateStatus")?.Text ?? "";
                // Invoke is queued below rendering, so a busy machine runs it late: wait for the click to arrive, not for a fixed time.
                async Task Click()
                {
                    if (Now() is not { IsEnabled: true } b) return;
                    var arrived = new TaskCompletionSource();
                    RoutedEventHandler seen = (_, _) => arrived.TrySetResult();
                    b.Click += seen;
                    ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
                    await Task.WhenAny(arrived.Task, Task.Delay(10000));
                    b.Click -= seen;
                    await Task.Delay(300);
                }
                Check("updates: the About card has a 'Check for updates' button, usable with automatic checks off", Now() is { IsEnabled: true });
                UpdateService.Fetch = () => Task.FromResult(Release(UpdateService.CurrentVersion)); await Click();
                Check("updates: on the latest version it says so", Said().Contains("latest version") && Said().Contains(UpdateService.CurrentVersion), Said());
                UpdateService.Fetch = () => Task.FromException<string>(new System.Net.Http.HttpRequestException("offline")); await Click();
                Check("updates: a failed check says so, not 'up to date'", Said().StartsWith("Couldn't check"), Said());
                var fetched = new List<ReleaseAssets>();
                UpdateService.Fetch = () => Task.FromResult(Release("99.0.0"));
                UpdateService.Download = a => { fetched.Add(a); return Task.FromResult<(string, string)?>(null); };
                await Click();
                Check("updates: a newer release is downloaded for installing straight away", fetched.Count == 1 && fetched[0].InstallerName == "Tempo-Setup-99.0.0.exe", fetched.Count.ToString());
                Check("updates: a failed download is reported and the button works again", Said().Contains("couldn't be downloaded") && Now() is { IsEnabled: true }, Said());
                var hold = new TaskCompletionSource<(string, string)?>();
                UpdateService.Download = a => { fetched.Add(a); return hold.Task; };
                await Click();
                Check("updates: the button is busy while downloading, so a second download can't start", fetched.Count == 2 && Now() is { IsEnabled: false }, $"{fetched.Count} {Said()}");
                await Click();
                Check("updates: a second click during a download is ignored", fetched.Count == 2, fetched.Count.ToString());
                win.Navigate("Overview"); await Task.Delay(120); win.Navigate("Settings"); await Task.Delay(200); await Click();
                Check("updates: coming back to Settings mid-download joins it instead of starting another", fetched.Count == 2, fetched.Count.ToString());
                hold.SetResult(null); await Task.Delay(300);
                UpdateService.Fetch = () => Task.FromResult($"{{\"tag_name\":\"v99.0.0\",\"html_url\":\"{at}tag/v99.0.0\",\"assets\":[]}}"); await Click();
                Check("updates: a release with nothing for this copy is offered, not reported as a failed download", Said().Contains("99.0.0") && !Said().Contains("couldn't be downloaded") && fetched.Count == 2, Said());
                Check("updates: the release page is offered", Walk(win).OfType<Button>().Any(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "ViewRelease" && b.IsVisible));
                var opened = new List<string>(); var openUrl = MainWindow.OpenUrl; MainWindow.OpenUrl = opened.Add;
                var bad = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tempo-uitest-badupdate-" + Guid.NewGuid().ToString("N") + ".exe");
                System.IO.File.WriteAllText(bad, "not an installer");
                UpdateService.Fetch = () => Task.FromResult(Release("99.0.0"));
                UpdateService.Download = a => Task.FromResult<(string, string)?>((bad, new string('0', 64)));
                await Click();
                Check("updates: an update that can't be applied says so and offers the release page, without opening a browser", Said().Contains("Couldn't update") && opened.Count == 0 && Walk(win).OfType<Button>().Any(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "ViewRelease" && b.IsVisible), $"{Said()} / opened {opened.Count}");
                System.IO.File.WriteAllText(bad, "not an installer");
                var slow = new TaskCompletionSource<(string, string)?>();
                UpdateService.Download = a => slow.Task;
                await Click();
                var typing = new Window { Owner = win, Width = 240, Height = 120 }; typing.Show();
                slow.SetResult((bad, new string('0', 64))); await Task.Delay(700);
                Check("updates: nothing is installed while a dialog is open, so what's typed there isn't lost", !Said().Contains("Couldn't update") && System.IO.File.Exists(bad), Said());
                typing.Close(); await Task.Delay(1200);
                Check("updates: the install goes ahead once the dialog closes", Said().Contains("Couldn't update") && opened.Count == 0, Said());
                MainWindow.OpenUrl = openUrl;
                UpdateService.Fetch = async () => { await Task.Delay(100); return Release(UpdateService.CurrentVersion); };
                var focusable = Now()!; focusable.Focus(); var hadFocus = focusable.IsKeyboardFocused; await Click();
                Check("updates: the button keeps keyboard focus after checking", hadFocus && focusable.IsKeyboardFocused, $"had {hadFocus}, has {focusable.IsKeyboardFocused}");
                Check("updates: checking by hand leaves automatic checks off", !State.Data.Settings.CheckUpdates);
                if (Now() is { } shown)
                {
                    shown.BringIntoView(); await Task.Delay(300);
                    var el = (FrameworkElement)win.Content;
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(el); var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using var f = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "about-updates.png")); enc.Save(f);
                }
                UpdateService.Fetch = fetch; UpdateService.Download = download;
            }
        }
        catch (Exception ex) { Check("ui test ran", false, ex.ToString()); }
        Log.AppendLine(fails == 0 ? $"ALL PASSED ({passes})" : $"{fails} FAILED");
        System.IO.File.WriteAllText(path, Log.ToString());
        Application.Current.Shutdown();
    }
}
