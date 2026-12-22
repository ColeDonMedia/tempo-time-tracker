using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Tempo;

/// <summary>
/// The compact view: a 200 × 100 borderless glass window with the clock, start/pause/stop and a project picker
/// (plus pin and "full view" buttons). Picking another project saves the running session and starts the new
/// project's timer straight away. Drag it by any empty part of its surface. The task text is edited in the full view.
/// </summary>
public sealed class MiniWindow : Window
{
    public const double MiniWidth = 200, MiniHeight = 100, Radius = 16;

    TextBlock clock = null!;
    ComboBox combo = null!;
    Border status = null!;
    TextBlock statusText = null!;
    bool building, allowClose;
    DateTime statusUntil;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public MiniWindow()
    {
        Title = "Tempo";
        Width = MiniWidth;
        Height = MiniHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        FontSize = 12;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        this.SetResourceReference(ForegroundProperty, "TextBrush");
        Icon = Ui.LogoBitmap(32);
        Topmost = State.Data.Settings.MiniPinned;
        WindowStartupLocation = WindowStartupLocation.Manual;

        // Drawn by Tempo itself (not the system backdrop) so the corners can be properly rounded.
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        PreviewKeyDown += OnKey;
        State.Changed += () => Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Build(); }), DispatcherPriority.Background);
        State.ToastRequested += (msg, _) => { if (IsVisible) Say(msg); };
        tick.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) => { if (IsVisible) { Build(); tick.Start(); } else tick.Stop(); };
        Closing += (_, e) =>
        {
            if (allowClose || Dispatcher.HasShutdownStarted) return;
            e.Cancel = true;                      // Alt+F4 means "back to the full view", not "quit"
            MainWindow.Instance.ShowFull();
        };
        Build();
    }

    /// <summary>Places the window where it was last (or the bottom-right corner) and keeps it on screen.</summary>
    public void Prepare()
    {
        var s = State.Data.Settings;
        var wa = SystemParameters.WorkArea;
        double left = s.MiniLeft ?? wa.Right - MiniWidth - 24;
        double top = s.MiniTop ?? wa.Bottom - MiniHeight - 24;
        Left = Math.Max(wa.Left, Math.Min(left, wa.Right - MiniWidth));
        Top = Math.Max(wa.Top, Math.Min(top, wa.Bottom - MiniHeight));
        Topmost = s.MiniPinned;
    }

    public void SavePosition()
    {
        if (!IsVisible) return;
        State.Data.Settings.MiniLeft = Left;
        State.Data.Settings.MiniTop = Top;
        State.Save();
    }

    public void Shutdown() { SavePosition(); allowClose = true; Close(); }

    // ---------------------------------------------------------------- UI
    void Build()
    {
        building = true;
        var d = State.Data;
        var projects = State.ActiveProjects.ToList();
        var locked = State.Proj(d.Timer.ProjectId);
        if (locked != null && !projects.Contains(locked)) projects.Add(locked);

        var root = new Grid();
        root.Children.Add(Glow("Blob1C", "Blob1T", HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(-110, -130, 0, 0)));
        root.Children.Add(Glow("Blob2C", "Blob2T", HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, -120, -140)));

        var col = new Grid { Margin = new Thickness(10, 8, 10, 8) };
        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });

        // ---- row 1: clock + start/pause + stop
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        clock = new TextBlock { FontSize = 23, FontWeight = FontWeights.SemiBold, Text = "0h 00m", VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Documents.Typography.SetNumeralAlignment(clock, FontNumeralAlignment.Tabular);
        top.Children.Add(clock);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var main = State.Running
            ? Ui.Btn("", ToggleTimer, "GlassButton", Icons.Pause, "Pause")
            : Ui.Btn("", ToggleTimer, "PrimaryButton", Icons.Play, State.HasTimer ? "Resume" : "Start timer");
        main.Padding = new Thickness(7); main.IsEnabled = projects.Count > 0;
        tools.Children.Add(main);
        var stop = Ui.Btn("", StopAndSave, "GlassButton", Icons.Stop, "Stop & save");
        stop.Padding = new Thickness(7); stop.Margin = new Thickness(4, 0, 0, 0);
        stop.IsEnabled = State.HasTimer;
        tools.Children.Add(stop);
        Grid.SetColumn(tools, 1); top.Children.Add(tools);
        col.Children.Add(top);

        // ---- row 3: project picker + pin + full view
        var bottom = new Grid();
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        combo = Ui.Combo(projects, locked ?? projects.FirstOrDefault());
        combo.FontSize = 12;
        combo.Padding = new Thickness(8, 0, 30, 0);   // the arrow sits 24px in from the right
        var shown = new FrameworkElementFactory(typeof(TextBlock));
        shown.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        shown.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        combo.ItemTemplate = new DataTemplate { VisualTree = shown };
        System.Windows.Automation.AutomationProperties.SetName(combo, Loc.T("Project"));
        combo.Height = 30;
        combo.VerticalContentAlignment = VerticalAlignment.Center;
        combo.IsEnabled = projects.Count > 0;
        combo.ToolTip = Loc.T("Switching projects saves the running session and starts the new one.");
        combo.SelectionChanged += (_, _) => { if (!building && combo.SelectedItem is Project p) Switch(p); };
        bottom.Children.Add(combo);
        var small = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        small.Children.Add(PinButton());
        var expand = Ui.IconBtn(Icons.Expand, "Full view", () => MainWindow.Instance.ShowFull());
        expand.Padding = new Thickness(4);
        small.Children.Add(expand);
        Grid.SetColumn(small, 1); bottom.Children.Add(small);
        Grid.SetRow(bottom, 2); col.Children.Add(bottom);

        // ---- transient message, shown over the picker row
        statusText = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        statusText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        status = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 0, 8, 0), Visibility = Visibility.Collapsed, Child = statusText };
        status.SetResourceReference(Border.BackgroundProperty, "PopupBrush");
        Grid.SetRow(status, 2); col.Children.Add(status);

        root.Children.Add(col);
        root.MouseLeftButtonDown += Drag;

        // Rounded glass card: the glows are clipped to the same corners as the border.
        root.Clip = new RectangleGeometry(new Rect(0, 0, MiniWidth - 2, MiniHeight - 2), Radius - 1, Radius - 1);
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Radius), Child = root };
        frame.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        frame.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        Content = frame;
        building = false;
        Tick();
    }

    /// <summary>Drag the window from any empty area (not from buttons or the project list).</summary>
    void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        for (var d = e.OriginalSource as DependencyObject; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase or TextBoxBase or ComboBox or Popup) return;
        try { DragMove(); } catch { }
    }

    static Ellipse Glow(string c, string t, HorizontalAlignment h, VerticalAlignment v, Thickness m)
    {
        var br = new RadialGradientBrush();
        br.GradientStops.Add(new GradientStop((Color)Application.Current.FindResource(c), 0));
        br.GradientStops.Add(new GradientStop((Color)Application.Current.FindResource(t), 1));
        return new Ellipse { Width = 260, Height = 260, HorizontalAlignment = h, VerticalAlignment = v, Margin = m, Fill = br, IsHitTestVisible = false };
    }

    Button PinButton()
    {
        var b = Ui.Btn("", () => { }, "IconButton", Icons.Pin, "Keep on top");
        b.Padding = new Thickness(4);
        void Paint() => b.Content = Ui.Icon(Icons.Pin, 16, Topmost ? "AccentBrush" : "MutedBrush");
        Paint();
        b.Click += (_, _) =>
        {
            Topmost = !Topmost;
            State.Data.Settings.MiniPinned = Topmost;
            State.Save();
            Paint();
        };
        return b;
    }

    // ---------------------------------------------------------------- behaviour
    void ToggleTimer()
    {
        var d = State.Data;
        if (State.Running) { State.PauseTimer(); return; }
        if (combo.SelectedItem is not Project p) { State.Toast("Choose a project first", true); return; }
        State.StartTimer(p.Id, d.Timer.Task);
    }

    void StopAndSave()
    {
        var d = State.Data;
        var ms = State.ElapsedMs;
        var p = State.Proj(d.Timer.ProjectId);
        var s = State.StopTimer();
        State.Toast(s != null ? Loc.F("Saved {0} to {1}", Fmt.Hm(ms), p?.Name) : "Timer cleared (under 1 second)");
    }

    /// <summary>Choosing a different project: save what's running, then carry on tracking the new one.</summary>
    static void Switch(Project p) => State.SwitchProject(p);

    void Say(string msg)
    {
        if (statusText == null) return;
        statusText.Text = msg;
        status.Visibility = Visibility.Visible;
        statusUntil = DateTime.UtcNow.AddSeconds(2.5);
    }

    void Tick()
    {
        if (clock == null) return;
        clock.Text = Fmt.ClockHm(State.ElapsedMs);
        clock.SetResourceReference(TextBlock.ForegroundProperty, State.Running ? "TextBrush" : "MutedBrush");
        clock.ToolTip = Loc.T(State.Running ? "TIMER RUNNING" : State.HasTimer ? "TIMER PAUSED" : "READY WHEN YOU ARE");
        if (status.Visibility == Visibility.Visible && DateTime.UtcNow >= statusUntil) status.Visibility = Visibility.Collapsed;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.M) { e.Handled = true; MainWindow.Instance.ShowFull(); }
        else if (e.Key == Key.Space) { e.Handled = true; ToggleTimer(); }
    }
}
