using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using OverShell.App.Notifications;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;
using OverShell.Core.Notifications;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

/// <summary>The host has no WPF window loop. Start a small STA only for an enabled tray icon.</summary>
internal sealed class BackgroundAlerts(InstanceRoots roots) : IDisposable
{
    private string? Pool => roots.Pool;
    private sealed record Target(string Instance, string Generation, string? Tab, int Count, int Background, InstanceSettings Identities);
    private volatile Target? _target;
    private volatile Dispatcher? _dispatcher;
    private volatile bool _closed;
    private volatile bool _registered;
    public bool Registered => _registered;
    private bool _handling;
    private int _hideTip;
    public void ExplainHide() => Interlocked.Exchange(ref _hideTip, 1);
    private bool _started;
    private const int Callback = 0x8001;

    public void Notify(string name, string generation, NotificationEvent notice, InstanceSettings identities)
    {
        var url = ProtocolRequest.FocusUrl(notice.TabId) + $"?instance={name}&live={generation}" + (Pool is null ? "" : "&pool=" + Pool);
        _ = Task.Run(() =>
        {
            try
            {
                NativeToast.EnsureRegistered("OverShell", Path.Combine(AppContext.BaseDirectory, "OverShell.ico"));
                var title = identities.Badge(Pool, name).ListTitle(name);
                var error = NativeToast.Show($"{title} · {notice.TabLabel}", notice.Message, "OverShell · background", url,
                    notice.TabId, "overshell", true, [("Open terminal", url)]);
                if (error is not null) Diagnostics.TraceLog.Agents.Write($"background toast: {error}");
            }
            catch (Exception e) when (e is not OutOfMemoryException) { Diagnostics.TraceLog.Agents.Write($"background toast: {e.Message}"); }
        });
    }

    public void Tray(string instance, string generation, string? tab, int count, int background, InstanceSettings identities)
    {
        if (_target is not { } previous || previous.Identities != identities ||
            (previous.Instance, previous.Generation, previous.Tab, previous.Count, previous.Background) != (instance, generation, tab, count, background))
            _target = new(instance, generation, tab, count, background, identities);
        if (_started) return;
        _started = true;
        var thread = new Thread(Pump) { Name = "OverShell notification area", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private async void Activate(nint window, bool menu)
    {
        if (_handling || _closed || _target is not { } target) return;
        _handling = true;
        try
        {
            if (menu)
            {
                // Read only when the menu opens. Never enter a native modal loop
                // under the host's ownership lock or on a terminal's IO thread.
                using var snapshot = await LiveClient.Open(roots, new(LaunchAction.List), inventory: true);
                if (_closed || snapshot.Welcome.Directory is not { } directory || directory.Instances.Count == 0) return;
                using var popup = new WorkspaceTrayMenu(directory, target.Identities);
                var entry = popup.Pick(window);
                if (entry is null || _closed) return;
                var workspace = entry.Workspace;
                if (entry.Operation is { } operation)
                {
                    if (operation == InstanceOperation.Terminate)
                    {
                        var question = $"End {Pool ?? "default"}/{workspace.Name}?\n\nThis stops {workspace.Tabs.Count} terminal(s) and their running processes.\n" +
                            $"{workspace.Tabs.Count(t => t.State == "Working")} working · {workspace.Tabs.Count(t => t.Waiting)} waiting";
                        // MB_YESNO | MB_ICONWARNING | MB_DEFBUTTON2. Only an explicit Yes ends a workspace.
                        if (MessageBoxW(window, question, "OverShell · End workspace", 0x0134) != 6 || _closed) return;
                    }
                    var request = InstanceRequest.ForWorkspace(Pool, workspace, operation);
                    using var reply = await LiveClient.Open(roots, new(LaunchAction.List), management: request);
                    return;
                }
                target = target with { Instance = workspace.Name, Generation = workspace.Generation, Tab = null };
            }
            var args = new List<string>();
            if (Pool is not null) args.AddRange(["--host", Pool]);
            args.AddRange(["--attach", target.Instance, "--expect", target.Generation]);
            if (target.Tab is { } id) args.Add(ProtocolRequest.FocusUrl(id));
            await ToolLaunch.DetachAsync(args);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Diagnostics.TraceLog.Agents.Write($"Tray action: {e.Message}");
            if (!_closed) MessageBoxW(window, e.Message, "OverShell · Workspace unavailable", 0x30);
        }
        finally { _handling = false; }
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
                Message = Callback, Icon = icon };
            (int Count, int Background) last = default;
            void Publish(bool add)
            {
                if (_closed || _target is not { } current) return;
                if (!add && _registered && last == (current.Count, current.Background)) return;
                last = (current.Count, current.Background);
                data.Tip = $"OverShell · {Pool ?? "default"}\n{last.Count} workspace(s) · {last.Background} in background\nRight-click to manage";
                if (data.Tip.Length > 127) data.Tip = data.Tip[..127];
                _registered = Shell_NotifyIcon(add || !_registered ? 0 : 1, ref data);
            }
            window.AddHook((nint hwnd, int msg, nint w, nint l, ref bool handled) =>
            {
                if (created != 0 && msg == created) Publish(true);
                if (msg == Callback && (int)l is 0x202 or 0x205 or 0x7b or 0x401)
                {
                    var right = (int)l is 0x205 or 0x7b;
                    window.Dispatcher.BeginInvoke(() => Activate(hwnd, right));
                    handled = true;
                }
                return 0;
            });
            Publish(true);
            // Refresh counts when they change and retry when Explorer isn't ready at startup.
            var updates = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            updates.Tick += (_, _) =>
            {
                Publish(false);
                if (!_registered || Interlocked.Exchange(ref _hideTip, 0) == 0 || _target is not { Background: > 0 }) return;
                var marker = Path.Combine(roots.Root, ".hide-tip");
                if (File.Exists(marker)) return;
                var tip = new IconData { Size = data.Size, Window = data.Window, Id = data.Id, Flags = 0x10,
                    Title = "OverShell is still running", InfoFlags = 0x11,
                    Info = "Your terminals are running in the background. Right-click this icon or use the workspace switcher to reconnect." };
                if (!Shell_NotifyIcon(1, ref tip)) return;
                try { File.WriteAllText(marker, "1\n"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diagnostics.TraceLog.Agents.Write(ex.Message); }
            };
            updates.Start();
            try { Dispatcher.Run(); }
            finally { updates.Stop(); _registered = false; Shell_NotifyIcon(2, ref data); }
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int MessageBoxW(nint window, string message, string caption, uint flags);
}
