using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Integrations;
using ShapePath = System.Windows.Shapes.Path;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunHerdOrderAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (herdorder) start ===");
        void Check(bool ok, string what) => Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        var original = File.Exists(AppPaths.SettingsFile) ? File.ReadAllText(AppPaths.SettingsFile) : null;
        var width = window.Width;
        static string DirectoryFor(string project)
        {
            var dir = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, project)).FullName;
            Directory.CreateDirectory(Path.Combine(dir, ".git"));
            return dir;
        }
        TerminalTab Project(string project, string name) =>
            window.AddTab(first.Profile with { StartingDirectory = DirectoryFor(project) }, false, userLabel: name);
        var api = Project("Backend", "Review API");
        var ui = Project("Storefront-checkout-details", "Test checkout");
        var tests = Project("Backend", "Run tests");
        var sequence = 0;
        void Report(TerminalTab tab, AgentState state = AgentState.Working)
        {
            tab.ApplyReport(new IntegrationReport(tab.Id, "fixture", ++sequence, state, tab == api ? "copilot" : "opencode", "stream " + sequence,
                null, tab.Id + "-conversation", null, Release: false));
            window.Sidebar.Refresh(window.Tabs);
        }
        static ShapePath[] Arcs(DependencyObject root) => FindAll<ShapePath>(root).Where(p => p.Name == "WorkMark" && p.IsVisible).ToArray();
        bool ShowsStates(DependencyObject root) =>
            Arcs(root) is [{ DataContext: var working, HasAnimatedProperties: false, ActualWidth: >= 14 }] && working == ui &&
            FindAll<Border>(root).Where(b => b.Name == "BlockedRing" && b.IsVisible).Select(b => b.DataContext).SequenceEqual([api]);
        try
        {
            window.ShowViewById("herd");
            Check(await TransferUntilAsync(() => window.Tabs.All(t => t.AcceptsInput)), "all source terminals are live");
            Report(api);
            Report(tests);
            Report(ui);
            window.Width = 1060;
            window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            SaveVisual(window.Strip, "herd-working-tabs.png", (Brush)window.FindResource("Surface.Base"));
            SaveVisual(window.Sidebar, "herd-working-sidebar.png", (Brush)window.FindResource("Surface.Base"));
            var line = FindAll<TextBlock>(window.Strip).First(t => t.Name == "TabDetail" && ReferenceEquals(t.DataContext, ui));
            var measured = new FormattedText("working…", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(line.FontFamily, line.FontStyle, line.FontWeight, line.FontStretch), line.FontSize, line.Foreground,
                VisualTreeHelper.GetDpi(line).PixelsPerDip);
            Check(line.IsVisible && line.Text.StartsWith("working", StringComparison.Ordinal) && line.ActualWidth > measured.Width &&
                ui.SidebarDetail.StartsWith("working", StringComparison.Ordinal), "a long project name cannot push Working beyond the visible caption or sidebar");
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

            // Render real transitions, not just the initial binding of an already-working tab.
            first.ApplyReport(LabelReport(first, 1, "docs", "Edit the guide") with { WorkingDirectory = DirectoryFor("Docs") });
            window.ActiveTab = ui;
            Report(tests, AgentState.Idle);
            Check(first.State == AgentState.Idle && api.State == AgentState.Blocked && ui.State == AgentState.Working && tests.State == AgentState.Done,
                "four concurrent sessions include an idle agent, a request, ongoing work and an unseen result");
            var previousOverlay = window.Notifications!.ToastHost!;
            var pending = previousOverlay.Toasts.ToArray();
            foreach (var style in new[] { "modern", "classic" })
            {
                var settings = Jsonc.Parse(original ?? "{}", out _)!.AsObject();
                settings["style"] = style;
                settings["density"] = "adaptive";
                settings["palette"] = style == "modern" ? "rose" : "porcelain";
                settings["accent"] = "system";
                File.WriteAllText(AppPaths.SettingsFile, settings.ToJsonString());
                window.ReloadConfiguration(all: false, settings: true);
                window.Width = 1160;
                window.UpdateLayout();
                await Task.Delay(Chrome.ChromeMotion.Activity.TimeSpan + TimeSpan.FromMilliseconds(60));
                if (style == "modern")
                    Check(pending.Length > 0 && pending.All(t => t.Timer?.IsEnabled != true) && previousOverlay.Toasts.Count == 0 && !previousOverlay.IsVisible,
                        "reloading settings with live notifications retires the old overlay and its timers before resize");
                Check(Chrome.StyleManager.Current == style && ShowsStates(window.Strip) && ShowsStates(window.Sidebar),
                    $"{style}: only Working retains a static arc after the pulse; only Blocked has the closed ring in tabs and Herd");
                Check(Arcs(window.StatusContext) is [{ DataContext: var active }] && active == ui, $"{style}: the active context shows the working mark");
                SaveVisual(window.Strip, $"agent-indicators-{style}.png", (Brush)window.FindResource("Surface.Base"));
                SaveVisual(window.Sidebar, $"agent-indicators-{style}-herd.png", (Brush)window.FindResource("Surface.Base"));
                window.Width = 840;
                Check(await TransferUntilAsync(() => window.Strip.IsCrowded && ShowsStates(window.Strip) &&
                    !FindAll<TextBlock>(window.Strip).Any(t => t.Name == "TabDetail" && t.IsVisible)),
                    $"{style}: crowded tabs keep the marks when the detail is hidden");
                SaveVisual(window.Strip, $"agent-indicators-{style}-narrow.png", (Brush)window.FindResource("Surface.Base"));
                foreach (var layout in new[] { "left-list", "left-rail" })
                {
                    // Use the session override so a late settings-watcher tick
                    // cannot restore the view's default between layout and capture.
                    window.Commands.TryExecute($"layout.{layout}");
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Check(window.CurrentLayout.Name == layout && ShowsStates(window.Strip), $"{style}: {layout} preserves both marks");
                    SaveVisual(window.Strip, $"agent-indicators-{style}-{layout}.png", (Brush)window.FindResource("Surface.Base"));
                }
                window.Commands.TryExecute("layout.left-rail"); // toggle off the override, back to Herd
            }
            ui.SetViewed(true);
            Report(ui, AgentState.Idle);
            window.UpdateLayout();
            Check(ui.State == AgentState.Idle && Arcs(window.Strip).Length == 0 && Arcs(window.Sidebar).Length == 0 && Arcs(window.StatusContext).Length == 0,
                "viewed completion clears the working mark in the tabs, Herd and context line");
        }
        finally
        {
            window.Width = width;
            if (original is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllText(AppPaths.SettingsFile, original);
            window.ShowViewById("terminal");
            foreach (var tab in new[] { api, tests, ui }) window.CloseTab(tab);
        }
        Log($"=== selftest (herdorder) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
