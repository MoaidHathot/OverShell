using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace OverShell.App.Chrome;

/// <summary>Geometry of the owner's monitor, including negative desktop coordinates.
/// Use the owner's DPI, rather than the primary monitor's logical work area.</summary>
internal readonly record struct WindowWorkArea(Rect Work, Rect Owner, double Scale)
{
    internal static bool OnScreen(Window owner, Rect bounds)
    {
        var start = owner.PointToScreen(bounds.TopLeft);
        var end = owner.PointToScreen(bounds.BottomRight);
        var pixels = new NativeRect
        {
            Left = (int)Math.Floor(start.X), Top = (int)Math.Floor(start.Y),
            Right = (int)Math.Ceiling(end.X), Bottom = (int)Math.Ceiling(end.Y),
        };
        return MonitorFromRect(ref pixels, 0) != 0;
    }

    internal static WindowWorkArea? Read(Window owner)
    {
        var handle = new WindowInteropHelper(owner).Handle;
        if (handle == 0) return null;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(handle, 2), ref info) || !GetWindowRect(handle, out var bounds)) return null;
        var dpi = GetDpiForWindow(handle);
        return dpi > 0 ? new(info.Work.ToRect(), bounds.ToRect(), dpi / 96d) : null;
    }

    internal void Fit(Window dialog)
    {
        // Initial bounds only. A subsequent move to a larger display should
        // leave the native maximize/snap behavior intact.
        var width = Math.Max(1, Work.Width / Scale - 12);
        var height = Math.Max(1, Work.Height / Scale - 12);
        dialog.MinWidth = Math.Min(dialog.MinWidth, width);
        dialog.MinHeight = Math.Min(dialog.MinHeight, height);
        if (dialog.Width > width) dialog.Width = width;
        if (dialog.Height > height) dialog.Height = height;
        if (dialog.SizeToContent == SizeToContent.Height) dialog.MaxHeight = height;
    }

    internal Rect Picker(double desiredWidth, double desiredHeight)
    {
        var width = Math.Min(Work.Width, desiredWidth * Scale);
        var height = Math.Min(Work.Height, desiredHeight * Scale);
        var x = Math.Clamp(Owner.Left + (Owner.Width - width) / 2, Work.Left, Work.Right - width);
        var y = Math.Clamp(Owner.Top + 72 * Scale, Work.Top, Work.Bottom - height);
        return new Rect(x / Scale, y / Scale, width / Scale, height / Scale);
    }

    /// <summary>Anchor is in screen pixels; return WPF units on the owner's monitor.</summary>
    internal Rect Flyout(Point anchor, double desiredWidth, double desiredHeight)
    {
        var width = Math.Min(Work.Width, desiredWidth * Scale);
        var height = Math.Min(Work.Height, desiredHeight * Scale);
        var x = Math.Clamp(anchor.X, Work.Left, Work.Right - width);
        var y = Math.Clamp(anchor.Y, Work.Top, Work.Bottom - height);
        return new Rect(x / Scale, y / Scale, width / Scale, height / Scale);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public readonly Rect ToRect() => new(Left, Top, Right - Left, Bottom - Top);
    }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref NativeRect rect, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
}
