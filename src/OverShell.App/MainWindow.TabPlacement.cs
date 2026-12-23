using System.Text.Json.Nodes;
using OverShell.App.Chrome;
using OverShell.Config;
using OverShell.Core.Blocks;
using OverShell.Core.Extensibility;
using OverShell.Core.Git;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    // The same decision owns both indices. A split is one page but can contain
    // more than one terminal; a document page may have no terminal at all.
    internal sealed record TabBirth(int Index, string? Group, int PageIndex, string Reason, bool Controlled = false);
    private bool _editingOrder;
    internal bool EditingOrder => _editingOrder;

    private string? PageGroup(BlockPage page) => PageTerminals(page).FirstOrDefault() is { } tab ? tab.Group : page.Group;
    private string PageTitle(BlockPage page)
    {
        var first = Block(page.Root.Ids().First());
        if (page.Root.Stack?.Length == 1 && first.Terminal != null) return first.Terminal.DisplayLabel;
        return page.Name ?? first.Title;
    }
    private IEnumerable<TerminalTab> PageTerminals(BlockPage page) => page.Root.Ids().Select(id => _tabsById.GetValueOrDefault(id)).OfType<TerminalTab>();
    private BlockPage? TabPage(string? id) => id == null ? null : _layout.Find(id) ?? _layout.Pages.FirstOrDefault(p => p.Id == id);

    private static string? Worktree(string? cwd) => string.IsNullOrWhiteSpace(cwd) ? null : GitRepository.FindRoot(cwd) ?? cwd;

    private TabBirth PlanBirth(TerminalProfile profile, TabRequest request, string reason, string? source = null) =>
        PlanBirth(request, TerminalTab.ResolveStartingDirectory(profile), reason, source ?? CurrentBlock, profile.Name, "terminal");

    private TabBirth PlanBirth(TabRequest request, string cwd, string reason, string? source, string? profile, string app)
    {
        if (request.Position == null && _modes?.PlacementSource is { } policy && IsLoaded && _handoff == null)
        {
            var snapshot = LuaStrip(source, request.Controlled);
            if (snapshot["current"] is JsonObject current)
            {
                snapshot["id"] = source;
                snapshot["tab"] = Field(current, "id");
            }
            snapshot["new"] = Node(new { cwd, profile, app, reason, request.Group, request.Label, request.Scratch,
                request.Activate, request.Floating, OneShot = request.Process != null });
            var (choice, error) = _modes.DecidePlacement(snapshot);
            if (choice != null)
            {
                try { return LocateInsertion(choice, source, request.Group, cwd, reason, request.Controlled); }
                catch (ArgumentException ex) { error = ex.Message; }
            }
            if (error != null)
            {
                _trace.Write($"tab placement: {policy}: {error}");
                if (error != "Lua is busy") ShowStatusMessage($"Tab placement · {error} · using {_settings.Tabs.EffectiveNewTabPosition}");
            }
        }
        var where = request.Position?.Checked() ?? new TabPosition(_settings.Tabs.EffectiveNewTabPosition);
        if (where.Strategy == TabPlacement.Default && request.Group == null)
            return new(Tabs.Count, null, _layout.Pages.Count, reason, request.Controlled);
        return LocateInsertion(where, source, request.Group, cwd, reason, request.Controlled);
    }

    private TabBirth LocateInsertion(TabPosition where, string? source, string? group, string? cwd, string reason,
        bool controlled, BlockPage? moving = null)
    {
        where = where.Checked();
        var current = TabPage(source);
        var pages = InsertionPages(moving);
        if ((where.Before ?? where.After) is { } anchor)
        {
            var target = TabPage(anchor);
            if (target == null || target == moving || !target.IsTab || controlled && target.Root.Ids().Any(id => !Controllable(Block(id))))
                throw new ArgumentException("The tab placement anchor is unavailable");
            where = where.Before != null ? new(Before: target.Id) : new(After: target.Id);
        }
        var projects = where.Strategy == "projectEnd";
        var roots = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? Root(string? path)
        {
            if (!projects || path == null) return null;
            if (!roots.TryGetValue(path, out var root)) roots[path] = root = Worktree(path);
            return root;
        }
        var candidates = pages.Where(p => p.IsTab && (!controlled || p.Root.Ids().All(id => Controllable(Block(id))))).ToList();
        var slots = candidates.Select(p => new TabSlot(p.Id, PageGroup(p), projects ? Root(Block(p.Focused).Directory) : null)).ToArray();
        var resolved = TabPlacement.Resolve(slots, current?.Id, where, group, Root(cwd));
        var pageIndex = resolved.Index == candidates.Count ? pages.Length : Array.IndexOf(pages, candidates[resolved.Index]);
        if (moving != null) return new(0, resolved.Group, pageIndex, reason, controlled);
        var right = pages.Skip(pageIndex).SelectMany(PageTerminals).Select(t => t.Id).ToHashSet();
        var index = Tabs.TakeWhile(t => !right.Contains(t.Id)).Count();
        return new(index, resolved.Group, pageIndex, reason, controlled);
    }

    // Removing the first member of a group must not shift the whole group
    // behind another one. For moves, take the visual order *before* removal.
    private BlockPage[] InsertionPages(BlockPage? moving)
    {
        if (moving == null) return _layout.Pages.ToArray();
        var visible = new Queue<BlockPage>(StripPages());
        return _layout.Pages.Select(p => p.IsTab ? visible.Dequeue() : p).Where(p => p != moving).ToArray();
    }

    internal TabActionResult RepositionTab(string id, TabPosition position, string? current = null)
    {
        if (!HostConnected || _handoff != null || _closingBlocks || _buildingBlocks || _editingOrder)
            return TabActionResult.Fail("Workspace unavailable or changing owners");
        if (TabPage(id) is not { IsTab: true } page) return TabActionResult.Fail("Choose a live tab in this window");
        try
        {
            var where = position.Checked();
            current ??= CurrentBlock;
            if (TabPage(current) == page && where.Strategy is "afterCurrent" or "beforeCurrent") return TabActionResult.Ok;
            var group = where.Strategy is "groupStart" or "groupEnd" ? PageGroup(page) ?? "" : null;
            if (group != null && !StripPages().Any(p => p != page && PageGroup(p) == PageGroup(page))) return TabActionResult.Ok;
            if (where.Strategy == "end")
            {
                if (StripPages().LastOrDefault() == page) return TabActionResult.Ok;
                if (StripPages().LastOrDefault(p => p != page) is { } last) where = new(After: last.Id);
            }
            if (where.Strategy == "start" && StripPages().FirstOrDefault() == page) return TabActionResult.Ok;
            var at = LocateInsertion(where, current, group, Block(page.Focused).Directory, "move", false, page);
            MovePage(page, at);
            return TabActionResult.Ok;
        }
        catch (ArgumentException e) { return TabActionResult.Fail(e.Message); }
    }

    private void MovePage(BlockPage page, TabBirth at)
    {
        var oldGroup = PageGroup(page);
        var from = StripPages().ToList().IndexOf(page) + 1;
        var members = Tabs.Where(t => page.Root.Contains(t.Id)).ToArray();
        _editingOrder = true;
        try
        {
            var pages = InsertionPages(page).ToList();
            pages.Insert(at.PageIndex, page);
            for (var i = 0; i < pages.Count; i++)
                if (_layout.Pages[i] != pages[i]) _layout.InsertAt(pages[i], i);
            page.Group = members.Length == 0 ? at.Group : null;
            foreach (var member in members) member.Group = at.Group;
            SyncTerminalOrder();
        }
        finally { _editingOrder = false; }
        _shell.RaiseTabOrderChanged();
        if (ComplexLayout) RefreshBlockHeaders();
        if (ActiveTab != null) _tabStrip.EnsureVisible(ActiveTab);
        if (oldGroup != PageGroup(page)) TabEvent(page, "grouped", at.Reason);
        if (from != StripPages().ToList().IndexOf(page) + 1) TabEvent(page, "moved", at.Reason, from: from);
    }

    private void SyncTerminalOrder()
    {
        // Move only, never remove/recreate: aliases, HWNDs and captured hints survive.
        var pages = _layout.Pages.SelectMany((p, i) => p.Root.Ids().Select(id => (id, i))).ToDictionary(t => t.id, t => t.i);
        var order = Tabs.OrderBy(t => pages.GetValueOrDefault(t.Id, int.MaxValue)).ToArray();
        if (Tabs.SequenceEqual(order)) return;
        var editing = _editingOrder;
        _editingOrder = true;
        try { RestoreTabOrder(order); }
        finally { _editingOrder = editing; }
        if (!editing) _shell.RaiseTabOrderChanged();
    }

    private void RestoreTabOrder(IEnumerable<TerminalTab> order)
    {
        var index = 0;
        foreach (var tab in order)
        {
            if (Tabs[index] != tab) Tabs.Move(Tabs.IndexOf(tab), index);
            index++;
        }
    }

    private BlockPage? TargetPage => TabPage(CurrentBlock) is { IsTab: true } page ? page : null;
    private int StripIndex() => TargetPage is { } page ? StripPages().ToList().IndexOf(page) : -1;

    private void MoveRelative(int delta)
    {
        if (TargetPage is { } page) MoveOnStrip(page.Id, StripIndex() + delta);
    }

    private void MoveOnStrip(string id, int index)
    {
        var strip = StripPages().ToList();
        var from = strip.FindIndex(p => p.Id == id || p.Root.Contains(id));
        if (index < 0 || index >= strip.Count || from < 0 || from == index) return;
        var target = strip[index];
        var result = RepositionTab(id, from < index ? new(After: target.Id) : new(Before: target.Id));
        if (!result.Success) ShowStatusMessage(result.Error!);
    }

    private void RegisterPlacementCommands()
    {
        _tabStrip.BtnNewTab.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var button = _tabStrip.BtnNewTab;
            var menu = WorkspaceMenus.MenuFor(button);
            var source = CurrentBlock;
            var context = _commands.CaptureContext?.Invoke();
            foreach (var strategy in TabPlacement.Strategies)
            {
                var command = "tab.new." + strategy.Id;
                var selected = strategy.Id == _settings.Tabs.EffectiveNewTabPosition;
                WorkspaceMenus.Add(menu, strategy.Title, () =>
                {
                    if (source != CurrentBlock) { ShowStatusMessage("The source tab changed. Choose a position again."); return; }
                    _commands.TryExecute(command, context: context);
                }, selected ? (_modes?.PlacementSource == null ? "default" : "fallback") : HintFor(command));
            }
            WorkspaceMenus.Separate(menu);
            WorkspaceMenus.Add(menu, "Change new tab position…", () => _commands.TryExecute("settings.set.tabs.newTabPosition"), glyph: SettingsGlyph);
            button.ContextMenu = menu;
            menu.Closed += (_, _) => button.ContextMenu = null;
            menu.IsOpen = true;
        };
        foreach (var strategy in TabPlacement.Strategies)
        {
            var at = new TabPosition(strategy.Id);
            _commands.Register("tab.new." + strategy.Id, "New tab: " + strategy.Title, "Tabs", () => NewDefaultTab(at), description: strategy.Detail);
        }
        _commands.Register("tab.move", "Move tab to position…", "Tabs", invocation =>
        {
            if (TabPage(CommandBlock(invocation)) is not { IsTab: true } tab) return false;
            if (invocation.Arguments["position"] is { } node)
            {
                try
                {
                    var result = RepositionTab(tab.Id, TabPosition.Parse(node), _page?.Id);
                    if (!result.Success) ShowStatusMessage(result.Error!);
                }
                catch (ArgumentException ex) { ShowStatusMessage(ex.Message); }
            }
            else PickMove(tab);
            return true;
        }, () => TargetPage != null && StripPages().Skip(1).Any(), "Move a complete tab, including all its panes, before or after another tab");
    }

    private async void PickMove(BlockPage tab)
    {
        var moving = "Move “" + PageTitle(tab) + "”";
        var choices = new List<PickItem> { new("First tab", moving, Tag: new TabPosition("start")), new("Last tab", moving, Tag: new TabPosition("end")) };
        var index = 0;
        foreach (var page in StripPages())
        {
            index++;
            if (page == tab) continue;
            var title = PageTitle(page);
            var detail = (PageGroup(page) is { } group ? group + "  ·  " : "") + Block(page.Focused).Directory;
            choices.Add(new("Before · " + title, detail, $"#{index}", Tag: new TabPosition(Before: page.Id)));
            choices.Add(new("After · " + title, detail, $"#{index}", Tag: new TabPosition(After: page.Id)));
        }
        if ((await _shell.Ui.PickAsync("↔", "Choose a tab position", choices))?.Tag is not TabPosition at) return;
        var result = RepositionTab(tab.Id, at);
        if (!result.Success) ShowStatusMessage(result.Error!);
    }
}
