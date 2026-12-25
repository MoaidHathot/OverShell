using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;
using OverShell.Core.Shelf;

namespace OverShell.App;

public partial class MainWindow : ISavedWorkLibrary
{
    private readonly Dictionary<string, TaskCompletionSource<string?>> _moveReplies = [];
    private SavedWork? _agentSave;

    async Task<WorkRow[]> ISavedWorkLibrary.SearchAsync(string query) => ShelfListing.Search((await SavedRowsAsync()).Rows, query, DateTimeOffset.Now);
    async Task<string> ISavedWorkLibrary.ResumeAsync(Guid id) => await ResumeWorkAsync((await Shelf.ReadAsync()).Items.Single(i => i.Id == id));
    async Task<SavedWork> ISavedWorkLibrary.BookmarkAsync(string tabId, WorkHandoff? handoff)
    {
        var entry = CaptureBookmark(tabId, await Shelf.ReadAsync());
        var index = await Shelf.SaveAsync([entry with { Handoff = handoff ?? entry.Handoff }]);
        _hub?.RefreshSaved();
        return index.Items.Single(i => i.Id == entry.Id);
    }

    private SavedWork CaptureBookmark(string tabId, ShelfIndex index)
    {
        if (!HostConnected || _handoff is not null || _askingToClose || !_tabsById.TryGetValue(tabId, out var tab))
            throw new InvalidOperationException("The requested tab is unavailable");
        return SnapshotWork(tab, index);
    }

    private Task<WorkResponse> HandleWorkControlAsync(string operation, JsonObject args)
    {
        if (!IsVisible || !HostConnected || _handoff is not null || !_settings.Endpoint.Control || _live.Launch.Temporary)
            return Task.FromResult(WorkResponse.Error("Workspace control unavailable", 503));
        var access = new WorkAccess(_settings.Shelf, _live.Name, IsolatedSettings, true);
        var control = new WorkControl(Shelf, access)
        {
            Snapshot = CaptureBookmark,
            Inventory = async () => (await SavedRowsAsync()).Rows.Where(r => r.Live == null || AvailableToControl(r.Live)).ToArray(),
            Live = (action, data, saved) => LiveWorkActionAsync(access, action, data, saved),
            Saved = item =>
            {
                _hub?.RefreshSaved();
                if (operation != "save_for_later" || !IsVisible) return;
                _agentSave = item;
                SavedNoticeTitle.Text = $"Saved for later  ·  {item.Title}";
                SavedNoticeDetail.Text = item.Handoff?.Next ?? item.Note ?? "The terminal is still open. Review the saved copy or close this tab.";
                SavedNotice.Visibility = Visibility.Visible;
            },
        };
        return control.RunAsync(operation, args);
    }

    private bool AvailableToControl(DirectoryTab tab) => !tab.ControlDenied &&
        (tab.Address.Instance != _live.Name || _blocks.TryGetValue(tab.Address.Id, out var block) && Controllable(block));

    private async Task<WorkResponse> LiveWorkActionAsync(WorkAccess access, string op, JsonObject args, WorkRow? row)
    {
        var host = (await InspectAsync()).SingleOrDefault() ?? throw new InvalidOperationException("No live host");
        if (!IsVisible || !HostConnected || _handoff is not null || _askingToClose || !_settings.Endpoint.Control ||
            access.Workspace != _live.Name || !(access with { Settings = _settings.Shelf }).Allows(op))
            return WorkResponse.Error("The active workspace or settings changed. Retry.");
        var spaces = host.Instances.Where(access.Includes).ToArray();
        if (row?.Live is { } live && !spaces.Any(w => w.Generation == live.Address.Generation &&
            w.Tabs.Any(t => t.Address == live.Address && AvailableToControl(t)))) return WorkResponse.Error("Terminal is outside this scope", 403);
        switch (op)
        {
            case "list_workspaces":
                return WorkResponse.Ok(new { host.Pool, workspaces = spaces.Select(i => new { i.Name, i.Generation, i.UiPid, i.Parked, i.Version, terminals = i.Tabs.Count(AvailableToControl) }) });
            case "get_resource_usage":
                var h = host.Health;
                return WorkResponse.Ok(new { h.ProcessId, h.WorkingSetBytes, h.PrivateBytes, h.JournalBytes, h.DiskBytes, h.HistoryLimitBytes,
                    windows = spaces.Count(i => i.UiPid.HasValue), backgroundTerminals = spaces.Where(i => !i.UiPid.HasValue).Sum(i => i.Tabs.Count) });
            case "open_workspace":
                if (args["name"] is null)
                {
                    await LaunchInPool(host.Pool, "--new-instance");
                    return WorkResponse.Ok(new { opened = true });
                }
                var name = InstanceLaunch.CheckedName(WorkControl.Required(args, "name"));
                if (spaces.FirstOrDefault(i => i.Name == name) is { } existing)
                    await LaunchInPool(host.Pool, "--attach", name, "--expect", existing.Generation);
                else
                {
                    var roots = new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, host.Pool);
                    if (Directory.Exists(roots.For(name))) return WorkResponse.Error("Open saved or private workspaces from the UI first");
                    await LaunchInPool(host.Pool, "--instance", name, "--fresh");
                }
                return WorkResponse.Ok(new { opened = name });
            case "resume_saved":
                if (args["newWindow"]?.GetValue<bool>() == true)
                {
                    if (row!.Live is not null) return WorkResponse.Error("Use explicit live tab movement for a running terminal");
                    await ResumeTogetherAsync([row], true);
                    return WorkResponse.Ok(new { opened = row.Item.Id });
                }
                return WorkResponse.Ok(new { tab = await ResumeWorkAsync(row!.Item) });
            case "stop_saved":
                if (row?.Live?.Address.Id != WorkControl.Required(args, "tab") || args["revision"] is null ||
                    !spaces.Any(i => i.Generation == row!.Live!.Address.Generation && i.Parked))
                    return WorkResponse.Error("Only an explicitly reviewed parked terminal can be stopped");
                await StopSavedAsync([row!], requireParked: true);
                return WorkResponse.Ok(new { stopped = row!.Live!.Address.Id });
        }
        var destination = spaces.SingleOrDefault(i => i.Name == WorkControl.Required(args, "name"));
        if (destination is null) return WorkResponse.Error("Workspace unavailable", 404);
        if (op == "get_workspace") return WorkResponse.Ok(new { destination.Name, destination.Generation, destination.UiPid, destination.Parked,
            destination.Version, tabs = destination.Tabs.Where(AvailableToControl).Select(t => new { t.Address.Id, t.Label, t.Harness, t.State, t.ProcessId }) });
        if (destination.Generation != WorkControl.Required(args, "generation")) return WorkResponse.Error("The selected workspace changed");
        var ids = args["tabs"]?.AsArray().Select(t => t?.GetValue<string>() ?? "").ToArray() ?? [];
        if (ids.Length == 0 || ids.Distinct().Count() != ids.Length) return WorkResponse.Error("Supply distinct tab IDs", 400);
        if (op == "close_workspace")
        {
            if (destination.UiPid.HasValue || !destination.Tabs.All(AvailableToControl) || !ids.ToHashSet().SetEquals(destination.Tabs.Select(t => t.Address.Id)))
                return WorkResponse.Error("Only an unchanged background workspace can be stopped");
            var error = await ManageAsync(InstanceRequest.ForWorkspace(host.Pool, destination, InstanceOperation.Terminate));
            return error is null ? WorkResponse.Ok(new { ended = destination.Name }) : WorkResponse.Error(error);
        }
        if (op != "move_tabs" || host.Health.Capabilities?.SavedTerminals != true || destination.UiPid is null ||
            destination.Name == _live.Name || ids.Length >= Tabs.Count || !ids.All(id => _tabsById.ContainsKey(id) && Controllable(Block(id))))
            return WorkResponse.Error("Select a different attached window on a compatible host and leave at least one tab here");
        var receipt = Guid.NewGuid().ToString("N");
        var reply = _moveReplies[receipt] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            PublishLive();
            if (!_live.Send(new("move", destination.Name, Text: receipt, Ids: ids, Generation: destination.Generation))) return WorkResponse.Error("Session host disconnected");
            var error = await reply.Task.WaitAsync(ToolLaunch.StartupTimeout);
            return error is null ? WorkResponse.Ok(new { moved = ids, destination = destination.Name }) : WorkResponse.Error(error);
        }
        finally { _moveReplies.Remove(receipt); }
    }

    private void DismissSaved(object sender, RoutedEventArgs e) { _agentSave = null; SavedNotice.Visibility = Visibility.Collapsed; }
    private void ReviewSaved(object sender, RoutedEventArgs e) { ShowShelf(_agentSave?.Title); DismissSaved(sender, e); }
    private async void CloseBookmarked(object sender, RoutedEventArgs e)
    {
        if (_agentSave is not { } item || item.Tab.Id is not { } id || !_tabsById.TryGetValue(id, out var tab)) { DismissSaved(sender, e); return; }
        if (new SessionPrompt(this, "Close the saved terminal?", "Running jobs may stop. The saved entry and its handoff remain available.",
            $"{item.Title}\n{tab.DisplayLabel} · {tab.StateText} · PID {tab.Session.ProcessId}", "Close terminal", destructive: true).Ask() != SessionChoice.Proceed) return;
        try
        {
            var copy = (await Shelf.ReadAsync()).Items.FirstOrDefault(i => i.Id == item.Id);
            if (!IsVisible || !HostConnected || _handoff is not null || !Tabs.Contains(tab) || copy?.Revision != item.Revision || tab.SessionId != item.Tab.SessionId)
            { ShowStatusMessage("The task changed; review it before closing"); return; }
            DismissSaved(sender, e);
            CloseTab(tab, transferred: false); // already reviewed
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ShowStatusMessage(ex.Message); }
    }
}
