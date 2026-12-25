using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Extensibility;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow : IBlocks
{
    private readonly BlockLayout _layout = new();
    private readonly Dictionary<string, LiveBlock> _blocks = [];
    private readonly Dictionary<string, Func<BlockHostContext, IBlockContent>> _blockHosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<BlockConnection> _connections = [];
    private AppCatalog _apps = null!;
    private BlockPage? _page;
    private string? _focusedBlock;
    private bool _buildingBlocks, _closingBlocks;
    private event Action<BlockEvent>? BlockEventRaised;
    event Action<BlockEvent>? IBlocks.Changed { add => BlockEventRaised += value; remove => BlockEventRaised -= value; }
    internal IReadOnlyDictionary<string, LiveBlock> Blocks => _blocks;
    internal BlockLayout WorkspaceLayout => _layout;
    internal string? CurrentBlock => _commandTarget?.Id ?? FocusedFloat?.Panel.Tab.Id ?? (ActiveTerminalWindow() as Chrome.TearOffWindow)?.Tab.Id ?? _focusedBlock ?? ActiveTab?.Id;
    private LiveBlock Block(string id) => _blocks.GetValueOrDefault(id) ?? throw new ArgumentException($"Block '{id}' has closed");
    private static string? Field(JsonObject args, string name) => args[name]?.GetValue<string>();
    private string? SourceId(JsonObject args) => Field(args, "source") is { } id and not "self" ? id : CurrentBlock;
    private static string Required(JsonObject args, string name) => Field(args, name) is { Length: > 0 } value ? value : throw new ArgumentException($"Missing {name}");
    private static JsonNode? Node(object? obj) => JsonSerializer.SerializeToNode(obj, Jsonc.SerializerOptions);

    IDisposable IBlocks.RegisterHost(string name, Func<BlockHostContext, IBlockContent> create)
    {
        Dispatcher.VerifyAccess();
        if (!AppCatalog.Identifier(name) || AppCatalog.BuiltIn(name) || !_blockHosts.TryAdd(name, create))
            throw new ArgumentException($"Invalid or reserved host '{name}'");
        return new HostRegistration(() => _blockHosts.Remove(name));
    }

    private sealed class HostRegistration(Action remove) : IDisposable
    {
        private Action? _remove = remove;
        public void Dispose() => Interlocked.Exchange(ref _remove, null)?.Invoke();
    }

    private void RegisterTerminalBlock(TerminalTab terminal, TabBirth? birth)
    {
        _blocks.Add(terminal.Id, new(terminal.Id, terminal, null) { Controlled = birth?.Controlled == true });
        terminal.ShellCommands.Finished += result => PublishCommand(terminal, result);
        terminal.TransferRequested = DeliverTransfer;
        terminal.View.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && _awaitingPaneFocus == terminal.Id && _blocks.TryGetValue(terminal.Id, out var block))
                CompletePaneFocus(block, _paneGeneration);
        };
        var page = _layout.Add(PaneTree.Leaf(terminal.Id));
        if (birth != null) _layout.InsertAt(page, birth.PageIndex);
        if (!_buildingBlocks)
        {
            RefreshBlockHeaders();
            if (BlockEventRaised is not null || _apps.Companions.Rules is { Length: > 0 }) QueueBlockEvent(terminal.Id, "opened", new(), birth?.Controlled == true);
        }
    }

    JsonObject IBlocks.Execute(string operation, JsonObject arguments, bool controlled) => BlockRequest(operation, arguments, controlled);
    bool IBlocks.AllowsTerminalControl(string id) => !_blocks.TryGetValue(id, out var b) || Controllable(b);

    private void EnsureBlockAccess(bool controlled)
    {
        if (_closingBlocks || !HostConnected || _handoff is not null || _askingToClose) throw new InvalidOperationException("Workspace is unavailable or changing owners");
        if (controlled && !BlockControlEnabled) throw new InvalidOperationException("Block control is disabled");
    }

    private bool Controllable(LiveBlock block) => !block.ControlDenied && block.Plan?.App.AllowControl != false &&
        !_apps.Apps.Any(app => !app.AllowControl && (app.Id.Equals(block.AppId, StringComparison.OrdinalIgnoreCase) || app.Id.Equals(block.Recipe, StringComparison.OrdinalIgnoreCase)));

    private void CheckControl(LiveBlock block)
    {
        if (!Controllable(block)) throw new ArgumentException("Control disabled for this block");
    }

    internal JsonObject BlockRequest(string operation, JsonObject args, bool controlled = false)
    {
        Dispatcher.VerifyAccess();
        try
        {
            EnsureBlockAccess(controlled);
            var catalog = _apps;
            if (operation is "apps" or "intents" or "describe")
            {
                var src = SourceId(args);
                var block = src == null ? null : Block(src);
                if (block != null && controlled) CheckControl(block);
                var cwd = Path.GetFullPath(Field(args, "cwd") ?? ".", block?.Directory ?? Environment.CurrentDirectory);
                if (controlled) AppCatalog.CheckLocal(cwd);
                catalog = CatalogFor(cwd);
            }
            bool Allowed(AppManifest app) => !controlled || app.AllowControl;
            JsonNode? AppInfo(AppManifest app) => Node(new { app.Id, app.Name, app.Host, app.Provides, app.Capabilities, app.Events, app.Presentation, app.Instance, available = catalog.Available(app) });
            JsonNode? IntentInfo(IntentManifest intent) => Node(new
            {
                intent.Id, intent.Name, intent.Description, intent.Inputs, intent.Default, intent.Fallback,
                providers = catalog.Providers(intent.Id).Where(Allowed).Select(AppInfo)
            });
            switch (operation)
            {
                case "smart": return OpenSmart(args, controlled);
                case "task": return ProjectAction(args, controlled);
                case "project": return ProjectAction(args, controlled, workspaces: true);
                case "apps": return new() { ["apps"] = new JsonArray(catalog.Apps.Where(Allowed).Select(AppInfo).ToArray()) };
                case "intents": return new() { ["intents"] = new JsonArray(catalog.Intents.Select(IntentInfo).ToArray()) };
                case "describe": return IntentInfo(catalog.Intent(Required(args, "intent")))!.AsObject();
                case "list":
                    var summary = args["summary"]?.GetValue<bool>() == true;
                    var listed = _blocks.Values.Where(b => !controlled || Controllable(b)).ToDictionary(b => b.Id);
                    return new() { ["blocks"] = new JsonArray(listed.Values.Select(b => (JsonNode)DescribeBlock(b, summary)).ToArray()),
                        ["tabs"] = summary ? null : Node(_layout.Pages.Where(p => p.Root.Ids().All(listed.ContainsKey))
                            .Select(p => new { p.Id, p.Root, p.Focused, p.Placement, p.Pinned, p.Hidden, p.Zoomed })) };
                case "open": case "toggle":
                    var request = args.Deserialize<OpenBlock>(Jsonc.SerializerOptions)!;
                    var before = _layout.Capture(CurrentBlock);
                    var opened = OpenPrepared(PrepareOpen(request, controlled, operation == "toggle") with { Controller = Core.Integrations.ShellControl.Controller(args) });
                    if (!controlled && (request.Presentation?.Mode == "split" || operation == "toggle")) TrackLayout(before);
                    return _blocks.ContainsKey(opened.Id) ? DescribeBlock(opened) : new() { ["id"] = opened.Id, ["closed"] = true };
                case "manage":
                    var id = Field(args, "block") is { } target and not "self" ? target : SourceId(args) ?? throw new ArgumentException("No focused block");
                    var block = Block(id);
                    if (controlled) CheckControl(block);
                    var action = Required(args, "action");
                    var checkpoint = action is "split" or "swap" or "stack" or "move" or "pin" or "unpin" or "balance" or "resize" or "maximize" or "promote" or "detach" or "float" or "hide" or "follow" or "link" or "unlink" ? _layout.Capture(CurrentBlock) : null;
                    if (checkpoint is not null) _forceLayout = true;
                    ManageBlock(block, action, args, controlled);
                    if (checkpoint is not null && _batchDepth == 0 && !controlled) TrackLayout(checkpoint);
                    return _blocks.ContainsKey(id) ? DescribeBlock(block) : new() { ["id"] = id, ["closed"] = true };
                default: throw new ArgumentException($"Unknown block operation '{operation}'");
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _trace.Write($"blocks: {operation}: {e.Message}");
            return new() { ["error"] = e.Message };
        }
    }

    private JsonObject DescribeBlock(LiveBlock block, bool summary = false)
    {
        var page = _layout.Page(block.Id);
        var link = _layout.Links.GetValueOrDefault(block.Id);
        return new JsonObject
        {
            ["id"] = block.Id, ["tabId"] = page.Id, ["title"] = block.Title, ["app"] = block.AppId, ["host"] = block.Host,
            ["terminalId"] = block.Terminal?.Id, ["companion"] = link == null ? null : Node(new { link.Source, link.Key, link.Session, link.Follow }), ["mode"] = link?.Mode,
            ["presentation"] = page.Pinned ? "pinned" : page.Hidden ? "hidden" : page.Placement.Mode,
            ["focused"] = CurrentBlock == block.Id, ["visible"] = block.View.IsVisible && (_floatPage == null || page == _floatPage || page.Placement.Mode == "detached"), ["unread"] = block.Unread,
            ["rolled"] = _rolledFloats.Contains(page.Id), ["sticky"] = _stickyFloats.Contains(page.Id),
            ["capabilities"] = Node((block.Plan?.App.Capabilities ?? []).Concat(block.Content?.Capabilities ??
                (block.Terminal is null ? [] : new[] { "terminal.input", "terminal.screen", "files.dropTarget" })).Distinct()),
            ["events"] = Node(block.Plan?.App.Events), ["result"] = summary ? null : block.Result?.DeepClone()
        };
    }

    private sealed record PreparedOpen(OpenBlock Request, BlockContext Context, LaunchPlan Plan, BlockRecipe Recipe,
        AppCatalog Catalog, bool Toggle, string? Key)
    {
        public string? Command { get; init; }
        public string? Group { get; init; }
        public string? Prompt { get; init; }
        public bool PreserveOrder { get; init; }
        public Guid Controller { get; init; }
    }

    private bool _batchRender;
    private string? _batchFocus;

    // A provider can still reject content after preflight. Hold lifecycle events
    // until commit, and restore metadata as well as geometry on the original objects.
    private void ApplyBlockBatch(Action<IReadOnlySet<string>> apply, bool track)
    {
        var before = _layout.Capture(CurrentBlock);
        var initial = _blocks.Keys.ToHashSet();
        var tabs = Tabs.Select(t => (Tab: t, t.Group, t.UserLabel)).ToArray();
        var labels = _blocks.Values.Select(b => (Block: b, b.Label, b.Unread)).ToArray();
        var pending = _batchEvents.Count;
        _batchDepth++;
        try
        {
            apply(initial);
            if (track && _batchRender && _blocks.Count > 0) TrackLayout(before);
        }
        catch
        {
            foreach (var id in _blocks.Keys.Except(initial).Reverse().ToList()) DiscardBlock(id);
            RestoreGeometry(before);
            _editingOrder = true;
            try
            {
                foreach (var (block, label, unread) in labels) { block.Label = label; block.Unread = unread; }
                foreach (var (tab, group, label) in tabs) { tab.Group = group; tab.UserLabel = label; }
                RestoreTabOrder(tabs.Select(t => t.Tab).Where(Tabs.Contains));
            }
            finally { _editingOrder = false; }
            _shell.RaiseTabOrderChanged();
            _batchEvents.RemoveRange(pending, _batchEvents.Count - pending);
            _batchFocus = null;
            throw;
        }
        finally
        {
            _batchDepth--;
            if (_batchDepth == 0 && _batchEvents.Count > 0)
            {
                foreach (var dispatch in _batchEvents) PostBlockEvent(dispatch);
                _batchEvents.Clear();
            }
            if (_batchDepth == 0 && _batchRender)
            {
                var desired = _batchFocus ?? before.Focus;
                var activate = _batchFocus != null;
                _batchRender = false;
                _batchFocus = null;
                RenderBlocks(desired, activate);
            }
        }
    }

    private LiveBlock OpenContent(OpenBlock request, bool controlled, bool toggle = false, AppCatalog? catalog = null) =>
        OpenPrepared(PrepareOpen(request, controlled, toggle, catalog));

    private PreparedOpen PrepareOpen(OpenBlock request, bool controlled, bool toggle, AppCatalog? catalog = null)
    {
        EnsureBlockAccess(controlled);
        if (_buildingBlocks) throw new InvalidOperationException("Nested block creation must use a layout");
        var origin = request.Companion?.Of is { } of and not "self" ? of : request.Source ?? CurrentBlock;
        if (origin == "self") origin = CurrentBlock;
        var source = origin is not null ? Block(origin) : null;
        if (controlled && source is not null) CheckControl(source);
        if (request.Companion is not null && source is null) throw new ArgumentException("Choose a companion source");
        var owner = _layout.Find(origin);
        var context = new BlockContext(origin ?? "", owner?.Id ?? "", source?.Terminal?.Detached == true ? source.Id :
            owner?.Placement.Mode == "detached" ? owner.Id : "main", source?.Directory ?? Environment.CurrentDirectory,
            _live.Name, controlled, source?.Terminal?.SessionId);
        var cwd = Path.GetFullPath(request.Cwd ?? ".", context.Cwd);
        if (controlled) AppCatalog.CheckLocal(cwd);
        catalog ??= CatalogFor(cwd);
        var plan = catalog.Plan(request, context);
        if (request.Position != null && plan.Placement.Mode != "tab")
            throw new ArgumentException("position applies to a new tab, not a split, floating or detached panel");
        var key = plan.ReuseKey ?? (toggle ? "toggle:" + plan.App.Id : null);
        var recipe = BlockRecipe.Compile(catalog, plan, context);
        foreach (var leaf in recipe.Leaves.Values)
        {
            if (!Directory.Exists(leaf.Directory)) throw new ArgumentException($"Directory does not exist: {leaf.Directory}");
            if (leaf.App.Host == "ui") PanelBlock.Validate(leaf.Content);
            if (leaf.App.Host == "terminal" && _catalog.ResolveProfile(leaf.App.Profile ?? (leaf.Process != null ? _settings.Scratch.Profile : null), out var issue) == null)
                throw new ArgumentException(issue ?? "No launchable profile");
        }
        if (key is not null && _blocks.Values.FirstOrDefault(b => b.ReuseKey == key) is { } existing)
        {
            if (controlled) CheckControl(existing);
            if (existing.AppId != plan.App.Id && existing.Recipe != plan.App.Id) throw new ArgumentException("Companion key already belongs to another app");
            if (existing.Host != plan.App.Host && plan.App.Host != "layout") throw new ArgumentException("The app host changed. Close the old instance or open a new one.");
        }
        return new(request, context, plan, recipe, catalog, toggle, key);
    }

    private LiveBlock OpenPrepared(PreparedOpen prepared, PickerRequest? picker = null)
    {
        var (request, context, plan, recipe, catalog, toggle, key) = prepared;
        var controlled = context.Controlled;
        var origin = context.Source.Length == 0 ? null : context.Source;
        var source = origin is not null ? Block(origin) : null;
        var owner = _layout.Find(origin);
        var place = plan.Placement;
        if (source is null || place.Mode == "split" && source.Terminal is ({ Detached: true } or { Floating: true }))
            place = new();
        var activate = request.Activate ?? (toggle || !controlled || (request.Companion is not null && catalog.Defaults.Activate));
        var existing = key is null ? null : _blocks.Values.FirstOrDefault(b => b.ReuseKey == key);
        if (toggle && source?.AppId == plan.App.Id && source.ReuseKey is not null) existing = source;
        if (existing is not null)
        {
            if (controlled) CheckControl(existing);
            var page = _layout.Page(existing.Id);
            if (toggle && !page.Hidden && (page == _page || page.Pinned || page == _floatPage || page.Placement.Mode == "detached"))
            {
                if (controlled && _blocks.Count == 1) throw new ArgumentException("Cannot hide the last block through control");
                HideBlock(existing, whole: plan.App.Host == "layout" && page.Placement.Mode != "split" && page.Root.Ids().All(i => Block(i).Recipe == existing.Recipe));
                return existing;
            }
            if (existing.Terminal is { HasStarted: true, IsRunning: false } && _blocks.Count > 1) CloseBlock(existing.Id);
            else
            {
                if (request.Title is { Length: > 0 }) existing.Label = request.Title;
                if (existing.Host == "browser" && plan.Input["url"] is { } url && existing.Plan?.Input["url"]?.ToString() != url.ToString())
                    InvokeContent(existing, "navigate", plan.Input, controlled);
                if (existing.Host == "browser" && plan.Input["html"] is { } html && existing.Plan?.Input["html"]?.ToString() != html.ToString())
                    InvokeContent(existing, "html.update", plan.Input, controlled);
                if (existing.Host == "browser" && plan.Input["viewport"] is JsonObject viewport) InvokeContent(existing, "viewport", viewport, controlled);
                // A companion key is conversation-scoped, so the same terminal can now
                // be reviewing another worktree. Drop any old file filter/report on cd.
                var rebase = existing.Host is "diff" or "tests" && existing.Recipe == null &&
                    !string.Equals(existing.Directory, plan.Directory, StringComparison.OrdinalIgnoreCase);
                if (rebase)
                {
                    if (existing.Content is DocumentBlock document) document.BaseDirectory = plan.Directory;
                    if (existing.Content is InspectionBlock inspector) inspector.BaseDirectory = plan.Directory;
                    existing.ContentDirectory = plan.Directory;
                }
                if (rebase || plan.Input["path"] is not null && existing.Content?.Capabilities.Contains("preview.open") == true &&
                    (existing.Plan?.Input["path"]?.ToString() != plan.Input["path"]?.ToString() || existing.Host != "files")) InvokeContent(existing, "preview.open", plan.Input, controlled);
                else if (existing.Host is "tests" or "compare" or "diff") InvokeContent(existing, "refresh", plan.Input, controlled);
                if (plan.Content is not null && existing.Host == "ui")
                    InvokeContent(existing, "ui.update", new() { ["content"] = plan.Content.DeepClone(), ["data"] = plan.Input["data"]?.DeepClone(), ["preserve"] = true }, controlled);
                if (activate) ShowBlock(existing.Id, true);
                else { existing.Unread = !existing.View.IsVisible; RefreshBlockHeaders(); }
                return existing;
            }
        }
        if (_blocks.Count + recipe.Leaves.Count > 512) throw new InvalidOperationException("Too many blocks");

        // A background source may publish its own tab, but cannot cover the foreground work with a float or window.
        var background = !activate && origin is not null && owner != _page;
        var deferred = !activate && (place.Mode is "floating" or "detached" || background && catalog.Defaults.BackgroundBehavior == "badge" && place.Mode == "tab");
        var oldFocus = CurrentBlock;
        var created = new Dictionary<string, LiveBlock>();
        var fresh = place.Mode == "tab" && !deferred && picker == null && !prepared.PreserveOrder && IsLoaded;
        var birth = fresh ? PlanBirth(new TabRequest(Profile: plan.App.Profile, Label: plan.Title, Group: prepared.Group,
            Activate: activate, Scratch: plan.Process != null || prepared.Command != null, Process: plan.Process)
            { Position = request.Position, Controlled = controlled }, plan.Directory, "app", origin, plan.App.Profile, plan.App.Id)
            : new TabBirth(Tabs.Count, prepared.Group ?? (place.Mode == "split" && owner != null ? PageGroup(owner) : null),
                _layout.Pages.Count, prepared.PreserveOrder ? "workspace" : place.Mode, controlled);
        var terminalIndex = birth.Index;
        _buildingBlocks = true;
        try
        {
            foreach (var (name, leaf) in recipe.Leaves)
            {
                var item = CreateBlock(leaf, controlled, picker, plan.App.Host == "terminal" ? prepared : null,
                    birth with { Index = terminalIndex, PageIndex = _layout.Pages.Count });
                if (item.Terminal != null) terminalIndex++;
                item.ControlDenied = !plan.App.AllowControl || !leaf.App.AllowControl;
                // Never take ownership of a reused companion, even if it was
                // opened via automation originally. Grants die with this UI.
                if (controlled && !item.ControlDenied && prepared.Controller != Guid.Empty)
                {
                    if (item.Content is BrowserBlock browser) browser.AssignController(prepared.Controller);
                    if (item.Terminal is { } tab) tab.ShellCommands.Owner = prepared.Controller;
                }
                item.Picker = picker is not null;
                if (plan.App.Host == "layout") { item.Recipe = plan.App.Id; item.ReuseKey = null; }
                created.Add(name, item);
            }
            var tree = recipe.Tree.Prune(name => created[name].Id)!;
            foreach (var block in created.Values)
                if (_layout.Find(block.Id) is not null) _layout.Remove(block.Id, close: false);
            var first = Block(tree.Visible().First());
            first.ReuseKey = key;
            var sibling = request.Companion is null || place.Mode != "split" ? null : _layout.Links.FirstOrDefault(p =>
                p.Value.Source == origin && p.Value.Session == context.Session && p.Value.Follow && owner!.Root.Contains(p.Key)).Key;
            var target = sibling ?? origin;
            var page = _layout.Place(tree, place, target, activate, stack: sibling is not null);
            if (place.Mode != "split")
            {
                _layout.InsertAt(page, birth.PageIndex);
                if (!PageTerminals(page).Any()) page.Group = birth.Group;
                page.ReturnTo = origin;
                page.Hidden = deferred;
                if (plan.App.Host == "layout") page.Name = plan.Title ?? plan.App.Name;
            }
            if (request.Companion is { } link) _layout.Link(first.Id, new(origin!, link.Key, context.Session, link.Follow));
            foreach (var wire in recipe.Connections)
                _connections.Add(wire with { From = created[wire.From].Id, To = created[wire.To].Id });
            _buildingBlocks = false;
            first.Unread = !activate && (background || deferred || sibling is not null);
            if (fresh) TabEvent(page, "opened", birth.Reason, controlled);
            if (activate || _page is null) ShowBlock(first.Id, focus: true);
            else if (page == _page || page.Pinned || page.Placement.Mode == "detached" && !page.Hidden)
                RenderBlocks(oldFocus, focus: false);
            else RefreshBlockHeaders();
            foreach (var block in created.Values) QueueBlockEvent(block.Id, "opened", new(), controlled);
            return first;
        }
        catch
        {
            foreach (var b in created.Values.Reverse())
            {
                if (_layout.Find(b.Id) is null) _layout.Add(PaneTree.Leaf(b.Id));
                DiscardBlock(b.Id);
            }
            throw;
        }
        finally { _buildingBlocks = false; }
    }

    private LiveBlock CreateBlock(LaunchPlan plan, bool controlled, PickerRequest? picker = null, PreparedOpen? startup = null, TabBirth? birth = null)
    {
        var app = plan.App;
        if (app.Host == "terminal")
        {
            var scratch = plan.Process is not null || startup?.Command != null;
            var launch = app.Adapter == "yazi" && plan.Process is { } yazi ? picker?.Chooser is { } chooser
                ? yazi with { Arguments = [..yazi.Arguments ?? [], "--chooser-file", chooser] } : YaziAdapter.Wrap(yazi) : plan.Process;
            var terminal = OpenTabFor(new TabRequest(Profile: app.Profile, WorkingDirectory: plan.Directory,
                Label: plan.Title ?? (app.Id == "terminal" ? null : app.Name ?? app.Id), Activate: false,
                Process: launch, Scratch: scratch, Restore: !scratch && app.Instance?.Restore != false, History: !scratch, OnExit: app.OnExit,
                Group: startup?.Group, Prompt: startup?.Prompt, Command: startup?.Command), out var problem, birth: birth)
                ?? throw new ArgumentException(problem);
            var block = Block(terminal.Id);
            if (picker is not null) terminal.Exited += (_, _) => picker.Cancel();
            block.Plan = plan;
            block.Controlled = controlled;
            return block;
        }
        var id = Guid.NewGuid().ToString("N")[..12];
        var context = new BlockHostContext(id, plan, (name, data) => QueueBlockEvent(id, name, data, controlled))
            { IsPicker = picker is not null, Controlled = controlled };
        var content = app.Host switch
        {
            "browser" => (IBlockContent)new BrowserBlock(context, controlled && !_apps.Settings.AllowRemoteWeb, controlled, _apps.Settings.SuspendAfterSeconds),
            "files" => new FileBlock(context),
            "preview" or "diff" or "code" or "notebook" => new DocumentBlock(context, _settings.Compatibility.ReloadEnvironmentVariables),
            "log" or "tests" or "database" or "table" => new InspectionBlock(context),
            "resources" => new InspectionBlock(context, ResourceTable),
            "compare" => new CompareBlock(context),
            "pdf" or "diagram" => new WebDocument(context),
            "http" => new RequestBlock(context, controlled && !_apps.Settings.AllowRemoteWeb),
            "ui" => new PanelBlock(context),
            _ => _blockHosts[app.Host](context)
        };
        if (content.View is Window or not FrameworkElement { Parent: null })
        {
            content.Dispose();
            throw new ArgumentException("A WPF block must supply an unparented FrameworkElement");
        }
        var result = new LiveBlock(id, null, content, plan) { Controlled = controlled };
        _blocks.Add(id, result);
        return result;
    }

    private void ManageBlock(LiveBlock block, string action, JsonObject args, bool controlled = false)
    {
        var id = block.Id;
        var page = _layout.Page(id);
        var target = Field(args, "to") ?? Field(args, "source");
        if (target is not null && _layout.Pages.FirstOrDefault(p => p.Id == target) is { } toPage) target = toPage.Focused;
        if (controlled && target is not null && _blocks.TryGetValue(target, out var destination)) CheckControl(destination);
        var direction = Field(args, "direction") ?? "right";
        switch (action)
        {
            case "emit":
                var name = Required(args, "event");
                if (name.StartsWith("tab.", StringComparison.OrdinalIgnoreCase) || name.Equals("settings.changed", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("workspace.ready", StringComparison.OrdinalIgnoreCase) || name.Equals("agent.stateChanged", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Reserved workspace lifecycle event");
                if (block.Plan?.App.Events?.Contains(name) != true || name is "intent.open" or "opened" or "submit" or "closed" or "file.opened" or
                    "link.open" or "viewport.choose" or "viewport.beside" or "capture.before" or "capture.after" or "browser.ready" or "pick.result")
                    throw new ArgumentException("Event is not declared by this app");
                QueueBlockEvent(id, name, args["data"] as JsonObject ?? new(), controlled);
                return;
            case "focus": case "show": ShowBlock(id, true); return;
            case "sticky": case "roll":
                if (block.Picker) throw new ArgumentException("Finish or cancel the picker first");
                if (page.Placement.Mode != "floating") throw new ArgumentException("Float the block first");
                var set = action == "sticky" ? _stickyFloats : _rolledFloats;
                if (!set.Add(page.Id)) set.Remove(page.Id);
                break;
            case "toggle":
                if (_floatPage == page) HideBlock(block);
                else ManageBlock(block, "float", args, controlled);
                return;
            case "hide":
                if (controlled && _blocks.Count == 1) throw new ArgumentException("Cannot hide the last block through control");
                HideBlock(block); return;
            case "close":
                if (controlled && _blocks.Count == 1) throw new ArgumentException("Cannot close the last block through control");
                if (controlled && block.Terminal is { } active && (_reviewingClose || NeedsCloseReview(active)))
                    throw new ArgumentException("This terminal has work to review. Close it in OverShell.");
                CloseBlock(id); return;
            case "split": OpenContent(new(App: Field(args, "app") ?? "terminal", Source: id,
                Presentation: new("split", direction, Field(args, "size") ?? "50%"), Activate: args["activate"]?.GetValue<bool>()), controlled); return;
            case "resize": page.Resize(id, Placement.Fraction(Required(args, "size"))); break;
            case "balance": page.Balance(); break;
            case "neighbor": case "swap":
                if (page.Root.Neighbor(id, direction) is not { } adjacent) throw new ArgumentException("No pane in that direction");
                if (controlled) CheckControl(Block(adjacent));
                if (action == "neighbor") { ShowBlock(adjacent, true); return; }
                page.Swap(id, adjacent); break;
            case "next": case "previous":
                var ids = page.Root.Visible().ToList();
                var next = ids[(ids.IndexOf(id) + (action == "next" ? 1 : -1) + ids.Count) % ids.Count];
                if (controlled) CheckControl(Block(next));
                ShowBlock(next, true); return;
            case "maximize": page.Zoomed = !page.Zoomed; page.Focus(id); break;
            case "return":
                var home = _layout.Links.GetValueOrDefault(id)?.Source ?? page.ReturnTo ?? throw new ArgumentException("No source block");
                if (controlled) CheckControl(Block(home));
                ShowBlock(home, true); return;
            case "link":
                var link = new BlockLink(target ?? throw new ArgumentException("Choose a source"), Field(args, "key") ?? id,
                    Block(target).Terminal?.SessionId, true);
                _layout.Link(id, link);
                block.ReuseKey = link.InstanceKey();
                break;
            case "unlink": _layout.Unlink(id); if (block.ReuseKey?.StartsWith("link:") == true) block.ReuseKey = null; break;
            case "pin": case "unpin": case "promote": case "float": case "detach": case "move": case "stack": case "follow":
                if (action is "move" or "stack" && target is null) throw new ArgumentException("Choose a destination block or tab");
                if (action == "unpin" && !page.Pinned) throw new ArgumentException("This block is not pinned");
                if (block.Terminal is { Detached: true } detached) Attach(detached);
                if (block.Terminal is { Floating: true } floating) ReleaseFloat(floating, false);
                if (action == "follow") target = _layout.Links.GetValueOrDefault(id)?.Source ?? throw new ArgumentException("No source block");
                if (action == "unpin") target = _page?.Focused;
                if (target is not null && action is "follow" or "move" or "stack" or "unpin")
                {
                    if (controlled) CheckControl(Block(target));
                    if (Block(target).Terminal is { Detached: true } or { Floating: true }) throw new ArgumentException("Attach the destination terminal first");
                }
                var mode = action switch { "float" => "floating", "detach" => "detached", "move" or "stack" or "follow" or "unpin" when target != null => "split", _ => "tab" };
                if (mode != "split" && page == _page && page.Root.Stack?.Length == 1 && mode != "tab" && !OtherMainPage(page))
                    throw new ArgumentException("Open another tab before detaching the last block");
                if (action == "pin" && page == _page && page.Root.Stack?.Length == 1 && !OtherMainPage(page)) throw new ArgumentException("Open another tab before pinning");
                var sibling = action != "follow" ? null : _layout.Links.FirstOrDefault(l => l.Key != id && l.Value.Source == target &&
                    l.Value.Session == _layout.Links[id].Session && _layout.Page(target!).Root.Contains(l.Key)).Key;
                var moved = _layout.Move(id, new(mode, direction, Field(args, "size") ?? "45%"), sibling ?? target, stack: sibling is not null || action == "stack");
                if (action == "follow") _layout.Link(id, _layout.Links[id] with { Follow = true });
                if (action == "pin")
                {
                    foreach (var previous in _layout.Pages.Where(p => p.Pinned)) previous.Pinned = false;
                    moved.Pinned = true;
                }
                if (action == "promote") { _layout.Unlink(id); block.ReuseKey = null; }
                if (page != moved && mode != "split") moved.ReturnTo = page.Focused;
                ShowBlock(id, true); return;
            default: InvokeContent(block, action, args, controlled); return;
        }
        RenderBlocks(CurrentBlock, focus: false);
    }

    private bool OtherMainPage(BlockPage page) => _layout.Pages.Any(p => p != page && p.IsTab && Block(p.Focused).Terminal?.Detached != true);

    private void InvokeContent(LiveBlock block, string action, JsonObject args, bool controlled)
    {
        EnsureBlockAccess(controlled);
        if (action == "navigate" && !WebPolicy.Allowed(Required(args, "url"), controlled && !_apps.Settings.AllowRemoteWeb))
            throw new ArgumentException("URL is not permitted");
        if (controlled)
        {
            CheckControl(block);
            if (action is "preview.open" or "refresh")
                foreach (var field in new[] { "path", "before", "after" })
                    if (Field(args, field) is { } file) AppCatalog.CheckLocal(Path.GetFullPath(file, block.Directory));
            if (block.Content is BrowserBlock browser && action is "navigate" or "html.update" or "back" or "forward" or "refresh")
                browser.RequireControlledNavigation(!_apps.Settings.AllowRemoteWeb);
        }
        if (block.Content?.Invoke(action, args) != true) throw new ArgumentException($"{block.Title} does not support {action}");
        if (action == "ui.update") { block.Result = null; block.Controlled |= controlled; }
        if (controlled && action == "refresh" && args["path"] != null) block.Controlled = true;
        if (block.Plan is { } plan && action is "navigate" or "preview.open" or "html.update")
        {
            var key = action switch { "navigate" => "url", "html.update" => "html", _ => "path" };
            if (key == "url") plan.Input.Remove("html");
            if (key == "html") plan.Input.Remove("url");
            plan.Input[key] = args[key]?.DeepClone();
            block.Controlled |= controlled;
            _liveDirty = true;
        }
    }

    private void HideBlock(LiveBlock block, bool whole = false)
    {
        if (block.Plan?.App.Instance?.KeepAlive == false || _layout.Links.ContainsKey(block.Id) && !_apps.Defaults.PreserveState)
        { CloseBlock(block.Id); return; }
        var page = _layout.Page(block.Id);
        if (_pickRequests.TryGetValue(block.Id, out var pick)) { pick.Cancel(); return; }
        if (page.IsTab && !OtherMainPage(page) && (whole || page.Root.Stack?.Length == 1))
            throw new ArgumentException("Keep at least one visible tab");
        if (!whole && page.Root.Stack?.Length != 1)
        {
            var old = page;
            page = _layout.Move(block.Id, new());
            page.Placement = block.Plan?.Placement is { Mode: "split" } previous ? previous : new("split");
            page.ReturnTo = old.Focused;
        }
        page.Hidden = true;
        page.Pinned = false;
        RenderBlocks(page.Root.Contains(_focusedBlock ?? "") ? page.ReturnTo : _focusedBlock);
    }

    private void DiscardBlock(string id)
    {
        var wasBuilding = _buildingBlocks;
        _buildingBlocks = true;
        try
        {
            if (_blocks.GetValueOrDefault(id)?.Terminal is { } tab) tab.SetLifetime(tab.Lifetime with { History = false });
            CloseBlock(id, reviewed: true);
        }
        finally { _buildingBlocks = wasBuilding; }
    }

    private void CloseBlock(string id, bool reviewed = false)
    {
        if (!_blocks.TryGetValue(id, out var block)) return;
        if (block.Terminal is { } tab)
        {
            if (reviewed) CloseTab(tab, transferred: false);
            else CloseTab(tab);
            return;
        }
        if (_layout.Find(id) is { Root.Stack.Length: 1 } closingPage) TabEvent(closingPage, "closed", "close");
        if (!_pickRequests.ContainsKey(id)) RememberContent(block);
        if (block.View.Parent is Panel panel) panel.Children.Remove(block.View);
        ForgetBlock(id);
        block.Content?.Dispose();
        if (!_buildingBlocks) RenderBlocks(_focusedBlock);
    }

    private void ForgetBlock(string id)
    {
        if (!_blocks.Remove(id, out var removed)) return;
        _blockRecency.Remove(id);
        _serverUrls.Remove(id); _serverVersions.Remove(id); _autoPreview.Remove(id);
        _pickRequests.GetValueOrDefault(id)?.Cancel();
        foreach (var pending in _pickRequests.Values.Where(p => p.Source == id)) pending.Cancel();
        foreach (var key in _baselines.Keys.Where(k => k.Item1 == id).ToList()) _baselines.Remove(key);
        _feedbackHistory.RemoveAll(n => n.Source == id);
        foreach (var child in _layout.Links.Where(l => l.Value.Source == id))
            if (_blocks.TryGetValue(child.Key, out var companion)) companion.ReuseKey = null;
        if (_layout.Find(id) is { } home) _floatBounds.Remove(home.Id);
        _connections.RemoveAll(w => w.From == id || w.To == id);
        var page = _layout.Page(id);
        var remaining = _layout.Remove(id);
        if (_focusedBlock == id) _focusedBlock = remaining?.Focused ?? page.ReturnTo;
        if (page == _page && remaining is null) _page = null;
        if (BlockEventRaised is not null && !_buildingBlocks) Dispatcher.BeginInvoke(() => RaiseBlockEvent(new(id, "closed", new() { ["app"] = removed.AppId })));
        if (!_buildingBlocks) RefreshBlockHeaders();
    }
}
