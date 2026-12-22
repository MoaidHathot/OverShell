using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Integrations;
using Xunit;

namespace OverShell.Tests;

public sealed class BlockTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private BlockContext Here => new("origin", "first", "main", _root, "dev");
    private void Manifest(string file, string content)
    {
        var path = Path.Combine(_root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void Dotfiles_resolve_preferences_without_silently_overriding_explicit_provider_or_control_policy()
    {
        Manifest("apps/files.jsonc", """{ "host":"terminal", "process":{"executable":"my-files"}, "provides":["files.browse"], "allowControl":false, }""");
        Manifest("settings.jsonc", """{"intents":{"files.browse":{"default":"yazi", "fallback":"builtin.files"}},"blocks":{"workspaceDefaults":{"dev":{"files.browse":"files"}}}}""");
        var catalog = AppCatalog.Load(_root);
        Assert.Empty(catalog.Problems);
        catalog.HasExecutable = _ => true;
        Assert.Equal("files", catalog.Resolve(null, "files.browse", Here).Id);
        Assert.Equal("yazi", catalog.Resolve(null, "files.browse", Here with { Controlled = true }).Id);
        Assert.Equal("yazi", catalog.Resolve("yazi", "files.browse", Here).Id);
        catalog.HasExecutable = _ => false;
        Assert.Equal("builtin.files", catalog.Resolve(null, "files.browse", Here).Id);
        Assert.Throws<ArgumentException>(() => catalog.Resolve("files", "files.browse", Here));
        Assert.Throws<ArgumentException>(() => catalog.Resolve("terminal", "files.browse", Here));
    }

    [Fact]
    public void Typed_defaults_and_literal_argv_are_applied_once()
    {
        Manifest("intents/services.jsonc", """{"inputs":{"env":{"default":"dev"},"count":{"type":"integer","required":true},"name":{"required":true}}}""");
        Manifest("apps/bad.jsonc", """{"host":"terminal", "instance":{"scope":"unknown"}}""");
        Manifest("apps/good.jsonc", """{"host":"terminal", "process":{"executable":"tool","arguments":["{input.env}","{input.count}","{input.name}"]}, "provides":["services"]}""");
        var catalog = AppCatalog.Load(_root);
        Assert.Single(catalog.Problems);
        catalog.HasExecutable = _ => true;
        var input = new JsonObject { ["name"] = "{context.cwd}  \" %PATH%" };
        Assert.Throws<ArgumentException>(() => catalog.Plan(new(Intent: "services", Input: input), Here));
        input["count"] = "2";
        Assert.Throws<ArgumentException>(() => catalog.Plan(new(Intent: "services", Input: input), Here));
        input["count"] = 2;
        var launch = catalog.Plan(new(Intent: "services", Input: input), Here);
        Assert.Equal(["dev", "2", "{context.cwd}  \" %PATH%"], launch.Process!.Arguments);
        Assert.Null(input["env"]);
    }

    [Fact]
    public void Reuse_follows_worktrees_and_companion_keys_are_conversation_local()
    {
        var catalog = new AppCatalog(_root) { HasExecutable = _ => true };
        var repo = Directory.CreateDirectory(Path.Combine(_root, "worktree")).FullName;
        Manifest("worktree/.git", "gitdir: elsewhere");
        var launch = catalog.Plan(new("lazygit", Cwd: repo), Here);
        Assert.Equal(launch.ReuseKey, catalog.Plan(new("lazygit", Cwd: Path.Combine(repo, "src")), Here).ReuseKey);
        Assert.NotEqual(launch.ReuseKey, catalog.Plan(new("lazygit"), Here).ReuseKey);
        Assert.Null(catalog.Plan(new("lazygit", New: true), Here).ReuseKey);
        var preview = new OpenBlock("browser", Companion: new(Key: "checkout"));
        Assert.NotEqual(catalog.Plan(preview, Here).ReuseKey, catalog.Plan(preview, Here with { Source = "other" }).ReuseKey);
        Assert.NotEqual(catalog.Plan(preview, Here).ReuseKey, catalog.Plan(preview, Here with { Session = "next" }).ReuseKey);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080/x", true)]
    [InlineData("http://[::1]:8080", true)]
    [InlineData("https://localhost.example.com", false)]
    [InlineData("http://user:password@localhost", false)]
    [InlineData("file:///c:/foo", false)]
    [InlineData("overshell://focus/a", false)]
    public void Control_navigation_policy(string value, bool expected) => Assert.Equal(expected, WebPolicy.Allowed(value, true));

    [Fact]
    public void Shipped_layout_uses_the_users_intent_provider_and_typed_file_selection()
    {
        Manifest("settings.jsonc", """{ "intents": { "files.browse": { "default": "yazi" } } }""");
        var catalog = AppCatalog.Load(_root);
        catalog.HasExecutable = _ => true;
        var recipe = BlockRecipe.Compile(catalog, catalog.Plan(new("project-explorer"), Here), Here);
        Assert.Equal(3, recipe.Tree.Visible().Count());
        var selection = recipe.Connections.Single(w => w.Event == "selection.changed");
        Assert.Equal("yazi", recipe.Leaves[selection.From].App.Adapter);
        Assert.Equal("preview", recipe.Leaves[selection.To].App.Host);
        var tool = catalog.Plan(new(Intent: "project.inspect"), Here);
        Assert.Contains(new DirectoryInfo(_root).Name, tool.Content!["children"]![0]!["text"]!.ToString());
    }

    [Fact]
    public void Nested_recipes_wire_local_names_and_reject_cycles_before_instantiation()
    {
        Manifest("apps/explore.jsonc", """
        {"host":"layout", "layout":{"split":"vertical", "children":[
          {"id":"files","intent":"files.browse","size":"40%"}, {"id":"preview","intent":"files.preview"}]},
          "connections":[{"from":"files","event":"selection.changed","to":"preview","action":"preview.open"}]}
        """);
        Manifest("apps/loop.jsonc", """{"host":"layout", "layout":{"app":"loop"}}""");
        var catalog = AppCatalog.Load(_root);
        Assert.Empty(catalog.Problems);
        var recipe = BlockRecipe.Compile(catalog, catalog.Plan(new("explore"), Here), Here);
        Assert.True(recipe.Tree.Rows);
        Assert.Equal(.4, recipe.Tree.Ratio, 3);
        Assert.Equal("preview", recipe.Leaves[Assert.Single(recipe.Connections).To].App.Host);
        Assert.Throws<ArgumentException>(() => BlockRecipe.Compile(catalog, catalog.Plan(new("loop"), Here), Here));
    }

    [Fact]
    public void Split_stack_switch_tear_out_and_close_preserve_identity_and_focus()
    {
        var layout = new BlockLayout();
        var tab = layout.Add(PaneTree.Leaf("a"));
        layout.Place(PaneTree.Leaf("b"), new("split"), "a", false);
        layout.Place(PaneTree.Leaf("c"), new("split", "below"), "b", false);
        layout.Place(PaneTree.Leaf("d"), new("split"), "b", false, stack: true);
        Assert.Equal("a", tab.Focused);
        Assert.Equal(["a", "b", "c"], tab.Root.Visible());
        tab.Focus("d");
        tab.Resize("c", .3);
        Assert.Equal(.7, tab.Root.Second!.Ratio, 3);
        Assert.Equal(["a", "d", "c"], tab.Root.Visible());
        layout.Link("b", new("a", "file", null, true));
        layout.Link("c", new("b", "file", null, true));
        Assert.Throws<ArgumentException>(() => layout.Link("a", new("c", "file", null, true)));
        Assert.Throws<ArgumentException>(() => layout.Move("d", new("split"), "missing"));
        layout.Move("d", new("floating"));
        Assert.Equal(["a", "b", "c"], tab.Root.Visible());
        layout.Remove("b");
        Assert.Empty(layout.Links);
        Assert.Equal(["a", "c"], tab.Root.Visible());
        Assert.Equal("c", tab.Root.Second!.Selected);
    }

    [Fact]
    public void Repeated_arbitrary_moves_never_duplicate_or_orphan_a_live_block()
    {
        var layout = new BlockLayout();
        var ids = Enumerable.Range(0, 12).Select(i => i.ToString()).ToArray();
        foreach (var id in ids) layout.Add(PaneTree.Leaf(id));
        var rng = new Random(511);
        for (var i = 0; i < 500; i++)
        {
            var a = ids[rng.Next(ids.Length)];
            var b = ids[rng.Next(ids.Length)];
            layout.Move(a, new(a == b ? "tab" : "split", i % 2 == 0 ? "above" : "right"), b, stack: i % 3 == 0);
            Assert.Equal(ids.Order(), layout.Pages.SelectMany(p => p.Root.Ids()).Order());
            Assert.All(layout.Pages, p => Assert.Contains(p.Focused, p.Root.Visible()));
        }
    }

    [Fact]
    public void Cli_preserves_cwd_source_and_literal_inputs_with_independent_placement()
    {
        var (op, args) = BlockClient.Parse(["open", "files.preview", "--path", "a b.md", "--below", "--size", "42%", "--companion", "result", "--background"], _root);
        var req = Jsonc.To<OpenBlock>(args, out var error);
        Assert.Null(error);
        Assert.Equal("open", op);
        Assert.Equal(_root, req!.Cwd);
        Assert.False(req.Activate);
        Assert.Equal("result", req.Companion!.Key);
        Assert.Equal("a b.md", req.Input!["path"]!.ToString());
        Assert.Equal(new Placement("split", "below", "42%"), req.Presentation);
        Assert.Throws<ArgumentException>(() => BlockClient.Parse(["app", "toggle", "--cwd", "."], _root));
        Assert.Throws<ArgumentException>(() => BlockClient.Parse(["block", "close", "--unknown"], _root));
    }

    [Fact]
    public async Task Mcp_creation_and_updates_use_the_block_transport_and_validate_required_targets()
    {
        var routes = new List<(string Route, JsonObject? Data)>();
        var server = new McpServer((method, route, body, token) =>
        {
            routes.Add((route, body));
            return Task.FromResult<(int, JsonNode?)>((200, new JsonObject { ["id"] = "card" }));
        }, "test");
        async Task<bool> Call(string name, JsonObject args)
        {
            var reply = await server.HandleAsync(new JsonObject { ["id"] = 7, ["method"] = "tools/call", ["params"] = new JsonObject
                { ["name"] = "overshell_" + name, ["arguments"] = args } }, default);
            return reply?["result"]?["isError"]?.GetValue<bool>() == true;
        }
        Assert.False(await Call("show_ui", new() { ["companion"] = new JsonObject { ["key"] = "plan" }, ["content"] = new JsonObject { ["type"] = "text" } }));
        Assert.Equal("/v1/blocks/open", routes[0].Route);
        Assert.Equal("ui.show", routes[0].Data!["intent"]!.ToString());
        Assert.Equal("plan", routes[0].Data!["companion"]!["key"]!.ToString());
        Assert.True(await Call("manage_block", new() { ["action"] = "close" }));
        Assert.False(await Call("update_ui", new() { ["block"] = "card", ["content"] = new JsonObject { ["type"] = "form" } }));
        Assert.Equal(2, routes.Count);
        Assert.Equal("/v1/blocks/manage", routes[1].Route);
        Assert.Equal("ui.update", routes[1].Data!["action"]!.ToString());
    }

    public void Dispose() => Directory.Delete(_root, true);
}
