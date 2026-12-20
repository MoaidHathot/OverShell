using System.Windows;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core.Commands;
using OverShell.Core.Extensibility;

namespace OverShell.App;

public partial class MainWindow
{
    private Window? _workspacePicker;

    private void RegisterWorkspaceActions()
    {
        void Register(string id, string title, Action action, string description, string[] keywords, Func<bool>? available = null) =>
            _commands.Register(new CommandDescriptor(id, "Workspace: " + title, "Workspaces", () => { action(); return true; },
                () => HostConnected && _handoff is null && (available?.Invoke() ?? true), description) { Keywords = keywords });

        Register("instance.switch", "Switch or reconnect…", () => ChooseWorkspace(LaunchAction.Reuse),
            "Find a window, reconnect or create a workspace", ["workspace", "switch workspace", "reconnect", "background", "switch window"]);
        Register("instance.main", "Go to Main", () =>
        {
            if (_live.Name == InstanceLaunch.Main && _live.Launch.Pool is null) BringToFront();
            else StartInPool(null, "--instance", InstanceLaunch.Main);
        }, "Open, focus or reconnect the main workspace in the default pool", ["main", "open main", "main window", "main workspace"]);
        Register("instance.window", "New workspace window", () => StartWindow("--new-instance"),
            "Start an independent workspace with its own terminals", ["new window", "new workspace", "create window", "new instance"]);
        Register("instance.new", "Open or create a named workspace…", OpenNamedWorkspace,
            "Enter a name to focus, reconnect, restore or start a workspace", ["open workspace", "create workspace", "new named workspace", "named instance"]);
        Register("instance.moveTab", "Move tab to workspace…", () => ChooseWorkspace(LaunchAction.MoveTab),
            "Move this live terminal to an existing or new window", ["move tab", "move tab to new window"], () => TargetTab is not null);
        Register("instance.moveTabs", "Move tabs to workspace…", () => ChooseWorkspace(LaunchAction.MoveTab, chooseTabs: true),
            "Select live tabs to move together to an existing or new window", ["move tabs", "move tabs to new window", "new workspace from tabs", "split workspace"], () => Tabs.Count > 0);
        Register("instance.moveProject", "Move project to workspace…", () => ChooseWorkspace(LaunchAction.MoveProject),
            "Move running terminals in the same repository or directory together", ["move project"], () => TargetTab?.WorkingDirectory is not null);
        Register("instance.merge", "Merge into workspace…", () => ChooseWorkspace(LaunchAction.Merge),
            "Move all live tabs together and close this window", ["merge", "move all tabs"]);
        Register("instance.closePolicy", "Close behavior for this workspace…", PickWorkspaceClose,
            "Ask every time, hide, end, or use the default", ["close behavior", "ask every time", "remember decision", "close window"], () => !_live.Launch.Temporary);
        Register("instance.resetClose", "Reset close behavior", ResetWorkspaceClose,
            "Use Setting: When closing a window", ["forget close decision"], () => !_live.Launch.Temporary && WorkspaceClosePolicy is not null);
    }

    private async Task<string?> WorkspaceNameAsync(bool creating)
    {
        var name = await _shell.Ui.PromptAsync(creating ? "New workspace name for these tabs" : "Open or create a named workspace");
        if (!IsVisible || !HostConnected || string.IsNullOrWhiteSpace(name)) return null;
        try { return InstanceLaunch.CheckedName(name.Trim()); }
        catch (ArgumentException e) { ShowStatusMessage(e.Message); return null; }
    }

    private async void OpenNamedWorkspace()
    {
        if (await WorkspaceNameAsync(creating: false) is { } name) StartWindow("--instance", name);
    }

    private async Task ShowWorkspacePicker(Window picker)
    {
        _workspacePicker = picker;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PrepareWorkspaceWindow(picker, () => picker is not LaunchPicker { ReturnFocus: false });
        if (picker is LaunchPicker launch) launch.Anchor(picker.Owner, WorkspaceButton);
        picker.Closed += (_, _) => { _workspacePicker = null; finished.TrySetResult(); };
        ChromeRendering.Show(picker);
        await finished.Task;
    }

    private async void ChooseWorkspace(LaunchAction action, bool chooseTabs = false)
    {
        if (_workspacePicker is { IsVisible: true } existing) { existing.Activate(); return; }
        var tab = TargetTab;
        var moving = action != LaunchAction.Reuse;
        var source = WorkspaceKey;
        string[] ids = [];
        if (chooseTabs)
        {
            var select = new MoveTabsWindow(WorkspaceTitle, DisplayOrder.ToArray(), tab?.Id);
            await ShowWorkspacePicker(select);
            if (select.Selection is not { Length: > 0 } selected || !IsVisible || !HostConnected) return;
            ids = selected;
        }
        else if (moving) ids = Selection(action, tab);
        if (moving && !Ready()) return;

        PublishLive();
        var picker = new LaunchPicker(_settings.Instances, this, ids.Length, ids.Length == Tabs.Count);
        await ShowWorkspacePicker(picker);
        if (!IsVisible || !HostConnected || picker.Picked is not { } choice) return;
        if (!moving)
        {
            switch (choice.Action)
            {
                case LaunchPicker.Operation.Manage: _commands.TryExecute(picker.HubCommand); break;
                case LaunchPicker.Operation.Settings: _commands.TryExecute("settings.change"); break;
                case LaunchPicker.Operation.Menu: OpenWorkspaceMenu(); break;
                case LaunchPicker.Operation.Saved: ShowShelf(); break;
                case LaunchPicker.Operation.Resume when choice.Work is { } item: ResumeFromPicker(item); break;
                case LaunchPicker.Operation.MoveTabs: _commands.TryExecute("instance.moveTabs"); break;
                case LaunchPicker.Operation.Named: OpenNamedWorkspace(); break;
                case LaunchPicker.Operation.Connect when choice.Workspace?.Generation == _live.Welcome.Generation: BringToFront(); break;
                default: if (picker.Selection is { } args) StartInPool(null, args); break;
            }
            return;
        }

        string? name = null;
        if (choice.Action == LaunchPicker.Operation.Named && (name = await WorkspaceNameAsync(creating: true)) is null) return;
        if (!Ready()) return;
        if (action is LaunchAction.Merge or LaunchAction.MoveProject &&
            await _shell.Ui.AskAsync($"Move {ids.Length} live tab{(ids.Length == 1 ? "" : "s")} to {name ?? choice.Title}?", ["Cancel", "Move tabs"]) != 1) return;
        if (choice.Workspace is { } target)
        {
            if (target.UiPid is null)
            {
                // A hidden destination must first resume its own terminals. The
                // attach and subsequent move both target the displayed generation.
                if (!Ready()) return;
                try { await LaunchInPool(choice.Pool, "--attach", target.Name, "--expect", target.Generation); }
                catch (Exception e) when (e is not OutOfMemoryException) { if (IsVisible) ShowStatusMessage(e.Message); return; }
            }
            if (Ready()) MoveTo(target.Name, ids, target.Generation);
        }
        else if (choice.Action is LaunchPicker.Operation.New or LaunchPicker.Operation.Named && Ready())
        {
            PublishLive();
            if (!_live.Send(new("split", name, Ids: ids, Generation: _live.Welcome.Generation))) ShowStatusMessage("Could not reach the session host");
        }

        bool Ready()
        {
            if (!IsVisible || !HostConnected) return false;
            if (source == WorkspaceKey && _handoff is null && !_askingToClose && ids.Length > 0 && ids.All(_tabsById.ContainsKey) &&
                (action != LaunchAction.Merge || ids.Length == Tabs.Count)) return true;
            ShowStatusMessage("The workspace or selection changed. Move cancelled.");
            return false;
        }
    }

    private async void StartSplit(string name, string generation, string ticket)
    {
        _outgoingSplit = ticket;
        try
        {
            var title = _settings.Instances.Badge(_live.Launch.Pool, name).Title(name);
            ShowStatusMessage($"Opening {title} · input stays here until the move completes");
            await LaunchInPool(_live.Launch.Pool, "--attach", name, "--expect", generation, "--receive-tabs", ticket);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Release a reservation when starting this build failed. A late
            // failure cannot cancel a different transfer or undo a commit.
            _live.Send(new("cancelSplit", Ticket: ticket, Text: e.Message));
            if (IsVisible && _outgoingSplit == ticket) ShowStatusMessage(e.Message);
        }
        finally { if (_outgoingSplit == ticket) _outgoingSplit = null; }
    }

    private async void ChooseUpgrade()
    {
        if (_handoff is not null) return;
        var host = (await InspectAsync()).SingleOrDefault();
        if (!IsVisible || host is null) return;
        var rows = host.Instances.Where(i => i.UiPid is not null).Select(i =>
        {
            var badge = _settings.Instances.Badge(host.Pool, i.Name);
            return new PickItem(badge.Title(i.Name), $"{i.Tabs.Count} tabs · UI {i.Version?.Split('+')[0]}",
                Hint: i.Name == _live.Name ? "current" : badge.Environment, Keywords: i.Name, Tag: i);
        }).ToArray();
        if ((await _shell.Ui.PickAsync("›", "No matching window", rows))?.Tag is not DirectoryInstance instance) return;
        host = (await InspectAsync()).SingleOrDefault();
        if (!IsVisible) return;
        var target = host?.Instances.FirstOrDefault(i => i.Generation == instance.Generation && i.UiPid is not null);
        if (host is null || target is null) { ShowStatusMessage("The selected window is no longer available"); return; }
        if (ConfirmUpgrade(CommandOwner(), host, [target], App.DisplayVersion)) ReplaceUI(host, target, false);
    }
}
