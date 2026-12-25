using System.Text.Json;
using OverShell.Core.Integrations;
using Xunit;

namespace OverShell.Tests;

public sealed class McpRegistrationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("OverShell client ").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Missing_clients_provide_a_quoted_command_but_cannot_run()
    {
        var choices = McpRegistration.Discover(@"C:\Sam's tools\OverShell.exe", ".;bin;relative/path");
        Assert.Equal(4, choices.Count);
        foreach (var client in choices)
        {
            Assert.Null(client.Executable);
            Assert.EndsWith(@" -- 'C:\Sam''s tools\OverShell.exe' mcp", client.Command);
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.RegisterAsync(default));
        }
    }

    [Theory]
    [InlineData("claude", "--scope user --transport stdio overshell")]
    [InlineData("copilot", "overshell")]
    [InlineData("codex", "overshell")]
    public async Task Npm_shim_gets_one_absolute_server_path_and_a_second_setup_leaves_it_alone(string id, string options)
    {
        var log = Path.Combine(_root, "registered");
        var server = Path.Combine(_root, "Program Files", "OverShell.exe");
        File.WriteAllText(Path.Combine(_root, id + ".cmd"), """
            @echo off
            if "%~2"=="get" (
              if exist "%~dp0registered" exit /b 0
              exit /b 1
            )
            echo %*>>"%~dp0registered"
            exit /b 0
            """);
        var setup = McpRegistration.Discover(server, $"bin;\"{_root}\"").First();
        Assert.Equal(id, setup.Id);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.Equal(McpRegistration.Result.Registered, await setup.RegisterAsync(limit.Token));
        Assert.Equal(McpRegistration.Result.Existing, await setup.RegisterAsync(limit.Token));
        var sent = Assert.Single(File.ReadAllLines(log));
        Assert.Contains($"\"{server}\"", sent);
        Assert.Equal($"mcp add {options} -- {server} mcp", sent.Replace("\"", ""));
    }

    [Fact]
    public async Task OpenCode_preflight_respects_disabled_and_custom_entries_in_either_global_file()
    {
        var config = Path.Combine(_root, "opencode.jsonc");
        File.WriteAllText(Path.Combine(_root, "opencode.json"), """{"mcp":{"servers":{"other":{}}}}""");
        Assert.False(await McpRegistration.HasOpenCodeEntryAsync(_root, default));
        const string saved = """
            { // my machine
              "mcp": { "servers": { "overshell": { "type":"local", "command":["elsewhere"], "disabled":true }, } }
            }
            """;
        File.WriteAllText(config, saved);
        Assert.True(await McpRegistration.HasOpenCodeEntryAsync(_root, default));
        Assert.Equal(saved, File.ReadAllText(config));
        File.WriteAllText(config, "{bad");
        await Assert.ThrowsAnyAsync<JsonException>(() => McpRegistration.HasOpenCodeEntryAsync(_root, default));
    }

    [Fact]
    public async Task Existing_name_check_failure_does_not_launch_add()
    {
        var path = Path.Combine(_root, "copilot.cmd");
        File.WriteAllText(path, "@if \"%~2\"==\"get\" exit /b 2\n@echo changed>\"%~dp0touched\"\n");
        var setup = McpRegistration.Discover(@"C:\Tools\OverShell.exe", _root).First();
        Assert.Equal(McpRegistration.Result.Failed, await setup.RegisterAsync(default));
        Assert.False(File.Exists(Path.Combine(_root, "touched")));
    }
}
