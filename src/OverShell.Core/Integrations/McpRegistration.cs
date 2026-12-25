using System.Diagnostics;
using System.Text.Json;

namespace OverShell.Core.Integrations;

/// <summary>Register the stdio server using the client's own user-scoped CLI.
/// This is independent of the optional hooks that report agent activity.</summary>
public sealed class McpRegistration
{
    public string Id { get; }
    public string Name { get; }
    public string? Executable { get; }
    public string Check { get; }
    public string Command { get; }
    public string Availability => Executable is null ? "Not detected" : "Available";

    private readonly string _searchPath;
    private readonly string[] _arguments;

    private McpRegistration(string id, string name, string check, string? program, string server, string searchPath, string[] options)
    {
        Id = id;
        Name = name;
        Check = check;
        Executable = program;
        _searchPath = searchPath;
        _arguments = ["mcp", "add", .. options, "--", server, "mcp"];
        static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
        var client = program is null ? id : "& " + Literal(program);
        Command = $"{client} mcp add {string.Join(' ', options)} -- {Literal(server)} mcp";
    }

    public static IReadOnlyList<McpRegistration> Discover(string server, string? path)
    {
        // Resolve once. Show the actual executable, never search the current project
        // or let ShellExecute resolve a different program at the time of the click.
        var directories = (path ?? "").Split(';').Select(s => s.Trim().Trim('"'))
            .Where(Path.IsPathFullyQualified).ToArray();
        var searchPath = string.Join(';', directories);
        McpRegistration Client(string id, string name, string check, params string[] options)
        {
            var program = directories.SelectMany(d => new[] { Path.Combine(d, id + ".exe"), Path.Combine(d, id + ".cmd") })
                .FirstOrDefault(File.Exists);
            return new(id, name, check, program, server, searchPath, options);
        }
        return new McpRegistration[]
        {
            Client("opencode", "OpenCode", "Open /mcps and select overshell if the connection is pending.", "overshell", "--global"),
            Client("claude", "Claude Code", "Check /mcp in a project you trust.", "--scope", "user", "--transport", "stdio", "overshell"),
            Client("copilot", "GitHub Copilot CLI", "Run copilot mcp list to check registration.", "overshell"),
            Client("codex", "Codex CLI", "Use /mcp in Codex to check the connection.", "overshell"),
        }.OrderBy(c => c.Executable is null).ToArray();
    }

    public enum Result { Registered, Existing, Failed }

    public async Task<Result> RegisterAsync(CancellationToken token)
    {
        if (Executable is null) throw new InvalidOperationException("The selected client is not on PATH.");
        // Some 'add' verbs replace an existing server. Leave custom launch paths,
        // disabled entries and per-tool permissions to the client's settings UI.
        if (Id == "opencode")
        {
            if (await HasOpenCodeEntryAsync(IntegrationInstaller.OpenCodeConfigDir(), token).ConfigureAwait(false))
                return Result.Existing;
        }
        else
        {
            var status = await RunAsync(["mcp", "get", "overshell"], token).ConfigureAwait(false);
            if (status == 0) return Result.Existing;
            if (status != 1) return Result.Failed;
        }
        return await RunAsync(_arguments, token).ConfigureAwait(false) == 0 ? Result.Registered : Result.Failed;
    }

    // OpenCode's list command would start unrelated servers. Inspect only the
    // user settings it would write; leave parsing errors to the user.
    internal static async Task<bool> HasOpenCodeEntryAsync(string directory, CancellationToken token)
    {
        foreach (var file in new[] { "opencode.json", "opencode.jsonc" })
        {
            var path = Path.Combine(directory, file);
            if (!File.Exists(path)) continue;
            var text = await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text)) continue;
            using var doc = JsonDocument.Parse(text, Jsonc.DocumentOptions);
            if (!doc.RootElement.TryGetProperty("mcp", out var mcp)) continue;
            if (mcp.TryGetProperty("overshell", out _) ||
                mcp.TryGetProperty("servers", out var servers) && servers.TryGetProperty("overshell", out _)) return true;
        }
        return false;
    }

    internal ProcessStartInfo StartInfo(string[] args)
    {
        var program = Executable ?? throw new InvalidOperationException();
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        // A launcher or npm shim may itself need another executable (e.g. node).
        // Both 'get' and 'add' must see the same PATH that resolved this client.
        start.Environment["PATH"] = _searchPath;
        if (program.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            // npm shims are batch files. cmd has its own quoting and expansion
            // rules; decline ambiguous paths rather than passing them to it.
            if (args.Prepend(program).Any(a => a.IndexOfAny(['"', '%', '!', '\r', '\n', '&', '|', '<', '>', '^']) >= 0))
                throw new InvalidOperationException("Use the client’s MCP settings for this path.");
            start.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            start.Arguments = "/d /v:off /s /c \"\"" + program + "\" " + string.Join(' ', args.Select(a => $"\"{a}\"")) + "\"";
        }
        else foreach (var arg in args) start.ArgumentList.Add(arg);
        return start;
    }

    private async Task<int> RunAsync(string[] args, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(StartInfo(args)) ?? throw new InvalidOperationException();
        process.StandardInput.Close();
        try
        {
            // 'get' can include private client configuration. Don't retain it in
            // memory, in UI error reports or in the diagnostics log.
            await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, token),
                process.StandardError.BaseStream.CopyToAsync(Stream.Null, token), process.WaitForExitAsync(token)).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            throw;
        }
    }
}
