using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Tempo;

/// <summary>Windows 11 Mica / Acrylic system backdrop with a solid fallback for older builds.</summary>
public static class Backdrop
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins m);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [StructLayout(LayoutKind.Sequential)] struct Margins { public int L, R, T, B; }
    const int GWL_STYLE = -16; const long WS_SYSMENU = 0x00080000;

    /// <summary>
    /// With the glass frame extended over the whole window, Windows paints its own minimize / maximize / close
    /// buttons under ours. They line up only in the normal state; maximized, ours move inside the screen edge
    /// and both sets show (a doubled, ghosted look). Without WS_SYSMENU Windows draws no caption buttons.
    /// </summary>
    static void NativeCaptionButtons(IntPtr h, bool show)
    {
        var style = GetWindowLongPtr(h, GWL_STYLE).ToInt64();
        var want = show ? style | WS_SYSMENU : style & ~WS_SYSMENU;
        if (want != style) SetWindowLongPtr(h, GWL_STYLE, new IntPtr(want));
    }

    public static bool Supported => Environment.OSVersion.Version.Build >= 22621;

    static bool TransparencyOn()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("EnableTransparency") is not int v || v != 0;
        }
        catch { return true; }
    }

    public static void Apply(Window w)
    {
        if (w is MiniWindow) return;                                  // draws its own rounded glass card
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        int dark = App.IsDark ? 1 : 0;
        DwmSetWindowAttribute(h, 20, ref dark, 4);                    // immersive dark title bar
        int noColor = unchecked((int)0xFFFFFFFE);                        // DWMWA_COLOR_NONE: caption shows the backdrop, not the accent colour
        DwmSetWindowAttribute(h, 35, ref noColor, 4);
        int text = App.IsDark ? 0x00FAF4EE : 0x0033220E;              // caption text colour, COLORREF 0x00BBGGRR
        DwmSetWindowAttribute(h, 36, ref text, 4);
        int round = 2;                                                // DWMWCP_ROUND: soft corners, also on borderless windows
        DwmSetWindowAttribute(h, 33, ref round, 4);

        var mode = State.Data.Settings.Backdrop;
        var src = HwndSource.FromHwnd(h);
        // High contrast and "transparency effects off" both mean: no see-through glass behind text.
        if (!Supported || mode == "Solid" || SystemParameters.HighContrast || !TransparencyOn() || src?.CompositionTarget == null)
        {
            var none = new Margins();
            DwmExtendFrameIntoClientArea(h, ref none);
            w.SetResourceReference(Window.BackgroundProperty, "BgBrush");
            NativeCaptionButtons(h, true);
            return;
        }
        int type = mode == "Acrylic" ? 3 : 2;                         // DWMSBT_TRANSIENTWINDOW / DWMSBT_MAINWINDOW
        DwmSetWindowAttribute(h, 38, ref type, 4);
        src.CompositionTarget.BackgroundColor = Colors.Transparent;
        var all = new Margins { L = -1, R = -1, T = -1, B = -1 };
        DwmExtendFrameIntoClientArea(h, ref all);
        w.Background = Brushes.Transparent;
        NativeCaptionButtons(h, false);
    }
}
