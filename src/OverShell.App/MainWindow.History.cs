using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    internal event Action? HistoryChanged;
    private DateTimeOffset _lastClosure;
    private DateTimeOffset NextCloseTime()
    {
        var now = DateTimeOffset.Now;
        // Some Windows clocks have coarser ticks than a rapid group close.
        return _lastClosure = now > _lastClosure ? now : _lastClosure.AddTicks(1);
    }

    internal bool PrivateHistory => IsolatedSettings || _live.Launch.Temporary;
    internal string HistoryWorkspace => _live.Name;
    internal string HistoryWorkspaceName(string name) => _settings.Instances.Badge(_live.Launch.Pool, name).ListTitle(name);
    internal string? HistoryAppName(string? appId) => _apps.Apps.FirstOrDefault(a => a.Id == appId)?.Name ?? appId;
    internal bool CanReopenContent(string? id) => _closedContent.FirstOrDefault(c => c.Id == id) is { Request: { } request } original &&
        _apps.Apps.Any(a => a.Id == request.App && a.Host == original.Host && RestorableHost(a.Host) && a.DataSource == null && a.Instance?.Restore != false);

    internal IEnumerable<HistoryEntry> LocalClosures() =>
        _recentlyClosed.AsEnumerable().Reverse().Select(t => HistoryEntry.Closed(_live.Name, t, true))
        .Concat(_closedContent.AsEnumerable().Reverse().Select(c => new HistoryEntry(HistoryKind.App, _live.Name, true,
            c.When, [], ContentId: c.Id, ContentTitle: c.Request.Title, Directory: c.Request.Cwd, App: c.Request.App)))
        .OrderByDescending(c => c.When);

    internal Task<IReadOnlyList<HistoryEntry>> ReadHistoryAsync(CancellationToken token = default)
    {
        var roots = new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, _live.Launch.Pool);
        var (name, path, only) = (_live.Name, AppPaths.StateRoot, PrivateHistory);
        return Task.Run(() => roots.ReadHistory(name, path, only, token), token);
    }

    internal HistoryBatch PlanHistory(IEnumerable<HistoryChoice> choices, bool skipOpen) => HistoryBatch.Plan(choices,
        skipOpen ? Tabs.Select(t => new SavedTab { NamingId = t.NamingId, Harness = t.Harness, SessionId = t.SessionId }) : []);

    internal string HistoryResume(SavedTab tab)
    {
        var profile = ProfileFor(tab);
        if (profile == null) return "Profile unavailable";
        var plan = SessionRestore.Plan(tab, RestoreCommandLine(profile), _agents.Rules, _settings.Session);
        if (plan.Mode == ResumeMode.None) return "New process";
        return plan.UsesMostRecent ? "Resume latest" : "Resume agent";
    }

    private void ReopenBlock()
    {
        var entry = LocalClosures().FirstOrDefault(e => e.Kind != HistoryKind.App || CanReopenContent(e.ContentId));
        if (entry == null) { ShowStatusMessage("Nothing to reopen · try Session history"); return; }
        RestoreHistory(PlanHistory([new(entry)], false));
    }

    internal Task OpenHistoryWindowAsync(HistoryEntry entry)
    {
        if (PrivateHistory || entry.WindowReference is not { } reference)
            throw new InvalidOperationException("Open this entry in the current workspace");
        return LaunchInPool(_live.Launch.Pool, "--reopen-window", entry.Workspace, reference);
    }

    /// <summary>One resume plan for the entire selection: two different windows
    /// must not both resume an agent's machine-wide 'last conversation'.</summary>
    internal int RestoreHistory(HistoryBatch batch)
    {
        if (!HostConnected || _handoff != null || _superseded || _closingBlocks) return 0;
        var all = batch.Steps.SelectMany(s => s.Tabs).ToArray();
        var plans = SessionRestore.PlanAll(all, -1, t => RestoreCommandLine(ProfileFor(t)), _agents.Rules, _settings.Session);
        int index = 0, opened = 0;
        foreach (var step in batch.Steps)
        {
            var entry = step.Entry;
            if (entry.Kind == HistoryKind.App)
            {
                if (ReopenContent(entry.ContentId)) opened++;
                continue;
            }
            var restored = new Dictionary<string, TerminalTab>();
            TerminalTab? first = null;
            foreach (var saved in step.Tabs)
            {
                var plan = plans[index++];
                if (entry is { Kind: HistoryKind.Tab, Local: true } && !_recentlyClosed.Any(t => ReferenceEquals(t, saved))) continue;
                var tab = entry is { Kind: HistoryKind.Tab, Local: true } ? ReopenClosedTab(saved, plan) :
                    OpenSavedTab(saved, activate: false, plan, entry.When);
                if (tab == null) continue;
                if ((saved.NamingId ?? saved.Id) is { } name) restored.TryAdd(name, tab);
                first ??= tab;
                opened++;
            }
            if (first != null && entry is not { Kind: HistoryKind.Tab, Local: true }) ActiveTab = first;
            if (step.IncludeContent && entry.Archive?.Blocks is { } blocks)
            {
                var before = _blocks.Count;
                RestoreBlocks(blocks, false, restored);
                opened += _blocks.Count - before;
            }
        }
        if (opened > 0)
        {
            _liveDirty = true;
            SaveSessionSoon();
        }
        var skipped = batch.Count - opened;
        var message = opened == 0 ? "Nothing reopened" : batch.Steps is [{ Entry: { Archive: null } one }] ?
            $"Reopened {one.ContentTitle ?? one.App ?? NameOf(one.Tabs[0])}" : $"Reopened {opened} {(opened == 1 ? "item" : "items")}";
        if (batch.AlreadyOpen > 0) message += $" · {batch.AlreadyOpen} already open";
        if (batch.Duplicates > 0) message += $" · {batch.Duplicates} repeated";
        if (skipped > 0) message += $" · {skipped} unavailable";
        var left = _recentlyClosed.Count + _closedContent.Count;
        if (left > 0 && batch.Steps.Any(s => s.Entry.Local && s.Entry.Archive is null))
            message += $" · {left} more in History" + (HintFor("tab.reopenClosed") is { } keys ? $" · {keys} again" : "");
        ShowStatusMessage(message);
        return opened;
    }
}
