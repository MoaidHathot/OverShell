using System.IO;
using System.Text.Json.Nodes;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    // A tab is a strip page. A terminal is one block on that page. The two IDs
    // must remain distinct when a shell acquires a split or a companion.
    private string LuaWindowId(LiveBlock b, BlockPage page) => b.Terminal?.Detached == true ? b.Id :
        page.Placement.Mode == "detached" ? page.Id : "main";

    private JsonObject LuaTab(BlockPage page, int index, string? current)
    {
        var b = Block(page.Focused);
        var t = b.Terminal;
        var title = PageTitle(page);
        return new()
        {
            ["id"] = page.Id, ["index"] = index, ["block"] = b.Id, ["app"] = b.AppId, ["host"] = b.Host,
            ["title"] = title, ["label"] = title, ["cwd"] = b.Directory,
            ["group"] = PageGroup(page), ["profile"] = t?.Profile.Name, ["profileId"] = t?.Profile.Id,
            ["project"] = t?.Project, ["isAgent"] = t?.IsAgent == true, ["harness"] = t?.Harness,
            ["state"] = t?.State.ToString(), ["scratch"] = t?.IsScratch == true, ["active"] = page.Id == current,
            ["window"] = LuaWindowId(b, page), ["panes"] = Node(page.Root.Ids().ToArray()),
        };
    }

    private JsonObject LuaSettings() => new()
    {
        ["tabs.newTabPosition"] = _settings.Tabs.EffectiveNewTabPosition, ["tabs.labelMode"] = _settings.Tabs.LabelMode,
        ["tabs.twoLine"] = _settings.Tabs.TwoLine, ["tabs.showHarnessGlyph"] = _settings.Tabs.ShowHarnessGlyph,
        ["tabs.showDuplicateIds"] = _settings.Tabs.ShowDuplicateIds, ["tabs.showPickerNumbers"] = _settings.Tabs.ShowPickerNumbers,
        ["tabs.aliasDisplay"] = _settings.Tabs.AliasDisplay, ["theme"] = _settings.Theme, ["style"] = _settings.Style,
        ["density"] = _settings.Density, ["view"] = _settings.View, ["keys.leader"] = _settings.Keys.Leader,
        ["keys.altFree"] = _settings.Keys.AltFree, ["keys.vimNavigation"] = _settings.Keys.VimNavigation,
        ["keys.hints"] = _settings.Keys.Hints, ["attention.order"] = _settings.Attention.Order,
        ["attention.presentation"] = _settings.Attention.Presentation, ["dashboard.previewMode"] = _settings.Dashboard.EffectiveMode,
        ["dashboard.hoverPreview"] = _settings.Dashboard.HoverPreview, ["window.terminalOpacity"] = _settings.Window.TerminalOpacity,
        ["window.backdrop"] = _settings.Window.Backdrop,
    };

    private IEnumerable<BlockPage> LuaPages(bool controlled) => StripPages().Where(page => page.Root.Ids().All(id =>
        !Block(id).Picker && (!controlled || Controllable(Block(id)))));

    private JsonObject LuaStrip(string? currentBlock, bool controlled)
    {
        var current = TabPage(currentBlock)?.Id;
        var tabs = new JsonArray();
        JsonNode? selected = null;
        foreach (var page in LuaPages(controlled))
        {
            var row = LuaTab(page, tabs.Count + 1, current);
            tabs.Add(row);
            if (page.Id == current) selected = row;
        }
        return new()
        {
            ["tabs"] = tabs, ["current"] = selected?.DeepClone(), ["workspace"] = _live.Name, ["view"] = ViewId,
            ["controlled"] = controlled, ["settings"] = LuaSettings(),
            ["instance"] = new JsonObject { ["id"] = _live.Welcome.Generation, ["name"] = _live.Name,
                ["pool"] = _live.Launch.Pool ?? "default", ["current"] = true, ["attached"] = true,
                ["tabs"] = tabs.Count, ["isolated"] = IsolatedSettings },
        };
    }

    // Capture WPF-owned values here. Potentially slow project, catalog and host
    // lookups run only if queried, once per invocation, on the Lua worker.
    private Func<string, JsonNode?> LuaQueries(JsonObject context, string? current, string cwd, bool controlled, CancellationToken token)
    {
        var strip = LuaStrip(current, controlled);
        foreach (var (key, value) in strip) context[key] = value?.DeepClone();
        var panes = new JsonArray();
        var agents = new JsonArray();
        var windows = new JsonArray();
        var windowIds = new HashSet<string>();
        var directories = new List<string> { cwd };
        foreach (var page in StripPages().Concat(_layout.Pages.Where(p => !p.IsTab)))
        {
            foreach (var id in page.Root.Ids())
            {
                var b = Block(id);
                // A private neighbor excludes the page (which names all of its
                // panes), but must not hide a caller's own accessible block.
                if (b.Picker || controlled && !Controllable(b)) continue;
                var link = _layout.Links.GetValueOrDefault(id);
                var win = LuaWindowId(b, page);
                if (id == context["id"]?.ToString()) context["window"] = win;
                if (windowIds.Add(win)) windows.Add(new JsonObject { ["id"] = win, ["main"] = win == "main",
                    ["title"] = win == "main" ? WorkspaceTitle : b.Title, ["workspace"] = _live.Name });
                var t = b.Terminal;
                directories.Add(b.Directory);
                var pane = new JsonObject
                {
                    ["id"] = id, ["tab"] = page.Id, ["window"] = win, ["title"] = b.Title, ["app"] = b.AppId,
                    ["host"] = b.Host, ["cwd"] = b.Directory, ["mode"] = link?.Mode, ["key"] = link?.Key,
                    ["visible"] = b.View.IsVisible, ["focused"] = id == current, ["profile"] = t?.Profile.Name,
                    ["presentation"] = page.Hidden ? "hidden" : page.Pinned ? "pinned" : t?.Floating == true ? "floating" :
                        t?.Detached == true ? "detached" : page.Placement.Mode,
                    ["isAgent"] = t?.IsAgent == true, ["harness"] = t?.Harness, ["state"] = t?.State.ToString(),
                    ["scratch"] = t?.IsScratch == true, ["needsAttention"] = t?.NeedsAttention == true,
                };
                panes.Add(pane);
                if (t?.IsAgent == true)
                {
                    var agent = pane.DeepClone().AsObject();
                    agent["session"] = t.SessionId;
                    agent["summary"] = t.Summary;
                    agents.Add(agent);
                }
            }
        }
        context["blocks"] = panes;
        var instance = context["instance"]!.DeepClone();
        var pool = _live.Launch.Pool;
        var localOnly = controlled || IsolatedSettings || _live.Launch.Temporary;
        var state = AppPaths.StateRoot;
        var bindings = _keybindings;
        var commands = _commands.All.Select(c => (c.Id, c.Title, c.Category)).ToArray();
        var recipes = _workspaces.All.Select(w => new { Id = Workspace.Slug(w.Name), w.Name, w.Description }).ToArray();
        var project = new Lazy<ProjectTools?>(() => ProjectTools.Discover(cwd) is { } found && found.Approved(state) ? found : null);
        var projects = new Lazy<string[]>(() => directories.Distinct(StringComparer.OrdinalIgnoreCase).Select(d => Worktree(d) ?? d)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        var cache = new Dictionary<string, JsonNode?>();
        return key =>
        {
            token.ThrowIfCancellationRequested();
            if (cache.TryGetValue(key, out var result)) return result;
            return cache[key] = key switch
            {
                "windows" => windows, "agents" => agents,
                "projectRoot" => projects.Value[0],
                "projects" => Node(projects.Value.Select(d => new { Id = d, Root = d, Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(d)) })),
                "projectTasks" when project.Value is { } p => Node(p.Tasks.Where(kv => !controlled || kv.Value.AllowControl).Select(kv => kv.Key)),
                "projectWorkspaces" when project.Value is { } p => Node(p.Workspaces.All.Select(w => new { Id = Workspace.Slug(w.Name), w.Name })),
                "commands" when !controlled => Node(commands.Select(c => new { c.Id, c.Title, c.Category, Keys = bindings.FirstChordFor(c.Id) })),
                "recipes" when !controlled => Node(recipes),
                "workspaces" => LuaWorkspaces(instance, pool, localOnly, token),
                _ => null,
            };
        };
    }

    private static JsonArray LuaWorkspaces(JsonNode current, string? pool, bool localOnly, CancellationToken token)
    {
        var rows = new JsonArray(current.DeepClone());
        if (localOnly) return rows;
        var host = InventoryAsync(pool, false, token).GetAwaiter().GetResult().SingleOrDefault();
        if (host == null) return rows;
        foreach (var space in host.Instances.Where(i => !i.Temporary && !i.Isolated && !i.Parked && i.Generation != current["id"]?.ToString()))
            rows.Add(new JsonObject { ["id"] = space.Generation, ["name"] = space.Name, ["pool"] = pool ?? "default",
                ["attached"] = space.UiPid != null, ["current"] = false, ["tabs"] = space.Tabs.Count });
        return rows;
    }
}
