using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Modes;
using Xunit;

namespace OverShell.Tests;

public sealed class ModeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public async Task Shipped_review_uses_only_public_provider_contracts()
    {
        var modes = ModeCatalog.Load(_root);
        var catalog = AppCatalog.Load(_root);
        var actions = await modes.InvokeAsync("mode.review", new() { ["input"] = new JsonObject { ["url"] = "http://localhost:5173/" }, ["title"] = "Checkout" });
        var plans = actions.Select(a => catalog.Plan(Jsonc.To<OpenBlock>(a.Arguments, out _)!, new("terminal", "tab", "main", _root))).ToList();
        Assert.Equal(["browser", "diff", "tests", "ui"], plans.Select(p => p.App.Host));
        Assert.Equal(4, plans.Select(p => p.ReuseKey).Distinct().Count());
        var submit = await modes.InvokeAsync("event:submit", new() { ["key"] = "review", ["data"] = new JsonObject { ["button"] = "review.accept", ["comment"] = "Ship it" } });
        Assert.Equal("Accepted: Ship it", Assert.Single(submit).Arguments["text"]!.ToString());
    }

    [Fact]
    public async Task A_mode_installed_in_dotfiles_can_create_apps_bind_commands_and_handle_events()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "modes", "studio")).FullName;
        File.WriteAllText(Path.Combine(dir, "init.lua"), """
        assert(io == nil and os == nil and require == nil and loadfile == nil and debug == nil)
        overshell.app.register{id='mine', executable='tool.exe', scope='worktree', presentation='floating'}
        overshell.keymap.set('<leader>tg', function(ctx) overshell.app.toggle('mine') end)
        overshell.mode.register{id='studio', run=function(ctx) overshell.open{intent='files.preview', input={path=ctx.input.path}} end}
        overshell.on('server.ready', function(ctx) overshell.notify(ctx.data.url) end)
        """);
        var catalog = ModeCatalog.Load(_root);
        Assert.Equal("tool.exe", Assert.Single(catalog.Apps).Process!.Executable);
        var key = catalog.Keys.Single(k => k.Keys.EndsWith("t g", StringComparison.Ordinal));
        Assert.Equal("toggle", Assert.Single(await catalog.InvokeAsync(key.Command!, new())).Operation);
        var effects = await catalog.InvokeAsync("mode.studio", new() { ["input"] = new JsonObject { ["path"] = "file.md" } });
        Assert.Equal("file.md", effects.Single().Arguments["input"]!["path"]!.ToString());
        Assert.Equal("example", (await catalog.InvokeAsync("event:server.ready", new() { ["data"] = new JsonObject { ["url"] = "example" } })).Single().Arguments["text"]!.ToString());
    }

    [Fact]
    public void Runaway_modules_and_cyclic_outputs_do_not_block_or_leak_actions()
    {
        Assert.Throws<InvalidOperationException>(() => new LuaWorkspace("bad.lua", "while true do end"));
        var vm = new LuaWorkspace("bad.lua", "overshell.command{id='bad',run=function() local a={}; a.self=a; overshell.open(a) end}");
        Assert.ThrowsAny<Exception>(() => vm.Invoke("lua.bad", new()));
    }

    private void Module(string path, string source)
    {
        var file = Path.Combine(_root, "modes", path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, source);
    }

    [Fact]
    public async Task Documented_modes_work_with_direct_app_launch_and_the_same_user_inputs_as_the_cli()
    {
        var (modes, apps, problem) = WorkspacePackages.Read(Path.Combine(AppContext.BaseDirectory, "examples"));
        Assert.Null(problem);
        var here = new BlockContext("shell", "page", "main", _root);
        var direct = apps.Plan(new("studio.info"), here);
        var viaIntent = apps.Plan(new(Intent: "studio.summary"), here);
        Assert.True(JsonNode.DeepEquals(direct.Content, viaIntent.Content));
        var context = new JsonObject { ["title"] = "Cart", ["cwd"] = _root, ["input"] = new JsonObject { ["note"] = "Check totals" } };
        var studio = await modes.InvokeAsync("mode.studio", context);
        var launch = studio.Select(a => apps.Plan(Jsonc.To<OpenBlock>(a.Arguments, out _)!, here)).ToArray();
        Assert.Equal(["builtin.files", "studio.info"], launch.Select(p => p.App.Id));
        Assert.Equal("Check totals", launch[1].Content!["children"]![2]!["text"]!.ToString());
        context["input"] = new JsonObject { ["document"] = "guide.md" };
        var reading = Assert.Single(await modes.InvokeAsync("mode.focus", context));
        Assert.Equal("Notes · Cart", reading.Arguments["title"]!.ToString());
        Assert.Equal("guide.md", reading.Arguments["input"]!["path"]!.ToString());
    }

    [Fact]
    public async Task Json_mode_preserves_typed_values_passed_to_an_intent_and_interpolates_its_title_as_text()
    {
        Module("line.jsonc", """
          {"id":"line", "name":"Go to line", "inputs":{"row":{"type":"integer", "default":12}},
           "open":[{"intent":"code.view", "input":{"line":"{input.row}","path":"sample.cs"}, "title":"Line {input.row}"}]}
          """);
        var action = Assert.Single(await ModeCatalog.Load(_root).InvokeAsync("mode.line", new()));
        var plan = new AppCatalog(_root).Plan(Jsonc.To<OpenBlock>(action.Arguments, out _)!, new("a", "t", "main", _root));
        Assert.Equal(12, plan.Input["line"]!.GetValue<int>());
        Assert.Equal("Line 12", plan.Title);
    }

    [Theory]
    [InlineData("bad.jsonc", """{"id":"jump", "name":"Jump", "inputs":{"row":{"type":"integer","default":"wrong"}}, "open":[{"app":"terminal"}]}""")]
    [InlineData("broken.jsonc", """{"id":"jump", "name":"Jump", "open":[{"app":"terminal", "presentation":{"mode":"oops"}}]}""")]
    [InlineData("wrong.lua", "overshell.mode.register{id='jump',inputs='oops',run=function() end}")]
    [InlineData("provider.lua", "overshell.app.register{id='mine',host='files',process={executable='foo'}}")]
    public void Invalid_mode_edits_name_the_file_and_fail_at_load_instead_of_launch(string path, string content)
    {
        Module(path, content);
        Assert.Contains(path, WorkspacePackages.Read(_root).Problem);
    }

    [Fact]
    public async Task Declarative_override_composes_with_Lua_and_resolves_typed_inputs_once()
    {
        Module("custom.jsonc", """
        { // The file name is independent of the registered mode ID.
          "id":"review", "name":"My review", "version":1,
          "inputs":{"note":{"type":"string","required":true}},
          "open":[{"intent":"ui.show", "title":"{context.title}", "content":{"type":"text","text":"{input.note}"}}],
        }
        """);
        Module("my-tools/init.lua", """
        overshell.mode.register{id='compose', run=function(ctx)
          overshell.mode.open{id='review', input={note=ctx.input.note}}
          overshell.open{intent='code.view', input={line=12, column=3}}
        end}
        """);
        var catalog = ModeCatalog.Load(_root);
        Assert.EndsWith("custom.jsonc", catalog.Source("mode.review"));
        Assert.EndsWith("init.lua", catalog.Source("mode.compose"));
        Assert.False(catalog.Listens("submit"));
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.InvokeAsync("mode.review", new()));
        var data = new JsonObject { ["input"] = new JsonObject { ["note"] = "{context.title}" }, ["title"] = "Shipping" };
        var batch = await catalog.InvokeAsync("mode.compose", data);
        Assert.Equal(2, batch.Count);
        Assert.Equal("Shipping", batch[0].Arguments["title"]!.ToString());
        Assert.Equal("{context.title}", batch[0].Arguments["content"]!["text"]!.ToString());
        Assert.Equal(12, batch[1].Arguments["input"]!["line"]!.GetValue<int>());
    }

    [Fact]
    public async Task Nested_modes_share_control_and_limits_and_fail_before_returning_an_action()
    {
        Module("nested.lua", """
        local o = overshell
        o.mode.register{id='manual', allowControl=false, run=function() o.app.open('terminal') end}
        o.mode.register{id='parent', run=function() o.notify('start'); o.mode.open{id='manual'} end}
        o.mode.register{id='loop', run=function() o.mode.open{id='loop'} end}
        o.mode.register{id='many', run=function() for i=1,17 do o.mode.open{id='manual'} end end}
        """);
        var modes = ModeCatalog.Load(_root);
        foreach (var name in new[] { "manual", "parent" })
            await Assert.ThrowsAsync<ArgumentException>(() => modes.InvokeAsync("mode." + name, new() { ["controlled"] = true }));
        foreach (var name in new[] { "loop", "many" })
            await Assert.ThrowsAsync<ArgumentException>(() => modes.InvokeAsync("mode." + name, new()));
        Assert.Equal(["notify", "open"], (await modes.InvokeAsync("mode.parent", new())).Select(a => a.Operation));
    }

    [Fact]
    public async Task An_event_listener_failure_does_not_cancel_a_different_package_or_partially_apply_the_failing_callback()
    {
        Module("early.lua", "overshell.on('submit', function(e) overshell.open{app='terminal'}; error('offline') end)");
        var modes = ModeCatalog.Load(_root);
        var results = await modes.InvokeAsync("event:submit", new() { ["key"] = "review", ["data"] = new JsonObject { ["button"] = "review.history" } });
        Assert.Equal(["diagnostic", "feedback"], results.Select(a => a.Operation));
        Assert.Contains("early.lua", results[0].Arguments["text"]!.ToString());
        Assert.True(results[1].Arguments["history"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Lua_providers_are_available_to_settings_on_cold_load_and_multiple_invocations_serialize()
    {
        Module("studio.lua", """
        local count=0
        overshell.intent.register{id='studio.output', inputs={level={type='integer',default=1}}}
        overshell.app.register{id='studio', host='ui', provides={'studio.output'}, content={type='text',text='{input.level}'}}
        overshell.mode.register{id='counter',run=function(ctx) count=count+1; overshell.notify(tostring(count)) end}
        """);
        File.WriteAllText(Path.Combine(_root, "settings.jsonc"), """{"blocks":{"startup":"studio"},"intents":{"studio.output":{"default":"studio"}}}""");
        var (modes, apps, problem) = WorkspacePackages.Read(_root);
        Assert.Null(problem);
        Assert.EndsWith("studio.lua", apps.Definition("studio"));
        Assert.Equal("1", apps.Plan(new(Intent: "studio.output"), new("a", "t", "main", _root)).Content!["text"]!.ToString());
        var batches = await Task.WhenAll(Enumerable.Range(1, 30).Select(i => modes.InvokeAsync("mode.counter", new())));
        Assert.Equal(Enumerable.Range(1, 30), batches.Select(b => int.Parse(b.Single().Arguments["text"]!.ToString())).Order());
    }

    [Fact]
    public void A_bad_cold_install_identifies_the_file_and_preserves_shipped_modes()
    {
        Module("oops.lua", "overshell.mode.register{id='oops',version='invalid',run=function() end}");
        var packages = WorkspacePackages.Read(_root);
        Assert.Contains("oops.lua", packages.Problem);
        Assert.True(packages.Modes.Contains("mode.inspect"));
        Assert.True(packages.Modes.Contains("mode.review"));
        Assert.False(packages.Modes.Contains("mode.oops"));
    }
}
