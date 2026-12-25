namespace OverShell.Config.Generators;

/// <summary>Generate the same source/name keys as Windows Terminal for explicit OpenSSH aliases.</summary>
public sealed class SshHostGenerator : IProfileGenerator
{
    public const string SourceId = "Windows.Terminal.SSH";
    public string Source => SourceId;

    public IReadOnlyList<TerminalProfile> Generate(IList<string>? diagnostics = null)
    {
        var executable = new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }.Where(Path.IsPathFullyQualified)
            .Select(root => Path.Combine(root, "OpenSSH", "ssh.exe")).FirstOrDefault(File.Exists);
        if (executable == null) return [];
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var system = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return Read(executable, [Path.Combine(user, ".ssh", "config"), Path.Combine(system, "ssh", "ssh_config")], diagnostics);
    }

    internal static TerminalProfile[] Read(string executable, IEnumerable<string> files, IList<string>? diagnostics = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var profiles = new List<TerminalProfile>();
        foreach (var file in files)
        {
            if (!Path.IsPathFullyQualified(file) || !File.Exists(file)) continue;
            try
            {
                if (new FileInfo(file).Length > 1024 * 1024) { diagnostics?.Add($"Skipped oversized SSH config: {file}"); continue; }
                foreach (var raw in File.ReadLines(file))
                {
                    var line = raw.Split('#', 2)[0].Trim();
                    if (!line.StartsWith("Host", StringComparison.OrdinalIgnoreCase) || line.Length <= 4 ||
                        !char.IsWhiteSpace(line[4]) && line[4] != '=') continue;
                    var value = line[4..].TrimStart(' ', '\t', '=');
                    // Leave Includes, Match commands, patterns and option expansion
                    // to ssh.exe. Discovery never executes any part of a config.
                    foreach (var alias in Aliases(value))
                    {
                        if (alias.Length is 0 or > 255 || alias[0] == '-' || alias.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or ':')) ||
                            !seen.Add(alias)) continue;
                        var name = "SSH - " + alias;
                        profiles.Add(new() { Id = $"name:{SourceId}/{name}", Name = name, Source = SourceId,
                            CommandLine = $"\"{executable}\" {alias}", StartingDirectory = "%USERPROFILE%", Icon = "\uE977" });
                        if (profiles.Count == 256) { diagnostics?.Add("Showing the first 256 SSH aliases"); return [.. profiles]; }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { diagnostics?.Add($"SSH config skipped: {e.Message}"); }
        }
        return [.. profiles];
    }

    private static IEnumerable<string> Aliases(string line)
    {
        // Split only outside quotes: never turn part of a quoted pattern
        // into an unrelated host. Unsupported or incomplete tokens are skipped.
        var start = 0;
        var quoted = false;
        for (var i = 0; i <= line.Length; i++)
        {
            if (i < line.Length && line[i] == '"') quoted = !quoted;
            if (quoted || i < line.Length && !char.IsWhiteSpace(line[i])) continue;
            if (i > start)
            {
                var word = line[start..i];
                yield return word.Length >= 2 && word[0] == '"' && word[^1] == '"' ? word[1..^1] : word;
            }
            start = i + 1;
        }
    }
}
