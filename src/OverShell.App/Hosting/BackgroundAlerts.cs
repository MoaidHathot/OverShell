using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using OverShell.App.Notifications;
using OverShell.Core.Integrations;
using OverShell.Core.Notifications;

namespace OverShell.App.Hosting;

/// <summary>The host has no WPF window loop. Start a small STA only for an enabled tray icon.</summary>
internal sealed class BackgroundAlerts(string? pool) : IDisposable
{
    private sealed record Target(string Instance, string Generation, string? Tab);
    private volatile Target? _target;
    private volatile Dispatcher? _dispatcher;
    private volatile bool _closed;
    private bool _started;
    private const int Callback = 0x8001;

    public void Notify(string name, string generation, NotificationEvent notice)
    {
        var url = ProtocolRequest.FocusUrl(notice.TabId) + $"?instance={name}&live={generation}" + (pool is null ? "" : "&pool=" + pool);
        _ = Task.Run(() =>
        {
            try
            {
                NativeToast.EnsureRegistered("OverShell", Path.Combine(AppContext.BaseDirectory, "OverShell.ico"));
                var error = NativeToast.Show($"{name} · {notice.TabLabel}", notice.Message, "OverShell · disconnected", url,
                    notice.TabId, "overshell", true, [("Open terminal", url)]);
                if (error is not null) Diagnostics.TraceLog.Agents.Write($"background toast: {error}");
            }
            catch (Exception e) when (e is not OutOfMemoryException) { Diagnostics.TraceLog.Agents.Write($"background toast: {e.Message}"); }
        });
    }

    public void Tray(string instance, string generation, string? tab)
    {
        _target = new(instance, generation, tab);
        if (_started) return;
        _started = true;
        var thread = new Thread(Pump) { Name = "OverShell notification area", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Pump()
    {
        nint icon = 0;
        try
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            if (_closed) return;
            using var window = new HwndSource(new HwndSourceParameters("OverShell host notifications") { WindowStyle = 0, Width = 0, Height = 0 });
            ExtractIconEx(Environment.ProcessPath!, 0, 0, out icon, 1);
            var created = RegisterWindowMessage("TaskbarCreated");
            var data = new IconData { Size = Marshal.SizeOf<IconData>(), Window = window.Handle, Id = 1, Flags = 7,
                Message = Callback, Icon = icon, Tip = $"OverShell · {pool ?? "default"} · Open waiting terminal or reconnect" };
            window.AddHook((nint hwnd, int msg, nint w, nint l, ref bool handled) =>
            {
                if (created != 0 && msg == created) Shell_NotifyIcon(0, ref data);
                if (msg == Callback && ((int)l == 0x202 || (int)l == 0x205) && _target is { } target)
                {
                    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                    if (pool is not null) { start.ArgumentList.Add("--host"); start.ArgumentList.Add(pool); }
                    start.ArgumentList.Add("--attach"); start.ArgumentList.Add(target.Instance);
                    start.ArgumentList.Add("--expect"); start.ArgumentList.Add(target.Generation);
                    if (target.Tab is { } id) start.ArgumentList.Add(ProtocolRequest.FocusUrl(id));
                    try { using var child = Process.Start(start); }
                    catch (System.ComponentModel.Win32Exception e) { Diagnostics.TraceLog.Agents.Write(e.Message); }
                    handled = true;
                }
                return 0;
            });
            if (!Shell_NotifyIcon(0, ref data)) return;
            try { Dispatcher.Run(); }
            finally { Shell_NotifyIcon(2, ref data); }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Diagnostics.TraceLog.Agents.Write($"tray: {e.Message}"); }
        finally { if (icon != 0) DestroyIcon(icon); }
    }

    public void Dispose()
    {
        _closed = true;
        if (_dispatcher is { HasShutdownStarted: false } dispatcher) dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public nint Window;
        public int Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public int InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int message, ref IconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string path, int index, nint large, out nint small, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}
