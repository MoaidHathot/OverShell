using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.Core.Blocks;

public sealed record ProjectTask(string? Command = null, ProcessLaunch? Process = null, string? Cwd = null,
    string? App = null, OpenBlock? Companion = null, Placement? Presentation = null, bool AllowControl = true);

/// <summary>Read a bounded snapshot, then authorize exactly that snapshot. A later checkout
/// cannot change the approved content between the confirmation and launch.</summary>
public sealed record ProjectTools(string Root, string Revision, Dictionary<string, ProjectTask> Tasks,
    IReadOnlyList<AppManifest> Apps, IReadOnlyList<IntentManifest> Intents, OpenRule[] Rules)
{
    public CompanionSettings Companions { get; private init; } = new();
    public WorkspaceCatalog Workspaces { get; private init; } = new();
    public Dictionary<string, string> Preferences { get; private init; } = new(StringComparer.OrdinalIgnoreCase);

    public static ProjectTools? Discover(string cwd)
    {
        if (!Path.IsPathFullyQualified(cwd) || cwd.StartsWith("\\\\", StringComparison.Ordinal)) return null;
        for (var dir = new DirectoryInfo(cwd); dir != null; dir = dir.Parent)
        {
            var root = Path.Combine(dir.FullName, ".overshell");
            if (Directory.Exists(root)) return Read(dir.FullName, root);
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git"))) break;
        }
        return null;
    }

    private static ProjectTools Read(string directory, string root)
    {
        var tasks = new Dictionary<string, ProjectTask>(StringComparer.OrdinalIgnoreCase);
        var apps = new List<AppManifest>();
        var intents = new List<IntentManifest>();
        var rules = new List<OpenRule>();
        var companions = new CompanionSettings();
        var workspaces = new WorkspaceCatalog();
        var preferences = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = 0;
        var input = new StringBuilder(directory);
        foreach (var folder in new[] { "", "apps", "intents", "workspaces" })
        {
            var path = Path.Combine(root, folder);
            if (!Directory.Exists(path)) continue;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("Project config folders must be local directories");
            foreach (var file in Directory.EnumerateFiles(path, "*.jsonc").Take(129).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (++files > 128) throw new ArgumentException("Project configuration exceeds 128 files");
                var name = Path.GetFileName(file);
                if (folder == "" && name is not ("tasks.jsonc" or "settings.jsonc" or "companions.jsonc")) continue;
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 || new FileInfo(file).Length > 262144)
                    throw new ArgumentException("Project files must be regular JSONC files under 256 KiB");
                var text = File.ReadAllText(file);
                input.Append('\0').Append(folder).Append('/').Append(name).Append('\0').Append(text.Length).Append(':').Append(text);
                if (input.Length > 1048576) throw new ArgumentException("Project configuration exceeds 1 MiB");
                if (folder == "workspaces") { workspaces.Add(text, file); continue; }
                if (Jsonc.Parse(text, out var error) is not JsonObject obj) throw new ArgumentException($"{name}: {error ?? "Expected object"}");
                if (folder.Length > 0)
                {
                    obj["id"] ??= Path.GetFileNameWithoutExtension(name);
                    if (folder == "apps") apps.Add(obj.Deserialize<AppManifest>(Jsonc.SerializerOptions)!);
                    else intents.Add(obj.Deserialize<IntentManifest>(Jsonc.SerializerOptions)!);
                    continue;
                }
                if (name == "companions.jsonc") { companions = AppCatalog.CheckCompanions(obj.Deserialize<CompanionSettings>(Jsonc.SerializerOptions)!); continue; }
                if (name == "settings.jsonc")
                {
                    if (obj["openRules"] is { } list) rules.AddRange(AppCatalog.CheckRules(list.Deserialize<OpenRule[]>(Jsonc.SerializerOptions)!));
                    if (obj["intents"] is JsonObject intentsMap)
                        foreach (var (id, pref) in intentsMap)
                        {
                            var value = (pref is JsonObject p ? p["default"] : pref)?.GetValue<string>();
                            if (!AppCatalog.Identifier(id) || !AppCatalog.Identifier(value)) throw new ArgumentException($"{name}: invalid provider for {id}");
                            preferences.Add(id, value!);
                        }
                }
                if ((obj["tasks"] ?? (name == "tasks.jsonc" ? obj : null)) is not JsonObject definitions) continue;
                foreach (var (key, value) in definitions)
                {
                    if (key == "$schema") continue;
                    var task = value?.Deserialize<ProjectTask>(Jsonc.SerializerOptions);
                    if (!AppCatalog.Identifier(key) || task is null || new object?[] { task.App, task.Process, task.Command }.Count(v => v is not null) != 1)
                        throw new ArgumentException($"{key}: choose one app, command or process");
                    if (task.Process?.Validate() is { } message) throw new ArgumentException(message);
                    if (task.Command is { } line && (string.IsNullOrWhiteSpace(line) || line.Any(char.IsControl))) throw new ArgumentException("Choose a single command line");
                    if (task.Companion is { } companion && (companion.App == null && companion.Intent == null ||
                        companion.Companion is { } link && !AppCatalog.Identifier(link.Key)))
                        throw new ArgumentException($"{key}: choose a companion provider and a valid key");
                    task.Presentation?.Check();
                    task.Companion?.Presentation?.Check();
                    tasks.Add(key, task);
                }
            }
        }
        if (workspaces.Problems.Count > 0) throw new ArgumentException(workspaces.Problems[0]);
        var project = new ProjectTools(directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.ToString()))), tasks, apps, intents, rules.ToArray())
            { Preferences = preferences, Workspaces = workspaces, Companions = companions };
        foreach (var task in tasks.Values) project.WorkingDirectory(task);
        foreach (var tab in workspaces.All.SelectMany(w => w.Tabs)) project.ProjectDirectory(tab.Cwd);
        return project;
    }

    public bool Approved(string state) => File.Exists(Path.Combine(state, "trusted-projects", Revision));
    public void SetApproved(string state, bool approved)
    {
        var path = Path.Combine(state, "trusted-projects", Revision);
        if (!approved) { File.Delete(path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Root + "\n");
    }

    public string WorkingDirectory(ProjectTask task) => ProjectDirectory(task.Cwd);

    public string ProjectDirectory(string? cwd)
    {
        var path = Path.GetFullPath(cwd ?? ".", Root);
        var relative = Path.GetRelativePath(Root, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar)) throw new ArgumentException("Working directory must stay in the project");
        return path;
    }
}
