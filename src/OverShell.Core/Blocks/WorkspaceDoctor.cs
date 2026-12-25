using System.Text.Json.Nodes;
using OverShell.Core.Input;
using OverShell.Core.Modes;
using OverShell.Core.Settings;

namespace OverShell.Core.Blocks;

/// <summary>Offline diagnostics: use the same readers and resolver as the window. Never launch a provider.</summary>
public static class WorkspaceDoctor
{
    public static (bool Ok, string Text) Inspect(string root, string[] arguments, string cwd, string workspace = "main")
    {
        var errors = new List<string>();
        var lines = new List<string>();
        var (modes, apps, problem) = WorkspacePackages.Read(root);
        errors.AddRange(apps.Problems);
        foreach (var plugin in modes.Plugins.All)
        {
            lines.Add($"Plugin: {plugin.Id} · {plugin.Status} · {plugin.Detail}");
            if (plugin.Problem != null) errors.Add($"{plugin.Id}: {plugin.Problem}");
        }
        if (problem is not null && !errors.Contains(problem)) errors.Add(problem);
        var prefs = Path.Combine(root, "settings.jsonc");
        var settings = AppSettings.Load(File.Exists(prefs) ? prefs : null);
        errors.AddRange(settings.Problems);
        var bindings = Path.Combine(root, "keybindings.jsonc");
        var appKeys = (apps.Settings.Shortcuts ?? []).Select(p => new Keybinding(p.Value, p.Key));
        var map = KeybindingMap.LoadFor(settings, File.Exists(bindings) ? bindings : null, modes.Keys.Concat(appKeys));
        errors.AddRange(map.Problems);
        errors.AddRange(WorkspaceCatalog.Load(Path.Combine(root, "workspaces")).Problems);
        var context = new BlockContext("here", "page", "main", cwd, workspace);
        try
        {
            var project = ProjectTools.Discover(cwd);
            if (project?.Approved(AppPaths.StateRoot) == true) apps = apps.WithProject(project);
            if (arguments is ["app" or "intent", "explain", var id])
            {
                var selected = arguments[0] == "app" ? apps.App(id) : apps.Resolve(null, id, context);
                lines.Add($"{id} → {selected.Id}  ·  {selected.Host}  ·  {(apps.Available(selected) ? "available" : "unavailable")}");
                lines.Add($"Directory: {selected.Cwd ?? cwd}");
                lines.Add($"Placement: {selected.Presentation?.Mode ?? "tab"} {selected.Presentation?.Direction}");
                lines.Add($"Scope: {selected.Instance?.Scope ?? "new"}");
                if (selected.Process != null) lines.Add($"Executable: {selected.Process.Executable}");
                if (arguments[0] == "intent") lines.Add($"Providers: {string.Join(", ", apps.Providers(id).Select(a => a.Id))}");
            }
            else
            {
                lines.Add($"{root}\n{apps.Apps.Count} apps · {apps.Intents.Count} intents · {modes.Commands.Count(m => m.Mode)} modes");
                foreach (var app in apps.Apps)
                {
                    var available = apps.Available(app);
                    if (arguments is ["doctor", "apps"] || !available) lines.Add($"{app.Id,-24} {app.Host,-12} {(available ? "ready" : "unavailable: " + (app.Process?.Executable ?? app.Host))}");
                    if (app.Host == "layout")
                        try { BlockRecipe.Compile(apps, apps.Plan(new(app.Id), context), context); }
                        catch (ArgumentException e) { errors.Add($"{app.Id}: {e.Message}"); }
                }
                foreach (var intent in apps.Intents)
                {
                    var providers = apps.Providers(intent.Id).Select(a => a.Id).ToList();
                    foreach (var p in new[] { intent.Default, intent.Fallback })
                        if (p != null && !providers.Contains(p, StringComparer.OrdinalIgnoreCase)) errors.Add($"{intent.Id}: '{p}' is not a provider");
                    if (arguments is ["doctor", "intents"]) lines.Add($"{intent.Id,-24} {string.Join(", ", providers)}");
                }
                foreach (var rule in apps.OpenRules) apps.Intent(rule.Intent);
                foreach (var preset in new[] { apps.Settings.Startup, apps.Settings.NewTab }) if (preset != null) apps.App(preset);
                if (arguments is ["doctor", "modes"])
                {
                    lines.Add("Lua SDK v1 · API level 2");
                    var types = Path.Combine(root, "sdk", "overshell.lua");
                    if (File.Exists(types) && !File.ReadLines(types).Any(s => s.Contains("@field apiLevel 2", StringComparison.Ordinal)))
                        lines.Add("Older Lua editor types: move sdk/ aside, then run overshell settings sdk again.");
                    lines.Add($"Tab placement: {modes.PlacementSource ?? "settings"} · tabs.newTabPosition = {settings.Tabs.EffectiveNewTabPosition}");
                    foreach (var name in modes.Events.Order()) lines.Add("Event: " + name);
                    foreach (var command in modes.Commands) lines.Add($"{command.Id,-24} {map.FirstChordFor(command.Id) ?? "—"}  ·  {modes.Source(command.Id)}");
                }
                if (project is not null) lines.Add($"Project: {project.Root} · {project.Tasks.Count} tasks · {project.Workspaces.All.Count} workspaces · {(project.Approved(AppPaths.StateRoot) ? "trusted" : "review required")}");
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { errors.Add(e.Message); }
        lines.AddRange(errors.Select(e => "!  " + e));
        if (errors.Count == 0) lines.Add("Configuration valid");
        return (errors.Count == 0, string.Join('\n', lines));
    }

    public static string WriteRecipe(string root, AppManifest manifest)
    {
        if (!AppCatalog.Identifier(manifest.Id)) throw new ArgumentException("Choose an app ID containing letters, digits, dots or dashes");
        new AppCatalog(root).Add(manifest);
        var dir = Path.Combine(root, "apps");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, manifest.Id + ".jsonc");
        var document = System.Text.Json.JsonSerializer.SerializeToNode(manifest, Jsonc.SerializerOptions)!.AsObject();
        foreach (var name in new[] { "process", "dataSource" }) (document[name] as JsonObject)?.Remove("commandLine");
        if (File.Exists(Path.Combine(root, "sdk", "app.schema.json"))) document.Insert(0, "$schema", "../sdk/app.schema.json");
        WriteNew(path, Jsonc.Serialize(document) + "\n");
        return path;
    }

    public static string WriteSdk(string root)
    {
        var dir = Path.Combine(root, "sdk");
        Directory.CreateDirectory(dir);
        foreach (var resource in EmbeddedResources.List("sdk"))
        {
            var target = Path.Combine(dir, Path.GetFileName(resource));
            if (!File.Exists(target)) WriteNew(target, EmbeddedResources.Read(resource));
        }
        return dir;
    }

    public static string WriteMode(string root, string id, string title, string format)
    {
        if (!AppCatalog.Identifier(id) || format is not ("lua" or "jsonc")) throw new ArgumentException("Choose a mode ID and lua or jsonc");
        var file = NewModulePath(root, id, format);
        var name = title.Replace("\\", "\\\\").Replace("'", "\\'");
        if (name.Any(char.IsControl)) throw new ArgumentException("Enter a single-line name");
        var text = format == "lua" ? $$"""
            -- Save this file, then run it from the command palette or `overshell mode {{id}}`.
            local shell = overshell
            shell.mode.register {
              version = 1, id = '{{id}}', name = '{{name}}',
              run = function(ctx)
                shell.companion.open {key='{{id}}', intent='files.browse', input={path=ctx.cwd}, activate=false}
              end
            }
            """ : Jsonc.Serialize(new JsonObject
            {
                ["$schema"] = "../sdk/mode.schema.json", ["version"] = 1, ["id"] = id, ["name"] = title,
                ["open"] = new JsonArray(new JsonObject { ["intent"] = "files.browse", ["activate"] = false,
                    ["companion"] = new JsonObject { ["key"] = id }, ["input"] = new JsonObject { ["path"] = "{context.cwd}" } })
            });
        WriteNew(file, text + "\n");
        return file;
    }

    public sealed record Example(string Id, string Title, string Detail)
    {
        public string Script => EmbeddedResources.Read($"examples/{Id}.lua");
    }

    public static IReadOnlyList<Example> Examples { get; } =
    [
        new("tab-flow", "Tab flow", "Open nearby or by project"),
        new("tab-tools", "Tab tools", "Sidecar, jump back and move"),
        new("pulse", "Workspace pulse", "Agent activity at a glance"),
        new("studio", "Studio", "Notes, files and a picker"),
    ];

    public static string WriteExample(string root, string id)
    {
        var example = Examples.FirstOrDefault(e => e.Id == id) ?? throw new ArgumentException("Choose an example from overshell settings example");
        var path = NewModulePath(root, id, "lua");
        var current = ModeCatalog.Load(root);
        var script = example.Script;
        var module = new LuaWorkspace(id + ".lua", script);
        if (module.HasPlacement && current.PlacementSource is { } policy)
            throw new ArgumentException($"A tab placement rule is already installed in {policy}");
        if (module.Commands.FirstOrDefault(c => current.Contains(c.Id)) is { } duplicate)
            throw new ArgumentException($"{duplicate.Id} is already installed in {current.Source(duplicate.Id)}");
        if (module.Apps.Any(a => current.Source("app.open." + a.Id) != null) || module.Intents.Any(i => current.Source("intent.open." + i.Id) != null))
            throw new ArgumentException("An app or intent from this example is already installed");
        WriteNew(path, script);
        return path;
    }

    private static string NewModulePath(string root, string id, string format)
    {
        var dir = Path.Combine(root, "modes");
        Directory.CreateDirectory(dir);
        if (File.Exists(Path.Combine(dir, id + ".jsonc")) || File.Exists(Path.Combine(dir, id + ".lua")) || File.Exists(Path.Combine(dir, id, "init.lua")))
            throw new IOException($"A module named {id} already exists in {dir}");
        WriteSdk(root);
        return Path.Combine(dir, id + "." + format);
    }

    private static void WriteNew(string path, string text)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, text); File.Move(temp, path); }
        finally { File.Delete(temp); }
    }
}
