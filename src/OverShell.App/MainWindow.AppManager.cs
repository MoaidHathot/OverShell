using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using OverShell.App.Blocks;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;
using OverShell.Core.Search;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    private AppManager? _appManager;

    private void RegisterAppManager()
    {
        _commands.Register("app.manage", "Manage apps and modes…", "Apps", ManageApps, description: "Launch · edit · bind shortcuts · choose defaults and placement");
        _commands.Register("app.saveLayout", "Save tab layout as an app…", "Apps", () => SaveRecipe(false));
        _commands.Register("app.saveBlock", "Save focused block as an app…", "Apps", () => SaveRecipe(true));
        _commands.Register("app.copy", "Copy block definition", "Apps", () => SaveRecipe(true, true));
        _commands.Register("app.fromCommand", "Create app from a command…", "Apps", () => AppAction("add", null));
        _commands.Register("modes.new", "Create a mode…", "Modes", () => AppAction("mode", null));
        _commands.Register("modes.examples", "Install a Lua example…", "Modes", ChooseLuaExample, description: "Preview and install tab rules, commands, panels and shortcuts");
        _commands.Register("modes.sdk", "Install editor schemas and Lua types", "Modes", () => AppAction("sdk", null));
        _commands.Register("workspace.doctor", "Check workspace configuration…", "Apps", async () =>
        {
            try
            {
                var cwd = CurrentBlock is { } id ? Block(id).Directory : Environment.CurrentDirectory;
                var report = await Task.Run(() => WorkspaceDoctor.Inspect(AppPaths.ConfigRoot, ["doctor"], cwd, _live.Name));
                if (!_closingBlocks) await _shell.Ui.PickAsync(report.Ok ? "✓" : "!", "No diagnostics", report.Text.Split('\n').Select(line => new PickItem(line)).ToArray());
            }
            catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
        });
    }

    private void ChooseLuaExample()
    {
        var owner = CommandOwner();
        _palette?.Close();
        _palette = PaletteWindow.Picker(owner, "\uE943", "No matching Lua example", query => WorkspaceDoctor.Examples
            .Where(e => FuzzyMatcher.Score(query.Text, e.Id, e.Title, e.Detail) != null)
            .Select(e => new PaletteItem
            {
                Title = e.Title, Detail = e.Detail, Glyph = "\uE943",
                Hint = File.Exists(Path.Combine(AppPaths.ModesDir, e.Id + ".lua")) ? "installed" : e.Id + ".lua",
                Preview = () => e.Script, Invoke = () => Install(e)
            }).ToList(), literalQuery: true, context: "Enter installs one editable file in modes/ and reloads Lua. Existing files are kept.",
            filterHint: "Lua examples  ·  Type to filter");
        _palette.Closed += (_, _) => { _palette = null; RefocusOwner(owner); };

        async void Install(WorkspaceDoctor.Example example)
        {
            try
            {
                var root = AppPaths.ConfigRoot;
                var file = await Task.Run(() => WorkspaceDoctor.WriteExample(root, example.Id));
                if (_closingBlocks) return;
                await (_modeLoad = ReloadModes());
                if (!_closingBlocks && ModeProblem == null) ShowStatusMessage($"Installed {example.Title}  ·  {Path.GetRelativePath(root, file)}");
            }
            catch (Exception e) when (e is not OutOfMemoryException) { if (!_closingBlocks) ShowStatusMessage(e.Message); }
        }
    }

    private void ManageApps()
    {
        if (_appManager is { IsVisible: true }) { _appManager.Activate(); return; }
        var origin = CurrentBlock;
        var entries = _apps.Apps.Where(a => a.Id != "builtin.ui").OrderBy(a => a.Name ?? a.Id).Select(a =>
        {
            var shortcut = HintFor("app.toggle." + a.Id) ?? HintFor("app.open." + a.Id);
            var details = new[] { a.Provides is { Length: > 0 } ? string.Join(" · ", a.Provides) : null,
                $"{a.Presentation?.Mode ?? "tab"}   ·   {(a.Instance is { Reuse: true, Scope: not "new" } policy ? "Reuse by " + policy.Scope : "New instance")}", a.Process?.Executable,
                a.Capabilities is { Length: > 0 } ? string.Join(", ", a.Capabilities) : null };
            return new AppManager.Entry(a.Id, a.Name ?? a.Id, a.Host switch { "terminal" => "\uE756", "browser" => "\uE774", "files" => "\uE8B7", _ => "\uECA5" },
                a.Host.ToUpperInvariant(), _apps.Available(a) ? a.Host : "Unavailable", string.Join("\n\n", details.OfType<string>()), false,
                shortcut, _apps.Definition(a.Id), a.Provides is { Length: > 0 });
        }).ToList();
        entries.InsertRange(0, (_modes?.Commands ?? []).Where(c => c.Mode).Select(c => new AppManager.Entry(c.Id, c.Title, "\uE945", "MODE", "Mode",
            c.Description ?? c.Id, true, HintFor(c.Id), _modes!.Source(c.Id), Fields: c.Inputs)));
        var manager = _appManager = new AppManager(CommandOwner(), entries, (action, item) => AppAction(action, item, origin));
        manager.Closed += (_, _) => _appManager = null;
        manager.Show();
    }

    private async void AppAction(string action, AppManager.Entry? entry, string? origin = null)
    {
        try
        {
            if (_closingBlocks) return;
            if (action == "sdk") { ShowStatusMessage("Editor support · " + WorkspaceDoctor.WriteSdk(AppPaths.ConfigRoot)); return; }
            if (action == "mode")
            {
                var template = await _shell.Ui.PickAsync("◇", "Choose a mode template", [
                    new PickItem("Lua", "Script actions, shortcuts and events", Tag: "lua"),
                    new PickItem("JSONC", "Open a set of companion apps from a recipe", Tag: "jsonc")]);
                if (template?.Tag is not string format) return;
                var title = await _shell.Ui.PromptAsync("Name your new mode");
                if (string.IsNullOrWhiteSpace(title)) return;
                var slug = Workspace.Slug(title);
                if (_modes?.Contains("mode." + slug) == true) throw new ArgumentException("Choose a unique mode name");
                var created = WorkspaceDoctor.WriteMode(AppPaths.ConfigRoot, slug, title, format);
                await (_modeLoad = ReloadModes());
                EditDefinition(created);
                return;
            }
            if (action == "add")
            {
                var name = await _shell.Ui.PromptAsync("Name your new terminal app");
                if (string.IsNullOrWhiteSpace(name)) return;
                var exe = await _shell.Ui.PromptAsync("Executable · name or full path");
                if (string.IsNullOrWhiteSpace(exe)) return;
                var argv = await _shell.Ui.PromptAsync("Arguments as a JSON array", "[]");
                if (argv is null) return;
                var launch = new ProcessLaunch(exe, System.Text.Json.JsonSerializer.Deserialize<string[]>(argv));
                if (launch.Validate() is { } error) throw new ArgumentException(error);
                var app = new AppManifest(Workspace.Slug(name), "terminal", name, Process: launch, Presentation: new("floating"), Instance: new("worktree"));
                if (_apps.Apps.Any(a => a.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Choose a unique app name");
                ShowStatusMessage("Created " + WorkspaceDoctor.WriteRecipe(AppPaths.ConfigRoot, app));
                ReloadBlockCatalog();
                return;
            }
            if (entry == null) return;
            var id = entry.Id;
            if (action is "launch" or "with")
            {
                if (origin is null || !_blocks.ContainsKey(origin)) throw new ArgumentException("The source block closed");
                if (entry.Mode)
                {
                    var mode = _modes?.Commands.FirstOrDefault(c => c.Id == id) ?? throw new ArgumentException("The mode was removed");
                    RunModeCommand(mode, origin, new(), action == "with");
                }
                else OpenFromCommand(new() { ["app"] = id, ["source"] = origin }, false);
                return;
            }
            if (action == "shortcut")
            {
                var key = await _shell.Ui.PromptAsync("Shortcut or sequence · e.g. <leader> v g");
                if (key is null) return;
                if (!_keybindings.Profile.TryParse(key, out var sequence)) throw new ArgumentException("Enter a shortcut or a sequence of chords");
                var command = entry.Mode ? id : "app.toggle." + id;
                var conflict = _keybindings.Bindings.Values.FirstOrDefault(b => b.Keys.Equals(sequence) || b.Keys.StartsWith(sequence.Chords) || sequence.StartsWith(b.Keys.Chords));
                if (conflict is not null) throw new ArgumentException($"{conflict.Keys} already runs {conflict.Command}");
                var error = await SettingsFiles.SetAsync(["blocks", "shortcuts", command], Jsonc.Serialize(key), "OverShell");
                ShowStatusMessage(error ?? $"{sequence} → {entry.Name}");
                return;
            }
            var declared = entry.Mode ? _modes?.Source(id) : _apps.Definition(id);
            if (declared?.StartsWith("plugin:") == true)
            {
                ManagePlugins(declared[7..].Split('/')[0]);
                return;
            }
            var path = declared is not null && Path.IsPathFullyQualified(declared) ? declared :
                Path.Combine(entry.Mode ? AppPaths.ModesDir : AppPaths.AppsDir, entry.Mode ? id[5..] + ".lua" : id + ".jsonc");
            if (action == "edit")
            {
                if (entry.Mode && !File.Exists(path))
                {
                    if (declared is null || !EmbeddedResources.Exists(declared)) throw new ArgumentException("Reopen the manager after this edit.");
                    Directory.CreateDirectory(AppPaths.ModesDir);
                    using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write));
                    output.Write(EmbeddedResources.Read(declared));
                }
                else if (!File.Exists(path)) WorkspaceDoctor.WriteRecipe(AppPaths.ConfigRoot, _apps.App(id));
                EditDefinition(path);
                return;
            }
            var definition = _apps.App(id);
            var options = action switch
            {
                "default" => definition.Provides ?? [], "placement" => ["tab", "floating", "left", "right", "above", "below", "detached"],
                _ => new[] { "new", "global", "window", "tab", "block", "directory", "worktree" }
            };
            var choice = await _shell.Ui.PickAsync("›", "No options for this provider", options.Select(s => new PickItem(s)).ToArray());
            if (choice == null) return;
            var value = choice.Title;
            if (action == "default")
            {
                var error = await SettingsFiles.SetAsync(["intents", value, "default"], Jsonc.Serialize(id), "OverShell");
                ShowStatusMessage(error ?? $"{value} → {id}"); return;
            }
            if (path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use Edit definition to change placement or reuse on a Lua app");
            if (!File.Exists(path)) WorkspaceDoctor.WriteRecipe(AppPaths.ConfigRoot, definition);
            var old = await File.ReadAllTextAsync(path);
            var edit = action == "placement" ? Jsonc.Serialize(AppCatalog.CompanionPlacement(value, "45%")) :
                Jsonc.Serialize((definition.Instance ?? new()) with { Scope = value, Reuse = value != "new" });
            var text = JsoncEdit.Set(old, [action == "placement" ? "presentation" : "instance"], edit, out var issue) ?? throw new ArgumentException(issue);
            if (await File.ReadAllTextAsync(path) != old) throw new IOException("App changed during edit. Reopen the manager.");
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { await File.WriteAllTextAsync(temp, text); File.Move(temp, path, overwrite: true); }
            finally { File.Delete(temp); }
            ReloadBlockCatalog();
            ShowStatusMessage($"{entry.Name} · {value}");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }

    private static void EditDefinition(string path) => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"))
        { UseShellExecute = false, ArgumentList = { path } })?.Dispose();

    private async void SaveRecipe(bool single, bool copy = false)
    {
        if (CurrentBlock is not { } id || _layout.Find(id) is not { } page) return;
        try
        {
            var root = single ? PaneTree.Leaf(id) : page.Root;
            var keys = root.Ids().Select((key, index) => (key, name: $"pane{index + 1}")).ToDictionary(p => p.key, p => p.name);
            LayoutSpec Leaf(string key)
            {
                var b = Block(key);
                if (b.Picker || b.Controlled || b.Plan?.Input["html"] != null || b.Host == "ui" && b.Plan?.App.Content == null ||
                    !_apps.Apps.Any(a => a.Id == b.AppId) || b.Terminal is { IsOneShot: true } && b.Plan == null)
                    throw new ArgumentException("Save installed apps and local files. Published or temporary content is excluded.");
                var input = new JsonObject();
                if (b.Plan?.Input["path"] is { } file) input["path"] = file.ToString();
                if (((b.Content as BrowserBlock)?.Url ?? b.Plan?.Input["url"]?.ToString()) is { } url && WebPolicy.Allowed(url, false)) input["url"] = new Uri(url).GetLeftPart(UriPartial.Path);
                return new(keys[key], b.AppId, Input: input, Title: b.Label ?? b.Plan?.Title);
            }
            LayoutSpec Capture(PaneTree node)
            {
                if (node.Stack is { } ids) return ids.Length == 1 ? Leaf(ids[0]) : new(Split: "stack", Children: ids.Select(Leaf).ToArray());
                var percent = (node.Ratio * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
                return new(Split: node.Rows ? "vertical" : "horizontal", Children: [Capture(node.First!) with { Size = percent }, Capture(node.Second!)]);
            }
            var layout = Capture(root);
            var wires = _connections.Where(w => keys.ContainsKey(w.From) && keys.ContainsKey(w.To))
                .Select(w => w with { From = keys[w.From], To = keys[w.To] }).ToArray();
            var name = copy ? "My block" : await _shell.Ui.PromptAsync("Save as reusable app", page.Name ?? "My layout");
            if (string.IsNullOrWhiteSpace(name)) return;
            var manifest = new AppManifest(Workspace.Slug(name), "layout", name, Layout: layout, Connections: wires, Instance: new("worktree"));
            if (!copy && _apps.Apps.Any(a => a.Id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Choose a unique app name");
            var context = new BlockContext(id, page.Id, "main", Block(id).Directory, _live.Name);
            BlockRecipe.Compile(_apps, new LaunchPlan(manifest, context.Cwd, new(), new(), null, name, null, null), context);
            if (copy) { Clipboard.SetText(Jsonc.Serialize(manifest)); ShowStatusMessage("Copied block definition"); return; }
            var path = WorkspaceDoctor.WriteRecipe(AppPaths.ConfigRoot, manifest);
            ReloadBlockCatalog(); ShowStatusMessage($"Saved {name} · {path}");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }
}
