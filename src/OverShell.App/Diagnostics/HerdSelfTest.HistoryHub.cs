using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunHistoryHubAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_STATE_DIR")) ||
            (IInstanceDirectory)window is not { CurrentName: "main", CurrentPool: null }) throw new InvalidOperationException("Requires a disposable private Main");
        Environment.SetEnvironmentVariable("OVERSHELL_SELFTEST", null);
        Log("=== selftest (historyhub) start ===");
        void Check(bool ok, string text)
        {
            Log($"  {(ok ? "PASS" : "FAIL")}  {text}");
            if (!ok) throw new InvalidOperationException(text);
        }
        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        static void Press(UIElement element, Key key) => element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(element), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        static async Task Capture(WorkspaceHub hub, string file)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            hub.UpdateLayout();
            SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)hub.Content), "history-" + file + ".png", hub.Background);
        }
        async Task<WorkspaceHub> Open()
        {
            var handled = window.DispatchChord(Key.OemSemicolon, ModifierKeys.Control | ModifierKeys.Shift) && window.DispatchChord(Key.Z, ModifierKeys.Shift);
            var hub = window.OwnedWindows.OfType<WorkspaceHub>().Single();
            var focused = await TransferUntilAsync(() => hub.History.Ready && hub.History.Search.IsKeyboardFocused);
            Check(handled && focused, $"leader Shift+Z opens History ready to search (active={hub.IsActive}, focus={Keyboard.FocusedElement?.GetType().Name}, ready={hub.History.Ready})");
            return hub;
        }
        var roots = new InstanceRoots(AppPaths.StateRoot, null);
        var now = DateTimeOffset.Now;
        SavedTab Tab(string title, string project, string? harness = null) => new()
        {
            Id = Guid.NewGuid().ToString("N"), NamingId = Guid.NewGuid().ToString("N"), ProfileId = first.Profile.Id,
            ProfileName = "PowerShell", WorkingDirectory = @"D:\Projects\" + project, Project = project,
            Label = title, Harness = harness, Group = project
        };
        SessionSnapshot Snapshot(TimeSpan age, params SavedTab[] tabs) => new()
        {
            SavedAt = now - age, StartedAt = now - age - TimeSpan.FromHours(2), CloseReason = SessionCloseReason.Closed, Tabs = [..tabs]
        };
        void Archive(string workspace, SessionSnapshot snapshot) => Check(SessionHistory.Archive(roots.For(workspace), snapshot, out _) != null, $"archived {workspace} with {snapshot.Tabs.Count} tabs");
        var sourcePid = first.Session.ProcessId;
        var labels = new[] { "Local development server", "Cart integration tests", "Checkout review" };
        try
        {
            var brew = Snapshot(TimeSpan.FromMinutes(16), Tab("Coupon validation", "Brewday"), Tab("Mobile checkout", "Brewday"),
                Tab("Shipping thresholds", "Brewday") with { ControlDenied = true }, Tab("Order summary", "Brewday"));
            Archive("brewday", brew);
            Archive("atlas", Snapshot(TimeSpan.FromHours(4), Tab("API documentation", "Atlas"), Tab("Release build", "Atlas")));
            Archive("main", new SessionSnapshot { SavedAt = now.AddDays(-1), Tabs = [Tab("Fix the dashboard refresh", "OverShell", "OpenCode"), Tab("Keyboard navigation", "OverShell")] });
            Archive("main", Snapshot(TimeSpan.FromDays(3), Tab("Explore SQLite schema", "Metrics"), Tab("Synchronized log", "Metrics")));
            var archive = Snapshot(TimeSpan.FromDays(1), Tab("Local preview", "Studio"), Tab("Performance traces", "Studio"), Tab("Check migrations", "Studio"));
            Archive("studio", archive);
            var active = Tab("Current shell", "OverShell") with { NamingId = first.NamingId };
            Check(SessionAutosaves.Write(roots.Root, Snapshot(TimeSpan.FromMinutes(42), brew.Tabs[0], active, Tab("Refresh totals", "Brewday")), 7, out _) != null,
                "autosave overlaps a window and an open terminal");
            Check(SessionAutosaves.Write(roots.Root, Snapshot(TimeSpan.FromHours(18), Tab("Review navigation", "OverShell"), Tab("Run regression suite", "OverShell")), 7, out _) != null,
                "second autosave available");
            var repo = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "Brewday")).FullName;
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
            var live = labels.Select(name => window.AddTab(first.Profile with { Name = "PowerShell", StartingDirectory = repo }, false, userLabel: name)).ToArray();
            Check(await TransferUntilAsync(() => live.All(t => t.AcceptsInput && t.WorkingDirectory == repo)), "three independently running shells are ready");
            foreach (var tab in live) { tab.Group = "Brewday"; window.CloseTab(tab); }
            var panel = window.BlockRequest("open", new() { ["app"] = "builtin.files", ["title"] = "Project files", ["cwd"] = AppPaths.StateRoot });
            window.BlockRequest("manage", new() { ["block"] = panel["id"]!.ToString(), ["action"] = "close" });
            Check(window.LocalClosures().First().Kind == HistoryKind.App && window.RecentlyClosed.Count == 3, "the same recovery order includes app panels and terminals");
            var hub = await Open();
            var page = hub.History;
            IEnumerable<HistoryRow> Rows() => page.Rows.Items.Cast<HistoryRow>();
            void Filter(RadioButton button) { button.IsChecked = true; Click(button); }
            void Select(string title) { page.Rows.SelectedItem = Rows().Single(r => r.Title == title); page.Rows.ScrollIntoView(page.Rows.SelectedItem); }
            void Source(string name) { page.Rows.SelectedItem = Rows().Single(r => r.Entry.Workspace == name); page.Rows.ScrollIntoView(page.Rows.SelectedItem); }
            Check(Rows().Count() == 11 && Rows().First().Entry.Kind == HistoryKind.App, "all sources share one chronological timeline");
            Source("brewday");
            await Capture(hub, "overview");
            Filter(page.Closed);
            Check(Rows().Count() == 4 && Rows().Skip(1).Select(r => r.Title).SequenceEqual(labels.Reverse()), "closed terminals are newest first");
            Select(labels[2]);
            await Capture(hub, "closed");
            Filter(page.Windows);
            Source("brewday");
            hub.UpdateLayout();
            var options = FindAll<CheckBox>(page.Tabs).ToArray();
            Check(options.Length == 4, "the right side lists all four terminals from that window");
            Click(options[0]);
            Click(options[2]);
            Check(page.Reopen.Content.ToString() == "Reopen 2" && page.PopOut.Visibility == Visibility.Collapsed, "a subset restores only the chosen terminals");
            await Capture(hub, "choose-tabs");
            page.Search.Text = "studio";
            Check(Rows().Count() == 1 && page.Status.Text.Contains("hidden"), "search preserves marked items and discloses hidden selections");
            PreviewWindowKey(hub, Key.Escape);
            Check(hub.IsVisible && page.PopOut.IsVisible, "Escape clears selections before leaving History");
            page.Search.Clear();
            Filter(page.All);
            page.Search.Text = "checkout";
            Check(Rows().Any(r => r.Entry.Workspace == "brewday") && Rows().Any(r => r.Title == labels[2]), "search finds a terminal within a window and an individual closure");
            await Capture(hub, "search");
            page.Search.Text = "absent project";
            Check(!Rows().Any() && !page.Reopen.IsEnabled && page.Reset.IsVisible, "no-match view offers reset without a destructive action");
            await Capture(hub, "empty");
            Click(page.Reset);
            Filter(page.Autosaves);
            Check(Rows().Count() == 2 && page.Status.Text.Contains("already open") && page.Reopen.Content.ToString() == "Reopen 2", "the default count omits the running shell in a snapshot");
            window.ApplyAppearance("porcelain");
            await Capture(hub, "autosaves-light");
            Filter(page.All);
            hub.Width = 465;
            hub.Height = 630;
            Source("brewday");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            WorkspaceLists.Viewer(page.Rows)?.ScrollToTop();
            await Capture(hub, "tiled");
            Check(page.Inspect.IsVisible && !page.Card.IsVisible && page.Rows.ActualHeight > 190, "tiled History keeps the list and primary action accessible");
            Click(page.Inspect);
            await Capture(hub, "tiled-detail");
            Check(page.Card.IsVisible && page.ShowingDetails && page.PopOut.IsVisible, "tiled details expose individual tabs and new-window recovery");
            PreviewWindowKey(hub, Key.Escape);
            Check(page.Rows.IsVisible && page.Rows.SelectedItem is HistoryRow { Entry.Workspace: "brewday" }, "Back keeps the inspected selection");
            window.ApplyAppearance("rose");
            hub.Width = 1180;
            hub.Height = 728;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            hub.Close();
            Check(await TransferUntilAsync(() => window.IsActive && ShortcutRouter.FocusedWindow() == first.TerminalHwnd),
                "closing History returns native keyboard focus to the original terminal");
            bool Undo() => window.DispatchChord(Key.Z, ModifierKeys.Control | ModifierKeys.Shift);
            Check(Undo() && window.Blocks.Values.Any(b => b.Title == "Project files"), "the first reopen returns the most recently closed app");
            Check(Undo() && window.ActiveTab?.UserLabel == labels[2] && Undo() && window.ActiveTab?.UserLabel == labels[1], "repeated Ctrl+Shift+Z walks backwards without reopening an item twice");
            Check(window.Tabs.Skip(1).Select(t => t.UserLabel).SequenceEqual(labels.Skip(1)), "undo reinserts terminals at their previous positions, retaining group order");
            Check(window.RecentlyClosed.Count == 1 && window.RecentlyClosed[0].Label == labels[0], "only successful reopens leave the stack");
            hub = await Open();
            page = hub.History;
            Source("brewday");
            hub.UpdateLayout();
            options = FindAll<CheckBox>(page.Tabs).ToArray();
            Click(options[0]);
            Click(options[2]);
            Select(labels[0]);
            page.Rows.Focus();
            Press(page.Rows, Key.Space);
            Check(page.Reopen.Content.ToString() == "Reopen 3", "one local closure and two historical terminals form one batch");
            Source("brewday");
            await Capture(hub, "batch");
            var count = window.Tabs.Count;
            Click(page.Reopen);
            Check(await TransferUntilAsync(() => window.Tabs.Count == count + 3 && window.Tabs.Skip(count).All(t => t.AcceptsInput)), "a single action adds three usable terminals to the current workspace");
            Check(window.Tabs.Skip(1).Select(t => t.UserLabel).SequenceEqual(labels.Concat(["Coupon validation", "Shipping thresholds"])) &&
                window.RecentlyClosed.Count == 0 && first.Session.ProcessId == sourcePid, "only the selected tabs reopen, preserving current work and the original PID");
            Check(window.Blocks[window.Tabs.Last().Id].ControlDenied, "local-only control policy survives a partial window recovery");
            Check(SessionSnapshot.Load(AppPaths.SessionFile, out _)?.RecentlyClosed.Count == 0, "consuming the undo list survives a restart");
            hub = await Open();
            page = hub.History;
            Filter(page.Windows);
            Source("studio");
            await Capture(hub, "window");
            Check(page.PopOut.IsVisible && page.PopOut.Content.ToString() == "Reopen as a new window", "one complete window offers an independent workspace");
            page.Rows.Focus();
            Press(page.Rows, Key.Space);
            Source("atlas");
            Press(page.Rows, Key.Space);
            Check(page.PopOut.IsVisible && page.PopOut.Content.ToString() == "Reopen as 2 separate windows" && page.Reopen.Content.ToString() == "Reopen 5",
                "choosing two windows offers five tabs here or two separate workspaces");
            await Capture(hub, "windows");
            Click(page.PopOut);
            Check(await TransferUntilAsync(() => !hub.IsVisible), $"the window action completes a real process launch ({page.Status.Text})");
            var copies = (await window.InspectAsync()).Single().Instances.Where(i => i.Name != "main").ToArray();
            Check(copies.All(c => c.UiPid.HasValue) && copies.Select(c => c.UiPid).Distinct().Count() == 2 &&
                copies.Select(c => c.Tabs.Count).Order().SequenceEqual([2, 3]) && window.Tabs.Count == count + 3,
                "both snapshots open in independent processes without spare shells or changes to Main");
            foreach (var copy in copies)
                Check(await window.ManageAsync(InstanceRequest.ForWorkspace(null, copy, InstanceOperation.Terminate)) == null, "the restored fixture can end independently");
        }
        finally
        {
            foreach (var hub in window.OwnedWindows.OfType<WorkspaceHub>().ToArray()) hub.Close();
            foreach (var other in (await window.InspectAsync()).SelectMany(h => h.Instances).Where(i => i.Name != "main"))
                await window.ManageAsync(InstanceRequest.ForWorkspace(null, other, InstanceOperation.Terminate));
        }
        Log($"=== selftest (historyhub) result: {(_failed > 0 ? "FAILED" : "ALL PASS")} ===");
    }
}
