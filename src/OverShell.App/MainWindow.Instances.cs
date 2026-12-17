using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    private readonly LiveClient _live;
    private string? _handoff;
    private readonly List<TerminalTab> _staged = [];
    private bool _preserveHost, _superseded, _commitSent;
    private long _nextPublish;
    private string? _lastLiveState;
    internal bool OwnsDesktop => _live.Name == InstanceLaunch.Main && _live.Launch.Pool is null && !_live.Launch.Isolated && _handoff is null && !_superseded;
    private bool Reconnecting => _live.Launch.CloneLayout is null && _live.Welcome.Tabs is { Length: > 0 };

    private void InitializeInstances()
    {
        _live.Received += packet => Dispatcher.BeginInvoke(() => ReceiveLive(packet));
        _live.Listen();
        Activated += (_, _) => _live.Send(new("focus"));
        _commands.Register("instance.disconnect", "Instances: Disconnect and keep running", "Instances", Disconnect,
            () => _handoff is null, $"Leave {_live.Name} running in the background. Reconnect with --instance {_live.Name}");
        Loaded += (_, _) =>
        {
            PublishLive();
            if (_live.Launch.Action == LaunchAction.NewTab && Reconnecting) NewTab(_catalog.DefaultProfile);
            if (_handoff is not null) ShowStatusMessage($"Connecting to {_live.Name} · verifying live terminals…");
            else if (Reconnecting) ShowStatusMessage($"Reconnected to {_live.Name} · {Tabs.Count} live tabs");
        };
    }

    private LiveTab DescribeLive(TerminalTab tab) => new(CaptureTab(tab), tab.Profile, tab.Scheme, tab.IsOneShot,
        tab.Alias, tab.FontSize, tab.State.ToString(), tab.Session.ProcessId);

    private void PublishLive()
    {
        if (_handoff is not null || _superseded || _staged.Count != 0) return;
        var layout = BuildSessionSnapshot(null);
        var tabs = Tabs.Select(DescribeLive).ToArray();
        // Include scratch, one-shot and exited tabs in a live handoff even when disk restore omits them.
        var state = layout.ComparableJson() + Jsonc.Serialize(tabs);
        if (_lastLiveState == state) return;
        _lastLiveState = state;
        _live.Send(new("publish", Tabs: tabs, Layout: layout, Id: ActiveTab?.Id));
    }

    private void TickLive()
    {
        if (_handoff is not null && !_commitSent)
        {
            var ready = _staged.Count > 0 && _staged.All(t => t.Session.HasStarted && t.TerminalHwnd != 0 && t.Grid is { Columns: > 0, Rows: > 0 });
            if (ready && IsLoaded)
            {
                _commitSent = true;
                _live.Send(new("commit", Ticket: _handoff));
            }
        }
        if (Environment.TickCount64 < _nextPublish) return;
        _nextPublish = Environment.TickCount64 + 1500;
        PublishLive();
    }

    private string? RestoreLive()
    {
        if (_live.Welcome.Tabs is not { Length: > 0 } tabs) return null;
        if (_live.Launch.CloneLayout is not null)
        {
            // Templates may themselves launch agents. Always use a plain, non-profile shell.
            if (_catalog.DefaultProfile is not { } shell) return null;
            foreach (var info in tabs)
            {
                var saved = info.Saved;
                var profile = shell with { CommandLine = "powershell.exe -NoLogo -NoProfile", StartingDirectory = Directory.Exists(saved.WorkingDirectory) ? saved.WorkingDirectory : null };
                AddTab(profile, false, userLabel: saved.Label ?? saved.SessionTitle ?? saved.TerminalTitle, initialize: t => t.Group = saved.Group);
            }
        }
        else
        {
            foreach (var info in tabs)
            {
                var tab = AttachLive(info);
                if (_handoff is not null) _staged.Add(tab);
                if (info.Saved.Detached) _pendingDetach.Add((tab, info.Saved.Window));
            }
            if (_live.Welcome.Layout is { } layout)
            {
                foreach (var entry in layout.LayoutOverrides) _layoutOverrides[entry.Key] = entry.Value;
                foreach (var closed in layout.RecentlyClosed) if (!_recentlyClosed.Contains(closed)) _recentlyClosed.Add(closed);
            }
        }
        ActiveTab = Tabs.FirstOrDefault(t => t.Id == _live.Welcome.Text) ?? Tabs[0];
        return _live.Welcome.Layout?.View ?? _settings.View;
    }

    private TerminalTab AttachLive(LiveTab info)
    {
        var saved = info.Saved;
        var tab = AddTab(info.Profile, false, extra: saved.Extra, namingId: saved.NamingId, userLabel: saved.Label,
            scheme: info.Scheme, lifetime: saved.Lifetime, oneShot: info.OneShot, live: info, initialize: t => t.Group = saved.Group);
        tab.SeedResume(saved.SessionId, saved.ResumeCommand, saved.SessionTitle);
        if (info.Alias is not null) _addresses.Assign(tab.Id, info.Alias);
        return tab;
    }

    private void Disconnect()
    {
        _preserveHost = true;
        Close();
    }

    private void ReceiveLive(Packet packet)
    {
        if (_superseded) return;
        switch (packet.Kind)
        {
            case "activate" when packet.Launch is { } launch:
                if (launch.Action == LaunchAction.Disconnect) { Disconnect(); break; }
                if (launch.Action == LaunchAction.NewWindow && _catalog.DefaultProfile is { } profile)
                {
                    var created = AddTab(profile, activate: false);
                    Detach(created);
                    break;
                }
                if (launch.Action == LaunchAction.NewTab) NewTab(_catalog.DefaultProfile);
                if (launch.Links is { Length: > 0 } links) HandleArguments(links);
                else BringToFront();
                break;
            case "report" when packet.Report is { } report:
                if (_tabsById.TryGetValue(report.TabId, out var tab)) tab.ApplyReport(report);
                break;
            case "replaced":
                _superseded = true;
                Disconnect();
                break;
            case "committed" when packet.Ticket == _handoff:
                _handoff = null;
                _commitSent = false;
                foreach (var t in _staged) t.Session.Resize(t.Grid.Columns, t.Grid.Rows);
                _staged.Clear();
                ApplyEndpointControl();
                UpdateJumpList();
                PublishLive();
                BringToFront();
                ShowStatusMessage($"{_live.Name} · connected to {Tabs.Count} terminals · UI {App.DisplayVersion}");
                break;
            case "aborted":
                _trace.Write($"handoff: {packet.Error}");
                _superseded = true;
                Disconnect();
                break;
            case "lost":
                _trace.Write($"session host disconnected: {packet.Error}");
                _superseded = true;
                _preserveHost = true;
                ShowStatusMessage($"Connection lost. Reopen --instance {_live.Name} to reconnect or restore.");
                break;
            case "error": ShowStatusMessage(packet.Error ?? "Session host error"); break;
        }
    }

    private void StartWindow(params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        start.ArgumentList.Add("--no-detach");
        if (_live.Launch.Pool is { } pool) { start.ArgumentList.Add("--host"); start.ArgumentList.Add(pool); }
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        try { using var child = Process.Start(start); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { ShowStatusMessage(e.Message); }
    }
}
