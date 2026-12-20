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
    private FleetWindow? _fleet;
    private InstanceManager? _manager;
    private TerminalAddress? _lastWaiting;
    string IInstanceDirectory.CurrentName => _live.Name;
    string? IInstanceDirectory.CurrentPool => _live.Launch.Pool;

    private void RegisterFleetCommands()
    {
        _commands.Register("instances.manage", "Instances: Manage hosts and windows…", "Instances", ShowManager,
            description: "Workspace appearance, terminals, updates and host health");
        _commands.Register("instances.dashboard", "Dashboard: All instances", "Instances", () => ShowFleet(false),
            description: "Search live terminals and group by state, workspace, project or agent");
        _commands.Register("instances.inbox", "Inbox: All instances", "Instances", () => ShowFleet(true));
        _commands.Register("instances.search", "Search all running terminals", "Instances", () => ShowFleet(false));
        _commands.Register("instances.float", "Show floating terminal from any instance…", "Instances", () => ShowFleet(false, true));
        _commands.Register("instances.nextWaiting", "Jump to next waiting agent globally", "Instances", NextWaiting);
    }

    private void ShowManager() => OpenManager(null, this);

    internal void OpenManager(string? generation, IInstanceDirectory directory)
    {
        if (_manager is not null)
        {
            if (generation is not null) _manager.SelectWorkspace(generation);
            if (_manager.WindowState == WindowState.Minimized) _manager.WindowState = WindowState.Normal;
            _manager.Activate();
            return;
        }
        var manager = _manager = new InstanceManager(this, directory);
        if (generation is not null) manager.SelectWorkspace(generation);
        PrepareWorkspaceWindow(manager, () => manager.ReturnFocus);
        manager.Closed += (_, _) => _manager = null;
        manager.Show();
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
            if (returnFocus() && owner.IsVisible) RefocusOwner(owner, focus);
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

    private void ShowFleet(bool inbox, bool floating = false)
    {
        var timing = Timings.Begin(Interaction.GlobalDashboard);
        if (_fleet is null)
        {
            var fleet = _fleet = new FleetWindow(this);
            PrepareWorkspaceWindow(fleet, () => fleet.ReturnFocus);
            fleet.Closed += (_, _) => _fleet = null;
        }
        _fleet.Open(inbox, floating, timing);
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
