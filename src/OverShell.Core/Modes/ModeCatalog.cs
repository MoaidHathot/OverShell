using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MoonSharp.Interpreter;
using OverShell.Core.Blocks;
using OverShell.Core.Input;
using OverShell.Core.Plugins;
using OverShell.Core.Tabs;

namespace OverShell.Core.Modes;

public sealed record DeclarativeMode(string Id, string Name, OpenBlock[] Open, int Version = 1, string? Keys = null, string? Description = null,
    bool AllowControl = true, Dictionary<string, IntentInput>? Inputs = null);

/// <summary>A matched pair for initial startup, reload and the offline doctor. No UI work runs here.</summary>
public sealed record WorkspacePackages(ModeCatalog Modes, AppCatalog Apps, string? Problem)
{
    public static WorkspacePackages Read(string root)
    {
        // Hide the cost of reading declarations behind the existing personal
        // and bundled script initialization. No task or state access for an
        // installation with no plugin folder.
        var plugins = Directory.Exists(Path.Combine(root, "plugins"))
            ? Task.Run(() => PluginStore.For(root).Discover()) : null;
        return Read(root, plugins);
    }

    public static WorkspacePackages Read(string root, Task<PluginSet>? plugins)
    {
        try
        {
            var modes = ModeCatalog.LoadRecovering(root, PluginSet.Empty);
            if (plugins != null) modes.AddPlugins(plugins.GetAwaiter().GetResult());
            var apps = AppCatalog.Load(root, modes);
            return new(modes, apps, modes.Problems.FirstOrDefault() ?? apps.Problems.FirstOrDefault());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // During a live edit the caller keeps its original package set. A cold start
            // can still run built-in modes and open the editor for the broken file.
            return new(ModeCatalog.Load(root, bundledOnly: true), AppCatalog.Load(root), ModeCatalog.Message(ex));
        }
    }
}

/// <summary>Built entirely off the dispatcher; swapping the catalog drops the old callbacks and shortcut layer together.</summary>
public sealed partial class ModeCatalog
{
    private delegate IReadOnlyList<ModeEffect> Callback(JsonObject context, Func<string, JsonNode?>? query);
    private readonly Dictionary<string, Callback> _calls = new(StringComparer.OrdinalIgnoreCase);
    private sealed record ScriptModule(string FileName, Lazy<LuaWorkspace> Runtime);
    private readonly Dictionary<string, List<ScriptModule>> _listeners = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _serial = new(1, 1);
    private ScriptModule? _placement;
    private readonly List<string> _problems = [];
    public IReadOnlyList<string> Problems => _problems;
    public PluginSet Plugins { get; private set; } = PluginSet.Empty;
    internal int LoadedPluginCount => _pluginScripts.Count(m => m.Runtime.IsValueCreated);
    private readonly List<ScriptModule> _pluginScripts = [];
    public string? PlacementSource { get; private set; }
    public IEnumerable<string> Events => _listeners.Keys;
    private readonly List<ModeCommand> _commands = [];
    private readonly List<Keybinding> _keys = [];
    private readonly List<AppManifest> _apps = [];
    private readonly List<IntentManifest> _intents = [];
    private readonly Dictionary<string, string> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Name, string Text)> _modules = [];
    public bool SameModules(ModeCatalog other) => _modules.SequenceEqual(other._modules);
    public IReadOnlyList<ModeCommand> Commands => _commands;
    public IReadOnlyList<Keybinding> Keys => _keys;
    public IReadOnlyList<AppManifest> Apps => _apps;
    public IReadOnlyList<IntentManifest> Intents => _intents;
    public string? Source(string id) => _sources.GetValueOrDefault(id);
    public bool Listens(string name) => _listeners.ContainsKey(name);
    public bool Contains(string command) => _calls.ContainsKey(command);

    public static ModeCatalog Load(string root, bool bundledOnly = false) => Build(root, bundledOnly, false, PluginSet.Empty);
    internal static ModeCatalog LoadRecovering(string root, PluginSet plugins) => Build(root, false, true, plugins);

    private static ModeCatalog Build(string root, bool bundledOnly, bool recover, PluginSet plugins)
    {
        var catalog = new ModeCatalog();
        var shipped = EmbeddedResources.List("modes").ToDictionary(path => Path.GetFileNameWithoutExtension(path),
            path => (Name: path, Text: EmbeddedResources.Read(path)), StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, (string Name, string Text)>(shipped, StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(root, "modes");
        void Problem(string file, Exception e)
        {
            var problem = $"{file}: {Message(e)}";
            if (!recover) throw new ArgumentException(problem, e);
            catalog._problems.Add(problem);
        }
        void Script(string id, string file)
        {
            try { files[id] = (file, Read(file)); }
            catch (Exception e) when (e is not OutOfMemoryException) { Problem(file, e); }
        }
        if (!bundledOnly && Directory.Exists(dir))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.lua").Order(StringComparer.OrdinalIgnoreCase)) Script(Path.GetFileNameWithoutExtension(file), file);
            foreach (var folder in Directory.EnumerateDirectories(dir).Order(StringComparer.OrdinalIgnoreCase))
            {
                var entry = Path.Combine(folder, "init.lua");
                if (File.Exists(entry)) Script(Path.GetFileName(folder), entry);
            }
            foreach (var file in Directory.EnumerateFiles(dir, "*.jsonc").Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var text = Read(file);
                    var id = catalog.Declare(file, text);
                    if (files.TryGetValue(id, out var script) && !Path.IsPathRooted(script.Name)) files.Remove(id);
                }
                catch (Exception e) when (e is not OutOfMemoryException) { Problem(file, e); }
            }
        }
        // MoonSharp states are independent. Only construction is parallel;
        // conflict resolution and callbacks always follow deterministic order.
        var ordered = files.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        var runtimes = ordered.Select(p => new Lazy<LuaWorkspace>(() => new LuaWorkspace(p.Key + ".lua", p.Value.Text))).ToArray();
        if (runtimes.Length > 2)
            Parallel.ForEach(runtimes, new ParallelOptions { MaxDegreeOfParallelism = 4 }, vm =>
            {
                try { _ = vm.Value; }
                catch (Exception e) when (e is not OutOfMemoryException) { /* Lazy rethrows during ordered registration. */ }
            });
        for (var i = 0; i < ordered.Length; i++)
        {
            var (id, file) = ordered[i];
            try
            {
                if (!AppCatalog.Identifier(id)) throw new ArgumentException("Invalid module ID");
                catalog.Register(new(file.Name, runtimes[i]), PluginIndex.Describe(runtimes[i].Value));
                catalog._modules.Add(file);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Problem(file.Name, e);
                if (shipped.TryGetValue(id, out var original) && !catalog.Contains("mode." + id))
                {
                    var fallback = new Lazy<LuaWorkspace>(() => new LuaWorkspace(id + ".lua", original.Text));
                    catalog.Register(new(original.Name, fallback), PluginIndex.Describe(fallback.Value));
                    catalog._modules.Add(original);
                }
            }
        }
        catalog.AddPlugins(plugins);
        return catalog;
        static string Read(string path) => new FileInfo(path).Length <= 256 * 1024 ? File.ReadAllText(path) : throw new ArgumentException($"{path} is too large");
    }

    private string Declare(string file, string text)
    {
        var mode = JsonSerializer.Deserialize<DeclarativeMode>(text, Jsonc.SerializerOptions);
        if (mode is not { Version: 1, Open.Length: > 0 and <= 32 } || !AppCatalog.Identifier(mode.Id) || string.IsNullOrWhiteSpace(mode.Name) || mode.Open.Any(o => o is null || o.App is null && o.Intent is null))
            throw new ArgumentException("Expected id, name and 1–32 open actions (version 1)");
        AppCatalog.CheckInputs(mode.Inputs);
        foreach (var action in mode.Open) action.Presentation?.Check();
        if (mode.Keys != null && !KeyProfile.Default.TryParse(mode.Keys, out _)) throw new ArgumentException("Invalid keys");
        var templates = mode.Open.Select(Template).ToArray();
        var id = "mode." + mode.Id;
        _sources.Add(id, file);
        _commands.Add(new(id, mode.Name, mode.Keys, mode.Description, true, mode.AllowControl, mode.Inputs));
        if (mode.Keys != null) _keys.Add(new(mode.Keys, id));
        _calls.Add(id, (ctx, _) => templates.Select(t => t(ctx)).ToArray());
        _modules.Add((file, text));
        return mode.Id;
    }

    private void Register(ScriptModule module, PluginIndex data)
    {
        if (data.Placement && _placement != null) throw new ArgumentException($"Tab placement already registered by {PlacementSource}");
        foreach (var command in data.Commands) AppCatalog.CheckInputs(command.Inputs);
        foreach (var app in data.Apps) AppCatalog.CheckApp(app);
        foreach (var intent in data.Intents) AppCatalog.CheckIntent(intent);
        var ids = data.Commands.Select(c => c.Id).Concat(data.Apps.Select(a => "app.open." + a.Id)).Concat(data.Intents.Select(i => "intent.open." + i.Id)).ToArray();
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids) if (!unique.Add(id) || _sources.ContainsKey(id)) throw new ArgumentException($"Duplicate contribution '{id}'");
        foreach (var id in ids) _sources.Add(id, module.FileName);
        if (data.Placement) { _placement = module; PlacementSource = module.FileName; }
        foreach (var command in data.Commands) _calls.Add(command.Id, (ctx, query) => module.Runtime.Value.Invoke(command.Id, ctx, query));
        foreach (var name in data.Events)
        {
            if (!_listeners.TryGetValue(name, out var listeners)) _listeners[name] = listeners = [];
            listeners.Add(module);
        }
        _commands.AddRange(data.Commands);
        _keys.AddRange(data.Bindings);
        _apps.AddRange(data.Apps);
        _intents.AddRange(data.Intents);
    }

    private static readonly Regex Variable = new(@"\{(context|input)\.([\w.-]+)\}", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));

    // A whole value in the input object can carry the caller's actual JSON type. Mixed
    // text and strings such as titles always remain strings. Never expand a value twice.
    private static Func<JsonObject, ModeEffect> Template(OpenBlock request)
    {
        var template = JsonSerializer.SerializeToNode(request with { Input = null }, Jsonc.SerializerOptions)!.AsObject();
        return context =>
        {
            JsonNode Value(Match match)
            {
                var obj = match.Groups[1].Value == "input" ? context["input"] : context;
                return obj?[match.Groups[2].Value] ?? throw new ArgumentException($"Missing {match.Value}");
            }
            string Text(string text) => Variable.Replace(text, match => Value(match).ToString());
            var args = AppCatalog.Transform(template, Text);
            if (request.Input is { } input)
                args["input"] = AppCatalog.TransformValues(input, s => Variable.Match(s) is { Success: true } match && match.Length == s.Length
                    ? Value(match).DeepClone() : Text(s));
            return new("open", args);
        };
    }

    public static string Message(Exception e) => (e as InterpreterException)?.DecoratedMessage ?? e.Message;

    /// <summary>Native creation is synchronous. Do not queue behind another
    /// callback, pump the dispatcher, or run script code on the UI thread.</summary>
    public (TabPosition? Position, string? Error) DecidePlacement(JsonObject snapshot) =>
        PlacementWithinBudget(EvaluatePlacementAsync(snapshot));

    // The UI deadline includes thread-pool scheduling. A late worker still owns
    // the VM until it unwinds, but cannot apply its result to an existing tab.
    internal static (TabPosition? Position, string? Error) PlacementWithinBudget(Task<(TabPosition?, string?)> task) =>
        task.Wait(40) ? task.Result : (null, "Placement exceeded 40 ms");

    internal Task<(TabPosition? Position, string? Error)> EvaluatePlacementAsync(JsonObject snapshot)
    {
        if (_placement is not { } vm) return Task.FromResult<(TabPosition?, string?)>(default);
        if (!_serial.Wait(0)) return Task.FromResult<(TabPosition?, string?)>((null, "Lua is busy"));
        return Task.Run<(TabPosition?, string?)>(() =>
        {
            try { return (vm.Runtime.Value.Decide(snapshot), null); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return (null, Message(ex)); }
            finally { _serial.Release(); }
        });
    }

    // Expand nested modes on the worker, before any action reaches WPF. All nested calls
    // share the same control policy, source, depth, and action limit.
    private IReadOnlyList<ModeEffect> Expand(string id, JsonObject context, CancellationToken token, Func<string, JsonNode?>? query)
    {
        var result = new List<ModeEffect>();
        var remaining = 32;
        var controlled = context["controlled"]?.GetValue<bool>() == true;
        void Append(IEnumerable<ModeEffect> actions, JsonObject ctx, int depth)
        {
            foreach (var action in actions)
            {
                token.ThrowIfCancellationRequested();
                if (--remaining < 0) throw new ArgumentException("Mode action limit exceeded");
                var nestedId = action.Operation switch
                {
                    "mode" => "mode." + action.Arguments["id"],
                    "commands.run" when _calls.ContainsKey(action.Arguments["id"]?.ToString() ?? "") => action.Arguments["id"]!.ToString(),
                    _ => null,
                };
                if (nestedId == null) { result.Add(action); continue; }
                var input = action.Arguments[action.Operation == "mode" ? "input" : "arguments"];
                if (input is not (null or JsonObject)) throw new ArgumentException("Mode input must be an object");
                var nested = ctx.DeepClone().AsObject();
                nested["input"] = input?.DeepClone() ?? new JsonObject();
                Invoke(nestedId, nested, depth + 1);
            }
        }
        void Invoke(string commandId, JsonObject ctx, int depth)
        {
            if (depth > 4) throw new ArgumentException("Mode nesting limit exceeded");
            if (!_calls.TryGetValue(commandId, out var call)) throw new ArgumentException($"Unknown mode command '{commandId}'");
            var command = _commands.First(c => c.Id.Equals(commandId, StringComparison.OrdinalIgnoreCase));
            if (controlled && !command.AllowControl) throw new ArgumentException($"Control disabled for {commandId}");
            var input = ctx["input"] as JsonObject ?? new JsonObject();
            ctx["input"] ??= input;
            AppCatalog.ApplyInputs(commandId, command.Inputs, input);
            Append(call(ctx, query), ctx, depth);
        }
        if (_calls.ContainsKey(id)) Invoke(id, context.DeepClone().AsObject(), 0);
        else if (id.StartsWith("event:") && _listeners.TryGetValue(id[6..], out var listeners))
        {
            foreach (var vm in listeners)
            {
                var start = result.Count;
                try { Append(vm.Runtime.Value.Invoke(id, context, query), context, 0); }
                catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException) && remaining >= 0)
                {
                    result.RemoveRange(start, result.Count - start);
                    result.Add(new("diagnostic", new() { ["text"] = $"{vm.FileName}: {Message(e)}" }));
                }
            }
        }
        else throw new ArgumentException($"Unknown mode command '{id}'");
        return result;
    }

    public async Task<IReadOnlyList<ModeEffect>> InvokeAsync(string id, JsonObject context, CancellationToken token = default,
        Func<string, JsonNode?>? query = null)
    {
        await _serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Expand(id, context, token, query), token).ConfigureAwait(false);
        }
        finally { _serial.Release(); }
    }
}
