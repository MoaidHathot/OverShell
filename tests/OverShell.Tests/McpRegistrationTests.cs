using System.Text.Json;
using OverShell.App.Terminal.ConPty;
using OverShell.Core.Integrations;
using Xunit;

namespace OverShell.Tests;

public sealed class McpRegistrationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("OverShell client ").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Refreshed_path_finds_user_installs_and_keeps_launcher_only_clients()
    {
        var current = Directory.CreateDirectory(Path.Combine(_root, "user bin")).FullName;
        var launcher = Directory.CreateDirectory(Path.Combine(_root, "launcher")).FullName;
        var server = Path.Combine(_root, "OverShell.exe");
        foreach (var exe in new[] { "opencode.exe", "copilot.exe" }) File.WriteAllText(Path.Combine(current, exe), "");
        File.WriteAllText(Path.Combine(launcher, "copilot.exe"), "");
        File.WriteAllText(Path.Combine(launcher, "codex.exe"), "");

        var path = UserEnvironment.ToolPath($". ; \"{current}\";bin", launcher);
        var clients = McpRegistration.Discover(server, path).ToDictionary(c => c.Id);
        Assert.Equal(Path.Combine(current, "opencode.exe"), clients["opencode"].Executable);
        Assert.Equal(Path.Combine(current, "copilot.exe"), clients["copilot"].Executable);
        Assert.Equal(Path.Combine(launcher, "codex.exe"), clients["codex"].Executable);
        Assert.True(new IntegrationStatus("opencode", "", false, false, false).FoundOn(path));

        var inherited = McpRegistration.Discover(server, UserEnvironment.ToolPath(null, launcher));
        Assert.Null(inherited.Single(c => c.Id == "opencode").Executable);
        Assert.Equal(Path.Combine(launcher, "copilot.exe"), inherited.Single(c => c.Id == "copilot").Executable);
    }

    [Fact]
    public async Task Client_shim_can_run_a_helper_that_is_only_on_the_refreshed_path()
    {
        var tools = Directory.CreateDirectory(Path.Combine(_root, "runtime")).FullName;
        var helper = "helper-" + Guid.NewGuid().ToString("N") + ".cmd";
        File.WriteAllText(Path.Combine(tools, helper), "@echo %1>>\"%~dp0called\"\n@if \"%1\"==\"get\" exit /b 1\n@exit /b 0\n");
        File.WriteAllText(Path.Combine(_root, "copilot.cmd"), $"@{helper} %~2\n");
        var original = Environment.GetEnvironmentVariable("PATH");
        var client = McpRegistration.Discover(Path.Combine(_root, "OverShell.exe"), UserEnvironment.ToolPath(tools, _root)).First();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.Equal(McpRegistration.Result.Registered, await client.RegisterAsync(limit.Token));
        Assert.Equal(["get", "add"], File.ReadAllLines(Path.Combine(tools, "called")));
        Assert.Equal(original, Environment.GetEnvironmentVariable("PATH"));
    }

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
