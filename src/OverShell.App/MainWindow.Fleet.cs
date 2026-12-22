using System.IO;
using System.Windows;
using System.Windows.Input;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;

namespace OverShell.App;

public partial class MainWindow : IInstanceDirectory
{
    private WorkspaceHub? _hub;
    private TerminalAddress? _lastWaiting;
    string IInstanceDirectory.CurrentName => _live.Name;
    string? IInstanceDirectory.CurrentPool => _live.Launch.Pool;

    private void RegisterFleetCommands()
    {
        void Route(string id, string label, HubSection section, string help, params string[] aliases) =>
            _commands.Register(new Core.Commands.CommandDescriptor(id, label, "Workspaces", () => { ShowHub(section); return true; },
                Description: help) { Keywords = aliases });
        Route("instances.dashboard", "Workspace Hub", HubSection.All, "All terminals, workspaces, saved work and hosts", "all instances", "all terminals", "global dashboard", "dashboard: all instances", "hub");
        Route("instances.manage", "Workspace Hub: Current workspace", HubSection.Workspace, "Appearance, preferences and live terminals", "instances: manage hosts and windows…", "manage hosts and windows", "instance manager", "workspace preferences", "workspace appearance");
        Route("instances.inbox", "Workspace Hub: Inbox", HubSection.Inbox, "Waiting agents and unseen results across workspaces", "inbox: all instances");
        Route("instances.background", "Workspace Hub: Background", HubSection.Background, "Reconnect or end hidden workspaces", "background workspaces", "end background workspace", "terminate workspace");
        Route("instances.hosts", "Workspace Hub: Hosts", HubSection.Hosts, "Host versions, resources, diagnostics and retirement", "manage hosts");
        Route("instances.search", "Search all running terminals", HubSection.All, "Search by workspace, label, project or alias");
        _commands.Register(new Core.Commands.CommandDescriptor("instances.float", "Show floating terminal from any workspace…", "Workspaces",
            () => { ShowHub(HubSection.All, floating: true); return true; }) { Keywords = ["show floating terminal from any instance…"] });
        _commands.Register("instances.nextWaiting", "Jump to next waiting agent globally", "Workspaces", NextWaiting);
    }

    // Only workspace navigation and help follow the user into these windows.
    // Text editing and local commands must never run a terminal shortcut.
    internal static bool HubNavigation(string id) => id is "instances.dashboard" or "instances.manage" or "instances.inbox" or
        "instances.background" or "instances.search" or "instances.float" or "instances.hosts" or "shelf.manage" or "session.history" or "instance.switch" or "help.keys";

    internal string? BoundHubCommand(Key key, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.None) return null;
        return _keybindings.TryResolve(ChordFor(key, modifiers), out var id) && HubNavigation(id) ? id : null;
    }

    internal TerminalTab? LocalSurface(TerminalAddress address) =>
        HostConnected && _handoff is null && address.Generation == _live.Welcome.Generation && address.Pool == _live.Launch.Pool
            ? _tabsById.GetValueOrDefault(address.Id) : null;

    private void ShowHub(HubSection section, bool floating = false, string? query = null)
    {
        if (section == HubSection.Workspace && !HostConnected) section = HubSection.Hosts;
        var timing = Timings.Begin(Interaction.GlobalDashboard);
        if (_hub is null)
        {
            var hub = _hub = new WorkspaceHub(this);
            PrepareWorkspaceWindow(hub, () => hub.ReturnFocus);
            hub.Closed += (_, _) => _hub = null;
        }
        _hub.Open(section, section == HubSection.Workspace ? _live.Welcome.Generation : null, query, floating, timing);
    }

    private void PrepareWorkspaceWindow(Window dialog, Func<bool> returnFocus)
    {
        var owner = dialog.Owner = CommandOwner();
        WindowWorkArea.Read(owner)?.Fit(dialog);
        var focus = Keyboard.FocusedElement;
        TrackInputWindow(dialog, routeCommands: false);
        dialog.SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(dialog);
        dialog.Closed += (_, _) =>
        {
            if (!returnFocus() || !owner.IsVisible || _closingBlocks) return;
            // Like the composer and palette, reactivate the local owner before
            // restoring its input. Windows may not do so on closing a tiled Hub.
            WindowChromeInterop.ActivateLocal(owner);
            RefocusOwner(owner, focus);
        };
    }

    public Task<string?> ManageAsync(InstanceRequest request, CancellationToken cancellation = default) =>
        SendManagementAsync(request, cancellation);

    // The startup picker can manage a background workspace before any renderer exists.
    internal static async Task<string?> SendManagementAsync(InstanceRequest request, CancellationToken cancellation)
    {
        try
        {
            var roots = new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, request.Pool);
            using var client = await LiveClient.Open(roots, new(LaunchAction.List), cancellation: cancellation, management: request);
            return null;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return "The host did not reply. Refresh to check the workspace."; }
        catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        { return e.Message; }
    }

    internal void ConnectTo(DirectoryHost host, DirectoryInstance instance, bool upgrade)
    {
        if (upgrade) ReplaceUI(host, instance, false);
        else StartInPool(host.Pool, "--attach", instance.Name, "--expect", instance.Generation);
    }

    private async void NextWaiting()
    {
        var tabs = (await InspectAsync(_settings.Instances.AllPools)).Tabs().Inbox().Where(t => t.Waiting).ToList();
        if (!IsVisible) return;
        if (tabs.Count == 0) { ShowStatusMessage("No agent is waiting"); return; }
        var index = tabs.FindIndex(t => t.Address == _lastWaiting);
        _lastWaiting = tabs[(index + 1) % tabs.Count].Address;
        Present(_lastWaiting);
    }

    public Task<IReadOnlyList<DirectoryHost>> InspectAsync(bool allPools = false, CancellationToken cancellation = default) =>
        InventoryAsync(_live.Launch.Pool, allPools, cancellation);

    internal static Task<IReadOnlyList<DirectoryHost>> InventoryAsync(string? currentPool, bool allPools, CancellationToken cancellation) =>
        Task.Run<IReadOnlyList<DirectoryHost>>(async () =>
        {
            var root = AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path;
            var pools = new HashSet<string?>(StringComparer.OrdinalIgnoreCase) { currentPool };
            if (allPools)
            {
                pools.Add(null);
                var directory = Path.Combine(root, "hosts");
                try
                {
                    if (Directory.Exists(directory))
                        foreach (var path in Directory.EnumerateDirectories(directory, "pool-*"))
                        {
                            try { pools.Add(InstanceLaunch.CheckedName(Path.GetFileName(path)[5..])); }
                            catch (ArgumentException) { }
                        }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diagnostics.TraceLog.Agents.Write(ex.Message); }
            }
            var result = await Task.WhenAll(pools.Select(async pool =>
            {
                try
                {
                    using var client = await LiveClient.Open(new(root, pool), new(LaunchAction.List, Pool: pool), inventory: true, cancellation: cancellation);
                    return client.Welcome.Directory;
                }
                catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException)
                { return null; }
            }));
            cancellation.ThrowIfCancellationRequested();
            return result.OfType<DirectoryHost>().ToArray();
        }, cancellation);

    public void Present(TerminalAddress address, bool floating = false)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Present(address, floating)); return; }
        if (HostConnected && address.Generation == _live.Welcome.Generation)
        {
            if (floating) FloatTabById(address.Id);
            else ShowPresentationResult(Presentations.ShowNormally(address.Id));
            return;
        }
        StartInPool(address.Pool, "--attach", address.Instance, "--expect", address.Generation,
            floating ? ProtocolRequest.FloatUrl(address.Id) : ProtocolRequest.FocusUrl(address.Id));
    }
}
