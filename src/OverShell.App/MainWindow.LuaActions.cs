using System.IO;
using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    // Resolve all IDs and validate the entire Lua batch before starting a process.
    // A page ID selects the pane that was focused when this callback ran.
    private Action<JsonArray> PrepareTabAction(string op, JsonObject args, string origin, string directory, bool controlled, bool passive, JsonArray tabs)
    {
        if (controlled) throw new ArgumentException($"{op} requires a local command or local lifecycle handler");
        if (passive && op is "tabs.focus" or "agents.open") throw new ArgumentException($"{op} requires a foreground command");
        var position = args["position"] is { } node ? TabPosition.Parse(node) : null;
        if ((position?.Before ?? position?.After) is { } anchor && TabPage(anchor) is not { IsTab: true })
            throw new ArgumentException("The tab placement anchor is unavailable");
        if (op is "tabs.open" or "agents.open")
        {
            var request = TabRequestParser.Parse(args, out var problem, defaultActivate: true) ?? throw new ArgumentException(problem);
            if (request.Floating) throw new ArgumentException("Use panes.float or open with a floating presentation");
            ValidateGroup(request.Group);
            if (passive && (request.Process != null || request.Command != null || request.Prompt != null))
                throw new ArgumentException("Launch commands and prompts require a foreground command");
            if (op == "agents.open")
            {
                var harness = Required(args, "harness");
                if (request.Process != null || request.Command != null || _rules.Find(harness)?.Launch is not { Length: > 0 } launch)
                    throw new ArgumentException("Use a configured harness with a launch rule for agents.open");
                request = request with { Command = launch };
            }
            else if (args["harness"] != null) throw new ArgumentException("Use agents.open to specify a harness");
            var cwd = Path.GetFullPath(request.WorkingDirectory ?? ".", directory);
            if (!Directory.Exists(cwd)) throw new ArgumentException($"Directory '{cwd}' does not exist");
            if (_catalog.ResolveProfile(request.Profile ?? (request.Scratch ? _settings.Scratch.Profile : null), out var error) == null)
                throw new ArgumentException(error ?? "No launchable profile");
            request = request with { WorkingDirectory = cwd, Activate = !passive && request.Activate };
            return opened =>
            {
                if (_blocks.Count >= 512) throw new InvalidOperationException("Too many blocks");
                var tab = OpenTabFor(request, out var issue, source: origin, reason: op) ?? throw new ArgumentException(issue);
                opened.Add(tab.Id);
            };
        }

        var id = Required(args, "id");
        var page = TabPage(id) is { IsTab: true } p ? p : throw new ArgumentException("The selected tab has closed or is hidden");
        var row = tabs.OfType<JsonObject>().FirstOrDefault(t => Field(t, "id") == page.Id)
            ?? throw new ArgumentException("The selected tab has changed");
        var block = Block(id == page.Id ? Required(row, "block") : id);
        if (!page.Root.Contains(block.Id) || !row["panes"]!.AsArray().Any(pane => pane?.ToString() == block.Id))
            throw new ArgumentException("The selected pane has moved");
        var terminal = block.Terminal;
        if (op == "tabs.move" && position == null) throw new ArgumentException("tabs.move requires a position");
        if (op == "tabs.move" && TabPage(position?.Before ?? position?.After) == page)
            throw new ArgumentException("A tab cannot be its own anchor");
        if (op == "tabs.duplicate" && (terminal == null || terminal.IsOneShot))
            throw new ArgumentException("Select a shell to duplicate");
        var group = Field(args, "group");
        var label = Field(args, op == "tabs.rename" ? "name" : "label");
        ValidateGroup(group);
        var activate = !passive && (args["activate"]?.GetValue<bool>() ?? true);
        return opened =>
        {
            if (TabPage(block.Id) != page || !page.IsTab) throw new ArgumentException("The selected tab has changed");
            switch (op)
            {
                case "tabs.duplicate":
                    if (_blocks.Count >= 512) throw new InvalidOperationException("Too many blocks");
                    opened.Add(DuplicateTab(terminal!, position, activate, label, group).Id);
                    break;
                case "tabs.move":
                    var moved = RepositionTab(page.Id, position!, origin);
                    if (!moved.Success) throw new ArgumentException(moved.Error);
                    break;
                case "tabs.focus": ShowBlock(block.Id, true); break;
                case "tabs.rename":
                    if (terminal != null && page.Root.Stack?.Length == 1) terminal.UserLabel = label;
                    else
                    {
                        var next = TabLabels.Clean(label ?? "") is { Length: > 0 } title ? title : null;
                        if (next == page.Name) break;
                        page.Name = next;
                        RefreshBlockHeaders();
                        TabEvent(page, "renamed", "lua");
                    }
                    break;
                case "tabs.group": SetPageGroup(page, group); break;
                default: throw new ArgumentException("Unknown tab operation: " + op);
            }
        };

        static void ValidateGroup(string? group)
        {
            if (group is { Length: > 128 } || group?.Any(char.IsControl) == true) throw new ArgumentException("Use a single-line group name of up to 128 characters");
        }
    }

    private static bool TabOperation(string op) => op.StartsWith("tabs.", StringComparison.Ordinal) || op == "agents.open";

    private static bool LocalOperation(string op) => op is "settings.set" or "ui.view" or "commands.run" or "windows.focus" or "workspaces.open" or "workspaces.focus";

    private Func<Task> PrepareLocalAction(string op, JsonObject args, bool passive, Action checkSource)
    {
        if (passive) throw new ArgumentException($"{op} requires a local foreground command");
        static Func<Task> Immediate(Action apply) => () => { apply(); return Task.CompletedTask; };
        if (op == "settings.set")
        {
            var path = Required(args, "path");
            var knob = SettingsCatalog.Find(path);
            if (knob == null || !LuaSettings().ContainsKey(path) || args["value"] is not JsonValue value)
                throw new ArgumentException($"Unknown or unavailable Lua setting: {path}");
            var json = knob.Choices.FirstOrDefault(c => JsonNode.DeepEquals(value, JsonNode.Parse(c.Json)))?.Json;
            if (json == null && (knob.Kind == SettingKind.Number && value.GetValueKind() == System.Text.Json.JsonValueKind.Number ||
                knob.Kind == SettingKind.Text && value.TryGetValue<string>(out _))) json = knob.JsonForTyped(value.ToString());
            if (json == null) throw new ArgumentException($"Invalid value for {path}");
            return Immediate(() => { if (!ApplySetting(knob, json)) throw new ArgumentException($"Could not apply {path}"); });
        }
        var id = Required(args, "id");
        switch (op)
        {
            case "commands.run":
                if (args["arguments"] is not (null or JsonObject) || _commands.Find(id) is not { } command || _modes?.Contains(id) == true)
                    throw new ArgumentException($"Unknown command or invalid arguments: {id}");
                var context = _commands.CaptureContext?.Invoke();
                return Immediate(() =>
                {
                    if (_commands.Find(id) != command || !_commands.TryExecute(id, args["arguments"] as JsonObject, context))
                        throw new ArgumentException($"Command unavailable: {id}");
                });
            case "ui.view":
                if (!AppSettings.ViewOrder.Contains(id)) throw new ArgumentException($"Unknown view: {id}");
                return Immediate(() => ShowViewById(id));
            case "workspaces.open":
                var recipe = _workspaces.Find(id) ?? throw new ArgumentException($"Unknown workspace recipe: {id}");
                return Immediate(() => OpenWorkspace(recipe));
            case "windows.focus":
                if (id == "main") return Immediate(BringToFront);
                var window = _tearOffs.FirstOrDefault(w => w.Tab.Id == id) as System.Windows.Window ??
                    _blockWindows.FirstOrDefault(pair => pair.Key.Id == id).Value ?? throw new ArgumentException("Window unavailable");
                return Immediate(() =>
                {
                    if (!window.IsVisible) throw new ArgumentException("Window closed");
                    if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
                    WindowChromeInterop.ActivateLocal(window);
                });
            case "workspaces.focus":
                if (id == _live.Welcome.Generation) return Immediate(BringToFront);
                if (IsolatedSettings || _live.Launch.Temporary) throw new ArgumentException("This workspace is isolated");
                return async () =>
                {
                    var host = (await InspectAsync(false, _workspaceLifetime.Token)).SingleOrDefault();
                    checkSource();
                    var match = host?.Instances.FirstOrDefault(i => i.Generation == id && !i.Temporary && !i.Parked && !i.Isolated)
                        ?? throw new ArgumentException("Workspace unavailable");
                    await LaunchInPool(host!.Pool, "--attach", match.Name, "--expect", match.Generation);
                };
            default: throw new ArgumentException($"Unknown operation: {op}");
        }
    }
}
