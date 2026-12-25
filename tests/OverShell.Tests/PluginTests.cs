using System.IO.Compression;
using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Modes;
using OverShell.Core.Plugins;
using Xunit;

namespace OverShell.Tests;

public sealed class PluginTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("OverShell packages ").FullName;
    private string Config => Path.Combine(_root, "config");
    private string Source => Path.Combine(_root, "source");
    private PluginStore Store => new(Config, Path.Combine(_root, "state"));
    private ModeCatalog Load() => ModeCatalog.LoadRecovering(Config, Store.Discover());
    public void Dispose() => Directory.Delete(_root, true);

    private void FileIn(string directory, string name, string text)
    {
        var path = Path.Combine(directory, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public PluginTests()
    {
        FileIn(Source, "plugin.jsonc", """{"id":"doctor","name":"Doctor","version":"1.2.3","options":{"report":{"type":"string","default":"tests"}}}""");
        FileIn(Source, "lib/format.lua", "return function(value) return 'open: ' .. value end");
        FileIn(Source, "modes/doctor.lua", """
            local s = overshell
            local format = require('format')
            s.command{id='check',keys='<leader>vx',run=function(ctx) s.notify(format(s.plugin.options().report)) end}
            s.on('command.finished', function(ctx) s.notify('exit: ' .. ctx.data.exitCode) end)
            """);
        FileIn(Source, "modes/notes.jsonc", """{"id":"notes","name":"Notes","open":[{"app":"doctor.notes"}]}""");
        FileIn(Source, "apps/doctor.notes.jsonc", """{"name":"Notes","host":"ui","content":{"type":"text","text":"notes"}}""");
        FileIn(Source, "agents/dummy.jsonc", """{"displayName":"QA"}""");
        FileIn(Source, "layouts/quiet.jsonc", """{"description":"focus"}""");
        FileIn(Source, "palettes/quiet.jsonc", """{"colors":{"background":"#121212"}}""");
    }

    [Fact]
    public async Task The_documented_package_filters_commands_and_uses_the_configured_report()
    {
        var store = Store;
        store.Accept(await store.InstallAsync(Path.Combine(AppContext.BaseDirectory, "sample-plugin"), null));
        store.SetOption("test-receipt", "openReport", "true");
        store.SetOption("test-receipt", "report", "\"suite.xml\"");
        var catalog = Load();
        Task<IReadOnlyList<ModeEffect>> Run(string text) => catalog.InvokeAsync("event:command.finished", new()
        {
            ["id"] = "shell", ["cwd"] = _root,
            ["data"] = new JsonObject { ["command"] = text, ["exitCode"] = 1, ["durationMs"] = 70 }
        });
        Assert.Empty(await Run("dotnet tester"));
        Assert.Empty(await Run("git status"));
        foreach (var line in new[] { "dotnet test", "DotNet Test --no-build" })
        {
            var actions = await Run(line);
            Assert.Equal(["notify", "open"], actions.Select(x => x.Operation));
            Assert.Equal("suite.xml", actions.Last().Arguments["input"]?["path"]?.ToString());
            Assert.Equal("shell", actions.Last().Arguments["source"]?.ToString());
        }
    }

    [Theory]
    [InlineData("layouts/quiet.jsonc", "{\"tabs\":null}")]
    [InlineData("agents/dummy.jsonc", "{\"detect\":null}")]
    public async Task Bad_layout_or_agent_update_keeps_the_approved_revision(string file, string invalid)
    {
        var store = Store;
        store.Accept(await store.InstallAsync(Source, null));
        var original = Assert.Single(store.Discover().Active).Package!.Pin;
        FileIn(Source, file, invalid);
        var next = await store.PrepareAsync("doctor", "update");
        Assert.Throws<ArgumentException>(() => store.Accept(next));
        Assert.Equal(original, Assert.Single(store.Discover().Active).Package!.Pin);
    }

    [Fact]
    public async Task Startup_reads_an_approved_index_and_first_use_needs_no_source_or_network()
    {
        var store = Store;
        var review = await store.InstallAsync(Source, null);
        Assert.Empty(store.Discover().All);
        store.Accept(review);
        Directory.Delete(Source, true);
        var catalog = Load();
        Assert.Equal("Ready", Assert.Single(catalog.Plugins.All).Status);
        Assert.Contains(catalog.Keys, k => k.Command == "lua.check");
        Assert.True(catalog.Listens("command.finished"));
        Assert.Equal("doctor.notes", Assert.Single(catalog.Apps).Id);
        Assert.Equal("doctor.notes", Assert.Single(await catalog.InvokeAsync("mode.notes", new())).Arguments["app"]?.ToString());
        Assert.Equal(0, catalog.LoadedPluginCount);
        Assert.Equal("open: tests", Assert.Single(await catalog.InvokeAsync("lua.check", new())).Arguments["text"]?.ToString());
        Assert.Equal(1, catalog.LoadedPluginCount);
        Assert.Equal("exit: 3", Assert.Single(await catalog.InvokeAsync("event:command.finished", new() { ["data"] = new JsonObject { ["exitCode"] = 3 } })).Arguments["text"]?.ToString());
        Assert.NotNull(Core.Agents.AgentRules.Load(null, catalog.Plugins).Find("dummy"));
        Assert.Contains(Core.Layout.LayoutCatalog.Load(null, catalog.Plugins).All, x => x.Name == "quiet");
        Assert.Contains(Core.Appearance.PaletteCatalog.Load(null, catalog.Plugins).All, x => x.Id == "quiet");
        Assert.Empty(new PluginStore(Config, Path.Combine(_root, "other PC")).Discover().Active);
        Assert.DoesNotContain("require(", File.ReadAllText(Path.Combine(Config, "plugins.lock.json")));
    }

    [Fact]
    public async Task Editing_one_file_preserves_comments_and_changing_a_local_revision_requires_a_new_review()
    {
        FileIn(Config, "plugins/doctor.jsonc", "// Personal settings\n{\"path\":\"../source\"}");
        var store = Store;
        Assert.Equal("Needs review", Assert.Single(store.Discover().All).Status);
        var plan = await store.PrepareAsync("doctor", "sync");
        FileIn(Source, "lib/format.lua", "return function() return 'updated' end");
        store.Accept(plan);
        store.SetOption("doctor", "report", "\"coverage\"");
        Assert.StartsWith("// Personal", File.ReadAllText(store.Definition("doctor")));
        Assert.Throws<ArgumentException>(() => store.SetOption("doctor", "report", "true"));
        Assert.Throws<ArgumentException>(() => store.SetOption("doctor", "typo", "true"));
        async Task<string?> Message() => Assert.Single(await Load().InvokeAsync("lua.check", new())).Arguments["text"]?.ToString();
        Assert.Equal("open: coverage", await Message());
        var update = await store.PrepareAsync("doctor", "update");
        Assert.Contains("~ lib/format.lua", update.Changes);
        store.Accept(update);
        Assert.Equal("updated", await Message());
        store.Accept(await store.PrepareAsync("doctor", "rollback"));
        Assert.Equal("open: coverage", await Message());
        store.Configure("doctor", false);
        Assert.False(Load().Contains("lua.check"));
        store.Configure("doctor", true);
        Assert.True(Load().Contains("lua.check"));
        store.Remove("doctor");
        Assert.Empty(store.Discover().All);
        Assert.True(Directory.Exists(Source));
    }

    [Fact]
    public async Task Preview_never_executes_lua_and_failed_updates_keep_the_old_version()
    {
        var store = Store;
        store.Accept(await store.InstallAsync(Source, null));
        FileIn(Source, "modes/doctor.lua", "error('evaluated')");
        var plan = await store.PrepareAsync("doctor", "update");
        Assert.Contains("evaluated", Assert.ThrowsAny<Exception>(() => store.Accept(plan)).Message);
        FileIn(Source, "modes/doctor.lua", "local x = require('../other')");
        var outside = await store.PrepareAsync("doctor", "update");
        Assert.Contains("No such package library", Assert.ThrowsAny<Exception>(() => store.Accept(outside)).Message);
        Assert.True(Load().Contains("lua.check"));
    }

    [Fact]
    public async Task Changed_declarations_cannot_be_overwritten_by_a_stale_review()
    {
        var store = Store;
        store.Accept(await store.InstallAsync(Source, null));
        var update = await store.PrepareAsync("doctor", "update");
        store.Configure("doctor", false);
        Assert.Throws<IOException>(() => store.Accept(update));
        Assert.Empty(store.Discover().Active);
    }

    [Fact]
    public async Task Broken_modules_and_colliding_plugins_leave_unrelated_personal_commands_available()
    {
        Store.Accept(await Store.InstallAsync(Source, null));
        FileIn(Config, "modes/me.lua", "overshell.command{id='check',run=function() overshell.notify('personal') end}");
        FileIn(Config, "modes/review.lua", "not valid lua");
        FileIn(Config, "modes/other.jsonc", "oops");
        var catalog = Load();
        Assert.Equal(2, catalog.Problems.Count);
        Assert.Equal("personal", Assert.Single(await catalog.InvokeAsync("lua.check", new())).Arguments["text"]?.ToString());
        Assert.True(catalog.Contains("mode.review"));
        Assert.Equal("Error", Assert.Single(catalog.Plugins.All).Status);
        Assert.False(catalog.Listens("command.finished"));
    }

    [Fact]
    public void GitHub_subdirectory_uses_only_approved_file_kinds_without_extracting_an_archive()
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        foreach (var name in new[] { "plugin.jsonc", "modes/a.lua", "../modes/b.lua", "modes/../escape.lua", "extensions/other.dll", "settings.jsonc" })
        {
            using var writer = new StreamWriter(zip.CreateEntry("repo-123/p/" + name).Open());
            writer.Write("{}");
        }
        using var input = new ZipArchive(bytes, ZipArchiveMode.Read);
        var files = PluginSource.FromZip(new(Source: "github.com/a/b/p"), "123", "p/", input, default).Files;
        Assert.Equal(["plugin.jsonc", "modes/a.lua"], files.Keys);
    }
}
