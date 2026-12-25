using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;
using OverShell.Core.Modes;

namespace OverShell.App;

public partial class MainWindow
{
    private ModeCatalog? _modes;
    private IKeyBindingLayer? _modeKeys;
    private IKeyBindingLayer? _appKeys;
    private void ApplyAppKeys() => _appKeys?.Replace((_apps.Settings.Shortcuts ?? []).Select(p => new Keybinding(p.Value, p.Key)));
    private int _modeGeneration, _pendingModes, _batchDepth;
    private readonly HashSet<(string Source, string Name)> _pendingEvents = [];
    private readonly Dictionary<(string Source, string Name), (BlockEvent Event, EventPath? Path)> _lastEvent = [];
    private readonly Dictionary<string, string> _serverUrls = [];
    private readonly CancellationTokenSource _workspaceLifetime = new();
    internal string? ModeProblem { get; private set; }
    private Task _modeLoad = Task.CompletedTask;
    internal Task ModeLoad => _modeLoad;

    private void InitializeModes(WorkspacePackages packages)
    {
        _modeKeys = _shell.Keys.CreateDefaultLayer("workspace.modes");
        _appKeys = _shell.Keys.CreateDefaultLayer("workspace.apps");
        ApplyAppKeys();
        _commands.Register("modes.choose", "Run a mode…", "Modes", ChooseMode);
        _commands.Register("modes.toggle", "Hide or restore mode companions", "Modes", invocation =>
        {
            if (CommandBlock(invocation) is { } id)
                NotifyBlockResult(PresentMode(id, invocation.Arguments["id"]?.ToString(), "toggle", false));
            return true;
        });
        _commands.Register("modes.reload", "Reload Lua and JSON modes", "Modes", () => { _modeLoad = ReloadModes(); });
        _commands.Register("modes.folder", "Open modes folder", "Modes", () =>
        {
            Directory.CreateDirectory(AppPaths.ModesDir);
            OpenFolder(AppPaths.ModesDir);
        });
        BlockEventRaised += OnModeEvent;
        _shell.TabStateChanged += (tab, change) =>
        {
            if (tab.IsAgent && _modes?.Listens("agent.stateChanged") == true)
                QueueBlockEvent(tab.Id, "agent.stateChanged", new() { ["from"] = change.From.ToString(), ["to"] = change.To.ToString(), ["at"] = change.At.ToString("o") });
            if (tab.IsAgent && change.To == Core.Agents.AgentState.Done) QueueBlockEvent(tab.Id, "agent.completed", new());
        };
        _shell.SettingsChanged += () =>
        {
            if (CurrentBlock is { } id && _modes?.Listens("settings.changed") == true) QueueBlockEvent(id, "settings.changed", new());
        };
        Loaded += (_, _) => NotifyWorkspaceReady();
        try { InstallModes(packages.Modes); }
        catch (ArgumentException error) { ModeProblem = error.Message; }
        if ((ModeProblem ?? packages.Problem) is { } problem)
        {
            ModeProblem = problem;
            _trace.Write("modes: " + problem);
            Loaded += (_, _) => ShowStatusMessage("Modes · " + problem);
        }
    }

    private async void ChooseMode()
    {
        var source = CurrentBlock;
        if (source is null || _modes is null) return;
        var modes = _modes.Commands.Where(c => c.Mode).Select(c => new PickItem(c.Title, c.Description, HintFor(c.Id), Tag: c)).ToList();
        if ((await _shell.Ui.PickAsync("◇", "Choose a mode", modes))?.Tag is ModeCommand command && _blocks.ContainsKey(source))
            RunModeCommand(command, source, new());
    }

    private async void RunModeCommand(ModeCommand command, string source, JsonObject input, bool configure = false)
    {
        try
        {
            if (!_blocks.TryGetValue(source, out var block)) return;
            var session = block.Terminal?.SessionId;
            var catalog = _modes;
            if (command.Inputs is { Count: > 0 } schema && (configure || schema.Any(p => p.Value.Required && p.Value.Default == null && input[p.Key] == null)))
            {
                var link = _layout.Links.GetValueOrDefault(source);
                var owner = link == null ? null : Block(link.Source);
                var ownerSession = owner?.Terminal?.SessionId;
                var editor = new Chrome.ModeInputs(CommandOwner(), command.Title, schema, input, block.Directory);
                if (editor.ShowDialog() != true) return;
                if (catalog != _modes || _blocks.GetValueOrDefault(source) != block || block.Terminal?.SessionId != session ||
                    link != _layout.Links.GetValueOrDefault(source) || owner?.Terminal?.SessionId != ownerSession)
                    throw new InvalidOperationException("The mode or source changed while editing. Open it again.");
                input = editor.Result;
            }
            await DispatchMode(command.Id, source, input, false);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (!_closingBlocks) ShowStatusMessage(e.Message); }
    }

    private void InstallModes(ModeCatalog next)
    {
        var collision = next.Commands.FirstOrDefault(c => _commands.Find(c.Id) is not null && _modes?.Contains(c.Id) != true);
        if (collision is not null) throw new ArgumentException($"Command {collision.Id} already exists");
        foreach (var c in _modes?.Commands ?? []) _commands.Remove(c.Id);
        _modes = next;
        foreach (var c in next.Commands)
            _commands.Register(c.Id, (c.Mode ? "Mode: " : "") + c.Title, "Modes", invocation =>
            {
                if ((invocation.Arguments["source"]?.ToString() ?? CommandBlock(invocation)) is { } source)
                    RunModeCommand(c, source, invocation.Arguments["input"] as JsonObject ?? invocation.Arguments);
                return true;
            }, description: c.Description);
        _modeKeys!.Replace(next.Keys);
    }

    private async Task ReloadModes(bool fromWatcher = false)
    {
        var generation = ++_modeGeneration;
        try
        {
            var root = AppPaths.ConfigRoot;
            var packages = await Task.Run(() => WorkspacePackages.Read(root));
            if (_closingBlocks || generation != _modeGeneration) return;
            if (packages.Problem is { } problem) throw new ArgumentException(problem);
            // Duplicate filesystem notifications must not reset module state
            // or invalidate a picker. An explicit reload always starts fresh.
            if (!fromWatcher || _modes?.SameModules(packages.Modes) != true) InstallModes(packages.Modes);
            InstallBlockCatalog(packages.Apps);
            UpdatePlugins(packages.Modes.Plugins);
            ModeProblem = null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_closingBlocks || generation != _modeGeneration) return;
            ModeProblem = ModeCatalog.Message(ex);
            _trace.Write("mode reload: " + ModeProblem);
            ShowStatusMessage("Modes · " + ModeProblem);
        }
    }

    private async void OnModeEvent(BlockEvent change)
    {
        if (change.Name == "closed") { _serverUrls.Remove(change.Id); return; }
        if (_modes?.Listens(change.Name) != true || _closingBlocks || _eventPath.Value?.Parent?.Contains(change.Name) == true) return;
        var key = (change.Id, change.Name);
        if (!_pendingEvents.Add(key)) { _lastEvent[key] = (change, _eventPath.Value); return; }
        try
        {
            for (var i = 0; i < 8; i++)
            {
                if (!_blocks.TryGetValue(change.Id, out var block)) break;
                await DispatchMode("event:" + change.Name, change.Id, change.Data, block.Controlled || _eventPath.Value?.Controlled == true, isEvent: true);
                if (!_lastEvent.Remove(key, out var next)) break;
                (change, _eventPath.Value) = next;
            }
        }
        finally { _lastEvent.Remove(key); _pendingEvents.Remove(key); }
    }

    // Only linked views created by the mode take part. A pre-existing browser,
    // a pinned pane and a manually dismissed tool retain their own presentation.
    private JsonObject PresentMode(string origin, string? id, string action, bool controlled)
    {
        try
        {
            EnsureBlockAccess(controlled);
            var caller = Block(origin);
            var from = _layout.Links.GetValueOrDefault(origin);
            var source = Block(from?.Source ?? origin);
            if (controlled) { CheckControl(caller); CheckControl(source); }
            var session = source.Terminal?.SessionId;
            if (from?.Session != null && from.Session != session) throw new ArgumentException("The companion belongs to a different conversation");
            var page = _layout.Page(source.Id);
            var members = _layout.Links.Where(p => p.Value.Source == source.Id && p.Value.Session == session && p.Value.Follow &&
                p.Value.Mode != null && (p.Value.Parking == CompanionParking.Mode || page.Root.Contains(p.Key))).ToArray();
            id ??= from?.Mode ?? members.LastOrDefault().Value?.Mode;
            if (id == null || action is not ("hide" or "show" or "toggle")) throw new ArgumentException("Run a mode with companion panes first");
            if (controlled && _modes?.Commands.Any(c => c.Id.Equals("mode." + id, StringComparison.OrdinalIgnoreCase) && c.AllowControl) != true)
                throw new ArgumentException("Mode control is unavailable");
            var group = members.Where(p => id.Equals(p.Value.Mode, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (group.Length == 0) throw new ArgumentException($"No linked panes for {id} in this conversation");
            if (controlled) foreach (var member in group) CheckControl(Block(member.Key));
            var hide = action == "hide" || action == "toggle" && group.Any(p => p.Value.Parking != CompanionParking.Mode);
            if (!hide && !page.IsTab) throw new ArgumentException("Return the source to a tab before restoring the mode");
            if (!hide && source.Terminal is { Floating: true } or { Detached: true }) throw new ArgumentException("Attach the source terminal first");
            if (!hide && page.Root.Depth() >= 24) throw new ArgumentException("Use another tab for layouts deeper than 24 levels");
            var focus = CurrentBlock;
            var returnFocus = hide && group.Any(p => p.Key == focus);
            var changed = false;
            foreach (var (key, link) in group)
            {
                if (hide && link.Parking != CompanionParking.Mode)
                {
                    var parked = _layout.Move(key, new());
                    parked.ReturnTo = source.Id;
                    parked.Hidden = true;
                    parked.Placement = Block(key).Plan?.Placement is { Mode: "split" } split ? split : new("split", Size: _apps.Defaults.Width);
                    _layout.Link(key, link with { Parking = CompanionParking.Mode });
                    changed = true;
                }
                else if (!hide && link.Parking == CompanionParking.Mode)
                {
                    var anchor = _layout.Links.FirstOrDefault(l => l.Value.Source == source.Id && l.Value.Session == session && l.Value.Follow && page.Root.Contains(l.Key)).Key;
                    var placement = _layout.Page(key).Placement;
                    _layout.Move(key, placement, anchor ?? source.Id, focus: false, stack: anchor != null);
                    _layout.Link(key, link with { Parking = CompanionParking.None });
                    changed = true;
                }
            }
            if (changed)
            {
                if (!hide && !controlled && page == _page && focus == source.Id)
                {
                    var last = _blockRecency.FirstOrDefault(key => group.Any(p => p.Key == key)) ?? group[0].Key;
                    var focused = page.Focused;
                    page.Focus(last);
                    if (page.Root.Visible().Contains(focused)) page.Focus(focused);
                }
                if (page == _page || page.Pinned || page.Placement.Mode == "detached") RenderBlocks(returnFocus ? source.Id : focus, returnFocus);
                else RefreshBlockHeaders();
                QueueBlockEvent(source.Id, hide ? "mode.hidden" : "mode.shown", new() { ["id"] = id }, controlled);
            }
            return new() { ["command"] = "mode." + id, ["source"] = source.Id, ["hidden"] = hide, ["blocks"] = Node(group.Select(p => p.Key)) };
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return new() { ["error"] = e.Message }; }
    }

    private async Task<JsonObject> DispatchMode(string command, string origin, JsonObject input, bool controlled, bool isEvent = false,
        CancellationToken cancellation = default, string? cwd = null, Guid controller = default)
    {
        if (_pendingModes >= 64) return new() { ["error"] = "Mode queue limit reached" };
        _pendingModes++;
        try
        {
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _workspaceLifetime.Token);
            EnsureBlockAccess(controlled);
            var source = Block(origin);
            var link = _layout.Links.GetValueOrDefault(origin);
            var session = source.Terminal?.SessionId;
            if (controlled) CheckControl(source);
            var directory = Path.GetFullPath(cwd ?? ".", source.Directory);
            if (controlled) AppCatalog.CheckLocal(directory);
            var page = _layout.Page(origin);
            var foreground = !controlled && !isEvent && CurrentBlock == origin;
            var owner = link == null ? null : Block(link.Source);
            var ownerSession = owner?.Terminal?.SessionId;
            if (link?.Session != null && link.Session != ownerSession) throw new ArgumentException("The companion belongs to a different conversation");
            await _modeLoad.WaitAsync(lifetime.Token);
            var catalog = _modes ?? throw new ArgumentException(ModeProblem ?? "Modes unavailable");
            CheckSource();
            if (page != _layout.Find(origin) || isEvent && input["tab"] is JsonObject eventTab &&
                command.StartsWith("event:tab.", StringComparison.OrdinalIgnoreCase) && Field(eventTab, "id") != page.Id)
                throw new InvalidOperationException("The originating page changed");
            var current = CurrentBlock;
            var visibleOwner = owner != null && !owner.Picker && (!controlled || Controllable(owner));
            var context = new JsonObject
            {
                ["id"] = origin, ["title"] = source.Title, ["app"] = source.AppId, ["cwd"] = directory,
                ["workspace"] = _live.Name, ["session"] = session, ["summary"] = source.Terminal?.Summary,
                ["url"] = _serverUrls.GetValueOrDefault(origin), ["source"] = visibleOwner ? link?.Source : null, ["key"] = link?.Key,
                ["owner"] = !visibleOwner || owner == null ? null : new JsonObject
                {
                    ["id"] = owner.Id, ["title"] = owner.Title, ["cwd"] = owner.Directory, ["session"] = ownerSession,
                    ["url"] = _serverUrls.GetValueOrDefault(owner.Id), ["summary"] = owner.Terminal?.Summary, ["app"] = owner.AppId
                },
                ["tab"] = page.Id, ["host"] = source.Host, ["focused"] = current == origin,
                ["event"] = isEvent ? command[6..] : null, ["mode"] = link?.Mode,
                ["input"] = input.DeepClone(), ["data"] = input.DeepClone(), ["controlled"] = controlled,
                ["companions"] = Node(_layout.Links.Where(kv => kv.Value.Source == origin && kv.Value.Session == session && !Block(kv.Key).Picker && (!controlled || Controllable(Block(kv.Key))))
                    .ToDictionary(kv => kv.Value.Key, kv => kv.Key))
            };
            var queries = LuaQueries(context, current, directory, controlled, lifetime.Token);
            var actions = await catalog.InvokeAsync(command, context, lifetime.Token, queries);
            void CheckSource()
            {
                lifetime.Token.ThrowIfCancellationRequested();
                EnsureBlockAccess(controlled);
                if (controlled) CheckControl(source);
                if (catalog != _modes) throw new InvalidOperationException("The Lua module was reloaded; try again");
                if (_blocks.GetValueOrDefault(origin) != source) throw new InvalidOperationException("The source block has closed");
                if (session != source.Terminal?.SessionId || link != _layout.Links.GetValueOrDefault(origin) || owner?.Terminal?.SessionId != ownerSession)
                    throw new InvalidOperationException("The conversation or companion changed; try again");
            }
            CheckSource();
            if (_layout.Find(origin) != page) throw new InvalidOperationException("The originating pane moved; try again");
            var opened = new JsonArray();
            var passive = !foreground || current != origin || CurrentBlock != origin;
            void CheckForeground()
            {
                CheckSource();
                if (CurrentBlock != origin) throw new InvalidOperationException("Focus changed; try again");
            }
            var plans = new Queue<PreparedOpen>();
            var tabActions = new Queue<Action<JsonArray>>();
            var localActions = new Queue<Func<Task>>();
            var keys = new Dictionary<string, string>();
            var apps = actions.Any(a => a.Operation is "open" or "toggle" or "smart") ? CatalogFor(directory) : _apps;
            foreach (var (op, args) in actions)
            {
                if (TabOperation(op)) tabActions.Enqueue(PrepareTabAction(op, args, origin, directory, controlled, passive, context["tabs"]!.AsArray()));
                else if (LocalOperation(op)) localActions.Enqueue(PrepareLocalAction(op, args, passive, CheckForeground));
                else if (op is "open" or "toggle" or "smart")
                {
                    if (op == "toggle" && passive) throw new ArgumentException("A background mode cannot toggle an app");
                    // A background event's "self" is its captured source. Resolving
                    // it in PrepareOpen would use whoever has the keyboard now.
                    if (Field(args, "source") is null or "self") args["source"] = origin;
                    args["cwd"] ??= directory;
                    if (passive) args["activate"] = false;
                    var actionDir = Field(args, "cwd");
                    var actionApps = actionDir == directory ? apps : CatalogFor(Path.GetFullPath(actionDir ?? ".", directory));
                    var request = op == "smart" ? ResolveSmart(args, controlled, actionApps) : args.Deserialize<OpenBlock>(Jsonc.SerializerOptions)!;
                    var planned = PrepareOpen(request, controlled, op == "toggle", actionApps);
                    if (planned.Key is { } key && !keys.TryAdd(key, planned.Plan.App.Id) && keys[key] != planned.Plan.App.Id)
                        throw new ArgumentException("Two apps cannot share a companion key");
                    plans.Enqueue(planned with { Controller = controller });
                }
                else if (op == "manage")
                {
                    if (Field(args, "block") is null or "self") args["block"] = origin;
                    var target = Block(Required(args, "block"));
                    if (controlled) CheckControl(target);
                    var action = Required(args, "action");
                    if (action == "close" && actions.Count > 1) throw new ArgumentException("Close must be a standalone mode action");
                    if (passive && action is "focus" or "show" or "return" or "neighbor" or "next" or "previous" or "float" or "detach" or "toggle" or "move" or "stack" or "follow" or "promote" or "pin" or "unpin" or "hide" or "close" or "maximize" or "roll")
                        throw new ArgumentException("A background mode cannot move keyboard focus");
                    if (passive && action == "split") args["activate"] = false;
                }
                else if (op == "presentation" && passive) throw new ArgumentException("A background mode cannot change companion visibility");
            }
            var mode = command.StartsWith("mode.", StringComparison.OrdinalIgnoreCase) ? command[5..] : null;
            ApplyBlockBatch(initial =>
            {
                if (!passive && mode != null && _layout.Links.Values.Any(p => p.Parking == CompanionParking.Mode &&
                    string.Equals(p.Mode, mode, StringComparison.OrdinalIgnoreCase) && p.Source == (link?.Source ?? origin) &&
                    p.Session == (link == null ? session : ownerSession)))
                {
                    var shown = PresentMode(origin, mode, "show", false);
                    if (shown["error"] != null) throw new ArgumentException(shown["error"]!.ToString());
                }
                foreach (var (op, args) in actions)
                {
                    if (TabOperation(op)) { tabActions.Dequeue()(opened); continue; }
                    switch (op)
                    {
                        case "open": case "toggle": case "smart":
                            var app = OpenPrepared(plans.Dequeue());
                            if (mode != null && !initial.Contains(app.Id) && _layout.Links.TryGetValue(app.Id, out var created))
                                _layout.Link(app.Id, created with { Mode = mode });
                            opened.Add(app.Id);
                            break;
                        case "manage":
                            var result = BlockRequest("manage", args, controlled);
                            if (result["error"] is { } error) throw new ArgumentException(error.ToString());
                            break;
                    }
                }
            }, track: !passive);
            foreach (var (op, args) in actions.Where(a => !TabOperation(a.Operation) && a.Operation is not ("open" or "toggle" or "smart" or "manage")))
            {
                CheckSource();
                if (LocalOperation(op)) { await localActions.Dequeue()(); continue; }
                switch (op)
                {
                    case "diagnostic": _trace.Write($"{command}: {args["text"]}"); break;
                    case "notify": ShowStatusMessage(Required(args, "text")); break;
                    case "feedback" when link is not null && CurrentBlock == origin:
                        if (args["history"]?.GetValue<bool>() == true) FeedbackHistory();
                        else Feedback(origin, Field(args, "text"));
                        break;
                    case "feedback": throw new ArgumentException("Focus the linked companion before requesting feedback");
                    case "presentation":
                        var shown = PresentMode(origin, Required(args, "id"), Required(args, "action"), controlled);
                        if (shown["error"] != null) throw new ArgumentException(shown["error"]!.ToString());
                        break;
                    case "pick":
                        args["source"] = origin;
                        args["cwd"] ??= directory;
                        var picked = await PickResult(args, controlled, lifetime.Token);
                        CheckSource();
                        picked["key"] = Field(args, "key");
                        QueueBlockEvent(origin, "pick.result", picked, controlled);
                        break;
                    default:
                        args["source"] = origin;
                        args["cwd"] ??= directory;
                        if (passive) args["activate"] = false;
                        var result = BlockRequest(op, args, controlled);
                        if (result["error"] is { } error) throw new ArgumentException(error.ToString());
                        if (result["id"] is { } id) opened.Add(id.ToString());
                        if (result["blocks"] is JsonArray ids) foreach (var entry in ids) opened.Add(entry?.ToString());
                        break;
                }
            }
            return new() { ["command"] = command, ["source"] = origin, ["blocks"] = opened };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            var error = ModeCatalog.Message(e);
            if (!_closingBlocks) { _trace.Write($"{command}: {error}"); if (!controlled) ShowStatusMessage($"{command} · {error}"); }
            return new() { ["error"] = error };
        }
        finally { _pendingModes--; }
    }

    async Task<JsonObject> IBlocks.ExecuteAsync(string operation, JsonObject args, bool controlled, CancellationToken cancellation)
    {
        Dispatcher.VerifyAccess();
        if (cancellation.IsCancellationRequested) return new() { ["cancelled"] = true };
        if (operation == "browser")
        {
            try
            {
                EnsureBlockAccess(true);
                var block = Block(Required(args, "block"));
                CheckControl(block);
                if (!controlled || !block.Controlled || block.Content is not Blocks.BrowserBlock browser)
                    throw new ArgumentException("Use a preview opened by this client");
                var reply = await browser.AutomateAsync(Core.Integrations.ShellControl.Controller(args), args, cancellation);
                EnsureBlockAccess(true);
                CheckControl(block);
                return reply;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return new() { ["error"] = e.Message }; }
        }
        if (operation == "pick") return await PickResult(args, controlled, cancellation);
        if (operation is "mode" or "modes")
        {
            if (controlled && !BlockControlEnabled) return new() { ["error"] = "Block control is disabled" };
            if (operation == "modes")
            {
                await _modeLoad;
                if (controlled && !BlockControlEnabled) return new() { ["error"] = "Block control is disabled" };
                return new() { ["modes"] = Node(_modes?.Commands.Where(c => c.Mode && (!controlled || c.AllowControl))
                    .Select(c => new { Id = c.Id[5..], Command = c.Id, c.Title, c.Description, Keys = HintFor(c.Id), c.Inputs })) };
            }
            var origin = args["source"]?.ToString() ?? CurrentBlock;
            if (origin == "self") origin = CurrentBlock;
            if (origin is null) return new() { ["error"] = "Choose a source block" };
            if (args["action"]?.ToString() is { } action and not "open") return PresentMode(origin, args["id"]?.ToString(), action, controlled);
            if (args["input"] is not (null or JsonObject)) return new() { ["error"] = "Mode input must be an object" };
            return await DispatchMode("mode." + args["id"], origin, args["input"] as JsonObject ?? new(), controlled,
                cancellation: cancellation, cwd: args["cwd"]?.ToString(), controller: Core.Integrations.ShellControl.Controller(args));
        }
        return BlockRequest(operation, args, controlled);
    }
}
