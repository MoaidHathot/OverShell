using System.Text.Json;
using System.Text.Json.Nodes;
using MoonSharp.Interpreter;
using OverShell.Core.Blocks;
using OverShell.Core.Input;
using OverShell.Core.Plugins;
using OverShell.Core.Tabs;

namespace OverShell.Core.Modes;

public sealed record ModeCommand(string Id, string Title, string? Keys, string? Description, bool Mode, bool AllowControl = true,
    Dictionary<string, IntentInput>? Inputs = null);
public sealed record ModeEffect(string Operation, JsonObject Arguments);

/// <summary>One Lua state per installed file. A callback builds a bounded batch of data-only
/// requests. No dispatcher, reflection, type registration or native host references enter Lua.</summary>
public sealed class LuaWorkspace
{
    private readonly Script _script = new(CoreModules.Preset_HardSandbox);
    private readonly Dictionary<string, DynValue> _handlers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ModeCommand> _commands = [];
    private readonly List<AppManifest> _apps = [];
    private readonly List<IntentManifest> _intents = [];
    private readonly List<Keybinding> _bindings = [];
    private List<ModeEffect>? _batch;
    private JsonObject? _snapshot;
    private Func<string, JsonNode?>? _query;
    private int _reads;
    private DynValue? _placement;
    public bool HasPlacement => _placement != null;
    private static readonly Lazy<string> Library = new(() => EmbeddedResources.Read("lua/workspace.lua"));
    private int _nodes;
    private int _characters;
    public IReadOnlyList<ModeCommand> Commands => _commands;
    public IReadOnlyList<AppManifest> Apps => _apps;
    public IReadOnlyList<IntentManifest> Intents => _intents;
    public IReadOnlyList<Keybinding> Bindings => _bindings;
    public IEnumerable<string> Events => _handlers.Keys.Where(k => k.StartsWith("event:")).Select(k => k[6..]);
    public string FileName { get; }

    public LuaWorkspace(string fileName, string source) : this(fileName, source, null, null) { }

    internal LuaWorkspace(string fileName, string source, InstalledPlugin? plugin, JsonObject? options)
    {
        FileName = fileName;
        if (source.Length > 128 * 1024) throw new ArgumentException("Lua file exceeds 128K");
        var sdk = new Table(_script);
        var mode = new Table(_script);
        var apps = new Table(_script);
        var intents = new Table(_script);
        var keys = new Table(_script);
        var companions = new Table(_script);
        _script.Globals["overshell"] = sdk;
        sdk["version"] = 1;
        sdk["mode"] = mode;
        sdk["app"] = apps;
        sdk["intent"] = intents;
        sdk["keymap"] = keys;
        sdk["companion"] = companions;
        mode["register"] = (Action<Table>)(t => Register(t, true));
        mode["open"] = (Action<Table>)(t => Effect("mode", t));
        foreach (var action in new[] { "show", "hide", "toggle" })
            mode[action] = (Action<string>)(id => Emit("presentation", new() { ["id"] = id, ["action"] = action }));
        sdk["command"] = (Action<Table>)(t => Register(t, false));
        sdk["on"] = (Action<string, DynValue>)((name, fn) => Handler("event:", name, fn));
        sdk["notify"] = (Action<string>)(text => Emit("notify", new() { ["text"] = text }));
        sdk["open"] = (Action<Table>)(t => Effect("open", t));
        sdk["smart"] = (Action<Table>)(t => Effect("smart", t));
        sdk["manage"] = (Action<Table>)(t => Effect("manage", t));
        sdk["pick"] = (Action<Table>)(t => Effect("pick", t));
        sdk["feedback"] = (Action<Table>)(t => Effect("feedback", t));
        sdk["task"] = (Action<string>)(id => Emit("task", new() { ["id"] = id }));
        sdk["project"] = (Action<string>)(id => Emit("project", new() { ["id"] = id }));
        sdk["ui"] = (Action<Table>)(t => { var obj = Object(t); obj["intent"] = "ui.show"; Emit("open", obj); });
        companions["open"] = (Action<Table>)(t =>
        {
            var obj = Object(t);
            var link = new JsonObject();
            foreach (var field in new[] { "key", "of", "follow" })
                if (obj.Remove(field, out var value)) link[field] = value;
            obj["companion"] = link;
            Emit("open", obj);
        });
        apps["open"] = (Action<string>)(name => Emit("open", new() { ["app"] = name }));
        apps["toggle"] = (Action<string>)(name => Emit("toggle", new() { ["app"] = name }));
        intents["register"] = (Action<Table>)(t =>
        {
            Loading();
            _intents.Add(Object(t).Deserialize<IntentManifest>(Jsonc.SerializerOptions)!);
        });
        apps["register"] = (Action<Table>)(t =>
        {
            Loading();
            var obj = Object(t);
            if (obj.Remove("executable", out var exe))
            {
                obj["host"] ??= "terminal";
                obj.Remove("arguments", out var argv);
                obj["process"] = new JsonObject { ["executable"] = exe, ["arguments"] = argv };
            }
            if (obj.Remove("scope", out var scope)) obj["instance"] = new JsonObject { ["scope"] = scope };
            if (obj["presentation"] is JsonValue value) obj["presentation"] = new JsonObject { ["mode"] = value.ToString() };
            _apps.Add(obj.Deserialize<AppManifest>(Jsonc.SerializerOptions)!);
        });
        keys["set"] = (Action<string, DynValue>)((chord, action) =>
        {
            Loading();
            var id = action.String;
            if (action.Type == DataType.Function)
            {
                id = $"lua.{Path.GetFileNameWithoutExtension(fileName)}.key{_bindings.Count}";
                Handler("", id, action);
                _commands.Add(new(id, $"Shortcut: {chord}", null, null, false));
            }
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("keymap.set requires a function or command ID");
            _bindings.Add(new(Chord(chord), id));
        });
        // Lua modules are installed code, not terminal input. Keep library access explicit.
        _script.Globals["print"] = DynValue.Nil;
        _script.Globals["collectgarbage"] = DynValue.Nil;
        // Only snapshots and data effects cross this boundary. The helper
        // functions are captured privately by the bundled library.
        var callUi = Run(_script.LoadString(Library.Value, null, "overshell/sdk"),
            DynValue.FromObject(_script, (Func<string, DynValue>)ReadSnapshot),
            DynValue.FromObject(_script, (Action<string, Table>)Effect),
            DynValue.FromObject(_script, (Action<DynValue>)RegisterPlacement));
        sdk.Get("ui").Table.MetaTable = new Table(_script) { ["__call"] = callUi };
        if (plugin?.Package is { } package)
        {
            // Options are for callbacks; registration must be independent of
            // user settings so the approved index remains valid after edits.
            var api = new Table(_script);
            api["id"] = plugin.Id;
            api["version"] = package.Manifest().Version;
            api["options"] = (Func<DynValue>)(() => _snapshot == null ? throw new InvalidOperationException("Read plugin options inside a callback") : ToLua(options));
            sdk["plugin"] = api;
            var libraries = new Table(_script);
            foreach (var (path, text) in package.Files.Where(p => p.Key.StartsWith("lib/", StringComparison.Ordinal)))
                libraries[Path.GetFileNameWithoutExtension(path)] = _script.LoadString(text, null, path);
            // Require stays inside the same coroutine and instruction budget.
            Run(_script.LoadString("""
                local modules, loaded, loading = ..., {}, {}
                function require(name)
                  if loaded[name] ~= nil then return loaded[name] end
                  assert(modules[name], 'No such package library: ' .. name)
                  assert(not loading[name], 'Recursive library: ' .. name)
                  loading[name] = true
                  local value = modules[name](name)
                  loading[name] = nil
                  if value == nil then value = true end
                  loaded[name] = value
                  return value
                end
                """, null, "overshell/modules"), DynValue.NewTable(libraries));
        }
        Run(_script.LoadString(source, null, fileName));
    }

    private DynValue ReadSnapshot(string key)
    {
        if (_snapshot == null) throw new InvalidOperationException("Workspace queries require a callback");
        if (++_reads > 128) throw new InvalidOperationException("Lua snapshot query limit exceeded; keep the list in a local variable");
        return ToLua(_snapshot[key] ?? _query?.Invoke(key));
    }

    private void RegisterPlacement(DynValue callback)
    {
        Loading();
        if (_placement != null || callback.Type != DataType.Function) throw new ArgumentException("Register one tab placement function");
        _placement = callback;
    }

    internal TabPosition? Decide(JsonObject context)
    {
        if (_placement == null) return null;
        _snapshot = context;
        _nodes = _characters = _reads = 0;
        try
        {
            var result = Run(_placement, ToLua(context));
            return result.IsNil() ? null : TabPosition.Parse(FromLua(result, 0));
        }
        finally { _snapshot = null; }
    }

    private static string Chord(string text)
    {
        return KeyProfile.Default.TryParse(text, out _) ? KeyProfile.Normalize(text) : throw new ArgumentException($"Invalid key sequence: {text}");
    }

    private void Loading()
    {
        if (_snapshot is not null || _handlers.Count + _apps.Count + _intents.Count + _bindings.Count + (HasPlacement ? 1 : 0) >= 128)
            throw new ArgumentException("Register up to 128 contributions during module load");
    }

    private void Register(Table table, bool mode)
    {
        var id = table.Get("id").String;
        if (table.Get("version") is not ({ Type: DataType.Number, Number: 1 } or { Type: DataType.Nil })) throw new ArgumentException("Unsupported SDK version");
        if (table.Get("allowControl").Type is not (DataType.Boolean or DataType.Nil)) throw new ArgumentException("allowControl must be a boolean");
        if (table.Get("inputs").Type is not (DataType.Table or DataType.Nil)) throw new ArgumentException("inputs must be a table");
        if (table.Get("keys").Type is not (DataType.String or DataType.Nil)) throw new ArgumentException("keys must be a key sequence");
        if (!AppCatalog.Identifier(id)) throw new ArgumentException("Invalid mode or command ID");
        var command = mode ? "mode." + id : "lua." + id;
        Handler("", command, table.Get("run"));
        var keys = table.Get("keys").String;
        if (keys is not null) _bindings.Add(new(Chord(keys), command));
        var inputs = table.Get("inputs").Table is { } fields ? Object(fields).Deserialize<Dictionary<string, IntentInput>>(Jsonc.SerializerOptions) : null;
        _commands.Add(new(command, table.Get("name").String ?? id, keys, table.Get("description").String, mode,
            table.Get("allowControl") is not { Type: DataType.Boolean, Boolean: false }, inputs));
    }

    private void Handler(string prefix, string name, DynValue fn)
    {
        Loading();
        if (!AppCatalog.Identifier(name) || fn.Type != DataType.Function || !_handlers.TryAdd(prefix + name, fn))
            throw new ArgumentException($"Invalid or duplicate Lua handler '{name}'");
    }

    private DynValue Run(DynValue function, params DynValue[] args)
    {
        var coroutine = _script.CreateCoroutine(function).Coroutine;
        coroutine.AutoYieldCounter = 100000;
        var result = coroutine.Resume(args);
        if (result.Type == DataType.YieldRequest || coroutine.State != CoroutineState.Dead)
            throw new InvalidOperationException("Lua instruction budget exceeded");
        return result;
    }

    public IReadOnlyList<ModeEffect> Invoke(string id, JsonObject context, Func<string, JsonNode?>? query = null)
    {
        if (!_handlers.TryGetValue(id, out var fn)) throw new ArgumentException($"Unknown callback '{id}'");
        _batch = [];
        _snapshot = context;
        _query = query;
        _nodes = _characters = _reads = 0;
        try { Run(fn, ToLua(context)); return _batch; }
        finally { _query = null; _batch = null; _snapshot = null; }
    }

    private void Effect(string op, Table args) => Emit(op, Object(args));
    private void Emit(string op, JsonObject args)
    {
        if (_batch is null) throw new InvalidOperationException("Actions must run inside a command or event");
        if (_batch.Count >= 32 || args.ToJsonString().Length > 131072) throw new InvalidOperationException("Lua action limit exceeded");
        _batch.Add(new(op, args));
    }

    private JsonObject Object(Table table) => FromLua(DynValue.NewTable(table), 0)!.AsObject();

    private JsonNode? FromLua(DynValue value, int depth)
    {
        if (++_nodes > 4096 || depth > 20) throw new ArgumentException("Cyclic or oversized Lua value");
        switch (value.Type)
        {
            case DataType.Nil: case DataType.Void: return null;
            case DataType.Boolean: return value.Boolean;
            // JsonValue<double>.GetValue<int>() throws even for exact integers (viewport, line, timeout).
            case DataType.Number when double.IsInteger(value.Number) && value.Number is >= int.MinValue and <= int.MaxValue: return (int)value.Number;
            case DataType.Number when double.IsFinite(value.Number): return value.Number;
            case DataType.String:
                if ((_characters += value.String.Length) > 262144) throw new ArgumentException("Oversized Lua value");
                return value.String;
            case DataType.Table:
                var t = value.Table;
                if (t.Length > 0)
                {
                    if (t.Length > 4096 || t.Pairs.Any(p => p.Key.Type != DataType.Number || p.Key.Number < 1 || p.Key.Number > t.Length || !double.IsInteger(p.Key.Number)))
                        throw new ArgumentException("Use a dense Lua array or a string-keyed object");
                    var array = new JsonArray();
                    for (var i = 1; i <= t.Length; i++)
                    {
                        var item = t.Get(i);
                        if (item.IsNil()) throw new ArgumentException("Lua arrays must be dense");
                        array.Add(FromLua(item, depth + 1));
                    }
                    return array;
                }
                var obj = new JsonObject();
                foreach (var p in t.Pairs) obj.Add(p.Key.String ?? throw new ArgumentException("Object keys must be strings"), FromLua(p.Value, depth + 1));
                return obj;
            default: throw new ArgumentException($"Unsupported Lua value: {value.Type}");
        }
    }

    private DynValue ToLua(JsonNode? node)
    {
        if (node is null) return DynValue.Nil;
        if (node is JsonObject obj)
        {
            var table = new Table(_script);
            foreach (var (key, value) in obj) table.Set(key, ToLua(value));
            return DynValue.NewTable(table);
        }
        if (node is JsonArray array)
        {
            var table = new Table(_script);
            foreach (var value in array) table.Append(ToLua(value));
            return DynValue.NewTable(table);
        }
        return node.GetValueKind() switch
        {
            JsonValueKind.True or JsonValueKind.False => DynValue.NewBoolean(node.GetValue<bool>()),
            JsonValueKind.Number => DynValue.NewNumber(node.Deserialize<double>()),
            _ => DynValue.NewString(node.ToString())
        };
    }
}
