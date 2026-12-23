using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Blocks;
using OverShell.Core.Integrations;
using OverShell.Core.Tabs;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static void SeedLuaSdk()
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR"))) return;
        Directory.CreateDirectory(AppPaths.ModesDir);
        Directory.CreateDirectory(AppPaths.WorkspacesDir);
        Directory.CreateDirectory(AppPaths.AgentsDir);
        File.WriteAllText(Path.Combine(AppPaths.WorkspacesDir, "pair.jsonc"), """{"name":"Pair","tabs":[{"label":"API"},{"label":"Tests"}]}""");
        File.WriteAllText(Path.Combine(AppPaths.AgentsDir, "fixture.jsonc"), """{"id":"fixture","displayName":"Fixture","launch":"Write-Host ('fixture-'+'launched')"}""");
        File.WriteAllText(Path.Combine(AppPaths.ModesDir, "customize.lua"), """
            local s, t = overshell, overshell.tabs
            assert(s.version==1 and s.apiLevel==2)
            local seen = {}
            local function mark(event)
              seen[event.event] = true
              if event.data.tab and event.data.tab.title=='Discard me' then seen.ghost=true end
            end
            s.events.on('workspace.ready',mark)
            s.settings.on('changed',mark)
            s.agents.on('stateChanged',mark)
            for _,name in ipairs({'focused','moved','grouped','renamed'}) do t.on(name,mark) end
            t.on('opened',function(e)
              mark(e)
              if e.data.tab.title=='Auto tag' then t.rename(e.tab,'From event') end
              if e.data.tab.title=='Only once' then t.open{label='Only once',position='end'} end
              if e.data.tab.title=='Split me' then s.panes.split{source='self',activate=false} end
            end)
            t.on('closed',function(e)
              assert(t.get(e.tab)==nil and e.data.tab.id==e.tab)
              mark(e); s.ui.notify('Closed: '..e.data.tab.title)
            end)
            t.placement(function(ctx)
              if ctx.new.label=='Fail' then error('bad policy') end
              if ctx.new.label=='Stale' then return {before='closed-id'} end
              if ctx.new.label=='Fallback' then return nil end
              if ctx.new.scratch then return 'start' end
              if ctx.current then return {after=ctx.current.id} end
            end)
            s.commands.register { id='sidecar', name='Tabs: New sidecar', keys='<leader>vn',
              run=function(c) t.open{cwd=c.cwd,position={after=c.tab},label='Sidecar',activate=false} end }
            s.app.register {id='local-only',host='terminal',allowControl=false}
            s.mode.register { id='probe',run=function(c)
              local i=c.input
              if i.test=='read' then
                assert(t.current().id==c.tab and t.get(c.id).id==c.tab and #t.list()==i.count)
                assert(s.panes.current().id==c.id and s.panes.get(c.id).tab==c.tab)
                assert(s.windows.current().main and s.windows.get('main').workspace==c.workspace)
                assert(s.workspaces.current().current and s.workspaces.list()[1].current)
                assert(s.projects.current().root and #s.projects.list()>=1)
                assert(s.commands.get('tab.new') and s.keymap.get('tab.new') and s.settings.get('tabs.newTabPosition')=='end')
                assert(#s.workspaces.recipes()==1 and s.workspaces.recipes()[1].id=='pair')
              elseif i.test=='filtered' then
                assert(t.get(i.hidden)==nil and s.panes.get(i.hidden)==nil and #s.commands.list()==0 and #s.workspaces.list()==1)
              elseif i.test=='events' then
                for _,name in ipairs(i.names) do assert(seen[name], 'missing '..name) end
              elseif i.test=='rollback' then
                t.rename(c.tab,'Discard me'); t.group(c.tab,'Discard'); t.move{id=c.tab,position='end'}
                t.open{label='Transient',position='start'}; s.manage{action='unsupported'}
              elseif i.test=='committed' then assert(not seen.ghost,'received an event from a failed batch')
              elseif i.test=='project' then
                assert(s.projects.current().root==i.root)
                assert(#s.projects.tasks()==i.count and #s.projects.workspaces()==(i.count>0 and 1 or 0))
                if i.count>0 then assert(s.projects.workspaces()[1].id=='pair') end
              elseif i.test=='projectOpen' then s.projects.open('pair')
              elseif i.test=='task' then s.projects.task('browse')
              elseif i.test=='newWindow' then s.windows.open()
              elseif i.test=='windows' then
                assert(#s.windows.list()==2 and not s.windows.get(i.id).main)
                s.windows.focus(i.id)
              elseif i.test=='workfocus' then s.workspaces.focus(s.workspaces.current().id)
              elseif i.test=='hide' then s.panes.hide(c.id)
              elseif i.test=='mixed' then
                assert(s.panes.current().id==c.id and t.get(i.hidden)==nil and s.panes.get(i.hidden)==nil)
              elseif i.test=='header' then
                assert(t.get(c.id).id==c.tab and #t.get(c.tab).panes==2)
                t.rename(c.tab,'Review pair'); t.group(c.tab,'Review'); t.move{id=c.tab,position='groupStart'}
              elseif i.test=='verifyHeader' then
                local tab=t.get(c.tab)
                assert(tab.title==i.title and tab.group==i.group and tab.index==i.index,
                  tab.title..' / '..tostring(tab.group)..' / '..tab.index..' vs rendered '..i.index)
              elseif i.test=='edit' then
                t.rename(i.tab,'Checkout'); t.group(i.tab,'Work'); t.move{id=i.tab,position='start'}; t.focus(i.tab)
              elseif i.test=='duplicate' then t.duplicate(c.tab,{label='Twin',activate=false})
              elseif i.test=='copyGroup' then t.duplicate(c.tab,{label='Peer',group='Testing',activate=false})
              elseif i.test=='command' then s.commands.run('lua.sidecar')
              elseif i.test=='native' then s.commands.run('tab.new',{position='start'})
              elseif i.test=='split' then s.panes.split{direction='right',size='40%',activate=false}
              elseif i.test=='balance' then assert(#s.panes.list(c.tab)==2); s.panes.balance(c.id)
              elseif i.test=='agent' then assert(s.agents.current().id==c.id and s.agents.get(c.id).session=='qa-1')
              elseif i.test=='spawn' then s.agents.open{harness='fixture',label='Build runner',activate=false}
              elseif i.test=='workspace' then s.workspaces.open('pair')
              elseif i.test=='window' then s.windows.focus('main')
              elseif i.test=='view' then s.ui.view('herd')
              elseif i.test=='settings' then s.settings.set('tabs.newTabPosition','beforeCurrent')
              elseif i.test=='invalid' then t.open{label='Orphan'}; t.move{id='closed',position='end'}
              elseif i.test=='restricted' then s.settings.set('endpoint.control',false)
              elseif i.test=='rename' then t.rename(c.tab,'Unexpected') end
            end }
            """);
    }

    private static async Task RunLuaSdkAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")))
            throw new InvalidOperationException("Use the private desktop runner");
        Log("=== selftest (luasdk) start ===");
        void Check(bool ok, string message) => Log($"  {(ok ? "PASS" : "FAIL")}  {message}");
        var sdk = window.Shell.Blocks!;
        async Task<JsonObject> Probe(string test, bool controlled = false, bool expectError = false, JsonObject? input = null, string? cwd = null)
        {
            input ??= new();
            input["test"] = test;
            var reply = await sdk.ExecuteAsync("mode", new() { ["id"] = "probe", ["source"] = window.CurrentBlock, ["input"] = input, ["cwd"] = cwd }, controlled);
            Check((reply["error"] != null) == expectError, $"{test} · {(controlled ? "control" : "local")} · {reply["error"] ?? "OK"}");
            return reply;
        }
        async Task Events(params string[] names)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Probe("events", input: new() { ["names"] = new JsonArray(names.Select(n => (JsonNode?)n).ToArray()) });
        }
        var layout = window.WorkspaceLayout;
        var pid = first.Session.ProcessId;
        Check(window.ModeProblem == null && window.Commands.Find("lua.sidecar") != null, "module installed · " + window.ModeProblem);
        await Events("workspace.ready");
        await Probe("read", input: new() { ["count"] = 1 });
        var root = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "sample-project")).FullName;
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        var sub = Directory.CreateDirectory(Path.Combine(root, "src")).FullName;
        var projectDir = Directory.CreateDirectory(Path.Combine(root, ".overshell", "workspaces"));
        File.WriteAllText(Path.Combine(projectDir.Parent!.FullName, "tasks.jsonc"), """
            {"browse":{"app":"builtin.files","presentation":{"mode":"tab"}},"private":{"app":"terminal","allowControl":false}}
            """);
        File.WriteAllText(Path.Combine(projectDir.FullName, "pair.jsonc"), """{"name":"Pair","tabs":[{"label":"Project shell"}]}""");
        var project = ProjectTools.Discover(sub)!;
        await Probe("project", input: new() { ["root"] = root, ["count"] = 0 }, cwd: sub);
        project.SetApproved(AppPaths.StateRoot, true);
        await Probe("project", input: new() { ["root"] = root, ["count"] = 2 }, cwd: sub);
        await Probe("project", controlled: true, input: new() { ["root"] = root, ["count"] = 1 }, cwd: sub);
        await Probe("projectOpen", cwd: sub);
        Check(window.ActiveTab?.UserLabel == "Project shell", "the trusted project recipe takes precedence over a personal namesake");
        if (window.ActiveTab is { UserLabel: "Project shell" } projectTab) window.CloseTab(projectTab);
        await Probe("task", cwd: sub);
        var files = window.Blocks.Values.Single(b => b.Host == "files");
        Check(files.Directory == root, "the task used the approved project root");
        sdk.Execute("manage", new() { ["block"] = files.Id, ["action"] = "close" });
        project.SetApproved(AppPaths.StateRoot, false);
        window.ActiveTab = first;
        await Probe("newWindow");
        var separate = window.TearOffs.Single();
        await Probe("windows", input: new() { ["id"] = separate.Tab.Id });
        await Probe("workfocus");
        window.Attach(separate.Tab);
        window.CloseTab(separate.Tab);
        window.ActiveTab = first;
        var last = window.OpenTabFor(new(Label: "Tests", Activate: false) { Position = new("end") })!;
        await Events("tab.opened");
        var tagged = window.OpenTabFor(new(Label: "Auto tag", Activate: false))!;
        Check(window.DisplayOrder.SequenceEqual([first, tagged, last]), "placement returns an ID anchor before creation");
        Check(await TransferUntilAsync(() => tagged.UserLabel == "From event") && window.ActiveTab == first, "event can rename its exact background tab without taking focus");
        var scratch = window.OpenTabFor(new(Scratch: true, Activate: false))!;
        Check(window.DisplayOrder.First() == scratch, "scratch metadata reaches policy");
        window.CloseTab(scratch);
        foreach (var label in new[] { "Fail", "Stale", "Fallback" })
        {
            await Events("tab.opened");
            var fallback = window.OpenTabFor(new(Label: label, Activate: false))!;
            Check(window.DisplayOrder.Last() == fallback, label + " falls back to the default");
            window.CloseTab(fallback);
        }
        var order = window.Tabs.ToArray();
        var pages = layout.Pages.ToArray();
        var labelBefore = first.UserLabel;
        await Probe("rollback", expectError: true);
        Check(window.Tabs.SequenceEqual(order) && layout.Pages.SequenceEqual(pages) && window.ActiveTab == first &&
            first.UserLabel == labelBefore && first.Group == null, "provider failure rolls back page identities, group, label, order, focus and new terminals");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Probe("committed");
        await Probe("edit", input: new() { ["tab"] = layout.Page(last.Id).Id });
        Check(window.ActiveTab == last && last.UserLabel == "Checkout" && window.DisplayOrder.First() == last, "Lua moves and focuses the specified live page");
        await Events("tab.renamed", "tab.grouped", "tab.moved", "tab.focused");
        await Probe("duplicate");
        var twin = window.DisplayOrder[1];
        Check(twin.UserLabel == "Twin" && window.ActiveTab == last, "duplicate is adjacent and backgrounded");
        window.CloseTab(twin);
        await Events("tab.closed");
        await Probe("copyGroup");
        var peer = window.Tabs.FirstOrDefault(t => t.UserLabel == "Peer");
        Check(peer?.Group == "Testing" && window.ActiveTab == last, "an explicit group overrides the implicit adjacent duplicate position");
        if (peer != null) window.CloseTab(peer);
        await Probe("command");
        Check(window.DisplayOrder[1].UserLabel == "Sidecar" && window.ActiveTab == last, "nested command uses captured page ID");
        await Probe("native");
        Check(window.ActiveTab == window.DisplayOrder[0], "native command receives its explicit placement");
        window.ActiveTab = first;
        var count = window.Tabs.Count;
        await Probe("invalid", expectError: true);
        await Probe("restricted", expectError: true);
        foreach (var op in new[] { "rename", "native", "view", "settings", "spawn", "workspace", "window", "hide" })
            await Probe(op, controlled: true, expectError: true);
        Check(window.Tabs.Count == count && window.ActiveTab == first && first.UserLabel != "Unexpected", "rejected batches leave no tabs or changes");
        var hidden = sdk.Execute("open", new() { ["app"] = "local-only", ["activate"] = false, ["position"] = "end" })["id"]!.ToString();
        await Probe("filtered", controlled: true, input: new() { ["hidden"] = hidden });
        sdk.Execute("manage", new() { ["action"] = "move", ["block"] = hidden, ["to"] = first.Id });
        window.ActiveTab = first;
        await Probe("mixed", controlled: true, input: new() { ["hidden"] = hidden });
        window.CloseTab(window.Tabs.Single(t => t.Id == hidden));
        window.OpenTabFor(new(Label: "Only once", Activate: false));
        Check(await TransferUntilAsync(() => window.Tabs.Count(t => t.UserLabel == "Only once") == 2), "event can create a background terminal");
        await Events("tab.opened");
        Check(window.Tabs.Count(t => t.UserLabel == "Only once") == 2 && window.ActiveTab == first, "event ancestry prevents recursive tab creation");
        var previous = window.Tabs.ToHashSet();
        var background = window.OpenTabFor(new(Label: "Split me", Activate: false) { Position = new("end") })!;
        Check(await TransferUntilAsync(() => window.Tabs.Count == previous.Count + 2) && layout.Page(background.Id).Root.Ids().Count() == 2 &&
            layout.Page(first.Id).Root.Ids().Count() == 1 && window.ActiveTab == first, "self means the original background pane, even when another page has focus");
        foreach (var created in window.Tabs.Except(previous).Reverse().ToArray()) window.CloseTab(created);
        await Probe("window");
        await Probe("split");
        await Probe("balance");
        await Probe("header");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var visible = window.Strip.Items.Items.Cast<object>().ToList();
        var header = visible.OfType<Chrome.BlockHeader>().Single(h => h.Id == layout.Page(first.Id).Id);
        Check(header is { Title: "Review pair", Group: "Review" } && layout.Page(first.Id).Root.Ids().All(id => window.Blocks[id].Terminal?.Group == "Review"),
            "a named split has one header and all its terminals share the group");
        await Probe("verifyHeader", input: new() { ["index"] = visible.IndexOf(header) + 1, ["title"] = header.Title, ["group"] = header.Group });
        first.ApplyReport(new IntegrationReport(first.Id, "test", 1, AgentState.Working, "fixture", "Checking", null, "qa-1", null, false));
        await Probe("agent");
        await Events("agent.stateChanged");
        await Probe("spawn");
        var runner = window.Tabs.Single(t => t.UserLabel == "Build runner");
        Check(await TransferUntilAsync(() => { runner.RequestScreen(); return runner.ScreenRows.Any(line => line.Contains("fixture-launched")); }), "agents.open launched only the fixture's configured command");
        await Probe("workspace");
        Check(window.Tabs.TakeLast(2).Select(t => t.UserLabel).SequenceEqual(["API", "Tests"]), "Lua recipe honors declared order");
        await Probe("view");
        Check(window.ViewId == "herd", "Lua selected Herd");
        await Probe("settings");
        Check(await TransferUntilAsync(() => window.CurrentSettings.Tabs.NewTabPosition == "beforeCurrent"), "validated setting persisted and hot reloaded");
        await Events("settings.changed");
        var script = Path.Combine(AppPaths.ModesDir, "customize.lua");
        File.WriteAllText(script, "overshell.tabs.placement(42)");
        Check(await TransferUntilAsync(() => window.ModeProblem != null), "faulty reload rejected");
        Check(window.Commands.Find("lua.sidecar") != null, "last good bindings survive a bad module");
        File.Delete(script);
        Check(await TransferUntilAsync(() => window.Commands.Find("lua.sidecar") == null && window.ModeProblem == null), "removing the file drops the policy, commands and listeners");
        window.ActiveTab = first;
        var final = window.OpenTabFor(new(Activate: false))!;
        Check(window.DisplayOrder.IndexOf(final) + 1 == window.DisplayOrder.IndexOf(first), "native setting takes over when the policy is removed");
        Check(first.Session.ProcessId == pid && first.AcceptsInput, "agent terminal retained its original PID throughout");
        Log($"=== selftest (luasdk) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
