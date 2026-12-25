using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OverShell.Core.Blocks;
using OverShell.Core.Modes;
using OverShell.Core.Settings;

namespace OverShell.Core.Plugins;

public sealed record InstalledPlugin(string Id, PluginSpec? Spec, PluginPackage? Package, string? Problem = null)
{
    public string Status => Problem != null ? "Error" : Spec?.Enabled != true ? "Disabled" : Package == null ? "Needs review" : "Ready";
    public string Title => Package?.Manifest().Name ?? Id;
    public string Detail => Problem ?? (Package == null ? Spec?.Location ?? "" : $"{Package.Manifest().Version}   ·   {Spec?.Location}");
}

public sealed record PluginSet(IReadOnlyList<InstalledPlugin> All)
{
    public static readonly PluginSet Empty = new([]);
    public IEnumerable<InstalledPlugin> Active => All.Where(p => p.Package != null && p.Spec?.Enabled == true && p.Problem == null);
    public IEnumerable<(string Name, string Text)> Contributions(string section) => Active.SelectMany(p =>
        p.Package!.Files.Where(f => f.Key.StartsWith(section + "/", StringComparison.Ordinal)).Select(f => ($"plugin:{p.Id}/{f.Key}", f.Value)));
}

public sealed record PluginReview(string Id, PluginSpec Spec, PluginPackage Package, PluginPackage? Previous,
    string? OriginalSpec, PluginPin? OriginalPin)
{
    public string Changes => string.Join("\n", Package.Files.Keys.Concat(Previous?.Files.Keys.AsEnumerable() ?? []).Distinct()
        .Order(StringComparer.Ordinal).Select(name => $"{(Previous?.Files.ContainsKey(name) != true ? "+" : !Package.Files.ContainsKey(name) ? "−" : Previous.Files[name] == Package.Files[name] ? " " : "~")} {name}"));
}

/// <summary>One editable JSONC per plugin and one portable lock. Approved snapshots
/// are local to this configuration, not discovered in a project's working tree.</summary>
public sealed class PluginStore
{
    private readonly string _root, _local;
    private string Config => Path.Combine(_root, "plugins");
    private string LockFile => Path.Combine(_root, "plugins.lock.json");
    public static PluginStore For(string config) => new(config, AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path);
    public PluginStore(string config, string state)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(config));
        _local = Path.Combine(state, "plugins", Hash(_root.ToUpperInvariant()));
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private string Snapshot(string id, PluginPin pin) => Path.Combine(_local, Hash(id) + "-" + Hash(Jsonc.Serialize(pin)) + ".json");
    private string Previous(string id) => Path.Combine(_local, Hash(id) + ".previous");
    public bool CanRollback(string id) => File.Exists(Previous(id));
    public string Definition(string id)
    {
        if (!AppCatalog.Identifier(id) || id.EndsWith('.') || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            System.Text.RegularExpressions.Regex.IsMatch(id, @"^(CON|NUL|PRN|AUX|COM\d|LPT\d)(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new ArgumentException("Invalid plugin ID");
        return Path.Combine(Config, id + ".jsonc");
    }

    private static string Read(string path, int limit = 262144)
    {
        var file = new FileInfo(path);
        if (file.Length > limit || (file.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException($"Expected a regular file under {limit} bytes: {path}");
        return File.ReadAllText(path);
    }
    private static T Parse<T>(string text) where T : class => JsonSerializer.Deserialize<T>(text, Jsonc.SerializerOptions) ?? throw new InvalidDataException("Expected a JSON object");
    private SortedDictionary<string, PluginPin> Pins()
    {
        var map = new SortedDictionary<string, PluginPin>(StringComparer.Ordinal);
        if (File.Exists(LockFile))
            foreach (var (id, pin) in Parse<Dictionary<string, PluginPin>>(Read(LockFile)))
                map.Add(id, pin ?? throw new InvalidDataException("Invalid plugins.lock.json"));
        return map;
    }

    private PluginPackage? Approved(string id, PluginPin? pin)
    {
        if (pin == null || !File.Exists(Snapshot(id, pin))) return null;
        var package = Parse<PluginPackage>(Read(Snapshot(id, pin), 20 * 1024 * 1024));
        if (package.Pin != pin) throw new InvalidDataException("Package revision mismatch");
        package.Verify(id);
        return package;
    }

    // No HTTP, git, discovery of local source directories, or execution here.
    public PluginSet Discover()
    {
        if (!Directory.Exists(Config)) return PluginSet.Empty;
        try
        {
            var paths = Directory.GetFiles(Config, "*.jsonc").Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Length > 128) throw new InvalidDataException("At most 128 plugins can be enabled");
            var pins = Pins();
            var entries = new InstalledPlugin[paths.Length];
            void Inspect(int n)
            {
                var id = Path.GetFileNameWithoutExtension(paths[n]);
                PluginSpec? spec = null;
                try
                {
                    spec = Parse<PluginSpec>(Read(Definition(id)));
                    spec.Validate();
                    var pin = pins.GetValueOrDefault(id);
                    var package = spec.Enabled && pin?.Source == spec.Location && pin.Version == spec.Version ? Approved(id, pin) : null;
                    package?.Options(spec);
                    entries[n] = new(id, spec, package);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { entries[n] = new(id, spec, null, ex.Message); }
            }
            if (paths.Length > 2) Parallel.For(0, paths.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, Inspect);
            else for (var i = 0; i < paths.Length; ++i) Inspect(i);
            return new(entries);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return new([new("plugins", null, null, e.Message)]); }
    }

    public async Task<PluginReview> InstallAsync(string source, string? version, CancellationToken cancel = default)
    {
        var spec = source.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? new PluginSpec(Source: source, Version: version) : new PluginSpec(Path: source.StartsWith('~') ? source : Path.GetFullPath(source), Version: version);
        var package = await PluginSource.Fetch(spec, _root, null, cancel).ConfigureAwait(false);
        var id = package.Manifest().Id;
        if (File.Exists(Definition(id))) throw new ArgumentException($"{id} is already declared. Use update.");
        package.Options(spec);
        return new(id, spec, package, null, null, Pins().GetValueOrDefault(id));
    }

    public async Task<PluginReview> PrepareAsync(string id, string operation, CancellationToken cancel = default)
    {
        var text = Read(Definition(id));
        var spec = Parse<PluginSpec>(text);
        spec.Validate();
        var pin = Pins().GetValueOrDefault(id);
        PluginPackage? current;
        try { current = Approved(id, pin); }
        catch (Exception e) when (operation == "update" && e is IOException or ArgumentException or InvalidDataException or JsonException)
        { current = null; } // Repair a bad local copy from a fresh, reviewed source.
        var target = operation switch
        {
            "rollback" => File.Exists(Previous(id)) ? Parse<PluginPin>(Read(Previous(id))) : throw new ArgumentException("No previous version here"),
            "sync" when pin?.Source == spec.Location && pin.Version == spec.Version => pin,
            "sync" or "update" => null,
            _ => throw new ArgumentException("Choose sync, update or rollback")
        };
        if (target != null && (target.Source != spec.Location || target.Version != spec.Version)) throw new ArgumentException("Restore the earlier plugin declaration first");
        var next = Approved(id, target) ?? await PluginSource.Fetch(spec, _root, target, cancel).ConfigureAwait(false);
        if (target != null && target != next.Pin) throw new InvalidDataException("The downloaded content differs from the lock. Use update to review the new version.");
        next.Verify(id);
        next.Options(spec);
        return new(id, spec, next, current, text, pin);
    }

    // Called only after the user accepts this exact in-memory snapshot. No
    // re-download, no VM evaluation during preview and no code in dotfiles.
    public void Accept(PluginReview review)
    {
        var (id, spec, package, previous, original, pin) = review;
        package.Verify(id);
        var options = package.Options(spec);
        var index = new Dictionary<string, PluginIndex>();
        foreach (var file in package.Files.Keys.Where(n => n.StartsWith("modes/") && n.EndsWith(".lua")))
            index.Add(file, PluginIndex.Describe(new LuaWorkspace(file, package.Files[file], new(id, spec, package), options)));
        var indexed = package with { Index = index };
        var entry = new InstalledPlugin(id, spec, indexed);
        ModeCatalog.ValidatePlugin(entry);
        var set = new PluginSet([entry]);
        // Use the actual loaders on the isolated contribution before committing
        // a revision. An invalid theme or layout must not strand the user's UI.
        foreach (var (section, load) in new (string, Func<IReadOnlyList<string>>)[]
        {
            ("layouts", () => Layout.LayoutCatalog.Load(null, set).Problems),
            ("agents", () => Agents.AgentRules.Load(null, set).Problems),
            ("palettes", () => Appearance.PaletteCatalog.Load(null, set).Problems)
        })
            if (set.Contributions(section).Any() && load().FirstOrDefault() is { } problem) throw new ArgumentException(problem);
        var serialized = Jsonc.Serialize(indexed);
        if (Encoding.UTF8.GetByteCount(serialized) > 20 * 1024 * 1024) throw new InvalidDataException("Plugin index too large");
        Edit(pins =>
        {
            var path = Definition(id);
            if (pins.GetValueOrDefault(id) != pin || original != (File.Exists(path) ? Read(path) : null))
                throw new IOException("Plugin configuration changed. Review again.");
            Write(Snapshot(id, package.Pin), serialized);
            if (previous != null && previous.Pin != package.Pin) Write(Previous(id), Jsonc.Serialize(previous.Pin));
            pins[id] = package.Pin;
            Write(LockFile, Jsonc.Serialize(pins));
            if (original == null) Write(path, Jsonc.Serialize(spec), false);
        });
    }

    public void Configure(string id, bool enabled) => Set(id, ["enabled"], enabled ? "true" : "false");
    public void SetOption(string id, string option, string json) => Set(id, ["options", option], json);

    private void Set(string id, string[] keys, string json) => Edit(pins =>
    {
        var file = Definition(id);
        var text = Read(file);
        var next = JsoncEdit.Set(text, keys, json, out var issue) ?? throw new ArgumentException(issue);
        if (keys.Length == 2) (Approved(id, pins.GetValueOrDefault(id)) ?? throw new ArgumentException("Review the plugin first")).Options(Parse<PluginSpec>(next));
        if (text != Read(file)) throw new IOException("Declaration changed. Retry the edit.");
        Write(file, next);
    });

    public void Remove(string id) => Edit(pins =>
    {
        var path = Definition(id);
        if (!File.Exists(path)) throw new ArgumentException($"No declaration for {id}");
        File.Delete(path);
        if (pins.Remove(id)) Write(LockFile, Jsonc.Serialize(pins));
        foreach (var snapshot in Directory.EnumerateFiles(_local, Hash(id) + "-*.json")) File.Delete(snapshot);
        File.Delete(Previous(id));
    });

    private void Edit(Action<SortedDictionary<string, PluginPin>> change)
    {
        Directory.CreateDirectory(_local);
        Directory.CreateDirectory(Config);
        using var editor = new Mutex(false, @"Local\OverShell-plugins-" + Hash(_root.ToUpperInvariant()));
        try { if (!editor.WaitOne(2000)) throw new IOException("Plugins are being updated in another window"); }
        catch (AbandonedMutexException) { }
        try { change(Pins()); }
        finally { editor.ReleaseMutex(); }
    }

    private static void Write(string path, string text, bool overwrite = true)
    {
        var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(staging, text.ReplaceLineEndings("\n").TrimEnd() + "\n");
            File.Move(staging, path, overwrite);
        }
        finally { File.Delete(staging); }
    }
}
