using System.Text.Json;
using System.Text.Json.Nodes;
using OverShell.Core.Blocks;
using OverShell.Core.Plugins;

namespace OverShell.Core.Modes;

public sealed partial class ModeCatalog
{
    internal static ModeCatalog ValidatePlugin(InstalledPlugin plugin)
    {
        var package = plugin.Package!;
        var catalog = new ModeCatalog();
        var options = package.Options(plugin.Spec!);
        catalog._modules.Add((plugin.Id, package.Pin.Digest + options.ToJsonString()));
        foreach (var (path, text) in package.Files.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var file = $"plugin:{plugin.Id}/{path}";
            var kind = path.Split('/')[0];
            if (kind == "modes" && path.EndsWith(".lua"))
            {
                var info = package.Index[path];
                var runtime = new ScriptModule(file, new(() =>
                {
                    var vm = new LuaWorkspace(path, text, plugin, options);
                    if (Jsonc.Serialize(PluginIndex.Describe(vm)) != Jsonc.Serialize(info))
                        throw new ArgumentException($"{file}: registrations changed; update the plugin");
                    return vm;
                }));
                catalog.Register(runtime, info);
                catalog._pluginScripts.Add(runtime);
            }
            else if (kind == "modes") catalog.Declare(file, text);
            else if (kind is "apps" or "intents")
            {
                var node = Jsonc.Parse(text, out var error)?.AsObject() ?? throw new ArgumentException(error);
                node["id"] ??= Path.GetFileNameWithoutExtension(path);
                if (kind == "apps")
                {
                    var app = node.Deserialize<AppManifest>(Jsonc.SerializerOptions)!;
                    AppCatalog.CheckApp(app);
                    catalog._sources.Add("app.open." + app.Id, file);
                    catalog._apps.Add(app);
                }
                else
                {
                    var intent = node.Deserialize<IntentManifest>(Jsonc.SerializerOptions)!;
                    AppCatalog.CheckIntent(intent);
                    catalog._sources.Add("intent.open." + intent.Id, file);
                    catalog._intents.Add(intent);
                }
            }
        }
        return catalog;
    }

    // A broken package never takes the working set down with it. Personal files
    // have precedence; package-package conflicts are resolved in declaration order.
    internal void AddPlugins(PluginSet plugins)
    {
        if (plugins.All.Count == 0) return;
        var entries = plugins.All.ToArray();
        var stock = new AppCatalog("");
        for (var i = 0; i < entries.Length; i++)
        {
            var plugin = entries[i];
            if (plugin.Package == null || plugin.Spec?.Enabled != true) continue;
            try
            {
                var part = ValidatePlugin(plugin);
                var conflict = part._sources.Keys.FirstOrDefault(_sources.ContainsKey);
                if (conflict != null) throw new ArgumentException($"{conflict} already provided by {_sources[conflict]}");
                if (part._placement != null && _placement != null) throw new ArgumentException($"Placement already provided by {PlacementSource}");
                if (part.Apps.Any(a => stock.Apps.Any(b => a.Id.Equals(b.Id, StringComparison.OrdinalIgnoreCase))))
                    throw new ArgumentException("Choose a unique app ID instead of replacing a built-in");
                if (part._placement != null) { _placement = part._placement; PlacementSource = part.PlacementSource; }
                foreach (var (id, file) in part._sources) _sources.Add(id, file);
                foreach (var (id, call) in part._calls) _calls.Add(id, call);
                foreach (var (name, modules) in part._listeners)
                {
                    if (!_listeners.TryGetValue(name, out var listeners)) _listeners[name] = listeners = [];
                    listeners.AddRange(modules);
                }
                _keys.InsertRange(0, part._keys);
                _commands.AddRange(part._commands);
                _apps.AddRange(part._apps);
                _intents.AddRange(part._intents);
                _pluginScripts.AddRange(part._pluginScripts);
                _modules.AddRange(part._modules);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { entries[i] = plugin with { Problem = Message(e) }; }
        }
        Plugins = new(entries);
    }
}
