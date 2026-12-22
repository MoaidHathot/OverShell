using System.IO;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Integrations;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunHerdOrderAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (herdorder) start ===");
        void Check(bool ok, string what) => Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        TerminalTab Project(string project, string name)
        {
            var dir = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, project)).FullName;
            Directory.CreateDirectory(Path.Combine(dir, ".git"));
            return window.AddTab(first.Profile with { StartingDirectory = dir }, false, userLabel: name);
        }
        var api = Project("Backend", "Review API changes");
        var ui = Project("Storefront", "Check the checkout page");
        var tests = Project("Backend", "Run integration tests");
        var sequence = 0;
        void Report(TerminalTab tab, AgentState state = AgentState.Working)
        {
            tab.ApplyReport(new IntegrationReport(tab.Id, "fixture", ++sequence, state, "fixture", "stream " + sequence,
                null, tab.Id + "-conversation", null, Release: false));
            window.Sidebar.Refresh(window.Tabs);
        }
        try
        {
            window.ShowViewById("herd");
            Check(await TransferUntilAsync(() => window.Tabs.All(t => t.AcceptsInput)), "all source terminals are live");
            Report(api);
            Report(tests);
            Report(ui);
            var initial = window.Sidebar.Items.ToArray();
            Check(initial[0].Tabs.Contains(ui) && initial[1].Tabs.Contains(tests) && initial[1].Tabs.Contains(api),
                "the most recently started project leads other working projects");
            var projects = 0;
            var rows = 0;
            for (var i = 0; i < 24; i++)
            {
                Report((i % 4) switch { 0 => api, 2 => tests, _ => ui });
                if (!window.Sidebar.Items.Select(g => g.Project).SequenceEqual(initial.Select(g => g.Project))) projects++;
                if (!window.Sidebar.Items.Single(g => g.Tabs.Contains(api)).Tabs.SequenceEqual(initial[1].Tabs)) rows++;
            }
            Check(projects == 0 && rows == 0, $"24 alternating working reports keep project and row positions (projects changed: {projects}, rows changed: {rows})");
            Check(initial.SequenceEqual(window.Sidebar.Items), "no sidebar rebuild or scroll reset for ongoing work");
            Report(api, AgentState.Blocked);
            Check(window.SidebarOrder[0] == api, "a genuine request still jumps to the front");
            Report(ui);
            Check(window.SidebarOrder[0] == api, "continued output cannot dislodge a waiting request");
        }
        finally
        {
            window.ShowViewById("terminal");
            foreach (var tab in new[] { api, tests, ui }) window.CloseTab(tab);
        }
        Log($"=== selftest (herdorder) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
