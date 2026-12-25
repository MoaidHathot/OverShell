using System.Diagnostics;
using System.IO;
using System.Windows;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Commands;
using OverShell.Core.Extensibility;
using OverShell.Core.Git;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    private readonly LiveClient _live;
    internal event Action<string?>? ReplacementFinished;
    internal bool HostConnected => !_superseded && _live.IsConnected;
    internal bool IsolatedSettings => _live.Launch.Isolated;
    private string? _handoff;
    private long _handoffStarted;
    private readonly List<TerminalTab> _staged = [];
    private bool _preserveHost, _superseded, _commitSent;
    private bool _incoming;
    private bool _replayingReport;
    private string? _outgoingSplit;
    private long _nextPublish;
    private bool _liveDirty = true;
    private long _nextFullPublish;
    private long _nextHeartbeat;
    private bool _healthWarning;
    private string? _lastLiveState;
    internal bool OwnsDesktop => _live.Name == InstanceLaunch.Main && _live.Launch.Pool is null && !_live.Launch.Isolated && (_handoff is null || _incoming) && !_superseded;
    internal string InstanceDetail => $"Workspace: {WorkspaceKey}{(_live.Launch.Temporary ? " (temporary)" : _live.Launch.Isolated ? " (isolated)" : "")} · UI PID {Environment.ProcessId}\nSession host: {_live.Welcome.Version} (PID {_live.Welcome.Pid}, protocol {_live.Welcome.Protocol}, pool {_live.Launch.Pool ?? "default"})";
    private string WorkspaceTitle => _settings.Instances.Badge(_live.Launch.Pool, _live.Name).Title(_live.Name);
    private string WindowTitle(TerminalTab tab) => $"{tab.Label} — OverShell" + (OwnsDesktop ? "" : $" [{WorkspaceTitle}]");
    private bool Reconnecting => _live.Launch.CloneLayout is null && _live.Welcome.Tabs is { Length: > 0 };
    private bool StagingWindow => _handoff is not null && _handoff == _live.Welcome.Ticket;

    private string ApplyRestart() => ApplicationRestart.Apply(_settings.Session.RestartWithWindows && !_live.Launch.Temporary,
        (_live.Name == InstanceLaunch.Main ? "" : $" --instance {_live.Name}") + (_live.Launch.Pool is { } pool ? $" --host {pool}" : ""));

    private void InitializeInstances()
    {
        _live.Received += packet => Dispatcher.BeginInvoke(() => ReceiveLive(packet));
        _live.Listen();
        _shell.TabOrderChanged += () => _liveDirty = true;
        Tabs.CollectionChanged += (_, _) => { if (IsLoaded) FitChrome(); };
        _shell.ActiveTabChanged += _ => _liveDirty = true;
        LocationChanged += (_, _) => _liveDirty = true;
        SizeChanged += (_, _) => { _liveDirty = true; FitChrome(); };
        RegisterFleetCommands();
        RegisterUpdateCommands();
        RegisterWorkspaceActions();
        RegisterShelf();
        _shell.SettingsChanged += () => { if (OwnsDesktop) _live.Send(new("reload")); };
        Activated += (_, _) => _live.Send(new("focus"));
        _commands.Register("instance.disconnect", "Workspace: Hide and keep running", "Workspaces", Disconnect,
            () => _handoff is null, "Disconnect this window without ending terminals or agents");
        _commands.Register("instance.copyAttach", "Workspace: Copy attach command", "Workspaces", async () =>
        {
            var text = "OverShell " + string.Join(' ', LiveAttachArgs(_live.Name));
            try
            {
                await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(text); return true; });
                ShowStatusMessage($"Copied the live attach command for {WorkspaceTitle}");
            }
            catch (System.Runtime.InteropServices.ExternalException) { ShowStatusMessage($"Clipboard busy · {text}"); }
        });
        _commands.Register("instance.terminate", "Workspace: End workspace…", "Workspaces", TerminateInstance, () => _handoff is null && !_superseded,
            "End this workspace and all its terminals");
        _commands.Register("instance.cancelTransfer", "Workspace: Cancel transfer", "Workspaces", CancelHandoff,
            () => (_handoff is not null && !_commitSent || _outgoingSplit is not null) && HostConnected, "Keep the current owner of all terminals");
        void Register(string id, string title, string oldTitle, Action execute, Func<bool>? canExecute = null, string? description = null) =>
            _commands.Register(new CommandDescriptor(id, title, "Workspaces", () => { execute(); return true; }, canExecute, description) { Keywords = [oldTitle] });
        Register("instance.restart", "Workspace: Restart UI", "Instances: Restart UI", () => StartWindow("--instance", _live.Name, "--upgrade"),
            () => _handoff is null && !_superseded, "Reconnect this build to the same processes");
        Register("instance.dev", "Workspace: Open development environment", "Instances: Open development environment", () => StartWindow("--dev"));
        Register("instance.temporary", "Workspace: New temporary workspace", "Instances: New temporary instance", () => StartWindow("--temporary"));
        Register("instance.clone", "Workspace: Try this layout in a temporary workspace", "Instances: Try this layout in a temporary instance", () =>
        {
            PublishLive();
            StartWindow("--temporary", "--clone-layout", _live.Name);
        }, description: "Fresh shells in these directories; no agent or workspace commands replayed");
        Register("instance.upgrade", "Upgrade: Replace a workspace UI with this build…", "Upgrade: Replace an instance UI with this build…", ChooseUpgrade,
            description: $"Reconnect to the same running processes with UI {App.DisplayVersion}");
        Loaded += (_, _) =>
        {
            RefreshWorkspace();
            if (_handoff is null) { ActivateShortcuts(); RestoreLiveFloats(); }
            PublishLive();
            if (_live.Launch.Action == LaunchAction.NewTab && Reconnecting) NewTab(_catalog.DefaultProfile);
            if (_handoff is not null)
            {
                SetTerminalChromeEnabled(false);
                _handoffStarted = Environment.TickCount64;
                ShowStatusMessage($"Connecting to {WorkspaceTitle} · verifying live terminals…");
            }
            else if (Reconnecting) ShowStatusMessage($"Reconnected to {WorkspaceTitle} · {Tabs.Count} live tabs");
        };
    }

    private LiveTab DescribeLive(TerminalTab tab) => new(CaptureTab(tab), tab.Profile, tab.Scheme, tab.IsOneShot,
        tab.Alias, tab.FontSize, tab.State.ToString(), tab.Session.ProcessId, tab.NeedsAttention, tab.AttentionSince,
        tab.OpenRequest?.Title ?? tab.Summary, tab.IsFocused, RuntimeShortcuts.Where(r => r.TabId == tab.Id).ToArray(), CaptureLiveFloat(tab))
    {
        AppId = _blocks.GetValueOrDefault(tab.Id)?.AppId, ControlDenied = _blocks.TryGetValue(tab.Id, out var block) && !Controllable(block),
        Controlled = _blocks.GetValueOrDefault(tab.Id)?.Controlled == true,
        PendingDelivery = tab.PendingInput, UnsentDraft = _hasDraft
    };

    private void PublishLive()
    {
        if (_handoff is not null || _superseded || _staged.Count != 0) return;
        _liveDirty = false;
        _nextFullPublish = Environment.TickCount64 + 30000;
        var layout = BuildSessionSnapshot(null, live: true);
        var tabs = Tabs.Select(DescribeLive).ToArray();
        // Include scratch, one-shot and exited tabs in a live handoff even when disk restore omits them.
        var state = layout.ComparableJson() + Jsonc.Serialize(tabs);
        if (_lastLiveState == state) return;
        _lastLiveState = state;
        _live.Send(new("publish", Tabs: tabs, Layout: layout, Id: (FocusedTab() ?? ActiveTab)?.Id));
    }

    private void TickLive()
    {
        if (_superseded) return;
        if (Environment.TickCount64 >= _nextHeartbeat && _handoff is null)
        {
            var interval = Math.Clamp(_settings.SessionHost.HeartbeatSeconds, 2, 60) * 1000L;
            _nextHeartbeat = Environment.TickCount64 + interval;
            if (_live.QuietMilliseconds > interval * 3 && !_healthWarning)
            {
                ShowStatusMessage("Session host is not responding. Waiting for the original connection…");
                _healthWarning = true;
            }
            _live.Send(new("ping"));
        }
        if (_handoff is not null && !_commitSent)
        {
            var ready = _staged.Count(t => Tabs.Contains(t) && t.Session.HasStarted && t.TerminalHwnd != 0 && t.Grid is { Columns: > 0, Rows: > 0 });
            if (ready > 0 && ready == _staged.Count && IsLoaded)
            {
                _commitSent = true;
                HandoffBar.Visibility = Visibility.Collapsed;
                var error = ImportShortcuts();
                _live.Send(error is null ? new("commit", Ticket: _handoff) : new("abort", Text: error, Ticket: _handoff));
            }
            else if (IsLoaded && Environment.TickCount64 - _handoffStarted >= 1000)
            {
                HandoffProgress.Text = $"{(_incoming ? "Moving terminals" : "Replacing UI")} · {ready} of {_staged.Count} ready";
                var ui = _live.Welcome.PreviousVersion is { } prior && !_incoming ? $"{prior.Split('+')[0]} → {App.DisplayVersion}" : App.DisplayVersion;
                HandoffDetail.Text = $"UI {ui}   ·   Host {_live.Welcome.Version?.Split('+')[0]}   ·   Input stays with the original window";
                HandoffMeter.Maximum = Math.Max(1, _staged.Count);
                HandoffMeter.Value = ready;
                HandoffBar.Visibility = Visibility.Visible;
            }
        }
        if (Environment.TickCount64 < _nextPublish) return;
        _nextPublish = Environment.TickCount64 + 1500;
        if (_liveDirty || Environment.TickCount64 >= _nextFullPublish) PublishLive();
    }

    private string? RestoreLive()
    {
        if (_live.Welcome.Tabs is not { Length: > 0 } tabs) return null;
        if (_live.Launch.CloneLayout is not null)
        {
            // Templates may themselves launch agents. Always use a plain, non-profile shell.
            if (_catalog.DefaultProfile is not { } shell) throw new InvalidOperationException("No profile available for the layout copy");
            foreach (var info in tabs)
            {
                var saved = info.Saved;
                var profile = shell with { CommandLine = "powershell.exe -NoLogo -NoProfile", StartingDirectory = Directory.Exists(saved.WorkingDirectory) ? saved.WorkingDirectory : null };
                var copy = AddTab(profile, false, userLabel: saved.Label ?? saved.SessionTitle ?? saved.TerminalTitle, initialize: t => t.Group = saved.Group);
                if (saved.Detached) _pendingDetach.Add((copy, saved.Window));
            }
        }
        else
        {
            foreach (var info in tabs)
            {
                var tab = AttachLive(info);
                if (_handoff is not null) _staged.Add(tab);
                if (info.Saved.Detached) _pendingDetach.Add((tab, info.Saved.Window));
                // Explicit navigation wins. Never import a source window's overlay
                // when moving a tab or cloning a layout into a different workspace.
                if (info.Floating is { } panel && _live.Launch.Links is not { Length: > 0 } && _live.Launch.Action != LaunchAction.NewTab)
                    _pendingLiveFloats[tab.Id] = panel;
            }
            if (_handoff is null && ImportShortcuts() is { } error)
            {
                _incomingShortcuts.Clear();
                ShowStatusMessage(error);
            }
        }
        if (_live.Welcome.Layout is { } layout)
            foreach (var entry in layout.LayoutOverrides) _layoutOverrides[entry.Key] = entry.Value;
        ActiveTab = Tabs[Math.Max(0, Array.FindIndex(tabs, t => t.Id == _live.Welcome.Text))];
        if (_live.Launch.CloneLayout is null) RestoreBlocks(_live.Welcome.Layout?.Blocks, live: true);
        return _live.Welcome.Layout?.View ?? _settings.View;
    }

    private TerminalTab AttachLive(LiveTab info)
    {
        var saved = info.Saved;
        var tab = AddTab(info.Profile, false, extra: saved.Extra, namingId: saved.NamingId, userLabel: saved.Label,
            scheme: info.Scheme, lifetime: saved.Lifetime, oneShot: info.OneShot, live: info, initialize: t => t.Group = saved.Group);
        var block = Block(tab.Id);
        block.ControlDenied = info.ControlDenied || saved.ControlDenied;
        block.Controlled = info.Controlled;
        if (info.AppId is { } name and not "terminal" && _apps.Apps.FirstOrDefault(a => a.Id == name && a.Host == "terminal") is { } app)
            block.Plan = new(app, block.Directory, new(), app.Presentation ?? new(), null, null, null, null);
        tab.SeedResume(saved.SessionId, saved.ResumeCommand, saved.SessionTitle);
        if (info.Alias is not null) _addresses.Assign(tab.Id, info.Alias);
        if (info.Shortcuts is { Length: > 0 }) _incomingShortcuts.AddRange(info.Shortcuts.Where(s => s.TabId == tab.Id));
        return tab;
    }

    private void TerminateInstance()
    {
        if (_settings.Session.CloseAction(_live.Launch.Temporary, false, explicitEnd: true) == WindowCloseAction.Ask)
        {
            var tabs = DisplayOrder.ToArray();
            var reviewed = new WorkspaceScope(_live.Name, Environment.ProcessId, tabs.Select(t => t.Id).ToArray());
            var hints = Core.Tabs.TabHints.Assign(reviewed.TabIds);
            var choice = Chrome.SessionPrompt.ConfirmEnd(CommandOwner(), WorkspaceKey, WorkspaceTitle, true,
                tabs.Select((t, i) => (hints[i].Text, t.DisplayLabel, t.State.ToString(), t.Session.ProcessId)).ToArray());
            if (!HostConnected || _handoff is not null || !IsVisible) return;
            if (choice == Chrome.SessionChoice.Cancel) return;
            if (!reviewed.Matches(_live.Name, Environment.ProcessId, Tabs.Select(t => t.Id)))
            {
                ShowStatusMessage("The workspace changed. Review its terminals again before closing.");
                return;
            }
            if (choice == Chrome.SessionChoice.Alternative) { Disconnect(); return; }
        }
        if (IsVisible && _handoff is null && !_superseded) CloseWithoutAsking();
    }

    private void Disconnect()
    {
        _preserveHost = true;
        Close();
    }

    private void CancelHandoff_Click(object sender, RoutedEventArgs e) => CancelHandoff();

    private void CancelHandoff()
    {
        if (_outgoingSplit is { } ticket)
        {
            _live.Send(new("cancelSplit", Ticket: ticket));
            return;
        }
        // The host remains the authority. Until it confirms the abort, don't
        // remove any staged view or let a later timer tick send a commit.
        if (_handoff is null || _commitSent || !HostConnected) return;
        _commitSent = true;
        HandoffBar.Visibility = Visibility.Collapsed;
        _live.Send(new("abort", Text: "Transfer cancelled in the destination window", Ticket: _handoff));
    }

    private void ReceiveLive(Packet packet)
    {
        if (_superseded) return;
        switch (packet.Kind)
        {
            case "closeSaved" when packet.Management?.Expected is { } reviewed && packet.Id is { } closeId:
                if (_handoff is null && reviewed.Matches(_live.Name, Environment.ProcessId, Tabs.Select(t => t.Id)) &&
                    _tabsById.TryGetValue(closeId, out var closing)) CloseTab(closing, transferred: false);
                else ShowStatusMessage("Terminal selection changed; close cancelled");
                break;
            case "terminate":
                if (packet.Management?.Expected is { } expected && !expected.Matches(_live.Name, Environment.ProcessId, Tabs.Select(t => t.Id)))
                    ShowStatusMessage("The workspace changed. Termination cancelled.");
                else CloseWithoutAsking();
                break;
            case "renamed":
                RefreshWorkspace();
                if (ActiveTab is { } renamed) Title = WindowTitle(renamed);
                ApplicationRestart.Apply(false);
                ApplyRestart();
                ShowStatusMessage($"Renamed workspace to {_live.Name}");
                break;
            case "pong":
                _backgroundWorkspaces = packet.Health?.BackgroundWorkspaces;
                WorkspaceCaret.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, _backgroundWorkspaces > 0 ? "State.Success" : "Text.Secondary");
                if (_healthWarning) ShowStatusMessage("Session host is responding again");
                _healthWarning = false;
                break;
            case "activate" when packet.Launch is { } launch:
                if (launch.Destination is not null)
                {
                    MoveTo(launch.Destination, Selection(launch.Action, _tabsById.GetValueOrDefault(launch.SourceTab ?? "")), packet.Generation, packet.Ticket);
                    break;
                }
                if (launch.Action == LaunchAction.Disconnect)
                {
                    if (packet.Management is { HostUpgrade: not null } review &&
                        (review.Expected?.Matches(_live.Name, Environment.ProcessId, Tabs.Select(t => t.Id)) != true ||
                         _handoff != null || _askingToClose || MessageQueue.PendingCount != 0 ||
                         HasComposerDraft || Tabs.Any(t => !t.IsRunning || BusyAgent(t) || t.PendingInput ||
                             t.State == Core.Agents.AgentState.Error)))
                        ShowStatusMessage("Host restart paused. Review changed tabs, pending messages and drafts.");
                    else if (packet.Management?.HostUpgrade != null && !SaveSession(force: true))
                        ShowStatusMessage("Host restart paused. Could not save this workspace.");
                    else Disconnect();
                    break;
                }
                if (launch.Action == LaunchAction.NewWindow) { NewTerminalWindow(); break; }
                if (launch.ShowShelf) { BringToFront(); ShowShelf(); break; }
                if (launch.Action == LaunchAction.NewTab) NewTab(_catalog.DefaultProfile);
                if (launch.Links is { Length: > 0 } links) HandleArguments(links);
                else BringToFront();
                break;
            case "report" when packet.Report is { } report:
                _replayingReport = packet.Flag == true;
                try { if (_tabsById.TryGetValue(report.TabId, out var tab)) tab.ApplyReport(report); }
                finally { _replayingReport = false; }
                break;
            case "startSplit" when packet.Id is { } name && packet.Ticket is { } claim && packet.Generation is { } generation:
                StartSplit(name, generation, claim);
                break;
            case "offer" when packet.Ticket is { } ticket && packet.Tabs is { Length: > 0 } batch:
                if (_askingToClose)
                {
                    _live.Send(new("abort", Text: "The destination window is closing", Ticket: ticket));
                    break;
                }
                _handoff = ticket;
                _handoffStarted = Environment.TickCount64;
                _incoming = true;
                try
                {
                    foreach (var info in batch)
                    {
                        if (info.Alias is { } alias && Tabs.Any(t => alias.Equals(t.Alias, StringComparison.OrdinalIgnoreCase)))
                            throw new InvalidOperationException($"Alias @{alias} already exists in {WorkspaceTitle}");
                        _staged.Add(AttachLive(info));
                    }
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    _commitSent = true;
                    _live.Send(new("abort", Text: e.Message, Ticket: ticket));
                }
                break;
            case "moved" when packet.Ids is { } moved:
                foreach (var t in Tabs.Where(t => moved.Contains(t.Id)).ToArray()) CloseTab(t, transferred: true);
                if (Tabs.Count > 0)
                {
                    SaveSession(force: true);
                    PublishLive();
                    var destination = packet.Id is { } to ? _settings.Instances.Badge(_live.Launch.Pool, to).Title(to) : "another workspace";
                    ShowStatusMessage(packet.Flag == true ? $"Saved for later · {moved.Length} running in the background"
                        : $"Moved {moved.Length} live tab{(moved.Length == 1 ? "" : "s")} to {destination}");
                    _hub?.RefreshSaved();
                }
                break;
            case "replaced":
                _superseded = true;
                Disconnect();
                break;
            case "committed" when packet.Ticket == _handoff:
                var initial = StagingWindow;
                if (initial) SetTerminalChromeEnabled(true);
                _handoff = null;
                _commitSent = false;
                if (ActiveTab is { } active) Title = WindowTitle(active);
                foreach (var t in _staged)
                {
                    t.InputAvailabilityChanged();
                    t.Session.Resize(t.Grid.Columns, t.Grid.Rows);
                }
                if (_incoming && !initial && _staged.FirstOrDefault() is { } movedTab) Presentations.ShowNormally(movedTab.Id);
                else if (initial && !_incoming) FinishUiReplacement(packet.Pid);
                _incoming = false;
                _staged.Clear();
                ActivateShortcuts();
                ApplyEndpointControl();
                UpdateJumpList();
                PublishLive();
                SaveSession(force: true);
                BringToFront();
                ShowStatusMessage($"{WorkspaceTitle} · {Tabs.Count} terminal{(Tabs.Count == 1 ? "" : "s")} connected · UI {App.DisplayVersion} · host {_live.Welcome.Version?.Split('+')[0]}");
                if (packet.CanRollBack == true) RollbackAction.Visibility = Visibility.Visible;
                if (initial)
                {
                    RestoreLiveFloats();
                    NotifyWorkspaceReady();
                    ReplacementFinished?.Invoke(null);
                }
                CompleteCollection(packet);
                break;
            case "aborted" when packet.Ticket == _handoff:
                CompleteCollection(packet);
                HandoffBar.Visibility = Visibility.Collapsed;
                _trace.Write($"handoff: {packet.Error}");
                if (_incoming && !StagingWindow)
                {
                    _incomingShortcuts.Clear();
                    foreach (var staged in _staged) CloseTab(staged, transferred: true);
                    _staged.Clear();
                    _handoff = null;
                    _incoming = _commitSent = false;
                    ShowStatusMessage(packet.Error ?? "Move cancelled");
                    break;
                }
                ReplacementFinished?.Invoke(packet.Error ?? "UI replacement cancelled");
                _superseded = true;
                Disconnect();
                break;
            case "aborted": CompleteCollection(packet); break;
            case "moveResult" when packet.Ticket is { } receipt:
                if (_moveReplies.Remove(receipt, out var reply)) reply.TrySetResult(packet.Error);
                break;
            case "lost":
                foreach (var pending in _moveReplies.Values) pending.TrySetResult("Session host disconnected");
                _moveReplies.Clear();
                _collectResult?.TrySetException(new IOException("Session host disconnected"));
                HandoffBar.Visibility = Visibility.Collapsed;
                _trace.Write($"session host disconnected: {packet.Error}");
                if (StagingWindow)
                {
                    ReplacementFinished?.Invoke("Session host disconnected during transfer");
                    if (_incoming) { _superseded = true; Disconnect(); break; }
                }
                _superseded = true;
                _preserveHost = true;
                _statusTimer.Stop();
                // A disconnected renderer can remain open indefinitely. Release
                // both summon and tab keys before another UI tries to take over.
                _shell.DisposeHotKeys();
                _runtimeHotKeys.Clear();
                UpdateShortcutHints();
                foreach (var t in Tabs) t.HostDisconnected();
                _palette?.Close();
                CancelKeyMode();
                Title = $"Disconnected — {WorkspaceTitle} — OverShell";
                _backgroundWorkspaces = null;
                WorkspaceCaret.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Text.Secondary");
                ShowDisconnectedBanner(BarsHost);
                foreach (var tear in _tearOffs) ShowDisconnectedBanner(tear.Bars);
                SetTerminalChromeEnabled(false);
                ForgetEndpointFile();
                ShowStatusMessage($"Connection lost to {WorkspaceTitle}. Input paused.");
                if (_settings.SessionHost.Reconnect) RecoverConnection(automatic: true);
                else RecoveryStatus("Your last screen is read-only. Retry to reach the original live session.");
                break;
            case "error": CompleteCollection(packet); ShowStatusMessage(packet.Error ?? "Session host error"); break;
        }
    }

    private async void FinishUiReplacement(int? previous)
    {
        // The host commits before telling the old controller to shut down.
        // Its process extensions may still clear shared state on their way
        // out. Wait off the UI path, for every workspace, not just Main.
        if (previous is { } pid && pid > 0 && pid != Environment.ProcessId)
        {
            try
            {
                var retired = WaitForUiExitAsync(pid, _workspaceLifetime.Token);
                try { await retired.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (TimeoutException)
                {
                    // Keep the existing deadline for the summon chord only.
                    _trace.Write("handoff: waiting for the previous UI to release external publishers");
                    TakeDesktop();
                    await retired;
                }
            }
            catch (OperationCanceledException) { return; }
        }
        if (_closingBlocks || !HostConnected) return;
        _extensions.ActivateProcesses();
        TakeDesktop();
    }

    private static async Task WaitForUiExitAsync(int pid, CancellationToken cancellation)
    {
        var committed = DateTime.UtcNow;
        while (true)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                if (process.StartTime.ToUniversalTime() > committed) return; // PID reused during a retry
                await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
                return;
            }
            catch (ArgumentException) { return; } // already gone
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // A failed wait isn't proof of exit. Recheck until the PID is
                // gone or the replacement window itself has closed.
                await Task.Delay(1000, cancellation).ConfigureAwait(false);
            }
        }
    }

    private void TakeDesktop()
    {
        if (!IsVisible || !OwnsDesktop) return;
        if (_settings.Protocol.Register && Environment.ProcessPath is { } exe)
        {
            try { ProtocolRegistration.Register(exe); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { _trace.Write(e.Message); }
        }
        _extensions.Loaded.OfType<Extensions.SummonExtension>().FirstOrDefault()?.RetryRegistration();
    }

    private void SetTerminalChromeEnabled(bool enabled) =>
        Body.IsEnabled = CaptionTabsHost.IsEnabled = BottomBar.IsEnabled = ViewSwitch.IsEnabled = Prompt.IsEnabled = enabled;

    private string[] Selection(LaunchAction action, TerminalTab? tab)
    {
        if (action == LaunchAction.Merge) return DisplayOrder.Select(t => t.Id).ToArray();
        if (tab is null || !Tabs.Contains(tab)) return [];
        if (action == LaunchAction.MoveTab) return [tab.Id];
        static string? Root(TerminalTab t) => GitRepository.FindRoot(t.WorkingDirectory) ?? t.WorkingDirectory;
        var project = Root(tab);
        return project is null ? [] : DisplayOrder.Where(t => project.Equals(Root(t), StringComparison.OrdinalIgnoreCase)).Select(t => t.Id).ToArray();
    }

    private void MoveTo(string destination, string[] ids, string? generation, string? request = null)
    {
        if (ids.Length == 0 || ids.Any(id => !_tabsById.ContainsKey(id)))
        {
            if (request is not null) _live.Send(new("move", destination, Ids: [], Generation: generation, Ticket: request));
            ShowStatusMessage("The selected tab is no longer available");
            return;
        }
        PublishLive();
        _live.Send(new("move", destination, Ids: ids, Generation: generation, Ticket: request));
    }

    private void StartWindow(params string[] arguments) => StartInPool(_live.Launch.Pool, arguments);

    private static Task LaunchInPool(string? selectedPool, params string[] arguments)
    {
        if (selectedPool is { } pool && !arguments.Contains("--dev")) arguments = ["--host", pool, .. arguments];
        return ToolLaunch.DetachAsync(arguments);
    }

    private async void StartInPool(string? selectedPool, params string[] arguments)
    {
        try { await LaunchInPool(selectedPool, arguments); }
        catch (Exception e) when (e is not OutOfMemoryException) { if (IsVisible) ShowStatusMessage(e.Message); }
    }
}
