using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Git;
using OverShell.Core.Integrations;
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
    private TaskCompletionSource<InstanceInfo[]>? _listRequest;
    private long _nextPublish;
    private bool _liveDirty = true;
    private long _nextFullPublish;
    private long _nextHeartbeat;
    private bool _healthWarning;
    private string? _lastLiveState;
    internal bool OwnsDesktop => _live.Name == InstanceLaunch.Main && _live.Launch.Pool is null && !_live.Launch.Isolated && (_handoff is null || _incoming) && !_superseded;
    internal string InstanceDetail => $"Instance: {_live.Name}{(_live.Launch.Temporary ? " (temporary)" : _live.Launch.Isolated ? " (isolated)" : "")} · UI PID {Environment.ProcessId}\nSession host: {_live.Welcome.Version} (PID {_live.Welcome.Pid}, protocol {_live.Welcome.Protocol}, pool {_live.Launch.Pool ?? "default"})";
    private string WindowTitle(TerminalTab tab) => $"{tab.Label} — OverShell" + (OwnsDesktop ? "" : $" [{_live.Name} · {App.DisplayVersion}]");
    private bool Reconnecting => _live.Launch.CloneLayout is null && _live.Welcome.Tabs is { Length: > 0 };

    private string ApplyRestart() => ApplicationRestart.Apply(_settings.Session.RestartWithWindows && !_live.Launch.Temporary,
        (_live.Name == InstanceLaunch.Main ? "" : $" --instance {_live.Name}") + (_live.Launch.Pool is { } pool ? $" --host {pool}" : ""));

    private void InitializeInstances()
    {
        _live.Received += packet => Dispatcher.BeginInvoke(() => ReceiveLive(packet));
        _live.Listen();
        _shell.TabOrderChanged += () => _liveDirty = true;
        _shell.ActiveTabChanged += _ => _liveDirty = true;
        LocationChanged += (_, _) => _liveDirty = true;
        SizeChanged += (_, _) => { _liveDirty = true; FitChrome(); };
        RegisterFleetCommands();
        RegisterUpdateCommands();
        _shell.SettingsChanged += () => { if (OwnsDesktop) _live.Send(new("reload")); };
        Activated += (_, _) => _live.Send(new("focus"));
        _commands.Register("instance.disconnect", "Instances: Disconnect and keep running", "Instances", Disconnect,
            () => _handoff is null, $"Leave {_live.Name} running in the background. Reconnect with --instance {_live.Name}");
        _commands.Register("instance.switch", "Instances: Switch or reconnect…", "Instances", () => ChooseInstance(LaunchAction.Reuse), description: InstanceDetail.Replace('\n', ' '));
        _commands.Register("instance.terminate", "Instances: Terminate instance and all terminals", "Instances", TerminateInstance, () => _handoff is null && !_superseded);
        _commands.Register("instance.restart", "Instances: Restart UI", "Instances", () => StartWindow("--instance", _live.Name, "--upgrade"),
            () => _handoff is null && !_superseded, "Reconnect this build to the same processes");
        _commands.Register("instance.cancelTransfer", "Instances: Cancel incoming transfer", "Instances", CancelHandoff,
            () => _handoff is not null && !_commitSent && HostConnected, "Keep the current owner of all terminals");
        _commands.Register("instance.new", "Instances: New named instance…", "Instances", NewInstance);
        _commands.Register("instance.dev", "Instances: Open development environment", "Instances", () => StartWindow("--dev"));
        _commands.Register("instance.temporary", "Instances: New temporary instance", "Instances", () => StartWindow("--temporary"));
        _commands.Register("instance.clone", "Instances: Try this layout in a temporary instance", "Instances", () =>
        {
            PublishLive();
            StartWindow("--temporary", "--clone-layout", _live.Name);
        }, description: "Fresh shells in these directories; no agent or workspace commands replayed");
        _commands.Register("instance.upgrade", "Upgrade: Replace an instance UI with this build…", "Instances", () => ChooseInstance(LaunchAction.Upgrade),
            description: $"Reconnect to the same running processes with UI {App.DisplayVersion}");
        _commands.Register("instance.moveTab", "Instances: Move tab to…", "Instances", () => ChooseInstance(LaunchAction.MoveTab), () => TargetTab is not null);
        _commands.Register("instance.moveProject", "Instances: Move project to…", "Instances", () => ChooseInstance(LaunchAction.MoveProject),
            () => TargetTab?.WorkingDirectory is not null, "Move running terminals in the same repository or directory together");
        _commands.Register("instance.merge", "Instances: Merge into…", "Instances", () => ChooseInstance(LaunchAction.Merge));
        Loaded += (_, _) =>
        {
            RefreshWorkspace();
            if (_handoff is null) { ActivateShortcuts(); RestoreLiveFloats(); }
            PublishLive();
            if (_live.Launch.Action == LaunchAction.NewTab && Reconnecting) NewTab(_catalog.DefaultProfile);
            if (_handoff is not null)
            {
                _handoffStarted = Environment.TickCount64;
                ShowStatusMessage($"Connecting to {_live.Name} · verifying live terminals…");
            }
            else if (Reconnecting) ShowStatusMessage($"Reconnected to {_live.Name} · {Tabs.Count} live tabs");
        };
    }

    private LiveTab DescribeLive(TerminalTab tab) => new(CaptureTab(tab), tab.Profile, tab.Scheme, tab.IsOneShot,
        tab.Alias, tab.FontSize, tab.State.ToString(), tab.Session.ProcessId, tab.NeedsAttention, tab.AttentionSince,
        tab.OpenRequest?.Title ?? tab.Summary, tab.IsFocused, RuntimeShortcuts.Where(r => r.TabId == tab.Id).ToArray(), CaptureLiveFloat(tab));

    private void PublishLive()
    {
        if (_handoff is not null || _superseded || _staged.Count != 0) return;
        _liveDirty = false;
        _nextFullPublish = Environment.TickCount64 + 30000;
        var layout = BuildSessionSnapshot(null);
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
                HandoffProgress.Text = $"{(_incoming ? "Moving terminals" : "Replacing UI")} · {ready} of {_staged.Count} ready · input stays with the original window";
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
        return _live.Welcome.Layout?.View ?? _settings.View;
    }

    private TerminalTab AttachLive(LiveTab info)
    {
        var saved = info.Saved;
        var tab = AddTab(info.Profile, false, extra: saved.Extra, namingId: saved.NamingId, userLabel: saved.Label,
            scheme: info.Scheme, lifetime: saved.Lifetime, oneShot: info.OneShot, live: info, initialize: t => t.Group = saved.Group);
        tab.SeedResume(saved.SessionId, saved.ResumeCommand, saved.SessionTitle);
        if (info.Alias is not null) _addresses.Assign(tab.Id, info.Alias);
        if (info.Shortcuts is { Length: > 0 }) _incomingShortcuts.AddRange(info.Shortcuts.Where(s => s.TabId == tab.Id));
        return tab;
    }

    private async void TerminateInstance()
    {
        if (_settings.Session.CloseAction(_live.Launch.Temporary, false, explicitEnd: true) == WindowCloseAction.Ask &&
            await _shell.Ui.AskAsync($"Terminate all {Tabs.Count} terminals in {_live.Name}?", ["Cancel", "End processes"]) != 1) return;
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
            case "terminate": CloseWithoutAsking(); break;
            case "renamed":
                RefreshWorkspace();
                if (ActiveTab is { } renamed) Title = WindowTitle(renamed);
                ApplicationRestart.Apply(false);
                ApplyRestart();
                ShowStatusMessage($"Renamed instance to {_live.Name}");
                break;
            case "pong":
                if (_healthWarning) ShowStatusMessage("Session host is responding again");
                _healthWarning = false;
                break;
            case "activate" when packet.Launch is { } launch:
                if (launch.Destination is not null)
                {
                    MoveTo(launch.Destination, Selection(launch.Action, _tabsById.GetValueOrDefault(launch.SourceTab ?? "")), packet.Generation, packet.Ticket);
                    break;
                }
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
                _replayingReport = packet.Flag == true;
                try { if (_tabsById.TryGetValue(report.TabId, out var tab)) tab.ApplyReport(report); }
                finally { _replayingReport = false; }
                break;
            case "list": _listRequest?.TrySetResult(packet.Instances ?? []); break;
            case "offer" when packet.Ticket is { } ticket && packet.Tabs is { Length: > 0 } batch:
                _handoff = ticket;
                _handoffStarted = Environment.TickCount64;
                _incoming = true;
                try
                {
                    foreach (var info in batch)
                    {
                        if (info.Alias is { } alias && Tabs.Any(t => alias.Equals(t.Alias, StringComparison.OrdinalIgnoreCase)))
                            throw new InvalidOperationException($"Alias @{alias} already exists in {_live.Name}");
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
                    ShowStatusMessage($"Moved {moved.Length} live tabs to {packet.Id}");
                }
                break;
            case "replaced":
                _superseded = true;
                Disconnect();
                break;
            case "committed" when packet.Ticket == _handoff:
                _handoff = null;
                _commitSent = false;
                if (ActiveTab is { } active) Title = WindowTitle(active);
                foreach (var t in _staged)
                {
                    t.InputAvailabilityChanged();
                    t.Session.Resize(t.Grid.Columns, t.Grid.Rows);
                }
                if (_incoming && _staged.FirstOrDefault() is { } movedTab) Presentations.ShowNormally(movedTab.Id);
                else if (OwnsDesktop) TakeDesktop(packet.Pid);
                _incoming = false;
                _staged.Clear();
                ActivateShortcuts();
                ApplyEndpointControl();
                UpdateJumpList();
                PublishLive();
                SaveSession(force: true);
                BringToFront();
                ShowStatusMessage($"{_live.Name} · connected to {Tabs.Count} terminals · UI {App.DisplayVersion}");
                if (packet.Ticket == _live.Welcome.Ticket)
                {
                    RestoreLiveFloats();
                    ReplacementFinished?.Invoke(null);
                }
                break;
            case "aborted" when packet.Ticket == _handoff:
                HandoffBar.Visibility = Visibility.Collapsed;
                _trace.Write($"handoff: {packet.Error}");
                if (_incoming)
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
            case "lost":
                HandoffBar.Visibility = Visibility.Collapsed;
                _trace.Write($"session host disconnected: {packet.Error}");
                if (_handoff is not null && !_incoming) ReplacementFinished?.Invoke("Session host disconnected during UI replacement");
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
                Title = $"Disconnected — {_live.Name} — OverShell";
                ShowDisconnectedBanner(BarsHost);
                foreach (var tear in _tearOffs) ShowDisconnectedBanner(tear.Bars);
                Body.IsEnabled = CaptionTabsHost.IsEnabled = BottomBar.IsEnabled = ViewSwitch.IsEnabled = Prompt.IsEnabled = false;
                ForgetEndpointFile();
                ShowStatusMessage($"Connection lost to {_live.Name}. Input paused.");
                if (_settings.SessionHost.Reconnect && _live.Welcome.Generation is { } generation) RecoverConnection(generation);
                else ShowRecovery();
                break;
            case "error": ShowStatusMessage(packet.Error ?? "Session host error"); break;
        }
    }

    private void ShowDisconnectedBanner(System.Windows.Controls.Panel bars)
    {
        var pool = _live.Launch.Pool is { } name ? $" --host {name}" : "";
        var warning = new System.Windows.Controls.TextBlock
        {
            Text = $"Disconnected · Input disabled. Reconnect: OverShell{pool} --attach {_live.Name}",
            Padding = new Thickness(14, 8, 14, 8), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
        };
        warning.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "State.Error");
        warning.SetResourceReference(System.Windows.Controls.TextBlock.BackgroundProperty, "Surface.Chrome");
        bars.Children.Insert(0, warning);
    }

    private void ShowRecovery() => ShowStatusMessage($"No live connection. Use --attach {_live.Name} to retry, or --instance {_live.Name} for disk recovery.");

    private async void RecoverConnection(string generation)
    {
        // Use a fresh renderer instead of duplicating history in the damaged one.
        // A different host generation must never spawn replacement shells automatically.
        var until = Environment.TickCount64 + 1000L * Math.Clamp(_settings.SessionHost.ReconnectSeconds, 5, 300);
        var roots = new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, _live.Launch.Pool);
        var started = false;
        while (IsVisible && Environment.TickCount64 < until)
        {
            await Task.Delay(500);
            if (!IsVisible) return;
            try
            {
                using var probe = await LiveClient.Open(roots, new(LaunchAction.List));
                var match = probe.Welcome.Instances?.FirstOrDefault(i => i.Generation == generation);
                if (match is null || !IsVisible) break;
                if (match.UiPid is { } pid && pid != Environment.ProcessId && match.Tabs.Length > 0) { Disconnect(); return; }
                if (!started && match.UiPid is null)
                {
                    StartWindow("--attach", match.Name, "--expect", generation);
                    started = true;
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException or UnauthorizedAccessException) { }
        }
        if (IsVisible) ShowRecovery();
    }

    private async void TakeDesktop(int? previous)
    {
        // The outgoing process must release the global summon chord first.
        if (previous is { } pid)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception) { }
        }
        if (!IsVisible || !OwnsDesktop) return;
        if (_settings.Protocol.Register && Environment.ProcessPath is { } exe)
        {
            try { ProtocolRegistration.Register(exe); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { _trace.Write(e.Message); }
        }
        _extensions.Loaded.OfType<Extensions.SummonExtension>().FirstOrDefault()?.RetryRegistration();
    }

    private async void NewInstance()
    {
        var name = await _shell.Ui.PromptAsync("New instance name");
        if (string.IsNullOrWhiteSpace(name)) return;
        try { StartWindow("--instance", InstanceLaunch.CheckedName(name.Trim())); }
        catch (ArgumentException e) { ShowStatusMessage(e.Message); }
    }

    private async void ChooseInstance(LaunchAction action)
    {
        if (_listRequest is not null || _handoff is not null) return;
        var tab = TargetTab;
        var move = action is LaunchAction.Merge or LaunchAction.MoveProject or LaunchAction.MoveTab;
        PublishLive();
        _listRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _live.Send(new("list"));
        InstanceInfo[] instances;
        try { instances = await _listRequest.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { ShowStatusMessage("The session host did not answer"); return; }
        finally { _listRequest = null; }
        if (!IsVisible) return;
        var items = instances.Where(i => !move || i.UiPid is not null && i.Name != _live.Name)
            .Select(i => (Instance: i, Badge: _settings.Instances.Badge(_live.Launch.Pool, i.Name)))
            .OrderByDescending(row => row.Badge.Pinned).Select(row =>
            {
                var (i, badge) = row;
                return new PickItem($"{(badge.Pinned ? "★ " : "")}{badge.Title(i.Name)}{(i.Name == _live.Name ? " (current)" : "")}",
                    $"{i.Name} · {i.Tabs.Length} tabs · {i.Tabs.Count(t => t.Status == "Working")} working · {(i.UiPid is null ? "disconnected" : $"UI {i.Version?.Split('+')[0]}")}",
                    Hint: i.Temporary ? "temporary" : badge.Environment ?? (i.Isolated ? "isolated" : null),
                    Keywords: string.Join(' ', i.Tabs.Select(t => t.Saved.Project)), Tag: i);
            }).ToList();
        if (items.Count == 0) { ShowStatusMessage("Open another instance first"); return; }
        var pick = await _shell.Ui.PickAsync("›", "No matching instance", items);
        if (!IsVisible || pick?.Tag is not InstanceInfo instance) return;
        if (action == LaunchAction.Upgrade)
        {
            if (await _shell.Ui.AskAsync($"Replace {instance.Name}'s UI with {App.DisplayVersion}? Its terminals keep running.", ["Cancel", "Replace UI"]) == 1)
            {
                if (instance.Generation is { } generation) StartWindow("--instance", instance.Name, "--upgrade", "--expect", generation);
                else StartWindow("--instance", instance.Name, "--upgrade");
            }
        }
        else if (move)
        {
            var selected = Selection(action, tab);
            if (action == LaunchAction.MoveTab || await _shell.Ui.AskAsync($"Move {selected.Length} live tabs to {instance.Name}?", ["Cancel", "Move tabs"]) == 1)
                MoveTo(instance.Name, selected, instance.Generation);
        }
        else if (instance.Name == _live.Name) BringToFront();
        else if (instance.Generation is { } expected) StartWindow("--attach", instance.Name, "--expect", expected);
        else StartWindow("--instance", instance.Name);
    }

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

    private async void StartInPool(string? selectedPool, params string[] arguments)
    {
        if (selectedPool is { } pool && !arguments.Contains("--dev")) arguments = ["--host", pool, .. arguments];
        try { await ToolLaunch.DetachAsync(arguments); }
        catch (Exception e) when (e is not OutOfMemoryException) { if (IsVisible) ShowStatusMessage(e.Message); }
    }
}
