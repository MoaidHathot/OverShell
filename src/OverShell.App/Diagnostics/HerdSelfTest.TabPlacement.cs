using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunTabPlacementAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (tabplacement) start ===");
        void Check(bool ok, string description) => Log($"  {(ok ? "PASS" : "FAIL")}  {description}");
        var original = File.ReadAllText(AppPaths.SettingsFile);
        var shell = window.Shell;
        var project = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "checkout")).FullName;
        Directory.CreateDirectory(Path.Combine(project, ".git"));
        var child = Directory.CreateDirectory(Path.Combine(project, "src")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "other", "checkout")).FullName;
        var observed = new List<(string Id, string? Group, int Index)>();
        void Opened(ITab t) => observed.Add((t.Id, t.Group, window.DisplayOrder.FindIndex(x => x.Id == t.Id)));
        bool Order(params TerminalTab[] expected) => shell.DisplayOrder.SequenceEqual(expected);
        var pid = first.Session.ProcessId;
        first.UserLabel = "Checkout";
        shell.TabOpened += Opened;
        try
        {
            var second = window.OpenTabFor(new(WorkingDirectory: project, Label: "Build"))!;
            var third = window.OpenTabFor(new(WorkingDirectory: other, Label: "Notes"))!;
            Check(Order(first, second, third), "default setting appends new terminals");
            window.ActiveTab = second;
            Check(window.Commands.TryExecute("settings.set.tabs.newTabPosition"), "placement is discoverable in the command palette");
            var picker = window.Palette!;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var choices = ProfileRows(picker);
            Check(choices.Count == 7 && choices.All(c => c.TabPreview?.Count(chip => chip.Inserted) == 1), "seven illustrated strategies");
            var previews = FindAll<ItemsControl>(picker).Where(c => c.ItemsSource is Chrome.TabPreviewChip[]).ToList();
            Check(previews.Count == 7 && previews.Select(c => c.TranslatePoint(new Point(), picker).X).Distinct().Count() == 1,
                "all seven previews share a baseline grid including the current setting");
            ((ListBox)picker.FindName("List")).SelectedIndex = choices.FindIndex(c => c.Title == "After current tab");
            picker.UpdateLayout();
            if (!OnInputDesktop) SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)picker.Content), "tab-position-picker.png");
            ProfileKey(picker, Key.Enter);
            Check(await TransferUntilAsync(() => window.CurrentSettings.Tabs.EffectiveNewTabPosition == "afterCurrent"), "picker writes the setting and reloads live");
            window.ActiveTab = second;
            window.Strip.BtnNewTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var plus = window.ActiveTab!;
            Check(Order(first, second, plus, third) && observed[^1].Index == 2, "plus button publishes in the intended slot");
            var button = window.Strip.BtnNewTab;
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonUpEvent });
            var menu = button.ContextMenu!;
            Check(menu.IsOpen && menu.Items.OfType<MenuItem>().Count() == 8, "right-click plus offers one-off placements and the default picker");
            menu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "Before current tab")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(await TransferUntilAsync(() => window.Tabs.Count == 5) && window.ActiveTab is { } inserted && Order(first, second, inserted, plus, third) &&
                window.CurrentSettings.Tabs.EffectiveNewTabPosition == "afterCurrent", "one-off placement targets the live tab without saving a new default");
            if (window.Tabs.Count == 5) window.CloseTab(window.ActiveTab!);
            window.ActiveTab = plus;
            var background = window.OpenTabFor(new(Label: "Tests", Activate: false) { Position = new("start") })!;
            Check(Order(background, first, second, plus, third) && window.ActiveTab == plus, "explicit start wins without taking focus");
            var before = window.OpenTabFor(new(Label: "Review", Activate: false) { Position = new(Before: third.Id) })!;
            Check(Order(background, first, second, plus, before, third), "before-ID is independent of current focus");
            Check(window.OpenTabFor(new() { Position = new(After: "stale") }, out var issue) == null && issue != null && window.Tabs.Count == 6,
                "stale anchor rejected before publishing a terminal");
            var same = window.OpenTabFor(new(WorkingDirectory: child, Label: "Nested") { Position = new("projectEnd") })!;
            Check(Order(background, first, second, same, plus, before, third), "projectEnd uses the worktree, not the folder's display name");
            window.CloseTab(same);
            window.CloseTab(plus);
            window.CloseTab(background);
            window.CloseTab(before);
            window.SetGroup(first, "Source");
            Check(shell.MoveTab(first.Id, new("groupStart")).Success && Order(first, second, third), "moving the only member to its group start keeps the group in place");
            window.SetGroup(third, "Source");
            window.ActiveTab = first;
            var copy = window.DuplicateTab(first);
            Check(Order(first, copy, third, second) && observed[^1] == (copy.Id, first.Group, 1), "duplicate is born adjacent in its source group");
            window.CloseTab(copy);
            var start = window.OpenTabFor(new(Label: "Top") { Position = new("groupStart") })!;
            Check(Order(start, first, third, second) && start.Group == "Source", "groupStart keeps the current group");
            window.ActiveTab = first;
            var end = window.OpenTabFor(new(Label: "Tail") { Position = new("groupEnd") })!;
            Check(Order(start, first, third, end, second), "groupEnd precedes the next group");
            Check(shell.MoveTab(second.Id, new(Before: first.Id)).Success && Order(start, second, first, third, end) && second.Group == "Source", "cross-group ID move adopts the destination");
            window.ActiveTab = first;
            window.Commands.TryExecute("tab.moveLeft");
            Check(Order(start, first, second, third, end), "keyboard move counts visible neighbors");
            Check(await TransferUntilAsync(() => window.Tabs.All(t => t.AcceptsInput)), "all shells accept input");
            window.CloseTab(second);
            var restored = window.ReopenClosedTab()!;
            Check(Order(start, first, restored, third, end) && restored.Group == "Source" && observed[^1].Index == 2, "reopen honors the original slot and group before notification");
            window.ActiveTab = first;
            var split = window.BlockRequest("open", new() { ["app"] = "terminal", ["source"] = first.Id, ["presentation"] = new JsonObject { ["mode"] = "split" } });
            Check(split["error"] == null && window.WorkspaceLayout.Page(first.Id).Root.Ids().Count() == 2, "splitting never creates an independent tab header");
            var page = window.WorkspaceLayout.Page(first.Id);
            var app = window.BlockRequest("open", new() { ["app"] = "terminal", ["new"] = true, ["position"] = new JsonObject { ["after"] = page.Id } });
            var adjacent = app["id"]!.ToString();
            var pages = window.WorkspaceLayout.Pages.ToList();
            Check(pages.IndexOf(window.WorkspaceLayout.Page(adjacent)) == pages.IndexOf(page) + 1, "a block open can anchor to a split page ID");
            Check(shell.MoveTab(first.Id, new("start")).Success && window.WorkspaceLayout.Pages.First() == page && page.Root.Ids().Count() == 2,
                "moving a split preserves all its panes");
            window.OpenWorkspace(new Workspace { Name = "Pair", Tabs = [new() { Label = "One" }, new() { Label = "Two" }] });
            Check(window.Tabs.TakeLast(2).Select(t => t.UserLabel).SequenceEqual(["One", "Two"]), "workspace recipes preserve declared order");
            Check(first.Session.ProcessId == pid && first.AcceptsInput, "the original terminal keeps its PID and input");
        }
        finally
        {
            shell.TabOpened -= Opened;
            File.WriteAllText(AppPaths.SettingsFile, original);
        }
        Log($"=== selftest (tabplacement) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
