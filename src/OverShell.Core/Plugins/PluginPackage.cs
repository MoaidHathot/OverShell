using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OverShell.Core.Blocks;
using OverShell.Core.Input;
using OverShell.Core.Modes;

namespace OverShell.Core.Plugins;

public sealed record PluginSpec(string? Source = null, string? Path = null, string? Version = null,
    bool Enabled = true, JsonObject? Options = null)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Location => Source ?? Path ?? "";
    internal void Validate()
    {
        if ((Source == null) == (Path == null) || string.IsNullOrWhiteSpace(Location) || Location.Any(char.IsControl))
            throw new ArgumentException("Choose one GitHub source or local path");
        if (Version != null && (Path != null || Version.Length is 0 or > 160 || Version.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-._/".Contains(c)) || Version.Contains("..")))
            throw new ArgumentException("Use a Git branch, tag or commit for version");
        if (Source != null) PluginSource.GitHub(Source);
    }
}

public sealed record PluginManifest(string Id, string Name, string Version, string? Description = null,
    string? MinOverShell = null, Dictionary<string, IntentInput>? Options = null, int Schema = 1);

public sealed record PluginPin(string Source, string? Version, string Revision, string Digest);

// Registration is a data-only index generated locally after approval. Installed
// modules don't need a VM until their first action, event or placement query.
public sealed record PluginIndex(ModeCommand[] Commands, Keybinding[] Bindings, AppManifest[] Apps, IntentManifest[] Intents,
    string[] Events, bool Placement)
{
    internal static PluginIndex Describe(LuaWorkspace module) => new([..module.Commands], [..module.Bindings], [..module.Apps],
        [..module.Intents], [..module.Events], module.HasPlacement);
}

public sealed record PluginPackage(PluginPin Pin, Dictionary<string, string> Files, Dictionary<string, PluginIndex> Index)
{
    private PluginManifest? _manifest;
    // Literal hints only. Never run a script to populate its own trust dialog.
    private static readonly Regex Literal = new("""(?:\b(?<field>id|name|keys|executable)\s*=|(?<hook>\.on|\.set)\s*\()\s*['"](?<value>[^'"\r\n]{1,128})['"]""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(500));

    public string Summary()
    {
        var manifest = Manifest();
        var details = new StringBuilder(manifest.Description).AppendLine().AppendLine();
        foreach (var (name, text) in Files.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (name == "plugin.jsonc") continue;
            details.AppendLine(name);
            if (name.EndsWith(".lua"))
            {
                var found = Literal.Matches(text).Take(24);
                foreach (Match match in found)
                {
                    var label = match.Groups["hook"].Value switch { ".on" => "event", ".set" => "keys", _ => match.Groups["field"].Value };
                    details.AppendLine($"  {label,-11} {match.Groups["value"].Value}");
                }
            }
            else if (Jsonc.Parse(text, out _) is JsonObject obj)
                foreach (var key in new[] { "id", "name", "keys", "host", "process", "launch", "dataSource" })
                    if (obj[key] != null) details.AppendLine($"  {key}: {obj[key]}");
        }
        if (manifest.Options is { Count: > 0 } options)
        {
            details.AppendLine().AppendLine("Options");
            foreach (var (key, value) in options)
                details.AppendLine($"  {value.Label ?? key}  ·  {value.Default?.ToString() ?? value.Type}");
        }
        return details.AppendLine().Append("Names found in source. Open each file to review its full behavior.").ToString();
    }

    public PluginManifest Manifest()
    {
        if (_manifest != null) return _manifest;
        if (!Files.TryGetValue("plugin.jsonc", out var text)) throw new ArgumentException("Expected plugin.jsonc at the package root");
        var info = JsonSerializer.Deserialize<PluginManifest>(text, Jsonc.SerializerOptions);
        if (info == null || info.Schema != 1 || !AppCatalog.Identifier(info.Id) || string.IsNullOrWhiteSpace(info.Name) || string.IsNullOrWhiteSpace(info.Version))
            throw new ArgumentException("plugin.jsonc needs an id, name and version (schema 1)");
        if (info.MinOverShell != null && (!Version.TryParse(info.MinOverShell, out var minimum) || minimum > typeof(PluginPackage).Assembly.GetName().Version))
            throw new ArgumentException($"{info.Name} needs OverShell {info.MinOverShell} or later");
        AppCatalog.CheckInputs(info.Options);
        if (info.Options?.Values.Any(o => o.Type is not ("string" or "boolean" or "number" or "integer")) == true)
            throw new ArgumentException("Plugin options are string, boolean, integer or number");
        return _manifest = info;
    }

    public JsonObject Options(PluginSpec spec)
    {
        var manifest = Manifest();
        var args = spec.Options?.DeepClone().AsObject() ?? new();
        foreach (var item in args)
            if (manifest.Options?.ContainsKey(item.Key) != true) throw new ArgumentException($"Unknown {manifest.Id} option: {item.Key}");
        AppCatalog.ApplyInputs(manifest.Id, manifest.Options, args);
        return args;
    }

    internal void Verify(string id)
    {
        if (Manifest().Id != id || Files.Count > 128 || Files.Keys.Any(k => !PluginSource.Included(k)) || Pin.Digest != Digest(Files))
            throw new InvalidDataException($"{id}: the package changed. Review it again.");
    }

    internal static string Digest(Dictionary<string, string> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, text) in files.OrderBy(p => p.Key, StringComparer.Ordinal))
            hash.AppendData(Encoding.UTF8.GetBytes($"{name.Length}:{name}{text.Length}:{text}"));
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

/// <summary>Download only on explicit install/sync/update. Never check out a
/// repository or extract arbitrary files; the only install unit is bounded text.</summary>
internal static class PluginSource
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 32 * 1024 * 1024 };
    static PluginSource() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("OverShell-plugins/1");

    internal static (string Repository, string Folder) GitHub(string source)
    {
        const string prefix = "github.com/";
        if (source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) source = source[8..];
        if (!source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use github.com/owner/repository[/folder]");
        var parts = source[prefix.Length..].TrimEnd('/').Split('/');
        if (parts.Length < 2 || parts.Any(p => !AppCatalog.Identifier(p))) throw new ArgumentException("Invalid GitHub repository or folder");
        return ($"{parts[0]}/{parts[1]}", parts.Length == 2 ? "" : string.Join('/', parts.Skip(2)) + "/");
    }

    internal static bool Included(string path)
    {
        if (path == "plugin.jsonc") return true;
        var parts = path.Split('/');
        return parts.Length == 2 && AppCatalog.Identifier(Path.GetFileNameWithoutExtension(parts[1])) &&
            (parts[0] is "lib" or "modes" && parts[1].EndsWith(".lua", StringComparison.Ordinal) ||
             parts[0] is "modes" or "apps" or "intents" or "palettes" or "layouts" or "agents" && parts[1].EndsWith(".jsonc", StringComparison.Ordinal));
    }

    internal static async Task<PluginPackage> Fetch(PluginSpec spec, string config, PluginPin? pin, CancellationToken cancel)
    {
        spec.Validate();
        if (spec.Path != null)
        {
            var path = spec.Path.StartsWith("~/") || spec.Path.StartsWith("~\\") ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), spec.Path[2..]) : spec.Path;
            var root = Path.GetFullPath(path, config);
            AppCatalog.CheckLocal(root);
            static bool Regular(string p) => (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0;
            if (!Directory.Exists(root) || !Regular(root)) throw new ArgumentException("Choose a local plugin directory");
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
            var files = Directory.EnumerateFiles(root, "*", options).Select(p => (Path.GetRelativePath(root, p).Replace('\\', '/'), (Func<Stream>)(() => File.OpenRead(p))));
            return Collect(spec, "local", files, cancel);
        }
        var (repo, folder) = GitHub(spec.Source!);
        var commit = pin?.Revision ?? spec.Version ?? "HEAD";
        if (!IsCommit(commit))
        {
            if (pin != null) throw new InvalidDataException("Expected full commit id in plugins.lock.json");
            var response = await Http.GetStringAsync($"https://api.github.com/repos/{repo}/commits/{Uri.EscapeDataString(commit)}", cancel).ConfigureAwait(false);
            commit = JsonNode.Parse(response)?["sha"]?.ToString() ?? "";
            if (!IsCommit(commit)) throw new InvalidDataException("Could not resolve GitHub revision");
        }
        var archive = await Http.GetByteArrayAsync($"https://codeload.github.com/{repo}/zip/{commit}", cancel).ConfigureAwait(false);
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        return FromZip(spec, commit, folder, zip, cancel);
        static bool IsCommit(string s) => s.Length == 40 && s.All(char.IsAsciiHexDigit);
    }

    internal static PluginPackage FromZip(PluginSpec spec, string commit, string folder, ZipArchive zip, CancellationToken cancel)
    {
        var files = zip.Entries.Where(e => e.FullName.Contains('/')).Select(e => (Path: e.FullName[(e.FullName.IndexOf('/') + 1)..], Entry: e))
            .Where(e => e.Path.StartsWith(folder, StringComparison.Ordinal))
            .Select(e => (e.Path[folder.Length..], (Func<Stream>)e.Entry.Open));
        return Collect(spec, commit, files, cancel);
    }

    private static PluginPackage Collect(PluginSpec spec, string revision, IEnumerable<(string Name, Func<Stream> Open)> source, CancellationToken cancel)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var budget = 2 * 1024 * 1024;
        var utf8 = new UTF8Encoding(false, true);
        var buffer = new byte[256 * 1024 + 1];
        foreach (var (name, open) in source)
        {
            cancel.ThrowIfCancellationRequested();
            if (!Included(name)) continue;
            using var stream = open();
            var length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length == buffer.Length || (budget -= length) < 0 || files.Count >= 128) throw new InvalidDataException("Limit: 128 files, 256 KiB each, 2 MiB in total");
            var text = utf8.GetString(buffer, 0, length).TrimStart('\uFEFF').ReplaceLineEndings("\n");
            if (text.Contains('\0') || !files.TryAdd(name, text)) throw new InvalidDataException($"Duplicate or invalid file: {name}");
            if (name.EndsWith(".jsonc") && Jsonc.Parse(text, out var error) is not JsonObject) throw new ArgumentException($"{name}: {error ?? "Expected an object"}");
        }
        if (!files.Keys.Any(p => p != "plugin.jsonc" && !p.StartsWith("lib/"))) throw new ArgumentException("No modes, apps, intents, palettes, layouts or agent definitions found");
        return new(new(spec.Location, spec.Version, revision, PluginPackage.Digest(files)), files, []);
    }
}
