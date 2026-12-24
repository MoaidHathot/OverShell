using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Modes;
using OverShell.Core.Tabs;
using Xunit;

namespace OverShell.Tests;

public sealed class LuaCustomizationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(_root, true);
    private ModeCatalog Load(string source, string module = "experiment")
    {
        var modes = Directory.CreateDirectory(Path.Combine(_root, "modes"));
        File.WriteAllText(Path.Combine(modes.FullName, module + ".lua"), source);
        return ModeCatalog.Load(_root);
    }

    private static JsonObject Snapshot() => JsonNode.Parse("""
        {"id":"b1","tab":"p1","workspace":"main","window":"main","projectRoot":"checkout",
         "new":{"cwd":"match"},"current":{"id":"p1","isAgent":true},
         "tabs":[{"id":"p1","cwd":"match","panes":["b1","b2"]},{"id":"p2","cwd":"match"},{"id":"p3","cwd":"other"}],
         "blocks":[{"id":"b1","tab":"p1"},{"id":"b2","tab":"p1"}],
         "agents":[{"id":"b1","state":"Working"}],"settings":{"tabs.newTabPosition":"end"},
         "instance":{"name":"main"},"projects":[{"id":"checkout"}],"windows":[{"id":"main"}]}
        """)!.AsObject();

    // Policy correctness is independent of available thread-pool slots on CI.
    private static async Task<TabPosition?> Evaluate(ModeCatalog modes, JsonObject context)
    {
        var (position, error) = await modes.EvaluatePlacementAsync(context).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(error);
        return position;
    }

    [Fact]
    public void Native_creation_falls_back_when_the_worker_cannot_run_before_the_deadline()
    {
        var pending = new TaskCompletionSource<(TabPosition?, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var decision = ModeCatalog.PlacementWithinBudget(pending.Task);
        pending.SetResult((new TabPosition("start"), null));
        Assert.Equal((null, "Placement exceeded 40 ms"), decision);
        Assert.Equal(new TabPosition("start"), ModeCatalog.PlacementWithinBudget(pending.Task).Position);
    }

    [Fact]
    public async Task Optional_examples_are_the_documented_scripts_and_work_together_without_replacing_user_code()
    {
        foreach (var example in WorkspaceDoctor.Examples)
        {
            var installed = WorkspaceDoctor.WriteExample(_root, example.Id);
            var file = Path.Combine(AppContext.BaseDirectory, "examples", "modes", example.Id + ".lua");
            Assert.Equal(File.ReadAllText(file), File.ReadAllText(installed));
            Assert.Throws<IOException>(() => WorkspaceDoctor.WriteExample(_root, example.Id));
        }
        Assert.Throws<ArgumentException>(() => WorkspaceDoctor.WriteExample(_root, "../other"));
        var (modes, _, problem) = WorkspacePackages.Read(_root);
        Assert.Null(problem);
        var ctx = Snapshot();
        ctx["cwd"] = _root;
        ctx["companions"] = new JsonObject();
        Assert.Equal(new TabPosition("projectEnd"), await Evaluate(modes, ctx));
        ctx["current"]!["isAgent"] = false;
        Assert.Equal(new TabPosition(After: "p1"), await Evaluate(modes, ctx));
        var open = Assert.Single(await modes.InvokeAsync("lua.sidecar", ctx));
        Assert.Equal("p1", open.Arguments["position"]!["after"]!.ToString());
        Assert.False(open.Arguments["activate"]!.GetValue<bool>());
        var pulse = Assert.Single(await modes.InvokeAsync("lua.pulse", ctx));
        Assert.Equal("ui.show", pulse.Arguments["intent"]!.ToString());
        Assert.Contains("All clear.", pulse.Arguments["content"]!.ToString());
        ctx["controlled"] = true;
        Assert.Null(await Evaluate(modes, ctx));
        await Assert.ThrowsAsync<ArgumentException>(() => modes.InvokeAsync("lua.sidecar", ctx));
        var valid = WorkspaceDoctor.Inspect(_root, ["doctor", "modes"], _root);
        Assert.True(valid.Ok, valid.Text);
    }

    [Fact]
    public void Installing_a_template_cannot_displace_an_existing_policy_or_command()
    {
        Load("overshell.tabs.placement(function() return 'end' end)\novershell.command{id='pulse',run=function() end}");
        foreach (var name in new[] { "tab-flow", "pulse" })
        {
            Assert.Throws<ArgumentException>(() => WorkspaceDoctor.WriteExample(_root, name));
            Assert.False(File.Exists(Path.Combine(_root, "modes", name + ".lua")));
        }
    }

    [Fact]
    public void Exported_position_schemas_follow_runtime_strategies()
    {
        var contracts = JsonNode.Parse(EmbeddedResources.Read("sdk/contracts.json"))!;
        Assert.Equal(TabPlacement.Strategies.Select(s => s.Id).Order(),
            contracts["definitions"]!["tabStrategy"]!["enum"]!.AsArray().Select(value => value!.ToString()).Order());
        var schema = JsonNode.Parse(EmbeddedResources.Read("sdk/settings.schema.json"))!;
        Assert.Equal(TabPlacement.Default, schema["properties"]!["tabs"]!["properties"]!["newTabPosition"]!["default"]!.ToString());
    }

    [Fact]
    public async Task Placement_can_inspect_an_ordered_snapshot_and_decline_or_return_a_live_anchor()
    {
        var modes = Load("""
            local t = overshell.tabs
            t.placement(function(ctx)
              if ctx.new.scratch then return 'end' end
              if not t.current() then return nil end
              for i=#ctx.tabs,1,-1 do
                if ctx.tabs[i].cwd == ctx.new.cwd then return {after=ctx.tabs[i].id} end
              end
            end)
            """);
        var context = Snapshot();
        Assert.Equal(new TabPosition(After: "p2"), await Evaluate(modes, context));
        context.Remove("current");
        Assert.Null(await Evaluate(modes, context));
        context["new"]!["scratch"] = true;
        Assert.Equal(new TabPosition("end"), await Evaluate(modes, context));
        Assert.Contains("experiment.lua", WorkspaceDoctor.Inspect(_root, ["doctor", "modes"], _root).Text);
    }

    [Theory]
    [InlineData("while true do end")]
    [InlineData("return {before='p1',after='p2'}")]
    [InlineData("return 'nonsense'")]
    [InlineData("return false")]
    [InlineData("return 'start','end'")]
    [InlineData("return {after=2}")]
    [InlineData("local a={}; a.before=a; return a")]
    [InlineData("for i=1,129 do overshell.tabs.current() end")]
    [InlineData("overshell.tabs.open{}")]
    [InlineData("overshell.events.on('opened',function() end)")]
    [InlineData("error('no placement today')")]
    public async Task Bad_policies_are_bounded_and_cannot_queue_side_effects(string body)
    {
        var modes = Load("overshell.tabs.placement(function(ctx) " + body + " end)\n" +
            "overshell.command{id='ok',run=function() overshell.notify('still live') end}");
        var (position, error) = await modes.EvaluatePlacementAsync(Snapshot()).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(position);
        Assert.NotNull(error);
        Assert.Equal("still live", Assert.Single(await modes.InvokeAsync("lua.ok", Snapshot()).WaitAsync(TimeSpan.FromSeconds(4))).Arguments["text"]!.ToString());
    }

    [Fact]
    public async Task A_placement_never_queues_behind_an_event_or_reads_its_partial_state()
    {
        var modes = Load("""
            local s=overshell
            local status='start'
            s.events.on('probe',function()
              status='intermediate'
              s.workspaces.list()
              status='groupEnd'
            end)
            s.tabs.placement(function() return status end)
            """);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var callback = modes.InvokeAsync("event:probe", Snapshot(), query: _ =>
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return new JsonArray();
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.Equal((null, "Lua is busy"), modes.DecidePlacement(Snapshot()));
            Assert.False(callback.IsCompleted);
        }
        finally { release.Set(); }
        Assert.Empty(await callback);
        Assert.Equal(new TabPosition("groupEnd"), await Evaluate(modes, Snapshot()));
    }

    [Fact]
    public async Task A_policy_can_resolve_a_pane_ID_from_the_lightweight_strip_without_the_block_catalog()
    {
        var modes = Load("""
            overshell.tabs.placement(function(ctx)
              return {after=overshell.tabs.get(ctx.id).id}
            end)
            """);
        var strip = Snapshot();
        strip.Remove("blocks");
        Assert.Equal(new TabPosition(After: "p1"), await Evaluate(modes, strip));
    }

    [Fact]
    public void Duplicate_policies_are_an_actionable_configuration_error()
    {
        const string policy = "overshell.tabs.placement(function() return 'end' end)";
        Load(policy, "first");
        var problem = Assert.Throws<ArgumentException>(() => Load(policy, "second")).Message;
        Assert.Contains("first.lua", problem);
        Assert.Contains("second.lua", problem);
    }

    [Fact]
    public void Watcher_compares_source_contents_including_json_and_same_length_edits()
    {
        const string text = "overshell.tabs.placement(function() return 'groupEnd' end)";
        var first = Load(text);
        Assert.True(first.SameModules(Load(text)));
        Assert.False(first.SameModules(Load(text.Replace("groupEnd", "GroupEnd"))));
        File.WriteAllText(Path.Combine(_root, "modes", "notes.jsonc"), """{"id":"notes","name":"Notes","open":[{"app":"terminal"}]}""");
        Assert.False(first.SameModules(Load(text)));
    }

    [Fact]
    public async Task Queries_are_isolated_data_and_the_new_ui_table_retains_the_v1_call_shape()
    {
        var modes = Load("""
            local s=overshell
            assert(s.version==1 and s.apiLevel==2 and os==nil and io==nil and debug==nil)
            s.commands.register{id='test',run=function(c)
              local tabs=s.tabs.list(); tabs[1].id='changed'
              assert(s.tabs.get('b1').id==c.tab and s.tabs.list()[1].id=='p1')
              assert(s.tabs.get('gone')==nil and s.tabs.current().isAgent)
              assert(#s.panes.list(c.tab)==2 and s.panes.current().id=='b1')
              assert(s.windows.current().id=='main' and s.workspaces.current().name=='main')
              assert(s.agents.current().state=='Working' and s.projects.current().id=='checkout')
              assert(s.keymap.get('tab.new')=='Ctrl+Shift+T' and s.settings.get('tabs.newTabPosition')=='end')
              s.ui{title='Legacy'}; s.ui.open{title='Panel'}; s.ui.notify('Ready')
              s.tabs.open{position={after=c.tab}}; s.tabs.duplicate('p2',{activate=false})
              s.tabs.move{id='p3',position='start'}; s.tabs.focus('p1'); s.tabs.rename('p2','Two'); s.tabs.group('p3','Work')
              s.panes.split{direction='below'}; s.panes.balance('b1'); s.panes.resize('b2','30%')
            end}
            """);
        var context = Snapshot();
        var result = await modes.InvokeAsync("lua.test", context, query: key => key == "commands"
            ? JsonNode.Parse("""[{"id":"tab.new","keys":"Ctrl+Shift+T"}]""") : null);
        Assert.Equal(["open","open","notify","tabs.open","tabs.duplicate","tabs.move","tabs.focus","tabs.rename","tabs.group","open","manage","manage"],
            result.Select(t => t.Operation));
        Assert.Equal("ui.show", result[0].Arguments["intent"]!.ToString());
        Assert.Equal("p1", result[3].Arguments["position"]!["after"]!.ToString());
        Assert.False(result[4].Arguments["activate"]!.GetValue<bool>());
        Assert.Equal("p1", context["tabs"]![0]!["id"]!.ToString());
    }

    [Fact]
    public async Task Nested_commands_inherit_limits_and_control_and_event_failures_are_isolated()
    {
        var modes = Load("""
            local s=overshell
            s.tabs.on('opened',function() s.notify('discard'); error('broken') end)
            s.command{id='loop',run=function() s.commands.run('lua.loop') end}
            s.command{id='private',allowControl=false,run=function(c) s.notify(c.input.value) end}
            s.mode.register{id='caller',run=function() s.commands.run('lua.private',{value='ok'}) end}
            """);
        modes = Load("overshell.events.on('tab.opened',function() overshell.notify('other') end)", "other");
        Assert.Equal(["diagnostic", "notify"], (await modes.InvokeAsync("event:tab.opened", Snapshot())).Select(a => a.Operation));
        Assert.Equal("ok", Assert.Single(await modes.InvokeAsync("mode.caller", Snapshot())).Arguments["text"]!.ToString());
        await Assert.ThrowsAsync<ArgumentException>(() => modes.InvokeAsync("mode.caller", new() { ["controlled"] = true }));
        await Assert.ThrowsAsync<ArgumentException>(() => modes.InvokeAsync("lua.loop", Snapshot()));
    }
}
