using System.Text.Json;
using System.Text.Json.Nodes;

namespace OverShell.Core.Integrations;

/// <summary>Where an integration stands on this machine.</summary>
/// <param name="Id">opencode | copilot | claude</param>
/// <param name="Path">The file OverShell writes (or, for Claude, edits).</param>
/// <param name="Installed">Our entries are present.</param>
/// <param name="Current">They are what this build would write.</param>
/// <param name="HarnessFound">The harness executable is on PATH.</param>
/// <param name="Note">Something the user should know — e.g. why an install was refused.</param>
public sealed record IntegrationStatus(string Id, string Path, bool Installed, bool Current, bool HarnessFound, string? Note = null)
{
    public bool FoundOn(string searchPath) => HarnessFound || (Id == "shell"
        ? IntegrationInstaller.OnPath("pwsh", searchPath) || IntegrationInstaller.OnPath("powershell", searchPath)
        : IntegrationInstaller.OnPath(Id, searchPath));
}

/// <summary>
/// Writes the small files that make a harness report state to OverShell — as a separate
/// file the harness auto-loads wherever the harness allows it (OpenCode plugins, Copilot's
/// hooks directory). Claude Code has no such directory: its hooks live in
/// <c>~/.claude/settings.json</c>, so there the entries are merged in and out under a
/// marker, and a file with comments is left alone rather than rewritten.
/// </summary>
public static class IntegrationInstaller
{
    public const string Marker = "OverShell integration v1";

    /// <summary>Every hook command we write contains this, which is how uninstall finds its own entries.</summary>
    public const string CommandMarker = "OVERSHELL_ENDPOINT";

    public static IReadOnlyList<string> Ids => ["opencode", "copilot", "claude", "codex", "shell"];

    // ------------------------------------------------------------------ paths

    /// <summary>OpenCode's global config dir, resolved the way OpenCode does: <c>$XDG_CONFIG_HOME/opencode</c>, else <c>~/.config/opencode</c>.</summary>
    public static string OpenCodeConfigDir()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg)
            ? Path.GetFullPath(xdg)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(root, "opencode");
    }

    public static string OpenCodePluginPath() => Path.Combine(OpenCodeConfigDir(), "plugins", "overshell.ts");

    public static string OpenCodeV2PluginDirectory() => Path.Combine(OpenCodeConfigDir(), "plugins", "overshell-v2");

    public static string OpenCodeV2IndexContent() => EmbeddedResources.Read("integrations/opencode-v2-index.ts");
    public static string OpenCodeV2TuiContent() => EmbeddedResources.Read("integrations/opencode-v2-tui.ts");
    private const string OpenCodeV2Marker = "// OverShell OpenCode V2 integration";

    /// <summary>Copilot's user directory: <c>$COPILOT_HOME</c>, else <c>~/.copilot</c>.</summary>
    public static string CopilotHomeDir()
    {
        var home = Environment.GetEnvironmentVariable("COPILOT_HOME");
        return !string.IsNullOrWhiteSpace(home)
            ? Path.GetFullPath(home)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot");
    }

    public static string CopilotHookPath() => Path.Combine(CopilotHomeDir(), "hooks", "overshell.json");

    /// <summary>Claude Code's user settings: <c>$CLAUDE_CONFIG_DIR/settings.json</c>, else <c>~/.claude/settings.json</c>.</summary>
    public static string ClaudeSettingsPath()
    {
        var dir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var root = !string.IsNullOrWhiteSpace(dir)
            ? Path.GetFullPath(dir)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        return Path.Combine(root, "settings.json");
    }

    /// <summary>Codex's home: <c>$CODEX_HOME</c>, else <c>~/.codex</c>. Holds <c>config.toml</c> and our notify script.</summary>
    public static string CodexHomeDir()
    {
        var home = Environment.GetEnvironmentVariable("CODEX_HOME");
        return !string.IsNullOrWhiteSpace(home)
            ? Path.GetFullPath(home)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    }

    public static string CodexConfigPath() => Path.Combine(CodexHomeDir(), "config.toml");

    public static string CodexScriptPath() => Path.Combine(CodexHomeDir(), "overshell-notify.ps1");

    // ------------------------------------------------------------------ content

    /// <summary>The legacy V1 payload, retained for migration checks. New installs use the V2 directory.</summary>
    public static string OpenCodePluginContent() => EmbeddedResources.Read("integrations/opencode-overshell.ts");

    public static string CodexScriptContent() => EmbeddedResources.Read("integrations/codex-overshell-notify.ps1");

    /// <summary>The prompt wrapper appended to the PowerShell profiles by <c>integrations install shell</c>.</summary>
    public static string ShellPromptContent() => EmbeddedResources.Read("integrations/shell-overshell-prompt.ps1");

    /// <summary>
    /// Makes sure the injected copy of the shell integration script (§12.15) is on disk and
    /// current, and returns its path - or null when it cannot be written, in which case the
    /// launch goes out untouched and the directory probe stands in. Written once per start;
    /// the content is embedded, so a new build brings a new script.
    /// </summary>
    public static string? EnsureInjectedScript(string path)
    {
        try
        {
            var content = ShellPromptContent();
            if (File.Exists(path) && string.Equals(File.ReadAllText(path), content, StringComparison.Ordinal))
            {
                return path;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The per-host profiles of PowerShell 7 and Windows PowerShell (<c>$PROFILE</c>, i.e.
    /// CurrentUserCurrentHost) under the user's Documents folder - wherever that is redirected
    /// to. The per-host file rather than <c>profile.ps1</c> because it runs last: a prompt the
    /// user defines in it must be wrapped, not overwritten.
    /// </summary>
    public static IReadOnlyList<string> ShellProfilePaths()
    {
        // OVERSHELL_PROFILE_ROOT stands in for the Documents folder - the tests' sandbox, and
        // a way out for a Documents folder PowerShell is not actually reading from.
        var documents = Environment.GetEnvironmentVariable("OVERSHELL_PROFILE_ROOT") is { Length: > 0 } root
            ? Path.GetFullPath(root)
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return
        [
            Path.Combine(documents, "PowerShell", "Microsoft.PowerShell_profile.ps1"),
            Path.Combine(documents, "WindowsPowerShell", "Microsoft.PowerShell_profile.ps1"),
        ];
    }

    /// <summary>
    /// The <c>notify</c> line for <c>config.toml</c>. Codex spawns the program directly
    /// (no shell, JSON appended as the last argument), so the shim is a PowerShell script
    /// run with <c>-File</c>: script arguments arrive literally, which a <c>-Command</c>
    /// string or a <c>cmd.exe</c> line would not survive with JSON in it. Windows PowerShell
    /// rather than <c>pwsh</c>: always present.
    /// </summary>
    public static string CodexNotifyLine() =>
        $"notify = [\"powershell.exe\", \"-NoProfile\", \"-NonInteractive\", \"-ExecutionPolicy\", \"Bypass\", \"-File\", \"{TomlEscape(CodexScriptPath())}\"]";

    private static string TomlEscape(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    /// <summary>
    /// The one shim every hook-style harness gets: a <c>cmd.exe /d /c</c> line that cmd
    /// expands (<c>%VAR%</c>) and curl posts, the payload from stdin. Deliberately no quotes
    /// anywhere: a spawner quotes an argument containing spaces and cmd strips those outer
    /// quotes, but an inner quote would survive as <c>\"</c> and break the URL. The token
    /// therefore travels in the query string. Outside OverShell the variables are undefined
    /// and <c>if defined</c> skips the call. Works the same whether the harness runs the
    /// line through cmd or through bash, which passes <c>%…%</c> to cmd untouched.
    /// </summary>
    public static string ShimCommand(string route, string eventName) =>
        "if defined OVERSHELL_ENDPOINT curl.exe -s -m 3 -o NUL -X POST " +
        $"%OVERSHELL_ENDPOINT%/v1/{route}/%OVERSHELL_TAB_ID%/{eventName}?token=%OVERSHELL_TOKEN% " +
        "-H Content-Type:application/json --data-binary @-";

    /// <summary>One hook entry per event, in Copilot's hook-file shape.</summary>
    public static string CopilotHookContent()
    {
        var hooks = new JsonObject();
        foreach (var eventName in CopilotHookTranslator.Events)
        {
            hooks[eventName] = new JsonArray(new JsonObject
            {
                ["type"] = "command",
                ["exec"] = "cmd.exe",
                ["args"] = new JsonArray("/d", "/c", ShimCommand("copilot", eventName)),
                ["timeoutSec"] = 5,
            });
        }

        var root = new JsonObject
        {
            ["$comment"] = $"{Marker}. Written by `OverShell integrations install copilot`; safe to delete. Reports session state to a running OverShell over loopback; does nothing elsewhere.",
            ["version"] = 1,
            ["hooks"] = hooks,
        };

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine;
    }

    /// <summary>Claude's shape: <c>hooks.&lt;Event&gt;</c> is a list of matcher groups, each with its own <c>hooks</c> list.</summary>
    public static JsonObject ClaudeHookGroup(string eventName) => new()
    {
        ["hooks"] = new JsonArray(new JsonObject
        {
            ["type"] = "command",
            ["command"] = $"cmd.exe /d /c \"{ShimCommand("claude", eventName)}\"",
            ["timeout"] = 5,
        }),
    };

    // ------------------------------------------------------------------ actions

    public static IntegrationStatus Status(string id) => id.ToLowerInvariant() switch
    {
        "opencode" => OpenCodeStatus(),
        "copilot" => Describe(id, CopilotHookPath(), CopilotHookContent(), "copilot"),
        "claude" => ClaudeStatus(),
        "codex" => CodexStatus(),
        "shell" => ShellStatus(),
        _ => throw new ArgumentException($"Unknown integration '{id}'. Known: {string.Join(", ", Ids)}."),
    };

    public static IntegrationStatus Install(string id)
    {
        switch (id.ToLowerInvariant())
        {
            case "opencode":
                return InstallOpenCodeAt(OpenCodeConfigDir());
            case "copilot":
                WriteFile(CopilotHookPath(), CopilotHookContent());
                return Status(id);
            case "claude":
                return ClaudeInstall(remove: false);
            case "codex":
                return CodexInstall(remove: false);
            case "shell":
                return ShellInstall(remove: false);
            default:
                throw new ArgumentException($"Unknown integration '{id}'. Known: {string.Join(", ", Ids)}.");
        }
    }

    public static IntegrationStatus Uninstall(string id)
    {
        if (id.Equals("opencode", StringComparison.OrdinalIgnoreCase))
        {
            return UninstallOpenCodeAt(OpenCodeConfigDir());
        }

        if (id.Equals("claude", StringComparison.OrdinalIgnoreCase))
        {
            return ClaudeInstall(remove: true);
        }

        if (id.Equals("codex", StringComparison.OrdinalIgnoreCase))
        {
            return CodexInstall(remove: true);
        }

        if (id.Equals("shell", StringComparison.OrdinalIgnoreCase))
        {
            return ShellInstall(remove: true);
        }

        var status = Status(id);
        if (status.Installed)
        {
            File.Delete(status.Path);
        }

        return Status(id);
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new System.Text.UTF8Encoding(false));
    }

    internal static IntegrationStatus InstallOpenCodeAt(string configDir)
    {
        var directory = Path.Combine(configDir, "plugins", "overshell-v2");
        var legacy = Path.Combine(configDir, "plugins", "overshell.ts");
        foreach (var (path, marker) in new[] { (legacy, "// OverShell integration"), (Path.Combine(directory, "index.ts"), OpenCodeV2Marker), (Path.Combine(directory, "tui.ts"), OpenCodeV2Marker) })
        {
            if (File.Exists(path) && SafeRead(path)?.StartsWith(marker, StringComparison.Ordinal) != true)
                return OpenCodeStatus(configDir) with { Installed = false, Current = false, Note = $"{path} is not an OverShell-owned file; it was kept" };
        }
        WriteFile(Path.Combine(directory, "index.ts"), OpenCodeV2IndexContent());
        WriteFile(Path.Combine(directory, "tui.ts"), OpenCodeV2TuiContent());
        // A V1 entrypoint produces a failed-plugin badge in V2. Remove our old file only
        // after both replacement entrypoints have been written successfully.
        if (File.Exists(legacy)) File.Delete(legacy);
        return OpenCodeStatus(configDir);
    }

    internal static IntegrationStatus UninstallOpenCodeAt(string configDir)
    {
        var directory = Path.Combine(configDir, "plugins", "overshell-v2");
        foreach (var name in new[] { "index.ts", "tui.ts" })
        {
            var path = Path.Combine(directory, name);
            if (SafeRead(path)?.StartsWith(OpenCodeV2Marker, StringComparison.Ordinal) == true) File.Delete(path);
        }
        if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        var legacy = Path.Combine(configDir, "plugins", "overshell.ts");
        if (SafeRead(legacy)?.StartsWith("// OverShell integration", StringComparison.Ordinal) == true) File.Delete(legacy);
        return OpenCodeStatus(configDir);
    }

    private static IntegrationStatus OpenCodeStatus(string? configDir = null)
    {
        configDir ??= OpenCodeConfigDir();
        var directory = Path.Combine(configDir, "plugins", "overshell-v2");
        var legacy = Describe("opencode", Path.Combine(configDir, "plugins", "overshell.ts"), OpenCodePluginContent(), "opencode");
        var index = Describe("opencode", Path.Combine(directory, "index.ts"), OpenCodeV2IndexContent(), "opencode");
        var tui = Describe("opencode", Path.Combine(directory, "tui.ts"), OpenCodeV2TuiContent(), "opencode");
        var legacyOwned = SafeRead(legacy.Path)?.StartsWith("// OverShell integration", StringComparison.Ordinal) == true;
        var uiOwned = SafeRead(index.Path)?.StartsWith(OpenCodeV2Marker, StringComparison.Ordinal) == true && SafeRead(tui.Path)?.StartsWith(OpenCodeV2Marker, StringComparison.Ordinal) == true;
        return legacy with
        {
            Path = uiOwned ? index.Path : legacy.Path,
            Installed = legacyOwned || uiOwned,
            Current = !legacyOwned && index.Current && tui.Current,
            Note = legacyOwned ? "legacy OpenCode integration present; reinstall to migrate to V2" : uiOwned ? "OpenCode V2 per-client session/title bridge" : null,
        };
    }

    private static IntegrationStatus Describe(string id, string path, string expected, string exe)
    {
        var installed = File.Exists(path);
        var current = false;
        if (installed)
        {
            try
            {
                current = Normalize(File.ReadAllText(path)) == Normalize(expected);
            }
            catch (IOException)
            {
            }
        }

        return new IntegrationStatus(id, path, installed, current, OnPath(exe));
    }

    // ------------------------------------------------------------------ claude

    private static IntegrationStatus ClaudeStatus()
    {
        var path = ClaudeSettingsPath();
        var found = OnPath("claude");
        if (!File.Exists(path))
        {
            return new IntegrationStatus("claude", path, false, false, found);
        }

        var (root, note) = ReadClaudeSettings(path);
        if (root is null)
        {
            return new IntegrationStatus("claude", path, false, false, found, note);
        }

        var ours = OurClaudeEvents(root);
        var installed = ours.Count > 0;
        var current = installed && ClaudeHookTranslator.Events.All(ours.Contains);
        return new IntegrationStatus("claude", path, installed, current, found, note);
    }

    /// <summary>Merges our hook groups in (or takes them out) and rewrites the file; everything else is kept as parsed.</summary>
    private static IntegrationStatus ClaudeInstall(bool remove)
    {
        var path = ClaudeSettingsPath();
        JsonObject root;
        if (File.Exists(path))
        {
            var (parsed, note) = ReadClaudeSettings(path);
            if (parsed is null)
            {
                // Refusing beats destroying: a file we cannot round-trip faithfully is the user's.
                return new IntegrationStatus("claude", path, false, false, OnPath("claude"),
                    note ?? "settings.json could not be parsed") with
                {
                    Note = (note ?? "settings.json could not be parsed") + ". Add the hook entries by hand: `OverShell integrations show claude`.",
                };
            }

            root = parsed;
        }
        else if (remove)
        {
            return new IntegrationStatus("claude", path, false, false, OnPath("claude"));
        }
        else
        {
            root = new JsonObject();
        }

        var hooks = root["hooks"] as JsonObject;
        if (hooks is null)
        {
            hooks = new JsonObject();
            root["hooks"] = hooks;
        }

        foreach (var eventName in ClaudeHookTranslator.Events)
        {
            var groups = hooks[eventName] as JsonArray ?? [];
            var kept = new JsonArray();
            foreach (var group in groups.ToArray())
            {
                if (group is not null && !IsOurs(group))
                {
                    kept.Add(group.DeepClone());
                }
            }

            if (!remove)
            {
                kept.Add(ClaudeHookGroup(eventName));
            }

            if (kept.Count > 0)
            {
                hooks[eventName] = kept;
            }
            else
            {
                hooks.Remove(eventName);
            }
        }

        if (hooks.Count == 0)
        {
            root.Remove("hooks");
        }

        WriteFile(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
        return ClaudeStatus();
    }

    /// <summary>Strict JSON only: a file with comments would lose them on rewrite, so it is reported instead.</summary>
    private static (JsonObject? Root, string? Note) ReadClaudeSettings(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (IOException e)
        {
            return (null, e.Message);
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return (new JsonObject(), null);
        }

        try
        {
            var strict = JsonNode.Parse(text, Jsonc.NodeOptions, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false });
            return strict is JsonObject o ? (o, null) : (null, "settings.json is not a JSON object");
        }
        catch (JsonException)
        {
            // Lenient parse tells comments apart from corruption.
            return Jsonc.Parse(text, out var error) is JsonObject
                ? (null, "settings.json contains comments or trailing commas, which a rewrite would drop")
                : (null, $"settings.json is not valid JSON: {error}");
        }
    }

    private static HashSet<string> OurClaudeEvents(JsonObject root)
    {
        var events = new HashSet<string>(StringComparer.Ordinal);
        if (root["hooks"] is not JsonObject hooks)
        {
            return events;
        }

        foreach (var (eventName, groups) in hooks)
        {
            if (groups is JsonArray array && array.Any(g => g is not null && IsOurs(g)))
            {
                events.Add(eventName);
            }
        }

        return events;
    }

    /// <summary>A matcher group is ours when any of its hooks' commands names our environment variable.</summary>
    private static bool IsOurs(JsonNode group) =>
        group is JsonObject o && o["hooks"] is JsonArray list &&
        list.Any(h => h is JsonObject ho && ho["command"] is JsonValue v && v.TryGetValue<string>(out var c) && c.Contains(CommandMarker, StringComparison.Ordinal));

    private static string Normalize(string s) => s.ReplaceLineEndings("\n").Trim();

    // ------------------------------------------------------------------ codex

    /// <summary>The comment that marks our <c>notify</c> line in <c>config.toml</c>; the line after it is ours.</summary>
    private const string CodexMarkerLine = "# " + Marker + " - written by `OverShell integrations install codex`; safe to delete these two lines.";

    private static IntegrationStatus CodexStatus()
    {
        var config = CodexConfigPath();
        var found = OnPath("codex");
        var scriptCurrent = File.Exists(CodexScriptPath()) && SafeRead(CodexScriptPath()) is { } s && Normalize(s) == Normalize(CodexScriptContent());

        if (!File.Exists(config))
        {
            return new IntegrationStatus("codex", config, false, false, found);
        }

        var lines = SafeRead(config)?.ReplaceLineEndings("\n").Split('\n') ?? [];
        var ours = Array.IndexOf(lines, CodexMarkerLine);
        var installed = ours >= 0 && ours + 1 < lines.Length && lines[ours + 1].TrimStart().StartsWith("notify", StringComparison.Ordinal);
        var current = installed && lines[ours + 1].Trim() == CodexNotifyLine() && scriptCurrent;

        string? note = null;
        if (!installed && lines.Any(IsForeignNotify))
        {
            note = "config.toml already has a notify command of yours; Codex allows one, so OverShell will not replace it — `OverShell integrations show codex` prints ours to combine by hand";
        }

        return new IntegrationStatus("codex", config, installed, current, found, note);
    }

    /// <summary>
    /// Writes the notify script next to <c>config.toml</c> and puts (or takes out) a
    /// marked <c>notify</c> line among the file's top-level keys — before the first
    /// <c>[table]</c>, where TOML requires top-level keys to be. Everything else in the
    /// file is left byte for byte; a <c>notify</c> the user wrote is never touched.
    /// </summary>
    private static IntegrationStatus CodexInstall(bool remove)
    {
        var config = CodexConfigPath();
        var text = File.Exists(config) ? SafeRead(config) ?? string.Empty : string.Empty;
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Length == 0 ? new List<string>() : text.ReplaceLineEndings("\n").Split('\n').ToList();

        // Take ours out first; install re-adds it, so a re-run refreshes the line.
        var marker = lines.IndexOf(CodexMarkerLine);
        if (marker >= 0)
        {
            lines.RemoveAt(marker);
            if (marker < lines.Count && lines[marker].TrimStart().StartsWith("notify", StringComparison.Ordinal))
            {
                lines.RemoveAt(marker);
            }

            // The blank lines that framed our block would now be doubled; keep one.
            while (marker > 0 && marker < lines.Count && lines[marker].Trim().Length == 0 && lines[marker - 1].Trim().Length == 0)
            {
                lines.RemoveAt(marker);
            }
        }

        if (remove)
        {
            if (File.Exists(CodexScriptPath()))
            {
                File.Delete(CodexScriptPath());
            }
        }
        else
        {
            if (lines.Any(IsForeignNotify))
            {
                return CodexStatus();
            }

            // Top-level keys end at the first table header.
            var firstTable = lines.FindIndex(l => l.TrimStart().StartsWith('['));
            var insertAt = firstTable < 0 ? lines.Count : firstTable;
            if (insertAt > 0 && lines[insertAt - 1].Trim().Length > 0)
            {
                lines.Insert(insertAt++, string.Empty);
            }

            lines.Insert(insertAt++, CodexMarkerLine);
            lines.Insert(insertAt++, CodexNotifyLine());
            if (insertAt < lines.Count && lines[insertAt].Trim().Length > 0)
            {
                lines.Insert(insertAt, string.Empty);
            }

            WriteFile(CodexScriptPath(), CodexScriptContent());
        }

        // Drop trailing blank lines left by a removal, keep one newline at the end.
        while (lines.Count > 0 && lines[^1].Trim().Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        if (lines.Count > 0 || File.Exists(config))
        {
            WriteFile(config, string.Join(newline, lines) + newline);
        }

        return CodexStatus();
    }

    // ------------------------------------------------------------------ shell (PowerShell prompt)

    private const string ShellBeginMarker = "# " + Marker + " - written by `OverShell integrations install shell`; safe to delete this block.";
    private const string ShellEndMarker = "# /OverShell integration";

    private static IntegrationStatus ShellStatus()
    {
        var paths = ShellProfilePaths();
        var found = OnPath("pwsh") || OnPath("powershell");
        var installedIn = new List<string>();
        var current = true;
        foreach (var path in paths)
        {
            var block = ShellBlockIn(SafeRead(path));
            if (block is null)
            {
                continue;
            }

            installedIn.Add(path);
            current &= Normalize(block) == Normalize(ShellPromptContent());
        }

        var note = installedIn.Count == 0
            ? "appends a prompt wrapper to the PowerShell 7 and Windows PowerShell profiles; the shell then announces its directory (OSC 9;9) after every command"
            : $"in {installedIn.Count} profile(s): {string.Join("; ", installedIn)}";
        return new IntegrationStatus("shell", paths[0], installedIn.Count > 0, installedIn.Count > 0 && current, found, note);
    }

    /// <summary>The text between our markers in <paramref name="profile"/>, markers included; null when absent.</summary>
    private static string? ShellBlockIn(string? profile)
    {
        if (profile is null)
        {
            return null;
        }

        var begin = profile.IndexOf(ShellBeginMarker, StringComparison.Ordinal);
        if (begin < 0)
        {
            return null;
        }

        var end = profile.IndexOf(ShellEndMarker, begin, StringComparison.Ordinal);
        return end < 0 ? profile[begin..] : profile[begin..(end + ShellEndMarker.Length)];
    }

    /// <summary>
    /// Appends (or removes) the marked block at the end of each PowerShell profile, creating
    /// the file when there is none. At the end, so a prompt the profile defines is what gets
    /// wrapped. Everything else in the file is left byte for byte.
    /// </summary>
    private static IntegrationStatus ShellInstall(bool remove)
    {
        foreach (var path in ShellProfilePaths())
        {
            var text = File.Exists(path) ? SafeRead(path) ?? string.Empty : string.Empty;
            var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

            if (ShellBlockIn(text) is { } existing)
            {
                var at = text.IndexOf(existing, StringComparison.Ordinal);
                text = text.Remove(at, existing.Length).TrimEnd('\r', '\n');
            }

            if (remove)
            {
                if (File.Exists(path))
                {
                    WriteFile(path, text.Length == 0 ? string.Empty : text + newline);
                }

                continue;
            }

            var block = ShellPromptContent().ReplaceLineEndings(newline).TrimEnd('\r', '\n');
            text = text.TrimEnd('\r', '\n');
            WriteFile(path, (text.Length == 0 ? string.Empty : text + newline + newline) + block + newline);
        }

        return ShellStatus();
    }

    /// <summary>A top-level <c>notify</c> assignment that is not ours.</summary>
    private static bool IsForeignNotify(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("notify", StringComparison.Ordinal) &&
               trimmed.Length > 6 && (trimmed[6] == ' ' || trimmed[6] == '=') &&
               !trimmed.Contains("overshell-notify.ps1", StringComparison.OrdinalIgnoreCase);
    }

    private static string? SafeRead(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="name"/> (with any PATHEXT extension) exists on PATH.</summary>
    public static bool OnPath(string name) => OnPath(name, Environment.GetEnvironmentVariable("PATH") ?? string.Empty);

    internal static bool OnPath(string name, string path)
    {
        var exts = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT;.PS1")
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Prepend(string.Empty);

        foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var ext in exts)
            {
                try
                {
                    if (File.Exists(Path.Combine(dir.Trim(), name + ext)))
                    {
                        return true;
                    }
                }
                catch (ArgumentException)
                {
                    // A malformed PATH entry is not our problem.
                }
            }
        }

        return false;
    }
}
