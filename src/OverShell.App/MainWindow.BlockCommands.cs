using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Commands;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    private readonly List<string> _appCommandIds = [];
    private bool _invalidBlockPolicy;
    private bool BlockControlEnabled => !_invalidBlockPolicy && _apps.Settings.AllowControl && _settings.Endpoint.Control;

    private void UpdateBlockPolicy(AppCatalog catalog)
    {
        _invalidBlockPolicy = catalog.Problems.Count > 0 && (!catalog.Settings.AllowControl || catalog.Problems.Any(p => p.StartsWith("settings.jsonc:", StringComparison.OrdinalIgnoreCase)));
        if (_invalidBlockPolicy || !catalog.Settings.AllowControl)
            foreach (var pending in _pickRequests.Values.Where(p => p.Controlled)) pending.Cancel();
    }
    private void InitializeBlocks(AppCatalog initial)
    {
        InitializePaneActions();
        RegisterAppManager();
        _commands.Register("feedback.history", "Feedback history for this conversation…", "Companions", FeedbackHistory);
        InstallBlockCatalog(initial);
        _commands.Register("app.choose", "Open an app…", "Apps", () => ChooseApp(CurrentBlock));
        _commands.Register("intent.choose", "Open with…", "Apps", () => ChooseProvider(false));
        _commands.Register("intent.default", "Choose default app for an intent…", "Apps", () => ChooseProvider(true));
        _commands.Register("block.choose", "Switch block…", "Blocks", () => PickBlock("focus"), description: "Including hidden apps and companions");
        _commands.Register("block.beside", "Open app beside…", "Blocks", () => ChooseApp(CurrentBlock, split: true));
        _commands.Register("companion.choose", "Open a companion…", "Blocks", () => ChooseApp(CurrentBlock, companion: true));
        _commands.Register("companion.switch", "Switch companion…", "Blocks", () => PickBlock("companion"));
        _commands.Register("companion.link", "Link to a source block…", "Blocks", () => PickBlock("link"));
        _commands.Register("block.move", "Move beside another block…", "Blocks", () => PickBlock("move"));
        _commands.Register("block.rename", "Rename block…", "Blocks", () => { if (CurrentBlock is { } id) RenameBlock(id); });
        foreach (var (action, title) in new (string, string)[]
        {
            ("maximize", "Maximize / restore pane"), ("hide", "Hide block"), ("float", "Float block"),
            ("detach", "Detach block"), ("promote", "Make independent tab"), ("close", "Close block"),
            ("next", "Focus next pane"), ("previous", "Focus previous pane"), ("pin", "Pin beside every tab"),
            ("unpin", "Unpin block"), ("return", "Return to source"), ("unlink", "Unlink companion"),
            ("follow", "Follow source"), ("feedback", "Send feedback to source…"), ("refresh", "Refresh content")
        }) _commands.Register("block." + action, title, "Blocks", invocation =>
        {
            if (CommandBlock(invocation) is { } id) RunBlock(id, action);
            return true;
        }, () => CurrentBlock is not null);
        foreach (var direction in new[] { "right", "below", "left", "above" })
            _commands.Register("block.split." + direction, "Split " + direction, "Blocks", invocation =>
            {
                var args = invocation.Arguments;
                args["direction"] = direction;
                args["block"] = CommandBlock(invocation);
                args["action"] = "split";
                NotifyBlockResult(BlockRequest("manage", args));
                return true;
            });
        foreach (var operation in new[] { "open", "toggle", "manage" })
            _commands.Register("block." + operation, "Block: " + operation + " with arguments", "Blocks", invocation =>
            {
                var args = invocation.Arguments;
                if (args.Count == 0) { ChooseApp(CurrentBlock); return true; }
                if (operation == "manage" && args.Remove("operation", out var action)) args["action"] = action;
                args["source"] ??= CommandBlock(invocation);
                NotifyBlockResult(BlockRequest(operation, args));
                return true;
            });
    }

    private string? CommandBlock(CommandInvocation invocation) => invocation.Arguments.ContainsKey("target") && _commandTarget != null ?
        _commandTarget.Id : invocation.Context.BlockId ?? invocation.Context.TabId ?? CurrentBlock;

    private void ReloadBlockCatalog()
    {
        var next = AppCatalog.Load(AppPaths.ConfigRoot, _modes);
        if (next.Problems.Count > 0)
        {
            UpdateBlockPolicy(next);
            foreach (var error in next.Problems) _trace.Write("apps: " + error);
            if (IsLoaded) ShowStatusMessage(next.Problems[0]);
            return;
        }
        InstallBlockCatalog(next);
    }

    private void InstallBlockCatalog(AppCatalog next)
    {
        _apps = next;
        UpdateBlockPolicy(next);
        if (_appKeys is not null) ApplyAppKeys();
        _apps.HasHost = _blockHosts.ContainsKey;
        var tools = new Lazy<string>(AgentPath);
        _apps.ResolveTool = name => Terminal.ConPty.UserEnvironment.FindTool(name, tools.Value);
        foreach (var id in _appCommandIds) _commands.Remove(id);
        _appCommandIds.Clear();
        void Add(string id, string title, string? app, string? intent, bool toggle = false, bool fresh = false)
        {
            if (_commands.Find(id) is not null) return;
            _commands.Register(id, title, "Apps", invocation =>
            {
                var args = invocation.Arguments;
                if (app is not null) args["app"] = app;
                if (intent is not null) args["intent"] = intent;
                if (fresh) args["new"] = true;
                args["source"] ??= CommandBlock(invocation);
                OpenFromCommand(args, toggle);
                return true;
            });
            _appCommandIds.Add(id);
        }
        foreach (var app in _apps.Apps)
        {
            var name = app.Name ?? app.Id;
            Add("app.open." + app.Id, "Open: " + name, app.Id, null);
            Add("app.toggle." + app.Id, "Toggle: " + name, app.Id, null, toggle: true);
            Add("app.new." + app.Id, "New instance: " + name, app.Id, null, fresh: true);
        }
        foreach (var intent in _apps.Intents) Add("intent.open." + intent.Id, intent.Name ?? intent.Id, null, intent.Id);
    }

    private void NewDefaultTab() => NewDefaultTab(null);

    private void NewDefaultTab(TabPosition? position)
    {
        if (_apps.Settings.NewTab is { } app && OpenConfiguredTab(app, position)) return;
        NewTab(_catalog.DefaultProfile, position);
    }

    private bool OpenConfiguredTab(string app, TabPosition? position = null) => NotifyBlockResult(BlockRequest("open", new() { ["app"] = app, ["new"] = true,
        ["position"] = Node(position), ["presentation"] = new JsonObject { ["mode"] = "tab" } }));

    private bool NotifyBlockResult(JsonObject result)
    {
        if (result["error"] is not { } error) return true;
        ShowStatusMessage(error.ToString());
        return false;
    }

    private async void OpenFromCommand(JsonObject args, bool toggle)
    {
        try
        {
            if (Field(args, "intent") is { } intent && CatalogFor(Field(args, "cwd") ?? _blocks.GetValueOrDefault(Field(args, "source") ?? "")?.Directory ?? Environment.CurrentDirectory).Intent(intent).Inputs is { } inputs)
            {
                args["input"] ??= new JsonObject();
                foreach (var (key, field) in inputs)
                {
                    if (args["input"]![key] is not null || !field.Required && field.Type != "url" || field.Default is not null) continue;
                    var value = await _shell.Ui.PromptAsync(field.Description ?? $"{intent} · {key}");
                    if (string.IsNullOrWhiteSpace(value)) return;
                    args["input"]![key] = field.Type is "string" or "path" or "url" ? JsonValue.Create(value) : JsonNode.Parse(value);
                }
            }
            NotifyBlockResult(BlockRequest(toggle ? "toggle" : "open", args));
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { ShowStatusMessage(e.Message); }
    }

    private async void ChooseApp(string? origin, bool split = false, bool companion = false)
    {
        var catalog = CatalogFor(_blocks.GetValueOrDefault(origin ?? "")?.Directory ?? Environment.CurrentDirectory);
        var pick = await _shell.Ui.PickAsync("+", "Choose an app", catalog.Apps.Where(a => a.Id != "builtin.ui").Select(a =>
            new PickItem(a.Name ?? a.Id, $"{a.Host} · {string.Join(" · ", a.Provides ?? [])}", catalog.Available(a) ? null : "Unavailable", Tag: a)).ToList());
        if (pick?.Tag is not AppManifest app) return;
        var request = new OpenBlock(app.Id, Source: origin, Presentation: split ? new("split") : null,
            Companion: companion ? new(Key: app.Id) : null);
        OpenFromCommand(Node(request)!.AsObject(), false);
    }

    private async void ChooseProvider(bool setDefault)
    {
        var source = CurrentBlock;
        var catalog = setDefault ? _apps : CatalogFor(_blocks.GetValueOrDefault(source ?? "")?.Directory ?? Environment.CurrentDirectory);
        var selected = await _shell.Ui.PickAsync("→", "Choose an intent", catalog.Intents.Select(i => new PickItem(i.Name ?? i.Id,
            i.Id, i.Default, Tag: i)).ToList());
        if (selected?.Tag is not IntentManifest intent) return;
        var choice = await _shell.Ui.PickAsync("→", "No providers", catalog.Providers(intent.Id).Select(a =>
            new PickItem(a.Name ?? a.Id, a.Host, catalog.Available(a) ? null : "Unavailable", Tag: a)).ToList());
        if (choice?.Tag is not AppManifest app) return;
        if (!setDefault) { OpenFromCommand(new() { ["app"] = app.Id, ["intent"] = intent.Id, ["source"] = source }, false); return; }
        ShowStatusMessage(SettingsFiles.Set(["intents", intent.Id, "default"], Jsonc.Serialize(app.Id), "OverShell", out var error)
            ? $"{intent.Id} → {app.Name ?? app.Id}" : error ?? "Could not write settings");
    }

    private async void PickBlock(string action, string? current = null)
    {
        current ??= CurrentBlock;
        var source = current is null ? null : _layout.Links.GetValueOrDefault(current)?.Source ?? current;
        var session = source == null ? null : _blocks.GetValueOrDefault(source)?.Terminal?.SessionId;
        var items = _blocks.Values.Where(b => action == "focus" || (action == "hidden" ? _layout.Page(b.Id).Hidden : b.Id != current &&
            (action != "companion" || _layout.Links.TryGetValue(b.Id, out var link) && link.Source == source && link.Session == session)))
            .OrderBy(b => _blockRecency.IndexOf(b.Id) is var index && index >= 0 ? index : int.MaxValue).Select(b =>
        {
            var p = _layout.Page(b.Id);
            var parent = _layout.Links.GetValueOrDefault(b.Id)?.Source;
            return new PickItem(b.Title, parent is not null ? $"{b.AppId} · {Block(parent).Title}" : $"{b.AppId} · {b.Directory}",
                p.Hidden ? "Hidden" : p.Pinned ? "Pinned" : p.Placement.Mode, Tag: b.Id);
        }).ToList();
        var pick = await _shell.Ui.PickAsync("◇", "No matching blocks", items);
        if (pick?.Tag is not string id) return;
        if (action is "move" or "link" or "stack") NotifyBlockResult(BlockRequest("manage", new() { ["block"] = current, ["action"] = action, ["to"] = id }));
        else RunBlock(id, "focus");
    }

    private TabActionResult FloatBlockOrReturn(string id)
    {
        var result = BlockRequest("manage", new() { ["block"] = id, ["action"] = _floatPage?.Root.Contains(id) == true ? "hide" : "float" });
        return result["error"] is { } error ? TabActionResult.Fail(error.ToString()) : TabActionResult.Ok;
    }

    private void RunBlock(string id, string action)
    {
        if (action == "feedback") { Feedback(id); return; }
        NotifyBlockResult(BlockRequest("manage", new() { ["block"] = id, ["action"] = action }));
    }

    private async void RenameBlock(string id)
    {
        if (!_blocks.TryGetValue(id, out var block)) return;
        var name = await _shell.Ui.PromptAsync("Block name · leave blank to reset", block.Title);
        if (name is null || !_blocks.ContainsKey(id)) return;
        var label = TabLabels.Clean(name);
        if (block.Terminal is { } terminal) terminal.UserLabel = label.Length == 0 ? null : label;
        else block.Label = label.Length == 0 ? null : label;
        RenderBlocks(_focusedBlock);
    }

    private void BlockMenu(string id, FrameworkElement anchor)
    {
        if (_layout.Find(id) is not { } page) return;
        var menu = Chrome.WorkspaceMenus.MenuFor(anchor, pointer: true);
        void Add(string title, string action, Action? run = null)
        {
            Chrome.WorkspaceMenus.Add(menu, title, run ?? (() => RunBlock(id, action)), HintFor("block." + action), action == "close");
        }
        void Rule() => menu.Items.Add(new Separator { Style = (Style)FindResource("MenuSeparator") });
        if (_pickRequests.ContainsKey(id)) { Add("Cancel selection", "hide"); menu.IsOpen = true; return; }
        Add("Split right", "split.right", () => RunBlock(id, "split"));
        Add("Split below", "split.below", () => NotifyBlockResult(BlockRequest("manage", new() { ["block"] = id, ["action"] = "split", ["direction"] = "below" })));
        Add("Open app beside…", "beside", () => ChooseApp(id, split: true));
        Add("Move beside…", "move", () => PickBlock("move", id));
        Add("Stack with…", "stack", () => PickBlock("stack", id));
        if (page.Root.Stack is null) Add("Balance panes", "balance");
        Add("Rename…", "rename", () => RenameBlock(id));
        if (page.IsTab)
        {
            if (StripPages().Skip(1).Any()) Chrome.WorkspaceMenus.Add(menu, "Move tab to position…", () => PickMove(page), HintFor("tab.move"));
            Chrome.WorkspaceMenus.Add(menu, "Move tab to group…", () => ChoosePageGroup(page), HintFor("tab.moveToGroup"));
        }
        if (page.Root.Stack?.Length != 1) Add(page.Zoomed ? "Restore panes" : "Maximize pane", "maximize");
        Rule();
        Add("Open companion…", "", () => ChooseApp(id, companion: true));
        var session = Block(id).Terminal?.SessionId;
        if (_layout.Links.GetValueOrDefault(id)?.Mode != null || _layout.Links.Values.Any(l => l.Source == id && l.Session == session && l.Mode != null))
            Add("Hide or restore mode panes", "", () => NotifyBlockResult(PresentMode(id, null, "toggle", false)));
        if (_layout.Links.ContainsKey(id))
        {
            Add("Return to source", "return");
            Add("Follow source", "follow");
            if (_tabsById.ContainsKey(_layout.Links[id].Source)) Add("Send feedback…", "feedback");
            Add("Unlink", "unlink");
        }
        else Add("Link to source…", "", () => PickBlock("link", id));
        foreach (var pair in _layout.Links.Where(l => l.Value.Source == id && l.Value.Session == session))
            Add("↳  " + Block(pair.Key).Title, "", () => RunBlock(pair.Key, "focus"));
        Rule();
        Add(page.Pinned ? "Unpin" : "Pin beside every tab", page.Pinned ? "unpin" : "pin");
        Add("Float", "float");
        if (page.Placement.Mode == "floating")
        {
            Add(_stickyFloats.Contains(page.Id) ? "Unpin from tray" : "Keep in tray across tabs", "sticky");
            Add("Roll up panel", "roll");
        }
        Add("Make independent tab", "promote");
        Add("Detach into window", "detach");
        Add("Hide", "hide");
        Add("Close block", "close");
        menu.IsOpen = true;
    }
}
