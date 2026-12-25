using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OverShell.Core.Git;
using OverShell.Core.Modes;
using OverShell.Core.Tabs;

namespace OverShell.Core.Blocks;

/// <summary>Only installed manifests specify executables. Request input is data, substituted once into individual arguments.</summary>
public sealed partial class AppCatalog
{
    private readonly Dictionary<string, AppManifest> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IntentManifest> _intents = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _problems = [];
    private readonly Dictionary<string, string> _definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _userIntents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _configDirs = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _root;
    public string? Definition(string id) => _definitions.GetValueOrDefault(id);
    public IReadOnlyCollection<AppManifest> Apps => _apps.Values;
    public IReadOnlyCollection<IntentManifest> Intents => _intents.Values;
    public IReadOnlyList<string> Problems => _problems;
    public CompanionSettings Companions { get; private set; } = new();
    public CompanionDefaults Defaults => Companions.Defaults ?? new();
    public BlockSettings Settings { get; private set; } = new();
    public OpenRule[] OpenRules { get; private set; } = [];
    public Func<string, bool> HasHost { get; set; } = _ => false;
    public Func<string, bool> HasExecutable { get; set; } = ExecutableExists;
    public Func<string, string?>? ResolveTool { get; set; }

    public AppCatalog(string root) : this(root, true) { }

    private AppCatalog(string root, bool builtIns)
    {
        _root = root;
        if (!builtIns) return;
        Add(new AppManifest("terminal", "terminal", "Terminal", Provides: ["terminal.open"]));
        Add(new AppManifest("browser", "browser", "Browser", Provides: ["web.browse"], Capabilities: ["navigate", "html.update", "refresh", "back", "forward", "zoomIn", "zoomOut", "zoomReset", "find", "viewport", "suspend", "resume"], Events: ["browser.ready"]));
        Add(new AppManifest("builtin.files", "files", "Files", Provides: ["files.browse", "files.pick"],
            Capabilities: ["files.dragSource", "files.dropTarget", "navigation.directory"], Events: ["selection.changed", "file.opened", "directory.changed"]));
        Add(new AppManifest("builtin.preview", "preview", "Preview", Provides: ["files.preview", "image.view", "markdown.preview", "data.inspect"],
            Capabilities: ["preview.open", "files.dropTarget"]));
        Add(new AppManifest("builtin.diff", "diff", "Working tree changes", Provides: ["git.diff"]));
        foreach (var (host, intent, name) in new[] {
            ("tests", "tests.inspect", "Test results"), ("compare", "image.compare", "Visual comparison"),
            ("log", "logs.view", "Live log"), ("table", "table.view", "Table viewer"), ("database", "database.view", "SQLite explorer"),
            ("code", "code.view", "Source viewer"), ("pdf", "document.view", "PDF document"), ("diagram", "diagram.view", "Mermaid diagram"),
            ("notebook", "notebook.view", "Notebook"), ("http", "http.request", "HTTP client"), ("resources", "resources.view", "Resource monitor") })
        {
            Add(new AppManifest("builtin." + host, host, name, Provides: [intent], Capabilities: host switch
            {
                "compare" => ["refresh"], "resources" => ["refresh", "find"], "http" => [],
                "pdf" or "diagram" => ["refresh", "preview.open"], _ => ["refresh", "find", "preview.open"]
            }));
            Dictionary<string, IntentInput> inputs = host switch
            {
                "compare" => new() { ["before"] = new("path"), ["after"] = new("path") },
                "http" => new() { ["url"] = new("url") }, "resources" => new(),
                "code" => new() { ["path"] = new("path"), ["line"] = new("integer"), ["column"] = new("integer") },
                _ => new() { ["path"] = new("path") }
            };
            Add(new IntentManifest(intent, name, Inputs: inputs, Default: "builtin." + host));
        }
        Add(new AppManifest("builtin.ui", "ui", "Panel", Provides: ["ui.show"], Events: ["submit"], Capabilities: ["ui.update", "ui.data"]));
        Add(new AppManifest("lazygit", "terminal", "LazyGit", Provides: ["git.manage", "git.diff"], Process: new("lazygit"), Cwd: "{context.gitRoot}",
            Instance: new("worktree"), Presentation: new("floating", Width: "90%", Height: "85%")));
        Add(new AppManifest("yazi", "terminal", "Yazi", Provides: ["files.browse", "files.pick"], Process: new("yazi", ["{input.path}"]),
            Adapter: "yazi", Events: ["selection.changed", "directory.changed"], Presentation: new("split", Size: "35%")));
        Add(new AppManifest("neovim", "terminal", "Neovim", Provides: ["files.edit"], Process: new("nvim", ["--", "{input.path}"]), Events: ["file.changed"]));
        foreach (var resource in EmbeddedResources.List("apps"))
            Add(JsonSerializer.Deserialize<AppManifest>(EmbeddedResources.Read(resource), Jsonc.SerializerOptions)!);
        foreach (var (id, name, provider, field, required) in new (string, string, string, string?, bool)[]
        {
            ("terminal.open", "Open a shell", "terminal", null, false), ("web.browse", "Browse a URL", "browser", "url", false),
            ("files.browse", "Browse a directory", "builtin.files", "path", false), ("files.pick", "Pick a file", "builtin.files", "path", false),
            ("files.edit", "Edit a file", "neovim", "path", true), ("files.preview", "Preview a file", "builtin.preview", "path", false),
            ("image.view", "View an image", "builtin.preview", "path", true), ("markdown.preview", "Preview Markdown", "builtin.preview", "path", true),
            ("data.inspect", "Inspect data", "builtin.preview", "path", true), ("git.manage", "Manage a worktree", "lazygit", null, false),
            ("project.inspect", "Open project tools", "project-tools", null, false),
            ("git.diff", "View working tree changes", "builtin.diff", "path", false), ("ui.show", "Show a panel", "builtin.ui", null, false),
        }) Add(new IntentManifest(id, name, Inputs: field is null ? null : new() { [field] = new(field, required) }, Default: provider));
        Intent("files.pick").Inputs!["multiple"] = new("boolean");
        Intent("web.browse").Inputs!["html"] = new("string");
        Intent("web.browse").Inputs!["viewport"] = new("object", Description: "Width and height in CSS pixels (200–4096 per side)");
    }

    public static AppCatalog Load(string root, ModeCatalog? modes = null)
    {
        var catalog = new AppCatalog(root);
        if (modes is not null)
        {
            foreach (var app in modes.Apps)
            {
                catalog.Add(app);
                if (modes.Source("app.open." + app.Id) is { } source) catalog._definitions[app.Id] = source;
            }
            foreach (var intent in modes.Intents) { catalog.Add(intent); catalog._userIntents.Add(intent.Id); }
        }
        foreach (var kind in new[] { "apps", "intents" })
        {
            var dir = Path.Combine(root, kind);
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var path in Directory.EnumerateFiles(dir, "*.jsonc").Order(StringComparer.OrdinalIgnoreCase))
                    Read(path, obj =>
                    {
                        obj["id"] ??= Path.GetFileNameWithoutExtension(path);
                        if (kind == "apps")
                        {
                            var app = obj.Deserialize<AppManifest>(Jsonc.SerializerOptions)!;
                            catalog.Add(app);
                            catalog._definitions[app.Id] = path;
                        }
                        else
                        {
                            var intent = obj.Deserialize<IntentManifest>(Jsonc.SerializerOptions)!;
                            catalog.Add(intent);
                            catalog._userIntents.Add(intent.Id);
                        }
                    });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { catalog._problems.Add(e.Message); }
        }
        var prefs = Path.Combine(root, "settings.jsonc");
        if (File.Exists(prefs)) Read(prefs, obj =>
        {
            if (obj["blocks"] is { } settings) catalog.Settings = settings.Deserialize<BlockSettings>(Jsonc.SerializerOptions)!;
            var blocks = catalog.Settings;
            if (blocks.FloatDim is < 0 or > 1 || blocks.SuspendAfterSeconds is < 0 or > 3600 ||
                blocks.Shortcuts?.Any(p => !Identifier(p.Key) || !Input.KeyProfile.Default.TryParse(p.Value, out _)) == true)
                throw new ArgumentException("Check blocks.floatDim (0–1), suspendAfterSeconds (0–3600) and shortcuts");
            if (obj["openRules"] is { } rules) catalog.OpenRules = CheckRules(rules.Deserialize<OpenRule[]>(Jsonc.SerializerOptions)!);
            if (obj["intents"] is JsonObject defaults)
                foreach (var (id, pref) in defaults)
                {
                    var intent = catalog.Intent(id);
                    catalog._userIntents.Add(id);
                    var provider = pref is JsonObject o ? o["default"]?.GetValue<string>() : pref?.GetValue<string>();
                    catalog.Add(intent with { Default = provider ?? intent.Default, Fallback = (pref as JsonObject)?["fallback"]?.GetValue<string>() ?? intent.Fallback });
                }
        });
        var rules = Path.Combine(root, "companions.jsonc");
        if (File.Exists(rules)) Read(rules, obj => catalog.Companions = CheckCompanions(obj.Deserialize<CompanionSettings>(Jsonc.SerializerOptions)!));
        return catalog;

        void Read(string path, Action<JsonObject> apply)
        {
            try
            {
                if (Jsonc.ReadFile(path, out var error) is not JsonObject obj) throw new ArgumentException(error ?? "Expected a JSON object");
                apply(obj);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException or IOException or UnauthorizedAccessException)
            { catalog._problems.Add($"{Path.GetFileName(path)}: {ex.Message}"); }
        }
    }

    internal static OpenRule[] CheckRules(OpenRule[] rules)
    {
        foreach (var rule in rules)
        {
            if (rule?.Match is null || !Identifier(rule.Intent) || rule.App is not null && !Identifier(rule.App))
                throw new ArgumentException("Each open rule requires a match and an intent");
            if (rule.Presentation is { } placement) CompanionPlacement(placement, "45%");
        }
        return rules;
    }

    internal static CompanionSettings CheckCompanions(CompanionSettings options)
    {
        if (options.Rules?.Any(r => !Identifier(r?.When?.App) || !Identifier(r?.Companion?.Intent) || r!.Companion.Key is not null && !Identifier(r.Companion.Key)) == true)
            throw new ArgumentException("Each rule needs when.app and companion.intent");
        if (options.Defaults is { } d) { CompanionPlacement(d.Placement, d.Width); new Placement(Size: d.Width).Check(); }
        foreach (var rule in options.Rules ?? []) CompanionPlacement(rule.Companion.Placement, "45%");
        return options;
    }

    public AppCatalog WithProject(ProjectTools project)
    {
        var preferred = Companions.Rules ?? [];
        var extra = (project.Companions.Rules ?? []).Where(r => !preferred.Any(u => u.When == r.When));
        var catalog = new AppCatalog(_root, false) { Settings = Settings, HasHost = HasHost, HasExecutable = HasExecutable, ResolveTool = ResolveTool,
            Companions = new(Companions.Defaults ?? project.Companions.Defaults, [..preferred, ..extra]), OpenRules = [..OpenRules, ..project.Rules] };
        foreach (var app in Apps) catalog.Add(app);
        foreach (var intent in Intents) catalog.Add(intent);
        foreach (var pair in _definitions) catalog._definitions.Add(pair.Key, pair.Value);
        foreach (var app in project.Apps.Where(a => !_apps.ContainsKey(a.Id))) catalog.AddProjectApp(app, project);
        foreach (var intent in project.Intents.Where(i => !_userIntents.Contains(i.Id))) catalog.Add(intent);
        foreach (var (id, provider) in project.Preferences.Where(p => !_userIntents.Contains(p.Key)))
            catalog.Add(catalog.Intent(id) with { Default = provider });
        return catalog;
    }

    public void AddProjectApp(AppManifest app, ProjectTools project)
    {
        Add(app);
        _configDirs[app.Id] = Path.Combine(project.Root, ".overshell");
    }

    public static bool Identifier(string? id) => id is { Length: > 0 and <= 96 } && char.IsAsciiLetterOrDigit(id[0]) &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    public void Add(AppManifest app)
    {
        CheckApp(app);
        _apps[app.Id] = app;
        foreach (var id in app.Provides ?? []) _intents.TryAdd(id, new(id));
    }

    internal static void CheckApp(AppManifest app)
    {
        if (!Identifier(app.Id) || !Identifier(app.Host) || app.Provides?.Any(id => !Identifier(id)) == true)
            throw new ArgumentException("Expected app, host and provider IDs");
        if (app.Process?.Validate() is { } error) throw new ArgumentException(error);
        if (app.DataSource?.Validate() is { } problem) throw new ArgumentException(problem);
        if (app.Host != "terminal" && app.Process is not null) throw new ArgumentException("process requires host: terminal");
        if (app.DataSource is not null && app.Host != "ui") throw new ArgumentException("dataSource requires host: ui");
        if (app.BrowserProfile is { } profile && (app.Host != "browser" || !Identifier(profile))) throw new ArgumentException("Invalid browserProfile");
        if (app.Accent is { } color && (color.Length != 7 || color[0] != '#' || !color[1..].All(Uri.IsHexDigit))) throw new ArgumentException("Use #RRGGBB for accent");
        if (app.Host == "layout" && app.Layout is null) throw new ArgumentException("Missing app layout");
        if (app.Instance is { Scope: not ("new" or "global" or "window" or "tab" or "block" or "directory" or "worktree") })
            throw new ArgumentException("Unknown instance scope");
        if (!Enum.IsDefined(app.OnExit)) throw new ArgumentException("Unknown exit policy");
        if (app.Adapter is not (null or "yazi")) throw new ArgumentException("Unknown adapter");
        app.Presentation?.Check();
    }

    public void Add(IntentManifest intent)
    {
        CheckIntent(intent);
        _intents[intent.Id] = intent;
    }

    internal static void CheckIntent(IntentManifest intent)
    {
        if (!Identifier(intent.Id)) throw new ArgumentException("Invalid intent ID");
        CheckInputs(intent.Inputs);
    }

    internal static void CheckInputs(Dictionary<string, IntentInput>? inputs)
    {
        if (inputs == null) return;
        foreach (var (name, field) in inputs)
        {
            if (!Identifier(name) || field?.Type is not ("string" or "path" or "url" or "boolean" or "number" or "integer" or "object" or "array"))
                throw new ArgumentException($"Invalid input schema for '{name}'");
            if (field.Default is { } value) CheckValue(name, field, value);
        }
    }

    public IntentManifest Intent(string id) => _intents.GetValueOrDefault(id) ?? throw new ArgumentException($"Unknown intent '{id}'");
    public AppManifest App(string id) => _apps.GetValueOrDefault(id) ?? throw new ArgumentException($"Unknown app '{id}'");
    public IEnumerable<AppManifest> Providers(string id) => _apps.Values.Where(a => a.Provides?.Contains(id, StringComparer.OrdinalIgnoreCase) == true);
    public static bool BuiltIn(string host) => host is "terminal" or "browser" or "preview" or "files" or "diff" or "ui" or "layout" or
        "tests" or "compare" or "log" or "table" or "database" or "code" or "pdf" or "diagram" or "notebook" or "http" or "resources";
    public bool Available(AppManifest app) => (BuiltIn(app.Host) || HasHost(app.Host)) &&
        (app.Process is null || HasExecutable(Executable(app.Process, ConfigDir(app)))) &&
        (app.DataSource is null || HasExecutable(Executable(app.DataSource, ConfigDir(app))));

    private static bool ExecutableExists(string exe)
    {
        if (Path.IsPathRooted(exe)) return File.Exists(exe);
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Path.Combine(p.Trim(' ', '"'), exe)).Any(p => File.Exists(p) || File.Exists(p + ".exe"));
    }

    private string ConfigDir(AppManifest app) => _configDirs.GetValueOrDefault(app.Id, _root);

    private string Executable(ProcessLaunch process, string configDir)
    {
        var exe = Environment.ExpandEnvironmentVariables(process.Executable.Replace("{configDir}", configDir));
        return exe.Contains('/') || exe.Contains('\\') ? Path.GetFullPath(exe, configDir) : ResolveTool?.Invoke(exe) ?? exe;
    }

    public AppManifest Resolve(string? id, string? intent, BlockContext context)
    {
        if (context.Controlled && !Settings.AllowControl) throw new ArgumentException("Block control is disabled");
        var contract = intent is null ? null : Intent(intent);
        var candidates = contract is null ? [] : Providers(contract.Id).ToArray();
        bool Eligible(AppManifest app) => (!context.Controlled || app.AllowControl) && Available(app);
        if (id is not null)
        {
            var named = App(id);
            if (contract is not null && !candidates.Contains(named)) throw new ArgumentException($"{id} does not provide {intent}");
            if (!Eligible(named)) throw new ArgumentException($"{id} is unavailable. Check its host, executable and control settings.");
            return named;
        }
        if (contract is null) throw new ArgumentException("Specify app or intent");
        var preferred = Settings.WorkspaceDefaults?.GetValueOrDefault(context.Workspace ?? "")?.GetValueOrDefault(contract.Id);
        foreach (var key in new[] { preferred, contract.Default, contract.Fallback })
            if (key is not null && candidates.FirstOrDefault(a => key.Equals(a.Id, StringComparison.OrdinalIgnoreCase) && Eligible(a)) is { } match) return match;
        return candidates.FirstOrDefault(Eligible) ?? throw new ArgumentException($"No available provider for {intent}");
    }

    public static Placement CompanionPlacement(string direction, string size) => (direction is "floating" or "tab" or "detached"
        ? new Placement(direction) : new Placement("split", direction, size)).Check();

    internal static void ApplyInputs(string id, Dictionary<string, IntentInput>? schema, JsonObject input)
    {
        if (schema is not null)
            foreach (var (name, field) in schema)
            {
                if (input[name] is null && field.Default is not null) input[name] = field.Default.DeepClone();
                if (input[name] is not { } value)
                {
                    if (field.Required) throw new ArgumentException($"{id} requires input.{name}");
                    continue;
                }
                CheckValue(name, field, value);
            }
    }

    private static void CheckValue(string name, IntentInput field, JsonNode value)
    {
        var kind = value.GetValueKind();
        if (!(field.Type switch
        {
            "object" => kind == JsonValueKind.Object, "array" => kind == JsonValueKind.Array,
            "boolean" => kind is JsonValueKind.True or JsonValueKind.False, "number" => kind == JsonValueKind.Number,
            "integer" => kind == JsonValueKind.Number && long.TryParse(value.ToString(), out _),
            "url" => kind == JsonValueKind.String && WebPolicy.Allowed(value.ToString(), false),
            _ => kind == JsonValueKind.String && (!field.Required || !string.IsNullOrWhiteSpace(value.ToString()))
        })) throw new ArgumentException($"input.{name} must be {field.Type}");
    }

    public LaunchPlan Plan(OpenBlock request, BlockContext context)
    {
        var app = Resolve(request.App, request.Intent, context);
        var configDir = ConfigDir(app);
        var cwd = Path.GetFullPath(request.Cwd ?? ".", context.Cwd);
        if (context.Controlled) CheckLocal(cwd);
        var root = GitRepository.FindRoot(cwd) ?? cwd;
        var input = Jsonc.Merge(app.Input ?? new JsonObject(), request.Input ?? new())!.AsObject();
        if (request.Intent is { } id) ApplyInputs(id, Intent(id).Inputs, input);
        if (input.Any(p => p.Key.Equals("chooser", StringComparison.OrdinalIgnoreCase) || p.Key.Equals("picker", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Picker state is assigned by the host; use the pick operation");
        if (input["path"] is { } path) input["path"] = Path.GetFullPath(path.GetValue<string>(), cwd);
        else if (app.Host == "files" || app.Provides?.Contains("files.browse") == true || app.Id == "neovim") input["path"] = cwd;
        if (app.Host == "compare")
            foreach (var field in new[] { "before", "after" })
                if (input[field] is { } image) input[field] = Path.GetFullPath(image.GetValue<string>(), cwd);
        if (context.Controlled)
            foreach (var field in new[] { "path", "before", "after" }) if (input[field] is { } file) CheckLocal(Path.GetFullPath(file.GetValue<string>(), cwd));
        if (input["url"] is { } url && !WebPolicy.Allowed(url.GetValue<string>(), context.Controlled && !Settings.AllowRemoteWeb))
            throw new ArgumentException("Expected an allowed HTTP(S) URL. Control requests default to loopback.");
        if (app.Host == "browser")
        {
            if (input["url"] != null && input["html"] != null) throw new ArgumentException("Supply either a URL or inline HTML");
            if (input["viewport"] is { } viewport) WebPolicy.Viewport(viewport.AsObject());
        }
        string Expand(string value) => Placeholder().Replace(value, m => m.Value switch
        {
            "{context.cwd}" => cwd, "{context.gitRoot}" => root, "{context.project}" => new DirectoryInfo(root).Name,
            "{context.block}" => context.Source, "{configDir}" => configDir,
            _ => input[m.Groups[1].Value]?.ToString() ?? throw new ArgumentException($"Missing {m.Value} for {app.Id}")
        });
        var directory = app.Cwd is null ? cwd : Path.GetFullPath(Expand(app.Cwd), cwd);
        if (context.Controlled) CheckLocal(directory);
        ProcessLaunch? ExpandLaunch(ProcessLaunch? launch) => launch is null ? null : new(Executable(launch, configDir), launch.Arguments?.Select(Expand).ToArray());
        var process = ExpandLaunch(app.Process);
        if (app.Id == "neovim" && process is not null && input["line"] is { } line && int.TryParse(line.ToString(), out var row) && row > 0)
        {
            var column = int.TryParse(input["column"]?.ToString(), out var col) ? Math.Max(col, 1) : 1;
            process = process with { Arguments = [$"+call cursor({row},{column})", ..process.Arguments ?? []] };
        }
        if (app.DataSource is not null) app = app with { DataSource = ExpandLaunch(app.DataSource) };
        if (app.DataSource?.Validate() is { } issue) throw new ArgumentException(issue);
        if (process?.Validate() is { } error) throw new ArgumentException(error);
        var placement = request.Presentation ?? (request.Companion is not null ? CompanionPlacement(Defaults.Placement, Defaults.Width) : app.Presentation ?? new());
        var key = request.Companion is { } companion
            ? !Identifier(companion.Key) ? throw new ArgumentException("Invalid companion key") : new BlockLink(context.Source, companion.Key, context.Session, companion.Follow).InstanceKey()
            : InstanceKey(app, context, directory, root);
        if (request.Content is not null && app.Host != "ui") throw new ArgumentException("content requires a UI provider");
        if (key != null && request.Companion is null && _configDirs.ContainsKey(app.Id)) key += ":" + configDir.ToUpperInvariant();
        return new(app, directory, input, placement.Check(), request.New && request.Companion is null ? null : key, request.Title,
            process, request.Content?.DeepClone().AsObject() ?? (app.Content is null ? null : Transform(app.Content, Expand)));
    }

    public static void CheckLocal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith("\\\\", StringComparison.Ordinal)) throw new ArgumentException("Expected a local path");
    }

    [GeneratedRegex(@"\{(?:context\.(?:cwd|gitRoot|project|block)|configDir|input\.([a-zA-Z0-9_.-]+))\}")]
    private static partial Regex Placeholder();

    public static JsonObject Transform(JsonObject obj, Func<string, string> replace) => TransformValues(obj, s => replace(s));

    internal static JsonObject TransformValues(JsonObject obj, Func<string, JsonNode?> replace)
    {
        JsonNode? Copy(JsonNode? node) => node switch
        {
            JsonObject o => new JsonObject(o.Select(pair => KeyValuePair.Create(pair.Key, Copy(pair.Value)))),
            JsonArray a => new JsonArray(a.Select(Copy).ToArray()),
            JsonValue v when v.TryGetValue<string>(out var s) => replace(s),
            _ => node?.DeepClone()
        };
        return Copy(obj)!.AsObject();
    }

    private static string? InstanceKey(AppManifest app, BlockContext context, string directory, string root)
    {
        if (app.Instance is not { Reuse: true } policy || policy.Scope == "new") return null;
        var identity = policy.Scope switch
        {
            "window" => context.Window, "tab" => context.Tab, "block" => context.Source,
            "directory" => Path.TrimEndingDirectorySeparator(directory).ToUpperInvariant(),
            "worktree" => Path.TrimEndingDirectorySeparator(root).ToUpperInvariant(), _ => "*"
        };
        return $"app:{app.Id}:{policy.Scope}:{identity}";
    }
}

public static class WebPolicy
{
    public static (int Width, int Height) Viewport(JsonObject args)
    {
        var width = args["width"]?.GetValue<int>() ?? 0;
        var height = args["height"]?.GetValue<int>() ?? 0;
        if ((width != 0 || height != 0) && (width is < 200 or > 4096 || height is < 200 or > 4096))
            throw new ArgumentException("Use 200–4096 CSS pixels per side, or 0 × 0 to fit the pane");
        return (width, height);
    }

    public static bool Allowed(string? url, bool localOnly) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && (!localOnly || uri.Host is "127.0.0.1" or "localhost" or "[::1]");
}
