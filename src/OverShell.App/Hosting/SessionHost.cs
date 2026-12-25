using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

/// <summary>One local host per user/session/state pool. Only the control plane takes _gate;
/// terminal reads, writes, integration reports and pipe writes have independent queues.</summary>
internal sealed class SessionHost(InstanceRoots roots, bool probeLegacy = false) : IDisposable
{
    private sealed class Peer(Outbox output)
    {
        public Outbox Output { get; } = output;
        public string? Version;
        public string? Executable;
        public int? Pid;
        public InstanceLaunch? Route;
        public string? DestinationGeneration;
        public bool MoveReceipts;
        public bool Restoring;
        public Workspace? Workspace;
        public bool Send(Packet packet) => Output.Send(packet);
    }

    private sealed class Workspace(string name, bool isolated, bool temporary, FileStream lease)
    {
        public string Name { get; set; } = name;
        public bool Isolated { get; } = isolated;
        public bool Temporary { get; } = temporary;
        public FileStream Lease { get; } = lease;
        public string Generation { get; } = Guid.NewGuid().ToString("N");
        public HostCheckpoint Checkpoint { get; } = new(Path.GetDirectoryName(lease.Name)!);
        public bool Dirty;
        public long NextCheckpoint;
        public Peer? Owner;
        public string? PreviousExecutable;
        public Transfer? Transfer;
        public PendingMove? Move;
        public string? LocalMove;
        public bool Busy => Transfer is not null || Move is not null;
        // Only a newly allocated target may be discarded on abort. An ordinary
        // workspace with a lost controller is never an uncommitted destination.
        public bool Opening;
        public bool Parked;
        public long Focus;
        public SessionSnapshot? Layout;
        public EndpointInfo? Control;
        public string? ActiveId;
        public List<LiveTerminal> Terminals { get; } = [];
        public LiveTab[] Tabs => Terminals.Select(t => t.Describe()).ToArray();
        public InstanceInfo Info => new(Name, Owner?.Version, Owner?.Pid, Tabs, Isolated, Temporary, Generation);
    }

    // A command-line move first asks the source UI to resolve its selection. Keep
    // that caller until commit/abort. A stale response must not move a later set.
    private sealed class PendingMove(Peer caller)
    {
        public Peer Caller { get; } = caller;
        public string Ticket { get; } = Guid.NewGuid().ToString("N");
        public long Deadline { get; } = Environment.TickCount64 + 55000;
    }

    // For a replacement, From == To. A migration uses the same read-only staging
    // and commit handshake, but transfers a subset of the source's terminals.
    private sealed class Transfer(Workspace from, Workspace to, Peer? candidate, LiveTerminal[] terminals)
    {
        public Workspace From { get; } = from;
        public Workspace To { get; } = to;
        public Peer? Candidate { get; set; } = candidate;
        public LiveTerminal[] Terminals { get; } = terminals;
        public string Ticket { get; init; } = Guid.NewGuid().ToString("N");
        public long Deadline { get; set; } = Environment.TickCount64 + 45000;
        public HashSet<LiveTerminal> Attached { get; } = [];
        public bool Replacement => From == To;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Workspace> _instances = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _retiringPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Task> _checkpointCleanup = [];
    private readonly AgentRules _rules = AgentRules.Load(AppPaths.AgentsDir, Core.Plugins.PluginStore.For(AppPaths.ConfigRoot).Discover());
    private readonly CancellationTokenSource _stop = new();
    private int _connections;
    private long _clock;
    private long _lastUse = Environment.TickCount64;
    private bool _used;
    private bool _retiring;
    private readonly DateTimeOffset _started = DateTimeOffset.Now;
    private volatile string? _storageError;
    private SessionHostSettings _policy = new();
    private NotificationSettings _notifications = new();
    private InstanceSettings _identities = new();
    private long _reloadAfter = long.MaxValue;
    private bool _reloading;
    private BackgroundAlerts? _alerts;
    private bool _explainHide;
    private bool DesktopNotifications { get; init; }
    private readonly string _settingsFile = AppPaths.SettingsFile;
    private readonly ProgramResumeStore _programs = new(roots.Root);

    public static int Run(InstanceRoots roots)
    {
        using var singleton = new Mutex(true, @"Local\" + roots.PipeName, out var created);
        if (!created) return 0;
        try
        {
            using var host = new SessionHost(roots, roots.Pool is null)
            {
                // Unit hosts and private-desktop fixtures never register real Explorer icons or toasts.
                DesktopNotifications = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) &&
                    string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST")),
            };
            using var settings = host.WatchSettings();
            Task.Run(host.RunAsync).GetAwaiter().GetResult();
            return 0;
        }
        finally { singleton.ReleaseMutex(); }
    }

    public async Task RunAsync()
    {
        LoadPolicy();
        var pipeName = roots.PipeName;
        using var timer = new Timer(_ => Tick(), null, 500, 500);
        while (!_stop.IsCancellationRequested)
        {
            var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            try { await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { server.Dispose(); break; }
            catch (IOException) { server.Dispose(); continue; }
            lock (_gate) { _connections++; _used = true; }
            _ = Serve(server);
        }
    }

    // A pool may have only isolated windows, or no UI at all. Observe the host's
    // original shared file independently of any window's configuration root.
    private FileSystemWatcher? WatchSettings()
    {
        FileSystemWatcher? watcher = null;
        try
        {
            var folder = Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile)!);
            watcher = new FileSystemWatcher(folder.FullName, Path.GetFileName(_settingsFile));
            watcher.Created += (_, _) => QueueReload();
            watcher.Changed += (_, _) => QueueReload();
            watcher.Deleted += (_, _) => QueueReload();
            watcher.Renamed += (_, _) => QueueReload();
            watcher.Error += (_, _) => QueueReload();
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher?.Dispose();
            Diagnostics.TraceLog.Agents.Write($"Session host settings watch: {e.Message}");
            return null;
        }
    }

    private void QueueReload() => Interlocked.Exchange(ref _reloadAfter, Environment.TickCount64 + 400);

    private void LoadPolicy()
    {
        // Serialize reloads and keep parsing/file access outside the control lock.
        try
        {
            var settings = AppSettings.Load(File.Exists(_settingsFile) ? _settingsFile : null);
            if (settings.HasLoadError) return;
            lock (_gate)
            {
                if (_stop.IsCancellationRequested) return;
                var previous = _policy;
                _notifications = settings.Notifications;
                _identities = settings.Instances;
                _policy = settings.SessionHost;
                if (_policy.CheckpointSeconds < previous.CheckpointSeconds)
                    foreach (var space in _instances.Values) space.NextCheckpoint = 0;
                if ((_policy.MemoryMiB, _policy.HistoryMiB, _policy.DiskMiB) != (previous.MemoryMiB, previous.HistoryMiB, previous.DiskMiB))
                    BudgetHistory();
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Diagnostics.TraceLog.Agents.Write($"Session host settings: {e.Message}"); }
        finally { lock (_gate) _reloading = false; }
    }

    private void Tick()
    {
        lock (_gate)
        {
            var now = Environment.TickCount64;
            var due = Interlocked.Read(ref _reloadAfter);
            if (!_reloading && due <= now && Interlocked.CompareExchange(ref _reloadAfter, long.MaxValue, due) == due)
            {
                _reloading = true;
                _ = Task.Run(LoadPolicy);
            }
            var notifications = _notifications;
            var showTray = DesktopNotifications && notifications.TrayIcon;
            (Workspace Space, string? Tab)? tray = null;
            foreach (var space in _instances.Values.ToArray())
            {
                if (space.Move is { } move && move.Deadline < now) CancelMove(space, "The requested move timed out");
                if (space.Transfer is { } transfer && transfer.Deadline < now) Abort(transfer, "The destination did not become ready in time");
                foreach (var tab in space.Terminals)
                {
                    tab.Tick();
                    if (showTray && tray?.Tab is null && tab.Waiting) tray = (space, tab.Id);
                    if (tab.Notice() is { } notice && DesktopNotifications && notifications.BackgroundToast && space.Owner is null &&
                        notifications.Sinks.GetValueOrDefault("toast")?.When.Allows(notice, TimeOnly.FromDateTime(DateTime.Now)) != false)
                        (_alerts ??= new(roots)).Notify(space.Name, space.Generation, notice, _identities);
                }
                if (space.NextCheckpoint <= now) Checkpoint(space);
            }
            if (showTray && _instances.Values.Where(s => !s.Opening).MaxBy(s => s.Focus) is { } last)
            {
                var target = tray?.Space ?? last;
                (_alerts ??= new(roots)).Tray(target.Name, target.Generation, tray?.Tab, _instances.Values.Count(s => !s.Opening),
                    _instances.Values.Count(s => s.Owner is null && !s.Opening), _identities);
                if (_explainHide) { _alerts.ExplainHide(); _explainHide = false; }
            }
            else if (_alerts is not null) { _alerts.Dispose(); _alerts = null; }
            if (_instances.Count == 0 && _connections == 0 && _retiringPaths.Count == 0 && now - _lastUse > (_used ? 2500 : 15000)) _stop.Cancel();
        }
    }

    private async Task Serve(NamedPipeServerStream pipe)
    {
        using var connection = pipe;
        var peer = new Peer(new Outbox(pipe));
        var writing = peer.Output.Pump();
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            var hello = await LiveProtocol.Read(pipe, deadline.Token).ConfigureAwait(false);
            lock (_gate)
            {
                if (hello.Kind != "hello" || hello.Protocol != LiveProtocol.Major || hello.Launch is null)
                {
                    peer.Send(new("error", Error: $"Incompatible session host (protocol {LiveProtocol.Major}). Use a compatible UI or a separate --host name."));
                    return;
                }
                peer.Pid = hello.Pid;
                peer.Version = hello.Version;
                peer.MoveReceipts = hello.MoveReceipts == true;
                if (hello.Launch.Action != LaunchAction.List) peer.Executable = ClientExecutable(pipe, hello.Pid);
                if (hello.Management is { } request && hello.Launch.Action == LaunchAction.List)
                {
                    Manage(request);
                    peer.Send(new("ok"));
                    return;
                }
                if (hello.Flag == true && hello.Launch.Action == LaunchAction.List)
                {
                    peer.Send(new("list", Protocol: LiveProtocol.Major, Directory: Inspect()));
                    return;
                }
                if (!Open(peer, hello.Launch)) return;
            }
            while (true)
            {
                var packet = await LiveProtocol.Read(pipe, _stop.Token).ConfigureAwait(false);
                lock (_gate) { if (!Handle(peer, packet)) break; }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or JsonException or InvalidDataException) { }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            peer.Send(new("error", Error: e.Message));
        }
        finally
        {
            lock (_gate)
            {
                Leave(peer);
                _connections--;
                _lastUse = Environment.TickCount64;
            }
            peer.Output.Complete();
            await Task.WhenAny(writing, Task.Delay(2000)).ConfigureAwait(false);
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int pid);

    // Rollback may only point at a real UI that actually held the controller lease.
    private static string? ClientExecutable(NamedPipeServerStream pipe, int? claimed)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid) || pid != claimed) return null;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            var path = process.MainModule?.FileName;
            return string.Equals(Path.GetFileName(path), "OverShell.exe", StringComparison.OrdinalIgnoreCase) ? path : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { return null; }
    }

    private IEnumerable<Workspace> Recent => _instances.Values.Where(s => !s.Opening).OrderByDescending(s => s.Focus);

    private void BudgetHistory()
    {
        var capacity = _policy.HistoryCapacity(_instances.Values.Sum(i => i.Terminals.Count));
        var directory = Path.Combine(roots.Root, "live-history");
        foreach (var space in _instances.Values)
            foreach (var terminal in space.Terminals)
                terminal.Budget(capacity, space.Temporary ? 0 : Math.Clamp(_policy.DiskMiB, 0, 128), directory);
    }

    private void Checkpoint(Workspace space)
    {
        space.NextCheckpoint = Environment.TickCount64 + 1000L * Math.Clamp(_policy.CheckpointSeconds, 1, 300);
        if (space.Temporary) return;
        foreach (var t in space.Terminals) space.Dirty |= t.TakeChange();
        if (!space.Dirty) return;
        space.Dirty = false;
        var snapshot = CaptureCheckpoint(space);
        _ = space.Checkpoint.WriteAsync(snapshot, error => { _storageError = error; Volatile.Write(ref space.Dirty, true); });
    }

    private SessionSnapshot CaptureCheckpoint(Workspace space, SessionCloseReason? reason = null)
    {
        var layout = space.Layout;
        var tabs = space.Terminals.Select(t => t.Checkpoint()).OfType<SavedTab>().ToList();
        return new SessionSnapshot
        {
            CloseReason = reason,
            StartedAt = layout?.StartedAt ?? _started, SavedAt = DateTimeOffset.Now, View = layout?.View ?? "terminal",
            Window = layout?.Window, LayoutOverrides = layout?.LayoutOverrides ?? new(), RecentlyClosed = layout?.RecentlyClosed ?? [],
            Blocks = layout?.Blocks,
            ActiveIndex = Math.Max(0, tabs.FindIndex(t => t.Id == space.ActiveId)), Tabs = tabs,
        };
    }

    private HostHealth Health()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var spaces = _instances.Values;
        var count = spaces.Sum(s => s.Terminals.Count);
        return new(Environment.ProcessId, App.InformationalVersion, LiveProtocol.Major, Environment.ProcessPath ?? "", _started,
            process.WorkingSet64, process.PrivateMemorySize64, spaces.Count(s => s.Owner is not null), count,
            spaces.Sum(s => s.Terminals.Sum(t => t.JournalBytes)), spaces.Sum(s => s.Owner?.Output.PendingBytes ?? 0), _storageError,
            Retiring: _retiring, DiskBytes: spaces.Sum(s => s.Terminals.Sum(t => t.DiskBytes)))
        {
            HistoryLimitBytes = 2L * count * _policy.HistoryCapacity(count),
            BackgroundWorkspaces = spaces.Count(s => s.Owner is null && !s.Opening),
            TrayStatus = !_notifications.TrayIcon ? "disabled" : !DesktopNotifications ? "private" : _alerts?.Registered == true ? "registered" : "unavailable",
            Capabilities = new(LiveShortcuts: true, LiveFloats: true, PanelGeometry: true, MoveReceipts: true) { MoveToNewWindow = true, SavedTerminals = true },
        };
    }

    private Packet List() => new("list", Instances: Recent.Select(s => s.Info).ToArray(), Version: App.InformationalVersion,
        Pid: Environment.ProcessId, Protocol: LiveProtocol.Major, Health: Health());

    private DirectoryHost Inspect() => new(roots.Pool, Health(), Recent.Select(space =>
    {
        var ordered = space.Terminals.GroupBy(t => t.Describe().Saved.Group ?? "", StringComparer.Ordinal).SelectMany(g => g).ToArray();
        var hints = Core.Tabs.TabHints.Assign(ordered.Select(t => t.Id).ToArray());
        var tabs = ordered.Select((t, i) => t.SummaryFor(new(roots.Pool, space.Name, space.Generation, t.Id), hints[i].Text)).ToArray();
        return new DirectoryInstance(space.Name, space.Generation, space.Owner?.Pid, space.Owner?.Version,
            space.Temporary, space.Isolated, tabs, space.Owner?.Executable, space.PreviousExecutable) { Parked = space.Parked };
    }).ToArray());

    private void Manage(InstanceRequest request)
    {
        var space = _instances.Values.FirstOrDefault(s => s.Generation == request.Generation)
            ?? throw new InvalidOperationException("The selected instance is no longer running");
        if (space.Busy) throw new InvalidOperationException("Wait for the current transfer");
        if (request.Expected is { } expected && !expected.Matches(space.Name, space.Owner?.Pid, space.Terminals.Select(t => t.Id)))
            throw new InvalidOperationException("The workspace changed. Refresh and review its terminals before retrying.");
        if (request.HostUpgrade is { } targets && request.Operation is InstanceOperation.Terminate or InstanceOperation.Disconnect)
        {
            var hideRestored = request.Operation == InstanceOperation.Disconnect && space.Owner?.Restoring == true;
            if (!_retiring && !hideRestored || request.Expected is null || space.Temporary || space.Parked || space.Opening ||
                request.Operation == InstanceOperation.Terminate && space.Owner is not null ||
                targets.Length != space.Terminals.Count || space.Terminals.Any(t =>
                {
                    var current = t.SummaryFor(new(roots.Pool, space.Name, space.Generation, t.Id), "");
                    return !t.Running || !targets.Contains(InstanceRequest.RestartTarget.For(current)) || current.ControlDenied ||
                        t.Describe() is { PendingDelivery: true } or { UnsentDraft: true } or { OneShot: true } or { Controlled: true } ||
                        current.State is "Working" or "Blocked" or "Error" or "Exited" ||
                        (current.Harness == null ? current.AtPrompt == false : current.SessionReported != true || current.State is not ("Idle" or "Done"));
                }))
                throw new InvalidOperationException("Host restart cancelled: a workspace became busy or changed.");
        }
        switch (request.Operation)
        {
            case InstanceOperation.CloseSavedTab:
                if (request.Expected is null || space.Terminals.FirstOrDefault(t => t.Id == request.Name) is not { } terminal)
                    throw new InvalidOperationException("The reviewed terminal is no longer available");
                if (space.Owner is { } controller)
                {
                    if (!controller.Send(new("closeSaved", terminal.Id, Management: request))) throw new InvalidOperationException("The window disconnected");
                }
                else if (space.Parked)
                {
                    space.Terminals.Remove(terminal);
                    _ = Task.Run(terminal.ClosePermanently);
                    if (space.Terminals.Count == 0) Remove(space);
                    else { space.Dirty = true; Checkpoint(space); BudgetHistory(); }
                }
                else throw new InvalidOperationException("Reconnect this workspace before closing a single terminal");
                break;
            case InstanceOperation.Disconnect:
                if (space.Owner?.Send(new("activate", Launch: new(LaunchAction.Disconnect), Management: request)) != true)
                    throw new InvalidOperationException("Already disconnected");
                break;
            case InstanceOperation.Terminate:
                // An attached UI archives its window on close. A hidden one
                // has no UI, so capture it here before disposing its terminals.
                if (space.Owner is null) Remove(space, space.Temporary || space.Parked || space.Opening ? null : CaptureCheckpoint(space, SessionCloseReason.Closed));
                else if (!space.Owner.Send(new("terminate", Management: request))) throw new InvalidOperationException("The window disconnected. Refresh before retrying.");
                break;
            case InstanceOperation.Rename:
                if (space.Temporary || space.Parked) throw new InvalidOperationException("Temporary and parked instances cannot be renamed");
                var name = InstanceLaunch.CheckedName(request.Name ?? "");
                if (_instances.ContainsKey(name)) throw new InvalidOperationException("That instance already exists");
                roots.Rename(space.Name, name);
                _instances.Remove(space.Name);
                _instances.Add(name, space);
                space.Name = name;
                space.Owner?.Send(new("renamed", Text: name));
                break;
            case InstanceOperation.Retire: _retiring = true; break;
            case InstanceOperation.CancelRetirement: _retiring = false; break;
            default: throw new ArgumentException("Unknown instance operation");
        }
    }

    private bool Open(Peer peer, InstanceLaunch launch)
    {
        if (launch.Temporary && (launch.Name is not null || !launch.Isolated || launch.Action != LaunchAction.Start))
            throw new ArgumentException("Temporary instances are always newly allocated");
        if (launch.Action == LaunchAction.List) { peer.Send(List()); return false; }
        var legacyMain = probeLegacy && !_instances.ContainsKey(InstanceLaunch.Main) && SingleInstance.LegacyRunning;
        // Unclaimed transfers reserve their number but never win a reuse request.
        var names = launch.Action == LaunchAction.Start ? _instances.Keys.ToArray() : Recent.Select(s => s.Name).ToArray();
        var name = launch.Resolve(names, legacyMain || _instances.ContainsKey(InstanceLaunch.Main));
        if (launch.Links?.FirstOrDefault() is { } link && ProtocolRequest.Parse(link) is
            { Action: ProtocolAction.Focus or ProtocolAction.Float or ProtocolAction.Reply, Target: { } id })
            name = Recent.FirstOrDefault(s => s.Terminals.Any(t => t.Id == id))?.Name ?? name;
        if (name == InstanceLaunch.Main && legacyMain) throw new InvalidOperationException(SingleInstance.LegacyMainNotice);
        _instances.TryGetValue(name, out var space);
        if (launch.Action == LaunchAction.RestoreHost && (space != null || launch.RestoreUpgrade == null || peer.Version != App.InformationalVersion ||
            !string.Equals(peer.Executable, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A host restore needs an unused workspace and the selected host build.");
        peer.Restoring = launch.Action == LaunchAction.RestoreHost;
        if (launch.Expected is not null && launch.Expected != space?.Generation) throw new InvalidOperationException("The original instance is no longer live");
        if (launch.MoveTicket is { } ticket)
        {
            if (launch.Action != LaunchAction.Attach || space is not { Opening: true, Transfer: { Candidate: null } offer } ||
                space != offer.To || space.Generation != launch.Expected || ticket != offer.Ticket || offer.Deadline < Environment.TickCount64)
                throw new InvalidOperationException("The workspace transfer is no longer available");
            peer.Workspace = space;
            offer.Candidate = peer;
            // Stage exactly the live selection. Tear-offs and floated views are
            // presentations owned by the source, not extra windows to restore.
            var batch = offer.Terminals.Select(t => t.Describe()).Select(t => t with
                { Floating = null, Saved = t.Saved with { Detached = false, Window = null } }).ToArray();
            peer.Send(new("welcome", name, offer.From.ActiveId, Version: App.InformationalVersion, Pid: Environment.ProcessId, Protocol: LiveProtocol.Major,
                Launch: launch with { Name = name, Isolated = space.Isolated }, Tabs: batch, Ticket: ticket, Generation: space.Generation)
                { SupportsProgramResume = ProgramResumeStore.Available });
            return true;
        }
        if (launch.Action == LaunchAction.Attach && (space is null || space.Terminals.Count == 0 ||
            launch.Expected is not null && space.Generation != launch.Expected))
            throw new InvalidOperationException($"No matching live instance '{name}'. No session was restored.");
        if (launch.Action == LaunchAction.Attach && launch.Links?.FirstOrDefault() is { } jump &&
            ProtocolRequest.Parse(jump) is { Target: { } tab, Action: ProtocolAction.Focus or ProtocolAction.Float } &&
            space!.Terminals.All(t => t.Id != tab)) throw new InvalidOperationException("That terminal has closed");
        if (launch.Destination is { } to)
        {
            if (space?.Owner is null || !_instances.TryGetValue(to, out var target) || target.Owner is null)
                throw new InvalidOperationException("Both instances must have an attached window to move live tabs");
            peer.DestinationGeneration = target.Generation;
        }
        if (launch.SourceTab is { } tabId && space?.Terminals.All(t => t.Id != tabId) != false)
            throw new InvalidOperationException("Unknown source tab. Use --instances to see live tab IDs.");
        if (space is not null && (launch.CloneLayout is not null || launch.Fresh || launch.Isolated && !space.Isolated))
            throw new InvalidOperationException("That instance already exists. Choose another name.");
        if (space?.Owner is { } owner && launch.Action != LaunchAction.Upgrade)
        {
            peer.Send(new("route", name, Pid: owner.Pid));
            peer.Workspace = space;
            peer.Route = launch;
            return true;
        }
        if (launch.Action == LaunchAction.Disconnect || (space is null && launch.Action == LaunchAction.Upgrade))
            throw new InvalidOperationException("No matching live instance");
        Workspace? clone = null;
        if (launch.CloneLayout is { } source)
        {
            if (!_instances.TryGetValue(source, out clone) || clone.Terminals.Count == 0) throw new InvalidOperationException("No such layout source");
            if (name == InstanceLaunch.Main || File.Exists(Path.Combine(roots.For(name), "session.json")))
                throw new InvalidOperationException("Clone into a new name or use --temporary to protect the saved session");
        }
        space ??= CreateWorkspace(name, launch.Isolated, launch.Temporary);
        if (space.Busy) throw new InvalidOperationException("A transfer is in progress");
        peer.Workspace = space;
        if (space.Owner is not null)
        {
            if (space.Terminals.Count == 0) throw new InvalidOperationException("The previous UI is still starting");
            space.Transfer = new Transfer(space, space, peer, space.Terminals.ToArray());
        }
        else
        {
            space.Parked = false;
            space.Owner = peer;
            space.Focus = ++_clock;
        }
        peer.Send(new("welcome", name, clone?.ActiveId ?? space.ActiveId, Version: App.InformationalVersion, Pid: Environment.ProcessId, Protocol: LiveProtocol.Major,
            PreviousVersion: space.Transfer is null ? null : space.Owner?.Version,
            Launch: launch with { Name = name, Isolated = space.Isolated, Temporary = space.Temporary },
            Tabs: clone?.Tabs ?? space.Tabs, Layout: clone?.Layout ?? space.Layout, Ticket: space.Transfer?.Ticket, Generation: space.Generation)
            { SupportsProgramResume = ProgramResumeStore.Available });
        return true;
    }

    private Workspace CreateWorkspace(string name, bool isolated, bool temporary, bool forTransfer = false)
    {
        if (_retiring) throw new InvalidOperationException("This host is retiring. Use a different --host pool or cancel retirement.");
        var path = roots.For(name);
        if (_retiringPaths.Contains(path)) throw new InvalidOperationException("The workspace is still shutting down");
        if (forTransfer && (name == InstanceLaunch.Main || _instances.ContainsKey(name) || Directory.Exists(path)))
            throw new InvalidOperationException("That workspace already exists or has saved work. Open it first or choose a new name.");
        if (temporary && Directory.Exists(path)) throw new InvalidOperationException("Temporary directory collision");
        var folder = Directory.CreateDirectory(path);
        var mode = forTransfer || temporary ? FileMode.CreateNew : FileMode.OpenOrCreate;
        FileStream lease;
        try { lease = new FileStream(Path.Combine(folder.FullName, ".live.lock"), mode, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException e) { throw new InvalidOperationException("Another host owns this state directory. Choose a different instance name.", e); }
        try
        {
            var space = new Workspace(name, isolated || Directory.Exists(Path.Combine(folder.FullName, "instance-config")), temporary, lease) { Opening = forTransfer };
            // A later lease (including one from another Windows session) invalidates
            // any outstanding cleanup request for this directory. A provisional
            // workspace only schedules cleanup if its initial handoff aborts.
            if (lease.Length > 0) lease.SetLength(0);
            if (temporary || forTransfer)
            {
                lease.Write(System.Text.Encoding.ASCII.GetBytes(space.Generation));
                lease.Flush();
            }
            _instances.Add(name, space);
            return space;
        }
        catch { lease.Dispose(); throw; }
    }

    private bool Handle(Peer peer, Packet packet)
    {
        var space = peer.Workspace!;
        if (peer.Route is { } route)
        {
            if (packet.Kind != "deliver" || space.Owner is not { } recipient)
            {
                peer.Send(new("error", Error: "Window has gone away"));
                return false;
            }
            if (route.Destination is not null && space.Busy)
            {
                peer.Send(new("error", Error: "Wait for the current transfer"));
                return false;
            }
            var move = route.Destination is not null && peer.MoveReceipts && recipient.MoveReceipts ? new PendingMove(peer) : null;
            if (!recipient.Send(new("activate", Launch: route, Generation: peer.DestinationGeneration, Ticket: move?.Ticket)))
                peer.Send(new("error", Error: "Window has gone away"));
            else if (move is not null)
            {
                space.Move = move;
                return true; // keep reading so a cancelled caller releases its reservation
            }
            else peer.Send(new("ok"));
            return false;
        }
        var owner = space.Owner == peer;
        var transfer = space.Transfer;
        var candidate = transfer?.Candidate == peer;
        var terminal = space.Terminals.FirstOrDefault(t => t.Id == packet.Id);
        if (packet.Kind == "attach")
        {
            var staged = candidate ? transfer!.Terminals.FirstOrDefault(t => t.Id == packet.Id) : null;
            if (staged is not null && transfer!.Attached.Add(staged)) transfer.Deadline = Environment.TickCount64 + 45000;
            var attach = staged ?? (owner ? terminal : null);
            if (attach is null) peer.Send(new("error", packet.Id, Error: "No longer available"));
            else attach.Subscribe(peer.Output);
            return true;
        }
        if (candidate && packet.Ticket == transfer!.Ticket)
        {
            if (packet.Kind == "commit") Commit(transfer);
            if (packet.Kind == "abort") Abort(transfer, packet.Text ?? "Destination cancelled");
            return true;
        }
        if (!owner) return packet.Kind is not ("end" or "detach");
        switch (packet.Kind)
        {
            case "control":
                space.Control = packet.Control;
                foreach (var t in space.Terminals) t.Control = space.Control;
                break;
            case "list": peer.Send(List()); break;
            case "ping": peer.Send(new("pong", Health: Health())); break;
            case "reload" when space.Name == InstanceLaunch.Main && !space.Isolated:
                QueueReload();
                break;
            case "focus": space.Focus = ++_clock; break;
            case "publish" when packet.Tabs is { } ordered:
                space.Layout = packet.Layout;
                space.Dirty = true;
                space.ActiveId = packet.Id;
                var order = new List<LiveTerminal>();
                foreach (var tab in ordered)
                {
                    var live = space.Terminals.FirstOrDefault(t => t.Id == tab.Id);
                    if (live is null || order.Contains(live)) continue;
                    if (space.Transfer is { } pending && pending.From == space && pending.Terminals.Contains(live))
                    {
                        var prior = live.Describe();
                        if (tab.Shortcuts is { } bindings && !(prior.Shortcuts ?? []).Select(b => b.Id).SequenceEqual(bindings.Select(b => b.Id)))
                            Abort(pending, "The source's shortcuts changed during handoff. Try again.");
                        else if (tab.Alias != prior.Alias) Abort(pending, "A terminal alias changed during handoff. Try again.");
                    }
                    live.Update(tab);
                    order.Add(live);
                }
                order.AddRange(space.Terminals.Except(order));
                space.Terminals.Clear();
                space.Terminals.AddRange(order);
                break;
            case "create" when packet.Tab is { } info && packet.Descriptor is { } descriptor:
                if (_instances.Values.Any(s => s.Terminals.Any(t => t.Id == info.Id))) throw new InvalidOperationException("Duplicate terminal ID");
                if (transfer is { Replacement: true }) Abort(transfer, "The tab set changed during replacement");
                var created = new LiveTerminal(info, descriptor, _rules, space.Temporary ? null : _programs) { Control = space.Control };
                created.Summary = () => Summaries(created);
                space.Terminals.Add(created);
                BudgetHistory();
                created.Subscribe(peer.Output);
                created.Start(packet.X ?? 80, packet.Y ?? 24);
                break;
            case "input" or "resize" when terminal is not null:
                if (packet.Kind == "resize" && (packet.X is not (> 0 and <= 32767) || packet.Y is not (> 0 and <= 32767))) break;
                if (!terminal.Input(packet)) peer.Send(new("error", packet.Id, Error: "Terminal input queue is full"));
                break;
            case "reply" when packet.Command is { } command: terminal?.Reply(command); break;
            case "report" when packet.Report is { } report: terminal?.Report(report); break;
            case "close" when terminal is not null:
                if (transfer?.Terminals.Contains(terminal) == true) Abort(transfer, "A selected tab was closed");
                space.Terminals.Remove(terminal);
                BudgetHistory();
                space.Dirty = true;
                _ = Task.Run(terminal.ClosePermanently);
                break;
            case "move" or "split" or "park":
                if (packet is { Kind: "move", Ticket: null, Text: { } receipt } && Guid.TryParseExact(receipt, "N", out _))
                {
                    if (space.Busy) { peer.Send(new("moveResult", Ticket: receipt, Error: "A transfer is already running")); break; }
                    space.LocalMove = receipt;
                }
                PrepareMove(space, packet);
                break;
            case "collect": Collect(space, peer, packet); break;
            case "cancelSplit" when transfer is not null && transfer.From == space && transfer.To.Opening && packet.Ticket == transfer.Ticket:
                Abort(transfer, packet.Text ?? "New workspace cancelled");
                break;
            case "end":
                if (transfer is not null) Abort(transfer, "The window closed");
                Remove(space);
                peer.Send(new("ok"));
                return false;
            case "detach":
                // A caller may immediately reattach after reading the acknowledgement.
                if (DesktopNotifications && _notifications.TrayIcon && space.Terminals.Count > 0) _explainHide = true;
                Leave(peer);
                peer.Workspace = null;
                peer.Send(new("ok"));
                return false;
        }
        return true;
    }

    private IReadOnlyList<TabSummary> Summaries(LiveTerminal terminal)
    {
        lock (_gate)
        {
            var space = _instances.Values.FirstOrDefault(s => s.Terminals.Contains(terminal));
            return space?.Tabs.Where(t => !t.ControlDenied).Select(t => new TabSummary(t.Id, t.Saved.Label ?? t.Profile.Name, t.Saved.Harness, t.Status ?? "Unknown", t.Saved.Project, null)).ToList() ?? [];
        }
    }

    private void PrepareMove(Workspace source, Packet packet)
    {
        if (packet.Ticket != source.Move?.Ticket || source.Transfer is not null || (packet.Kind != "move" && source.Move is not null))
        {
            source.Owner?.Send(new("error", Error: "Move request expired or another transfer is in progress"));
            return;
        }
        var ids = packet.Ids ?? [];
        var terminals = source.Terminals.Where(t => ids.Contains(t.Id)).ToArray();
        if (terminals.Length == 0 || terminals.Length != ids.Length)
        {
            FinishMove(source, "The selected terminals are no longer available");
            return;
        }
        if (packet.Kind is "split" or "park")
        {
            if (source.Generation != packet.Generation) { FinishMove(source, "The source workspace changed"); return; }
            // Only the current controller can reserve the selection. Allocate
            // under the same lock as normal opens and let that UI start its own
            // build. Until commit the new name has no owner or visible listing.
            Workspace reserved;
            try
            {
                var name = packet.Kind == "park" ? "park-" + Guid.NewGuid().ToString("N")[..12]
                    : new InstanceLaunch(Name: packet.Id) { Independent = true }.Resolve(_instances.Keys.ToArray(), true);
                reserved = CreateWorkspace(name, source.Isolated, temporary: false, forTransfer: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                FinishMove(source, e.Message);
                return;
            }
            if (packet.Kind == "park")
            {
                // There is deliberately no destination renderer. Queue the
                // source receipt before relinquishing its input under _gate.
                if (source.Owner is not { } owner || !owner.Send(new("moved", reserved.Name, Ids: ids, Flag: true)))
                {
                    Remove(reserved);
                    return;
                }
                foreach (var terminal in terminals)
                {
                    terminal.Unsubscribe(owner.Output);
                    terminal.Control = null;
                    source.Terminals.Remove(terminal);
                    reserved.Terminals.Add(terminal);
                }
                reserved.Opening = false;
                reserved.Parked = true;
                reserved.Dirty = source.Dirty = true;
                if (source.Temporary) BudgetHistory();
                Checkpoint(source);
                Checkpoint(reserved);
                if (DesktopNotifications && _notifications.TrayIcon) _explainHide = true;
                return;
            }
            var opening = new Transfer(source, reserved, null, terminals);
            source.Transfer = reserved.Transfer = opening;
            if (source.Owner?.Send(new("startSplit", reserved.Name, Ticket: opening.Ticket, Generation: reserved.Generation)) != true)
                Abort(opening, "Source disconnected before launching the new window");
            return;
        }
        if (packet.Id is null || !_instances.TryGetValue(packet.Id, out var destination) || destination == source ||
            packet.Generation is not null && destination.Generation != packet.Generation ||
            source.Move?.Caller is { } caller && (caller.Route?.Destination != packet.Id || caller.DestinationGeneration != packet.Generation) ||
            destination.Busy || destination.Owner is not { } target)
        {
            FinishMove(source, "Destination unavailable, busy, or selection changed");
            return;
        }
        var transfer = new Transfer(source, destination, target, terminals);
        source.Transfer = destination.Transfer = transfer;
        if (!target.Send(new("offer", source.Name, Ticket: transfer.Ticket, Tabs: terminals.Select(t => t.Describe()).ToArray())))
            Abort(transfer, "Destination disconnected before staging");
    }

    private void Collect(Workspace target, Peer peer, Packet packet)
    {
        if (packet.Ticket is not { } ticket || !Guid.TryParseExact(ticket, "N", out _) || packet.Id is null ||
            !_instances.TryGetValue(packet.Id, out var source) || !source.Parked || source.Generation != packet.Generation ||
            source.Busy || target.Busy || source == target || packet.Ids is not { Length: > 0 } ids ||
            source.Terminals.Where(t => ids.Contains(t.Id)).ToArray() is not { Length: > 0 } terminals || terminals.Length != ids.Length)
        {
            peer.Send(new("error", Ticket: packet.Ticket, Error: "Parked work changed or is busy. Refresh and try again."));
            return;
        }
        var transfer = new Transfer(source, target, peer, terminals) { Ticket = ticket };
        source.Transfer = target.Transfer = transfer;
        if (!peer.Send(new("offer", source.Name, Ticket: ticket, Tabs: terminals.Select(t => t.Describe()).ToArray())))
            Abort(transfer, "Destination disconnected before staging");
    }

    private void Commit(Transfer transfer)
    {
        if (transfer.Candidate is not { } candidate || transfer.Attached.Count != transfer.Terminals.Length) { Abort(transfer, "Not all terminals attached"); return; }
        var source = transfer.From;
        var target = transfer.To;
        var previous = source.Owner;
        // All ownership checks take _gate. Reserve the acknowledgement before
        // retiring the old controller; no subsequent input can pass us here.
        var prior = previous?.Executable;
        var changed = prior is not null && !prior.Equals(candidate.Executable, StringComparison.OrdinalIgnoreCase);
        if (!candidate.Send(new("committed", source.Name, Ticket: transfer.Ticket, Pid: previous?.Pid,
            CanRollBack: transfer.Replacement && (changed || target.PreviousExecutable is not null))))
        {
            Abort(transfer, "Destination disconnected before commit");
            return;
        }
        if (transfer.Replacement)
        {
            target.Control = null;
            if (changed) target.PreviousExecutable = prior;
        }
        source.Transfer = target.Transfer = null;
        foreach (var terminal in transfer.Terminals)
        {
            if (previous is not null) terminal.Unsubscribe(previous.Output);
            terminal.Control = target.Control;
            if (transfer.Replacement) continue;
            source.Terminals.Remove(terminal);
            target.Terminals.Add(terminal);
        }
        target.Opening = false;
        target.Owner = candidate;
        if (source.Temporary != target.Temporary) BudgetHistory();
        if (!transfer.Replacement)
        {
            target.Dirty = source.Dirty = true;
            Checkpoint(source);
            Checkpoint(target);
        }
        target.Focus = ++_clock;
        previous?.Send(new(transfer.Replacement ? "replaced" : "moved", target.Name, Ids: transfer.Terminals.Select(t => t.Id).ToArray()));
        if (!transfer.Replacement) FinishMove(source, null);
        if (source.Parked && source.Terminals.Count == 0) Remove(source);
    }

    private void Abort(Transfer transfer, string error)
    {
        transfer.From.Transfer = transfer.To.Transfer = null;
        if (transfer.Candidate is { } candidate)
        {
            foreach (var tab in transfer.Attached) tab.Unsubscribe(candidate.Output);
            candidate.Send(new("aborted", Ticket: transfer.Ticket, Error: error));
        }
        if (transfer.To.Opening) Remove(transfer.To);
        FinishMove(transfer.From, error);
    }

    private static void FinishMove(Workspace source, string? error)
    {
        if (source.LocalMove is { } receipt)
        {
            source.LocalMove = null;
            source.Owner?.Send(new("moveResult", Ticket: receipt, Error: error));
        }
        if (error is not null) source.Owner?.Send(new("error", Error: error));
        if (source.Move is not { } move) return;
        source.Move = null;
        move.Caller.Send(new(error is null ? "ok" : "error", Error: error, MoveReceipts: true));
    }

    private void CancelMove(Workspace space, string error)
    {
        if (space.Move is null) return;
        if (space.Transfer is { } transfer) Abort(transfer, error);
        else FinishMove(space, error);
    }

    private void Leave(Peer peer)
    {
        if (peer.Workspace is not { } space) return;
        if (peer.Route is not null)
        {
            if (space.Move?.Caller == peer) CancelMove(space, "Move caller disconnected");
            return;
        }
        if (space.Transfer is { } transfer && (transfer.Candidate == peer || space.Owner == peer)) Abort(transfer, "A window disconnected");
        if (space.Owner != peer) return;
        CancelMove(space, "The source window disconnected");
        space.Owner = null;
        space.Control = null;
        Checkpoint(space);
        foreach (var tab in space.Terminals) { tab.Unsubscribe(peer.Output); tab.Control = null; }
        if (space.Terminals.Count == 0) Remove(space);
    }

    private void Remove(Workspace space, SessionSnapshot? ended = null)
    {
        CancelMove(space, "The source window closed");
        _instances.Remove(space.Name);
        BudgetHistory();
        space.Owner = null;
        foreach (var t in space.Terminals) _ = Task.Run(t.Dispose);
        _checkpointCleanup.RemoveAll(t => t.IsCompleted);
        var cleanup = space.Checkpoint.Retire();
        if (!cleanup.IsCompleted) _checkpointCleanup.Add(cleanup);
        var original = Path.GetDirectoryName(space.Lease.Name)!;
        if (ended != null)
        {
            // Keep the directory lease until the final save, without doing file
            // I/O under the host lock or overwriting a subsequent generation.
            _retiringPaths.Add(original);
            _checkpointCleanup.Add(Task.Run(async () =>
            {
                try
                {
                    await cleanup.ConfigureAwait(false);
                    ended.Save(Path.Combine(original, "session.json"), out var error);
                    SessionHistory.Archive(original, ended, out var archiveError);
                    if ((error ?? archiveError) is { } problem) _storageError = problem;
                }
                finally
                {
                    space.Lease.Dispose();
                    lock (_gate) _retiringPaths.Remove(original);
                }
            }));
            return;
        }
        space.Lease.Dispose();
        if (!space.Temporary && !space.Opening && !space.Parked) return;
        _retiringPaths.Add(original);
        // Do not race a final checkpoint with directory retirement. Dispose
        // must drain this task outside _gate, just like checkpoint cleanup.
        _checkpointCleanup.Add(RetireAsync());

        async Task RetireAsync()
        {
            var reserved = true;
            try
            {
                await cleanup.ConfigureAwait(false);
                await RetireTemporaryAsync(original, space.Generation, _gate, () =>
                {
                    _retiringPaths.Remove(original);
                    reserved = false;
                }).ConfigureAwait(false);
            }
            finally
            {
                // A cancelled retirement may still own the name. A quarantined
                // one must never clear a subsequent generation's reservation.
                if (reserved) lock (_gate) _retiringPaths.Remove(original);
            }
        }
    }

    internal static async Task RetireTemporaryAsync(string original, string generation, Lock? gate = null, Action? released = null)
    {
        // Wait for Windows to release the terminal's open files. Only delete a
        // quarantined directory whose lease still identifies this exact instance.
        var directory = original + ".retired-" + generation;
        var renamed = false;
        var verified = false;
        gate ??= new Lock();
        for (var i = 0; i < 20; i++)
        {
            try
            {
                if (!renamed)
                {
                    // The rename and release are one operation with respect to
                    // CreateWorkspace. A retry need not wait for recursive IO.
                    lock (gate)
                    {
                        if (File.ReadAllText(Path.Combine(original, ".live.lock")) != generation) return;
                        Directory.Move(original, directory);
                        renamed = true;
                        released?.Invoke();
                    }
                }
                if (!verified)
                {
                    if (File.ReadAllText(Path.Combine(directory, ".live.lock")) != generation) return;
                    verified = true;
                }
                await Task.Run(() => Directory.Delete(directory, recursive: true)).ConfigureAwait(false);
                return;
            }
            catch (Exception e) when (e is DirectoryNotFoundException or FileNotFoundException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (i == 19) Diagnostics.TraceLog.Agents.Write($"Temporary state cleanup: {e.Message}");
                else await Task.Delay(150).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _alerts?.Dispose();
        Task[] cleanup;
        lock (_gate)
        {
            foreach (var space in _instances.Values.ToArray()) Remove(space);
            cleanup = _checkpointCleanup.ToArray();
        }
        Task.WhenAll(cleanup).GetAwaiter().GetResult();
    }
}
