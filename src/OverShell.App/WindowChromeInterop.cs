using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace OverShell.App;

/// <summary>Which Windows 11 system backdrop to draw behind the window chrome.</summary>
internal enum BackdropKind
{
    None = 0,

    /// <summary>Mica — wallpaper-tinted, does not show windows behind. Microsoft's pick for main windows.</summary>
    Mica = 2,

    /// <summary>Acrylic — stronger blur that *does* show what is behind the window.</summary>
    Acrylic = 3,

    /// <summary>Mica Alt — the tabbed-window variant, slightly stronger tint than Mica.</summary>
    MicaAlt = 4,
}

/// <summary>
/// Opts into the Windows 11 window presentation we still want even though the caption
/// is drawn by us: rounded corners, dark chrome, a muted border, and a system backdrop
/// behind the translucent parts of the chrome.
/// </summary>
internal static class WindowChromeInterop
{
    [DllImport("user32.dll")]
    private static extern nint SetActiveWindow(nint hwnd);

    /// <summary>Switch the active window on this dispatcher after an explicit in-app
    /// choice. Window.Activate asks for system foreground permission; the local handoff
    /// must work even when Windows does not grant that request.</summary>
    internal static void ActivateLocal(Window target)
    {
        if (!target.IsVisible || !target.IsEnabled || target.WindowState == WindowState.Minimized || target.IsActive) return;
        var hwnd = new WindowInteropHelper(target).Handle;
        if (hwnd != 0) _ = SetActiveWindow(hwnd);
    }

    private enum Attribute
    {
        UseImmersiveDarkMode = 20,
        WindowCornerPreference = 33,
        BorderColor = 34,
        CaptionColor = 35,
        TextColor = 36,
        SystemBackdropType = 38,
    }

    private enum CornerPreference
    {
        Round = 2,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    private const int GwlStyle = -16;
    private const long WsClipChildren = 0x02000000;

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    private const int WmNcActivate = 0x0086;

    /// <summary>
    /// Keeps the frame "active" for DWM while the window is not (12.25). DWM paints its material
    /// for the active window only and a flat fallback behind the others, and it takes the window's
    /// state from WM_NCACTIVATE as DefWindowProc processes it. Answering with wParam TRUE whatever
    /// was asked - lParam -1 as WPF's WindowChrome does, so nothing is painted over the caption -
    /// keeps the frame active, and the acrylic stays behind an inactive window the way Windows
    /// Terminal's does; measured over lime: a plain window reads the blur while active and DWM's
    /// grey the moment another window is active, and with this answer the blur in both. Needs
    /// WindowStyle None: with the caption style kept, DWM shows the fallback regardless. Hooks
    /// added later run first, so this one, added after the chrome's, is the one that answers.
    /// </summary>
    public static void HookNcActivate(Window window)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource source)
        {
            return;
        }

        source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg != WmNcActivate)
            {
                return IntPtr.Zero;
            }

            handled = true;
            return DefWindowProc(hwnd, msg, (IntPtr)1, (IntPtr)(-1));
        });
    }

    /// <summary>
    /// Whether the window clips its child windows out of its own painting. WPF sets it, and for an
    /// opaque HWND terminal it is right. A composed terminal body (12.20) needs it off: its child
    /// HWND has no pixels, and with clipping on, whatever WPF painted under that rectangle before
    /// the child covered it - a background, the margin ring at an earlier size - stays in the
    /// window's surface as a ghost under the translucent terminal, because WPF can never repaint
    /// there. With clipping off WPF repaints the whole client every frame; the child has nothing
    /// to lose to that, and the composition visual sits above both.
    /// </summary>
    private static void SetClipsChildren(IntPtr handle, bool clip)
    {
        var style = GetWindowLongPtr(handle, GwlStyle).ToInt64();
        var wanted = clip ? style | WsClipChildren : style & ~WsClipChildren;
        if (wanted != style)
        {
            SetWindowLongPtr(handle, GwlStyle, new IntPtr(wanted));
            // SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE
            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0020 | 0x0002 | 0x0001 | 0x0004 | 0x0010);
        }
    }

    /// <summary><c>window.backdrop</c> as last loaded; what <see cref="Resolve"/> uses when no setting is passed (tear-offs).</summary>
    public static string? ConfiguredBackdrop { get; set; }

    /// <summary>
    /// Backdrop selection: <c>window.backdrop</c> in settings, overridable at launch with
    /// <c>OVERSHELL_BACKDROP=acrylic|mica|micaalt|none</c> so the look can be compared without
    /// a rebuild or an edit. An unknown word means acrylic.
    /// </summary>
    public static BackdropKind Resolve(string? setting = null)
    {
        var word = Environment.GetEnvironmentVariable("OVERSHELL_BACKDROP");
        if (string.IsNullOrWhiteSpace(word))
        {
            word = setting ?? ConfiguredBackdrop;
        }

        return word?.Trim().ToLowerInvariant() switch
        {
            "none" => BackdropKind.None,
            "mica" => BackdropKind.Mica,
            "micaalt" => BackdropKind.MicaAlt,
            "acrylic" => BackdropKind.Acrylic,
            _ => BackdropKind.Acrylic,
        };
    }

    /// <summary>
    /// The user can switch "Transparency effects" off in Settings; honouring it keeps us
    /// consistent with the rest of the shell.
    /// </summary>
    public static bool TransparencyEffectsEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

            return key?.GetValue("EnableTransparency") is not int value || value != 0;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Applies chrome attributes.</summary>
    /// <param name="window">The window to decorate.</param>
    /// <param name="requested">Which backdrop to draw.</param>
    /// <param name="topBandDip">Title bar height, in DIPs.</param>
    /// <param name="bottomBandDip">Status bar height, in DIPs.</param>
    /// <param name="wholeClient">
    /// Extend the frame over the whole client area rather than the two chrome bands, so the
    /// backdrop is also behind the terminal body (12.20). Only for a terminal that renders through
    /// a composition visual: an HWND-hosted terminal over an extended frame flashes the desktop on
    /// every frame it has not painted yet, which is why the bands were the rule.
    /// </param>
    /// <returns>True when a system backdrop is actually active, so callers can pick brushes.</returns>
    public static bool Apply(Window window, BackdropKind requested, double topBandDip, double bottomBandDip, bool wholeClient = false)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        // DWM tints acrylic/mica by the window's dark-mode flag, so the backdrop follows the
        // palette's kind (§12.14, §12.32); the frame border is the palette's Surface.Border
        // (COLORREF, 0x00BBGGRR) - the classic palettes give the colours this used to hard-code.
        var light = Chrome.SkinLoader.CurrentTheme == "light";
        Set(handle, Attribute.UseImmersiveDarkMode, light ? 0 : 1);
        Set(handle, Attribute.WindowCornerPreference, (int)CornerPreference.Round);
        var border = window.TryFindResource("Surface.Border") is System.Windows.Media.SolidColorBrush { Color: var c }
            ? c.R | (c.G << 8) | (c.B << 16)
            : light ? 0x00E0D8D3 : 0x00332A26;
        Set(handle, Attribute.BorderColor, border);

        var wanted = requested;
        if (wanted != BackdropKind.None && !TransparencyEffectsEnabled())
        {
            wanted = BackdropKind.None;
        }

        SetClipsChildren(handle, clip: !(wholeClient && wanted != BackdropKind.None));

        if (wanted == BackdropKind.None)
        {
            Set(handle, Attribute.SystemBackdropType, 1);   // DWMSBT_NONE
            ClearFrameExtension(handle);
            SetCompositionTransparent(window, false);
            return false;
        }

        // The backdrop is only visible through pixels WPF leaves unpainted, so the
        // composition target itself has to be transparent. Without this the window
        // renders opaque and the DWM attribute silently appears to do nothing.
        if (!SetCompositionTransparent(window, true))
        {
            return false;
        }

        // Extend the frame over the title bar and status bar only.
        //
        // Using -1 ("whole client area is glass") is the usual recipe, but it composites
        // the region occupied by the terminal's child HWND too. That produces a visible
        // flash on every tab open or switch, because any frame where the child hasn't
        // painted yet shows straight through to the desktop.
        var dpi = VisualTreeHelper.GetDpi(window);
        var margins = wholeClient
            ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 }
            : new Margins
            {
                Left = 0,
                Right = 0,
                Top = (int)Math.Ceiling(topBandDip * dpi.DpiScaleY),
                Bottom = (int)Math.Ceiling(bottomBandDip * dpi.DpiScaleY),
            };

        if (DwmExtendFrameIntoClientArea(handle, ref margins) != 0)
        {
            SetCompositionTransparent(window, false);
            return false;
        }

        if (!Set(handle, Attribute.SystemBackdropType, (int)wanted))
        {
            ClearFrameExtension(handle);
            SetCompositionTransparent(window, false);
            return false;
        }

        return true;
    }

    /// <summary>Keep the native system menu, resize borders and snap affordances.</summary>
    internal static void StyleDialog(Window dialog)
    {
        var handle = new WindowInteropHelper(dialog).Handle;
        if (handle == 0) return;
        Set(handle, Attribute.UseImmersiveDarkMode, Chrome.SkinLoader.CurrentTheme == "dark" ? 1 : 0);
        Set(handle, Attribute.WindowCornerPreference, (int)CornerPreference.Round);
        Set(handle, Attribute.CaptionColor, BrushColor("Surface.Base"));
        Set(handle, Attribute.TextColor, BrushColor("Text.Primary"));
        int BrushColor(string key) => !SystemParameters.HighContrast && dialog.TryFindResource(key) is SolidColorBrush { Color: var c }
            ? c.R | c.G << 8 | c.B << 16 : -1;
    }

    private static void ClearFrameExtension(IntPtr handle)
    {
        var none = default(Margins);
        DwmExtendFrameIntoClientArea(handle, ref none);
    }

    private static bool SetCompositionTransparent(Window window, bool transparent)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource source ||
            source.CompositionTarget is null)
        {
            return false;
        }

        source.CompositionTarget.BackgroundColor = transparent ? Colors.Transparent : Colors.Black;
        return true;
    }

    private static bool Set(IntPtr handle, Attribute attribute, int value)
    {
        try
        {
            return DwmSetWindowAttribute(handle, (int)attribute, ref value, sizeof(int)) == 0;
        }
        catch (DllNotFoundException)
        {
            return false;   // pre-Win10 or a stripped SKU: the window just looks plainer
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}
