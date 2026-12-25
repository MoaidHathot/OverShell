using System.Text.Json.Nodes;

namespace OverShell.Core.Appearance;

/// <summary>
/// Every palette there is: the built-ins shipped under <c>Resources/palettes/</c> and each
/// <c>*.jsonc</c> in the user's <c>palettes\</c> directory - the layouts convention: a file named
/// like a built-in replaces it, any other name adds one. A file can start from another with
/// <c>"extends"</c> (its own name means the built-in it replaces), so a customised palette lists
/// only what it changes. Problems are collected, never thrown: a broken file never leaves the
/// window without colours.
/// </summary>
public sealed class PaletteCatalog
{
    public const string DefaultDark = "rose";

    public const string DefaultLight = "porcelain";

    /// <summary>The order pickers list the built-ins in; other built-ins follow by name, user palettes after them.</summary>
    public static readonly IReadOnlyList<string> BuiltInOrder =
        ["rose", "indigo-dusk", "graphite", "frost", "porcelain", "mocha", "evergreen", "ember", "solstice", "sakura", "classic", "classic-light"];

    private readonly List<PaletteDefinition> _all = [];
    private readonly Dictionary<string, PaletteDefinition> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Entry> _merged = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _problems = [];

    private PaletteCatalog()
    {
    }

    public IReadOnlyList<PaletteDefinition> All => _all;

    public IReadOnlyList<string> Problems => _problems;

    /// <summary>Where user palettes were read from; null for the built-ins only.</summary>
    public string? UserDirectory { get; private init; }

    public PaletteDefinition? Find(string? id) => string.IsNullOrWhiteSpace(id) ? null : _byId.GetValueOrDefault(NormalizeId(id));

    /// <summary>
    /// The palette to show: <paramref name="id"/> when it exists, else the default for the mode -
    /// a misspelt name falls back rather than leaving the chrome uncoloured - with the reason.
    /// </summary>
    public PaletteDefinition Resolve(string? id, bool light, out string? problem)
    {
        problem = null;
        if (Find(id) is { } found)
        {
            return found;
        }

        var fallback = light ? DefaultLight : DefaultDark;
        if (!string.IsNullOrWhiteSpace(id))
        {
            problem = $"palette '{id}' not found (built in: {string.Join(", ", _all.Where(p => p.IsBuiltIn).Select(p => p.Id))}; yours go in {UserDirectory ?? "palettes\\"}); using {fallback}";
        }

        return Find(fallback) ?? _all.FirstOrDefault() ?? Empty(light);
    }

    /// <summary>The same palette with another accent (settings' <c>accent</c>): its derived colours follow, the ones it chose stay.</summary>
    public PaletteDefinition WithAccent(PaletteDefinition palette, PaletteColor accent)
    {
        if (!_merged.TryGetValue(palette.Id, out var entry))
        {
            return palette;
        }

        return PaletteResolver.Resolve(palette.Id, entry.Spec, entry.Source, palette.Name, palette.IsBuiltIn, palette.ReplacesBuiltIn, accent, problems: []);
    }

    /// <summary>File names become ids the way settings and commands write them: lower case, spaces as dashes.</summary>
    public static string NormalizeId(string name) => name.Trim().ToLowerInvariant().Replace(' ', '-');

    public static PaletteCatalog LoadDefaults() => Load(null);

    public static PaletteCatalog Load(string? userDirectory) => Load(userDirectory, Plugins.PluginSet.Empty);
    public static PaletteCatalog Load(string? userDirectory, Plugins.PluginSet plugins)
    {
        var catalog = new PaletteCatalog { UserDirectory = userDirectory };
        var builtIn = new Dictionary<string, Raw>(StringComparer.OrdinalIgnoreCase);
        var user = new Dictionary<string, Raw>(StringComparer.OrdinalIgnoreCase);

        foreach (var resource in EmbeddedResources.List("palettes").Where(r => r.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase)))
        {
            if (catalog.Parse(EmbeddedResources.Read(resource), resource) is { } spec)
            {
                builtIn[NormalizeId(Path.GetFileNameWithoutExtension(resource))] = new Raw(spec, "built-in");
            }
        }

        foreach (var (file, text) in plugins.Contributions("palettes"))
        {
            var id = NormalizeId(Path.GetFileNameWithoutExtension(file));
            if (!builtIn.ContainsKey(id) && catalog.Parse(text, file) is { } spec) user.TryAdd(id, new Raw(spec, file));
        }
        if (userDirectory is not null && Directory.Exists(userDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(userDirectory, "*.jsonc").Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (catalog.Parse(File.ReadAllText(file), file) is { } spec)
                    {
                        user[NormalizeId(Path.GetFileNameWithoutExtension(file))] = new Raw(spec, file);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    catalog._problems.Add($"{file}: {e.Message}");
                }
            }
        }

        var order = BuiltInOrder.Where(builtIn.ContainsKey)
            .Concat(builtIn.Keys.Where(id => !BuiltInOrder.Contains(id, StringComparer.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase))
            .Concat(user.Keys.Where(id => !builtIn.ContainsKey(id)).Order(StringComparer.OrdinalIgnoreCase))
            .ToList();

        foreach (var id in order)
        {
            var entry = catalog.Merge(id, builtIn, user, []);
            var definition = PaletteResolver.Resolve(id, entry.Spec, entry.Source, entry.Name, entry.IsBuiltIn, entry.ReplacesBuiltIn, accentOverride: null, catalog._problems);
            catalog._merged[id] = entry;
            catalog._all.Add(definition);
            catalog._byId[id] = definition;
        }

        return catalog;
    }

    private JsonObject? Parse(string text, string source)
    {
        var node = Jsonc.Parse(text, out var error);
        if (node is JsonObject spec)
        {
            return spec;
        }

        _problems.Add($"{source}: {error ?? "a palette file is one JSON object"}");
        return null;
    }

    /// <summary>A palette's spec with its <c>extends</c> chain merged in, parents first.</summary>
    private Entry Merge(string id, Dictionary<string, Raw> builtIn, Dictionary<string, Raw> user, HashSet<string> visiting)
    {
        var fromUser = user.TryGetValue(id, out var own);
        var raw = fromUser ? own! : builtIn[id];
        return MergeRaw(id, raw, isBuiltIn: !fromUser, replacesBuiltIn: fromUser && builtIn.ContainsKey(id), builtIn, user, visiting);
    }

    private Entry MergeRaw(string id, Raw raw, bool isBuiltIn, bool replacesBuiltIn, Dictionary<string, Raw> builtIn, Dictionary<string, Raw> user, HashSet<string> visiting)
    {
        var name = raw.Spec["name"] is JsonValue n && n.TryGetValue<string>(out var given) && !string.IsNullOrWhiteSpace(given) ? given.Trim() : NameFor(id);
        var parentId = raw.Spec["extends"] is JsonValue e && e.TryGetValue<string>(out var p) && !string.IsNullOrWhiteSpace(p) ? NormalizeId(p) : null;
        var own = (JsonObject)raw.Spec.DeepClone();
        own.Remove("extends");
        if (parentId is null)
        {
            return new Entry(own, raw.Source, name, isBuiltIn, replacesBuiltIn);
        }

        visiting.Add(id);
        Entry? parent = null;
        if (parentId.Equals(id, StringComparison.OrdinalIgnoreCase))
        {
            // A file that extends its own name builds on the built-in it replaces.
            if (builtIn.TryGetValue(id, out var original) && !ReferenceEquals(original, raw))
            {
                parent = MergeRaw(id, original, isBuiltIn: true, replacesBuiltIn: false, builtIn, user, visiting);
            }
            else
            {
                _problems.Add($"{raw.Source}: extends '{parentId}', its own name, but there is no built-in palette of that name to start from");
            }
        }
        else if (visiting.Contains(parentId))
        {
            _problems.Add($"{raw.Source}: extends '{parentId}', which extends it back; ignoring extends");
        }
        else if (user.ContainsKey(parentId) || builtIn.ContainsKey(parentId))
        {
            parent = Merge(parentId, builtIn, user, visiting);
        }
        else
        {
            _problems.Add($"{raw.Source}: extends '{parentId}', which is not a palette; ignoring extends");
        }

        visiting.Remove(id);
        if (parent is null)
        {
            return new Entry(own, raw.Source, name, isBuiltIn, replacesBuiltIn);
        }

        // Name and description belong to a palette, not to its children: a new palette that starts
        // from Rosé is not called Rosé. A file replacing the built-in it extends keeps both.
        var inherited = (JsonObject)parent.Spec.DeepClone();
        if (!parentId.Equals(id, StringComparison.OrdinalIgnoreCase))
        {
            inherited.Remove("name");
            inherited.Remove("description");
        }
        else if (own["name"] is null)
        {
            name = parent.Name;
        }

        var merged = (JsonObject)Jsonc.Merge(inherited, own)!;
        return new Entry(merged, raw.Source, name, isBuiltIn, replacesBuiltIn);
    }

    /// <summary>The name a palette gets when its file gives none: <c>my-rose</c> → <c>My Rose</c>.</summary>
    public static string NameFor(string id) =>
        string.Join(' ', id.Split('-', '_').Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    private static PaletteDefinition Empty(bool light) =>
        PaletteResolver.Resolve(light ? "light" : "dark", new JsonObject { ["kind"] = light ? "light" : "dark" }, "built-in", light ? "Light" : "Dark", isBuiltIn: true, replacesBuiltIn: false, accentOverride: null, problems: []);

    private sealed record Raw(JsonObject Spec, string Source);

    private sealed record Entry(JsonObject Spec, string Source, string Name, bool IsBuiltIn, bool ReplacesBuiltIn);
}
