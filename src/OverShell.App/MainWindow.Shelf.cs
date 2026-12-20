using System.IO;
using System.Windows;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Commands;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using OverShell.Core.Shelf;

namespace OverShell.App;

public partial class MainWindow
{
    private ShelfStore? _shelf;
    internal ShelfStore Shelf => _shelf ??= WindowsShelf.Open(_live.Launch.Pool, IsolatedSettings && !_live.Launch.Temporary ? AppPaths.StateRoot : null);
    private bool _savingWork;
    private string? _collectTicket;
    private TaskCompletionSource? _collectResult;
    private ShelfWindow? _library;
    private bool CanSave => HostConnected && _handoff is null && !_askingToClose && !_savingWork && TargetTab is not null;

    private void RegisterShelf()
    {
        _commands.Register(new CommandDescriptor("shelf.save", "Save for later…", "Saved work", () => { SaveForLater(); return true; }, () => CanSave,
            "Remember this tab, its folder and its exact agent session when known") { Keywords = ["save", "save tab", "bookmark", "save for later", "shelve"] });
        _commands.Register("shelf.saveTabs", "Save tabs for later…", "Saved work", () => SaveForLater(choose: true), () => CanSave, "Choose several tabs to save together");
        _commands.Register("shelf.saveProject", "Save project for later…", "Saved work", () => SaveForLater(project: true), () => CanSave && TargetTab?.WorkingDirectory is not null);
        _commands.Register("shelf.resume", "Resume saved work…", "Saved work", QuickSaved, description: "Return to a live tab or reopen saved work");
        _commands.Register("shelf.handoff", "Saved work: Copy agent handoff request", "Saved work", async () =>
        {
            var id = TargetTab!.Id;
            var request = $"Save this work for later with the OverShell MCP tool overshell_save_for_later, tab ID {id}. Include a concise handoff: summary, completed, remaining, files, validation and next. Omit sensitive values. Leave the terminal open.";
            try
            {
                await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(request); return true; });
                ShowStatusMessage("Handoff request copied · paste into your agent with Saved for later: MCP access set to Write or Manage");
            }
            catch (System.Runtime.InteropServices.ExternalException) { ShowStatusMessage("Clipboard busy. Try again."); }
        }, () => CanSave && TargetTab?.IsAgent == true, "Copy a prompt for the current agent to save a structured summary and next steps");
        _commands.Register(new CommandDescriptor("shelf.manage", "Saved for later…", "Saved work", () => { ShowShelf(); return true; },
            Description: "Browse, group, edit and resume saved terminals and conversations") { Keywords = ["saved", "shelf", "bookmarks", "saved for later", "manage saved"] });
    }

    internal void ShowShelf(string? query = null)
    {
        if (_library is not null)
        {
            if (query is not null) _library.Search.Text = query;
            if (_library.WindowState == WindowState.Minimized) _library.WindowState = WindowState.Normal;
            _library.Activate();
            _library.Refresh();
            return;
        }
        var dialog = _library = new ShelfWindow(this);
        PrepareWorkspaceWindow(dialog, () => !dialog.Opened);
        dialog.Closed += (_, _) => _library = null;
        if (query is not null) dialog.Search.Text = query;
        ChromeRendering.Show(dialog);
    }

    internal async Task<(ShelfIndex Index, WorkRow[] Rows)> SavedRowsAsync()
    {
        var inventory = InspectAsync();
        var library = await Shelf.ReadAsync();
        var host = (await inventory).SingleOrDefault() ?? throw new InvalidOperationException("Cannot verify live sessions. Press F5 to retry.");
        var missing = await Task.Run(() => library.Items.Select(i => i.Tab.WorkingDirectory).OfType<string>()
            .Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Where(d => !Directory.Exists(d)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var rows = library.Items.Select(i =>
        {
            var live = host.Instances.SelectMany(s => s.Tabs).FirstOrDefault(i.Matches);
            var hidden = live is not null && host.Instances.Any(s => s.Generation == live.Address.Generation && s.UiPid is null);
            var profile = _catalog.ResolveRestoredProfile(i.Tab.ProfileId, i.Tab.ProfileName, out var note);
            var problem = i.Tab.WorkingDirectory is { } dir && missing.Contains(dir) ? "Directory not found" : profile is null ? "No profile available" : note;
            var exact = ResumeWorkPlan(i).Mode != ResumeMode.None;
            if (i.Tab.Harness is not null && !exact) problem ??= "No exact conversation resume available";
            var kind = problem is not null ? RecoveryKind.Attention : exact ? RecoveryKind.Conversation :
                i.Tab.WorkingDirectory is null && i.Output is not null ? RecoveryKind.Snapshot : RecoveryKind.Context;
            return new WorkRow(i, kind, live, hidden, problem);
        }).ToArray();
        return (library, rows);
    }

    internal void OpenSavedFolder(SavedWork item)
    {
        if (item.Tab.WorkingDirectory is not { } directory || !Directory.Exists(directory)) throw new IOException("The saved directory is unavailable");
        if (_catalog.DefaultProfile is not { } profile) throw new InvalidOperationException("No launchable profile");
        AddTab(profile with { CommandLine = "powershell.exe -NoLogo -NoProfile", StartingDirectory = directory }, true);
    }

    private SavedWork SnapshotWork(TerminalTab tab, ShelfIndex index)
    {
        var saved = SavedWork.Capture(CaptureTab(tab), tab.IsOneShot);
        var previous = index.Items.FirstOrDefault(i => i.SameTask(saved));
        var title = tab.UserLabel ?? tab.SessionTitle ?? tab.DisplayLabel;
        if (string.IsNullOrWhiteSpace(title)) title = tab.Profile.Name;
        var now = DateTimeOffset.Now;
        var item = previous ?? new SavedWork(Guid.NewGuid(), title[..Math.Min(title.Length, 240)], saved, _live.Name, now);
        return item with { Tab = saved, Workspace = _live.Name, SavedAt = now, Pool = _live.Launch.Pool, Branch = tab.Branch,
            WasOneShot = tab.IsOneShot, LastTabId = tab.Id, Archived = false };
    }

    private ResumePlan ResumeWorkPlan(SavedWork item) => item.Plan(RestoreCommandLine(ProfileFor(item.Tab)), _agents.Rules, _settings.Session.ResumeAgents);
    private static bool Ongoing(TerminalTab t) => BusyAgent(t) || t.IsRunning && (!t.IsAgent && t.LastProcessImages.Count > 0 || t.IsOneShot);

    private async Task<CapturedOutput> CaptureOutputAsync(TerminalTab tab, string mode)
    {
        var limit = Math.Clamp(_settings.Shelf.OutputChars, 1024, 1048576);
        var output = mode switch
        {
            "scrollback" => await _agents.Screen.ReadBufferAsync(tab.TerminalHwnd, limit).WaitAsync(TimeSpan.FromSeconds(8)),
            "selection" => CapturedOutput.Tail(tab.SelectedText(), mode, limit),
            _ => CapturedOutput.Tail(string.Join('\n', await _agents.Screen.ReadRowsAsync(tab.TerminalHwnd).WaitAsync(TimeSpan.FromSeconds(8))
                ?? throw new IOException("Could not read the screen. Choose no output to save without it.")), mode, limit),
        };
        if (output.Text.Length == 0 && mode != "screen") throw new IOException($"No {mode} to save for {tab.DisplayLabel}. Select another output option.");
        return output;
    }

    private async void SaveForLater(bool choose = false, bool project = false)
    {
        if (!CanSave || TargetTab is not { } active) return;
        var owner = CommandOwner();
        var workspace = WorkspaceKey;
        _savingWork = true;
        try
        {
            var ids = Selection(project ? LaunchAction.MoveProject : LaunchAction.MoveTab, active);
            if (choose)
            {
                if (_workspacePicker is { IsVisible: true } existing) { existing.Activate(); return; }
                var select = new MoveTabsWindow(WorkspaceTitle, DisplayOrder.ToArray(), active.Id, saving: true);
                await ShowWorkspacePicker(select);
                if (select.Selection is not { Length: > 0 } selection) return;
                ids = selection;
            }
            var library = await Shelf.ReadAsync();
            if (!owner.IsVisible || ids.Length == 0 || !ids.All(_tabsById.ContainsKey)) return;
            var tabs = ids.Select(id => _tabsById[id]).ToArray();
            var items = tabs.Select(t => SnapshotWork(t, library)).ToArray();
            var exact = items.Count(i => ResumeWorkPlan(i).Mode != ResumeMode.None);
            var scope = tabs.Length == 1 ? $"{tabs[0].Harness ?? tabs[0].Profile.Name}  ·  {tabs[0].WorkingDirectory}" : WorkspaceTitle;
            if (_live.Launch.Temporary) scope = "Saved to the shared library beyond this temporary window  ·  " + scope;
            var canPark = (await InspectAsync()).SingleOrDefault()?.Health.Capabilities?.SavedTerminals == true;
            if (!owner.IsVisible || !tabs.All(Tabs.Contains)) return;
            var dialog = new SaveWorkWindow(owner, items, scope, exact, _settings.Shelf.AfterSave?.ToLowerInvariant() ?? "open", canPark);
            dialog.ShowDialog();
            if (dialog.Result is not { } changes) return;
            var busy = tabs.Where(Ongoing).ToHashSet();
            bool Current() => IsVisible && HostConnected && _handoff is null && !_askingToClose && workspace == WorkspaceKey &&
                tabs.Select((t, i) => Tabs.Contains(t) && (t.IsOneShot || t.SessionId == items[i].Tab.SessionId) && t.WorkingDirectory == items[i].Tab.WorkingDirectory &&
                    (!Ongoing(t) || busy.Contains(t))).All(x => x);
            if (!Current()) { ShowStatusMessage("Selection changed. Nothing was closed."); return; }
            if (dialog.After == "close" && (busy.Count > 0 || exact < tabs.Length && _settings.Shelf.ConfirmPartial))
            {
                var summary = busy.Count > 0 ? "Work may still be running. Closing a terminal can interrupt it." : "A fresh shell can reopen in the saved directory. In-memory variables and running jobs will be lost.";
                var details = string.Join('\n', tabs.Select(t => $"{t.DisplayLabel}  ·  {t.StateText}  ·  {t.WorkingDirectory}"));
                if (new SessionPrompt(owner, $"Save and close {tabs.Length} tab{(tabs.Length == 1 ? "" : "s")}?", summary, details,
                    "Save and close", destructive: true).Ask() != SessionChoice.Proceed || !Current()) return;
            }
            var captures = new Dictionary<Guid, CapturedOutput>();
            if (dialog.OutputKind != "none")
            {
                for (var n = 0; n < tabs.Length; n++)
                {
                    if (!Current()) { ShowStatusMessage("Selection changed. Nothing was closed."); return; }
                    captures[changes[n].Id] = await CaptureOutputAsync(tabs[n], dialog.OutputKind);
                }
            }
            else changes = changes.Select(i => i with { Output = null }).ToArray();
            if (!Current()) { ShowStatusMessage("Selection changed. Nothing was closed."); return; }
            await Shelf.SaveAsync(changes, captures);
            _library?.Refresh();
            if (!Current()) { ShowStatusMessage("Saved. The selection changed, so the tabs were left open."); return; }
            if (dialog.After == "background")
            {
                PublishLive();
                if (!_live.Send(new("park", Ids: ids, Generation: _live.Welcome.Generation))) ShowStatusMessage("Saved. Parking failed; check your live terminals.");
                return;
            }
            if (dialog.After == "close")
            {
                foreach (var t in tabs) CloseTab(t);
                if (!IsVisible) return;
                SaveSession(force: true);
                PublishLive();
            }
            ShowStatusMessage($"Saved for later · {tabs.Length} tab{(tabs.Length == 1 ? "" : "s")} · { (dialog.After == "close" ? "closed" : "still open") }");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage($"Save for later: {e.Message}", keepOnReload: true); }
        finally { _savingWork = false; if (owner.IsVisible) RefocusOwner(owner); }
    }

    private async void QuickSaved()
    {
        try
        {
            var index = await Shelf.ReadAsync();
            var rows = index.Items.Where(i => !i.Archived).OrderByDescending(i => i.Pinned).ThenByDescending(i => i.SavedAt)
                .Select(i => new PickItem(i.Title, i.Tab.WorkingDirectory, i.Tab.Harness ?? i.Tab.ProfileName, Keywords: $"{i.Note} {string.Join(' ', i.Tags)}", Tag: i)).ToArray();
            if (!IsVisible) return;
            if ((await _shell.Ui.PickAsync("\uE8A4", "No matching saved work", rows))?.Tag is SavedWork chosen) await ResumeWorkAsync(chosen);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }

    private async void ResumeFromPicker(SavedWork item)
    {
        try { await ResumeWorkAsync(item); }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }

    private IReadOnlyList<PaletteItem> SavedPalette(WorkRow[] rows, string query)
    {
        var options = ShelfListing.Search(rows, query, DateTimeOffset.Now).Take(40).Select(row => new PaletteItem
        {
            Title = row.Title, Glyph = "\uE8A4", Hint = row.Status,
            Detail = $"{row.Agent} · {row.Item.Tab.WorkingDirectory} · {row.Labels}",
            Preview = () => string.Join('\n', new[] { row.Item.Note, row.Item.Handoff?.Display(), row.Problem, row.Item.Tab.WorkingDirectory }.Where(x => x is not null)),
            Invoke = () => ResumeFromPicker(row.Item), AlternateInvoke = () => ShowShelf(query),
        }).ToList();
        options.Add(new PaletteItem { Title = "Browse saved work…", Glyph = "\uE8A4", Detail = "Open the library with this search", Invoke = () => ShowShelf(query) });
        return options;
    }

    private ResumePlan ValidateRecovery(SavedWork item)
    {
        if (item.Tab.WorkingDirectory is { Length: > 0 } path && !Directory.Exists(path)) throw new InvalidOperationException($"Directory not found: {path}");
        var profile = _catalog.ResolveRestoredProfile(item.Tab.ProfileId, item.Tab.ProfileName, out var note);
        if (profile is null || note is not null) throw new InvalidOperationException("The original profile is unavailable. Review the saved context first.");
        var plan = ResumeWorkPlan(item);
        if (plan.Mode == ResumeMode.None && (item.Tab.Harness is not null || _agents.Rules.DetectFromCommandline(RestoreCommandLine(profile)) is not null))
            throw new InvalidOperationException("No exact agent recovery. Open the saved folder in a shell instead.");
        return plan;
    }

    private string OpenSavedGroup(SavedWork[] items)
    {
        var plans = items.Select(ValidateRecovery).ToArray();
        for (var i = 0; i < items.Length; i++)
            OpenSavedTab(items[i].Tab with { ResumeCommand = null, Pending = null }, i == 0, plans[i], items[i].SavedAt);
        return _settings.View;
    }

    internal async Task<string> ResumeWorkAsync(SavedWork item, bool moveHere = false)
    {
        using var reservation = Shelf.Reserve(item.Id);
        var index = await Shelf.ReadAsync();
        if (!index.Items.Any(i => i.Id == item.Id && i.Revision == item.Revision)) throw new InvalidOperationException("Saved work changed. Refresh and try again.");
        var host = (await InspectAsync()).SingleOrDefault() ?? throw new InvalidOperationException("Cannot verify live terminals. Retry the connection.");
        if (!IsVisible || !HostConnected || _handoff is not null) throw new InvalidOperationException("Window is unavailable");
        var live = host.Instances.SelectMany(s => s.Tabs).OrderByDescending(t => t.Address.Id == item.LastTabId).FirstOrDefault(item.Matches);
        string id;
        if (live is not null)
        {
            if (host.Instances.Any(i => i.Parked && i.Generation == live.Address.Generation)) await CollectAsync(live.Address);
            else if (moveHere && live.Address.Generation != _live.Welcome.Generation)
            {
                var origin = host.Instances.Single(i => i.Generation == live.Address.Generation);
                if (origin.UiPid is null) await LaunchInPool(host.Pool, "--attach", origin.Name, "--expect", origin.Generation);
                var roots = new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, host.Pool);
                using var receipt = await LiveClient.Open(roots, new(LaunchAction.MoveTab, origin.Name, host.Pool,
                    Destination: _live.Name, SourceTab: live.Address.Id, Expected: origin.Generation));
                if (receipt.Welcome.MoveReceipts != true) throw new InvalidOperationException("Move requested. Check the destination before retrying.");
            }
            else if (live.Address.Generation != _live.Welcome.Generation)
                await LaunchInPool(host.Pool, "--attach", live.Address.Instance, "--expect", live.Address.Generation, Core.Integrations.ProtocolRequest.FocusUrl(live.Address.Id));
            else Present(live.Address);
            id = live.Address.Id;
        }
        else
        {
            var plan = ValidateRecovery(item);
            var tab = OpenSavedTab(item.Tab with { ResumeCommand = null, Pending = null }, true, plan, item.SavedAt)
                ?? throw new InvalidOperationException("No launchable profile");
            id = tab.Id;
            PublishLive();
        }
        await Shelf.SaveAsync([item with { LastOpened = DateTimeOffset.Now, LastTabId = id }]);
        return id;
    }

    internal async Task ResumeTogetherAsync(WorkRow[] rows, bool newWindow)
    {
        if (newWindow && !IsolatedSettings && rows.All(r => r.Live is null))
        {
            await LaunchInPool(_live.Launch.Pool, "--resume-saved", string.Join(',', rows.Select(r => r.Item.Id.ToString("N"))));
            return;
        }
        var ids = new List<string>();
        var host = (await InspectAsync()).SingleOrDefault();
        if (newWindow && host?.Health.Capabilities?.MoveToNewWindow != true) throw new InvalidOperationException("This host cannot split to a new workspace. Open the destination first.");
        foreach (var row in rows) ids.Add(await ResumeWorkAsync(row.Item, moveHere: true));
        if (!newWindow) return;
        PublishLive();
        if (!_live.Send(new("split", Ids: ids.Distinct().ToArray(), Generation: _live.Welcome.Generation))) throw new IOException("Could not reach the session host");
    }

    private async Task CollectAsync(TerminalAddress address)
    {
        if (_collectResult is not null) throw new InvalidOperationException("Another transfer is still running");
        _collectResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _collectTicket = Guid.NewGuid().ToString("N");
        try
        {
            PublishLive();
            if (!_live.Send(new("collect", address.Instance, Ids: [address.Id], Generation: address.Generation, Ticket: _collectTicket)))
                throw new IOException("Could not reach the session host");
            await _collectResult.Task.WaitAsync(ToolLaunch.StartupTimeout);
        }
        finally { _collectResult = null; _collectTicket = null; }
    }

    private void CompleteCollection(Packet packet)
    {
        if (_collectResult is null || packet.Ticket != _collectTicket) return;
        if (packet.Kind == "committed") _collectResult.TrySetResult();
        else _collectResult.TrySetException(new InvalidOperationException(packet.Error ?? "Transfer cancelled"));
    }

    internal async Task StopSavedAsync(WorkRow[] rows, bool requireParked = false)
    {
        foreach (var row in rows)
        {
            if (row.Live?.Address is not { } address) continue;
            var host = (await InspectAsync()).SingleOrDefault();
            var instance = host?.Instances.FirstOrDefault(i => i.Generation == address.Generation);
            if (host?.Health.Capabilities?.SavedTerminals != true || instance is null || requireParked && !instance.Parked ||
                !instance.Tabs.Any(t => t.Address == address && row.Item.Matches(t)))
                throw new InvalidOperationException("The saved terminal moved or this host cannot stop it. Reconnect to review it.");
            var request = InstanceRequest.ForWorkspace(host.Pool, instance, InstanceOperation.CloseSavedTab) with { Name = address.Id };
            if (await ManageAsync(request) is { } error) throw new InvalidOperationException(error);
            // Wait for an attached UI to close through its normal tab path before
            // preparing a second request against the updated workspace scope.
            for (var i = 0; ; i++)
            {
                if (!(await InspectAsync()).Tabs().Any(t => t.Address == address)) break;
                if (i >= 40) throw new InvalidOperationException("Close was not confirmed. Refresh to check running work.");
                await Task.Delay(100);
            }
        }
    }
}
