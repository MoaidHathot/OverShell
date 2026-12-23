using System.Text.Json.Nodes;
using OverShell.Core.Blocks;

namespace OverShell.App;

public partial class MainWindow
{
    // Only descriptors cross the process boundary. No form answers, scripts, raw HTML, browser
    // history or command lines. A previously installed content app cannot become a process on restore.
    private SavedBlocks? CaptureBlocks(IEnumerable<TerminalTab> terminals, bool live)
    {
        if (_buildingBlocks || _blocks.Count == 0 || !ComplexLayout && !_blocks.Values.Any(b => b.Plan is not null)) return null;
        var saved = new Dictionary<string, SavedBlock>();
        foreach (var tab in terminals)
        {
            if (!_blocks.TryGetValue(tab.Id, out var block) || block.Picker) continue;
            saved[tab.Id] = new(tab.Id, block.AppId, "terminal", tab.NamingId, ReuseKey: live ? block.ReuseKey : null,
                Controlled: block.Controlled, ControlDenied: !Controllable(block));
        }
        foreach (var b in _blocks.Values)
        {
            if (b.Terminal is not null || b.Plan is not { } plan || plan.App.Instance?.Restore == false || b.Controlled ||
                plan.App.DataSource is not null || plan.Input["html"] is not null || b.Host == "ui" && plan.App.Content is null ||
                b.Picker || !RestorableHost(b.Host)) continue;
            var url = (b.Content as Blocks.BrowserBlock)?.Url ?? plan.Input["url"]?.ToString();
            if (url is not null && (url.Contains('?') || url.Contains('#') || !WebPolicy.Allowed(url, false))) url = null;
            saved.Add(b.Id, new(b.Id, b.AppId, b.Host, Title: b.Label ?? plan.Title, Directory: b.Directory,
                Path: plan.Input["path"]?.ToString(), Url: url, ControlDenied: !Controllable(b)));
        }
        if (saved.Count == 0) return null;
        var pages = new List<SavedPage>();
        foreach (var p in _layout.Pages)
        {
            if (p.Root.Prune(id => saved.ContainsKey(id) ? id : null) is not { } root) continue;
            pages.Add(new(root, p.Focused, p.Placement, p.Pinned, p.Hidden, p.Name, p.ReturnTo) { Group = p.Group });
        }
        return new(saved.Values.ToArray(), pages.ToArray(), _page?.Focused,
            _layout.Links.Where(l => saved.ContainsKey(l.Key) && saved.ContainsKey(l.Value.Source)).ToDictionary(),
            _connections.Where(c => saved.ContainsKey(c.From) && saved.ContainsKey(c.To)).ToArray());
    }

    private static bool RestorableHost(string host) => host is "ui" or "browser" or "preview" or "files" or "diff" or "code" or "notebook" or "table" or "log" or "tests" or "pdf" or "diagram";

    private void RestoreBlocks(SavedBlocks? saved, bool live, IReadOnlyDictionary<string, TerminalTab>? opened = null)
    {
        if (saved is not { Blocks.Length: > 0 and <= 512, Pages.Length: > 0 and <= 512 }) return;
        var mapped = new Dictionary<string, string>();
        var claimed = new HashSet<string>();
        var detached = new List<BlockPage>();
        _buildingBlocks = true;
        try
        {
            foreach (var descriptor in saved.Blocks)
            {
                if (descriptor is null || !AppCatalog.Identifier(descriptor.Id) || mapped.ContainsKey(descriptor.Id)) continue;
                try
                {
                    if (descriptor.Host == "terminal")
                    {
                        var tab = opened is not null ? opened.GetValueOrDefault(descriptor.NamingId ?? "") :
                            Tabs.FirstOrDefault(t => live ? t.Id == descriptor.Id : t.NamingId == descriptor.NamingId);
                        if (tab is null) continue;
                        mapped.Add(descriptor.Id, tab.Id);
                        var existing = Block(tab.Id);
                        existing.Controlled |= descriptor.Controlled;
                        existing.ControlDenied |= descriptor.ControlDenied;
                        if (descriptor.App != "terminal" && _apps.App(descriptor.App) is { Host: "terminal" } manifest)
                        {
                            existing.Plan = new(manifest, existing.Directory, new(), manifest.Presentation ?? new(), descriptor.ReuseKey, null, null, null);
                            existing.ReuseKey = descriptor.ReuseKey;
                        }
                        continue;
                    }
                    if (!RestorableHost(descriptor.Host) || descriptor.Controlled) continue;
                    var app = _apps.App(descriptor.App);
                    if (app.Host != descriptor.Host || app.DataSource is not null || app.Instance?.Restore == false) continue;
                    var input = new JsonObject();
                    if (descriptor.Path is not null) input["path"] = descriptor.Path;
                    if (descriptor.Url is not null) input["url"] = descriptor.Url;
                    var plan = _apps.Plan(new(app.Id, Cwd: descriptor.Directory, Input: input, Title: descriptor.Title),
                        new("", "", "main", Environment.CurrentDirectory, _live.Name));
                    var b = CreateBlock(plan, false);
                    b.ControlDenied = descriptor.ControlDenied;
                    mapped.Add(descriptor.Id, b.Id);
                    _layout.Add(PaneTree.Leaf(b.Id));
                }
                catch (Exception e) when (e is not OutOfMemoryException) { _trace.Write($"blocks: skipped {descriptor.Id}: {e.Message}"); }
            }
            string? Remap(string? key) => key is null ? null : mapped.GetValueOrDefault(key);
            foreach (var p in saved.Pages)
            {
                if (p?.Root?.Prune(Remap) is not { } tree || p.Placement is null) continue;
                var ids = tree.Ids().ToArray();
                if (tree.Depth() > 24 || ids.Length != ids.Distinct().Count() || ids.Any(claimed.Contains)) continue;
                var placement = p.Placement.Check();
                foreach (var id in ids) { claimed.Add(id); _layout.Remove(id); }
                var next = _layout.Add(tree, placement.Mode == "detached" ? new() : placement);
                next.Name = p.Name;
                next.Group = p.Group;
                next.ReturnTo = Remap(p.ReturnTo);
                next.Hidden = p.Hidden || placement.Mode == "floating";
                next.Pinned = p.Pinned && !_layout.Pages.Any(page => page.Pinned);
                if (Remap(p.Focused) is { } focused && tree.Contains(focused)) next.Focus(focused);
                if (placement.Mode == "detached" && _settings.Session.RestoreWindows) detached.Add(next);
            }
            foreach (var (id, link) in saved.Links ?? [])
            {
                if (Remap(id) is not { } child || Remap(link?.Source) is not { } source) continue;
                var restored = link! with { Source = source };
                _layout.Link(child, restored);
                Block(child).ReuseKey = restored.InstanceKey();
            }
            foreach (var c in saved.Connections ?? [])
                if (c is not null && Remap(c.From) is { } from && Remap(c.To) is { } to)
                    _connections.Add(c with { From = from, To = to });
            var active = Remap(saved.Active);
            _page = _layout.Find(active) ?? _page;
            _focusedBlock = active ?? _focusedBlock;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _trace.Write("blocks: restore: " + e.Message); }
        finally { _buildingBlocks = false; }
        if (_layout.Pages.Count > 0) RenderBlocks(_focusedBlock);
        if (detached.Count > 0) Dispatcher.BeginInvoke(() =>
        {
            foreach (var p in detached.Where(p => _layout.Pages.Contains(p) && p != _page)) p.Placement = new("detached");
            RenderBlocks(_focusedBlock, focus: false);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
}
