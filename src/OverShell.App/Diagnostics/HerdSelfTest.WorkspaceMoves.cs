using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;
using OverShell.Core.Integrations;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunWorkspaceMovesAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_STATE_DIR")) ||
            (IInstanceDirectory)window is not { CurrentName: "main", CurrentPool: null }) throw new InvalidOperationException("Requires a private desktop and disposable Main");
        // Only this process runs the fixture. The actual new windows inherit its
        // private namespace and desktop, but run normal startup and teardown.
        Environment.SetEnvironmentVariable("OVERSHELL_SELFTEST", null);
        Log("=== selftest (workspacemoves) start ===");
        var roots = new InstanceRoots(AppPaths.StateRoot, null);
        void Check(bool ok, string what)
        {
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
            if (!ok) throw new InvalidOperationException(what);
        }
        async Task<T> Dialog<T>() where T : Window
        {
            if (!await TransferUntilAsync(() => window.OwnedWindows.OfType<T>().Any(w => w.IsVisible)))
                throw new InvalidOperationException($"Missing {typeof(T).Name}: {window.TxtMessage.Text}");
            return window.OwnedWindows.OfType<T>().Single(w => w.IsVisible);
        }
        async Task<LaunchPicker> Picker(string command)
        {
            window.Commands.TryExecute(command);
            var picker = await Dialog<LaunchPicker>();
            if (!await TransferUntilAsync(() => picker.OpenButton.IsEnabled)) throw new InvalidOperationException(picker.Summary.Text);
            return picker;
        }
        async Task<DirectoryInstance> Workspace(Func<DirectoryInstance, bool> match)
        {
            for (var i = 0; i < 120; i++)
            {
                if ((await window.InspectAsync()).SelectMany(h => h.Instances).FirstOrDefault(match) is { } found) return found;
                await Task.Delay(100);
            }
            throw new InvalidOperationException($"Workspace did not become ready: {window.TxtMessage.Text}");
        }
        static void Capture(Window dialog, string file) => SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)dialog.Content), file, dialog.Background);
        try
        {
            var profile = first.Profile with { Name = "Shell", CommandLine = "cmd.exe /d /q" };
            var build = window.AddTab(profile, true, userLabel: "Compile");
            var stay = window.AddTab(profile, false, userLabel: "Shell");
            var review = window.AddTab(profile, false, userLabel: "Code review");
            Check(await TransferUntilAsync(() => window.Tabs.All(t => t.AcceptsInput)), "four independent shells are ready");
            var pids = window.Tabs.ToDictionary(t => t.Id, t => t.Session.ProcessId);
            Check(window.Addresses.Assign(build.Id, "compiler").Success && window.Shell.Keys.Assign(build.Id, new Keybinding("ctrl+alt+f11", "tab.activate")).Registration is not null,
                "the selected tab has a live alias and shortcut");
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
            http.DefaultRequestHeaders.Authorization = new("Bearer", window.Endpoint!.Token);
            using var report = await http.PostAsJsonAsync(window.Endpoint.BaseUrl + "/v1/report", new { tab = review.Id, source = "fixture", seq = 1,
                state = "blocked", harness = "fixture", requestId = "still-waiting", requestKind = "question" });
            Check(report.IsSuccessStatusCode && await TransferUntilAsync(() => review.OpenRequest is not null), "a real integration question is outstanding before the move");

            window.Commands.TryExecute("palette.commands");
            var palette = window.Palette!;
            ProfileInput(palette).Text = ">move tabs";
            palette.InvokeSelected();
            var select = await Dialog<MoveTabsWindow>();
            select.Search.Focus();
            select.Search.Text = "Code review";
            PreviewWindowKey(select, Key.Down);
            PreviewWindowKey(select, Key.Space);
            select.Search.Clear();
            select.UpdateLayout();
            Capture(select, "workspace-select.png");
            Check(select.Count.Text == "2 of 4 selected", "keyboard selection across a filter keeps the originally targeted tab");
            select.Next.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            var destination = await Dialog<LaunchPicker>();
            Check(await TransferUntilAsync(() => destination.OpenButton.IsEnabled) && destination.Choices.Items.Count == 2, "a single workspace can split to an automatic or named window");
            destination.UpdateLayout();
            Capture(destination, "workspace-destination.png");
            destination.Search.Text = "New named workspace";
            PreviewWindowKey(destination, Key.Return);
            var prompt = await Dialog<PaletteWindow>();
            ProfileInput(prompt).Text = "review";
            ProfileKey(prompt, Key.Return);
            var moved = await Workspace(i => i.Name == "review" && i.UiPid.HasValue && i.Tabs.Count == 2);
            Check(moved.Tabs.Select(t => t.Address.Id).SequenceEqual([build.Id, review.Id]) && moved.Tabs.All(t => t.ProcessId == pids[t.Address.Id]),
                "only the selected IDs and their original PIDs reach the new workspace, without a default terminal");
            Check(await TransferUntilAsync(() => window.Tabs.Count == 2) && first.AcceptsInput && stay.AcceptsInput && !build.AcceptsInput && !review.AcceptsInput,
                "the original UI gives up input only for the moved terminals");
            var path = Path.Combine(roots.For(moved.Name), "endpoint.json");
            Check(await TransferUntilAsync(() => EndpointInfo.Read(path)?.Pid == moved.UiPid), "control attaches to the new owner after commit");
            var endpoint = EndpointInfo.Read(path)!;
            http.DefaultRequestHeaders.Authorization = new("Bearer", endpoint.Token);
            var rows = (await http.GetFromJsonAsync<JsonObject>(endpoint.Url + "/v1/tabs"))!["tabs"]!.AsArray();
            Check(rows.All(t => t!["acceptsInput"]!.GetValue<bool>()) && rows[0]!["alias"]?.ToString() == "compiler" &&
                rows[0]!["shortcutHint"]?.ToString().Contains("f11", StringComparison.OrdinalIgnoreCase) == true && rows[1]!["request"]?["id"]?.ToString() == "still-waiting",
                "the destination owns input, the alias, the shortcut and the same unanswered question");

            Check(await window.ManageAsync(InstanceRequest.ForWorkspace(null, moved, InstanceOperation.Disconnect)) is null, "hide the destination without ending its processes");
            await Workspace(i => i.Generation == moved.Generation && !i.UiPid.HasValue);
            var list = await Picker("instance.switch");
            Check(list.Choices.SelectedItem is LaunchPicker.Choice { Hint: "Reconnect", Workspace.Name: "review" }, "the switcher offers the hidden target first");
            list.UpdateLayout();
            Capture(list, "workspace-background.png");
            PreviewWindowKey(list, Key.Escape);
            window.ActiveTab = stay;
            var hidden = await Picker("instance.moveTab");
            hidden.Search.Text = "review";
            PreviewWindowKey(hidden, Key.Return);
            var attached = await Workspace(i => i.Generation == moved.Generation && i.UiPid.HasValue && i.Tabs.Count == 3);
            Check(attached.UiPid != moved.UiPid && attached.Tabs.All(t => t.ProcessId == pids[t.Address.Id]) && await TransferUntilAsync(() => window.Tabs.Count == 1),
                "moving to a hidden destination reconnects the same generation and all three shells");

            var extra = window.AddTab(profile, true, userLabel: "Single");
            Check(await TransferUntilAsync(() => extra.AcceptsInput), "another live shell is ready");
            var cancel = await Picker("instance.moveTab");
            PreviewWindowKey(cancel, Key.Return);
            var stop = window.Commands.Find("instance.cancelTransfer")!;
            Check(await TransferUntilAsync(() => stop.IsEnabled) && window.Commands.TryExecute(stop.Id), "the source can cancel new-window startup before the commit");
            Check(await TransferUntilAsync(() => !stop.IsEnabled) && extra.AcceptsInput && window.Tabs.Contains(extra) &&
                (await window.InspectAsync()).Single().Instances.Count == 2, "a cancelled startup leaves no extra workspace and keeps input at the source");
            var auto = await Picker("instance.moveTab");
            PreviewWindowKey(auto, Key.Return);
            var numbered = await Workspace(i => i.Name.StartsWith("window-", StringComparison.Ordinal) && i.Tabs.Count == 1);
            Check(numbered.Tabs[0].Address.Id == extra.Id && numbered.Tabs[0].ProcessId == extra.Session.ProcessId &&
                window.CurrentSettings.Instances.Badge(null, numbered.Name).Title(numbered.Name) == "Window 2", "single-tab move creates a numbered window with the original process");
            window.Commands.TryExecute("instance.window");
            var independent = await Workspace(i => i.Name.StartsWith("window-", StringComparison.Ordinal) && i.Name != numbered.Name && i.Tabs.Count == 1);
            Check(independent.Tabs[0].Address.Id != extra.Id && first.AcceptsInput, "New workspace window allocates an independent shell and leaves Main usable");

            Check(await window.ManageAsync(InstanceRequest.ForWorkspace(null, attached, InstanceOperation.Disconnect)) is null, "hide the three-terminal workspace for direct termination");
            await Workspace(i => i.Generation == attached.Generation && !i.UiPid.HasValue);
            Check(!File.Exists(path), "the hidden workspace has no control endpoint");
            var reappeared = 0;
            using var watcher = new FileSystemWatcher(roots.For(attached.Name), "endpoint.json");
            watcher.Created += (_, _) => Interlocked.Increment(ref reappeared);
            watcher.Renamed += (_, _) => Interlocked.Increment(ref reappeared);
            watcher.EnableRaisingEvents = true;
            var ending = await Picker("instance.switch");
            ending.Search.Text = "review";
            ending.UpdateLayout();
            var end = FindAll<System.Windows.Controls.Button>(ending.Choices).Single(b => b is
                { Name: "EndRow", IsVisible: true, DataContext: LaunchPicker.Choice { Workspace.Name: "review" } });
            async Task<SessionPrompt> AskEnd()
            {
                _ = window.Dispatcher.BeginInvoke(() => end.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
                if (!await TransferUntilAsync(() => ending.OwnedWindows.OfType<SessionPrompt>().Any())) throw new InvalidOperationException("No end confirmation");
                return ending.OwnedWindows.OfType<SessionPrompt>().Single();
            }
            var keep = await AskEnd();
            Check(keep.Cancel.IsDefault && !keep.Alternative.IsVisible && keep.Summary.Text.Contains("3 terminals", StringComparison.Ordinal), "review lists all affected terminals and defaults to Cancel");
            keep.Close();
            Check((await Workspace(i => i.Generation == attached.Generation)).UiPid is null && ending.IsVisible, "cancelling End keeps the workspace hidden and switcher open");
            var confirm = await AskEnd();
            confirm.Proceed.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(await TransferUntilAsync(() => ending.Feedback.IsVisible && !ending.Choices.Items.Cast<LaunchPicker.Choice>().Any(c => c.Workspace?.Generation == attached.Generation)) &&
                (await window.InspectAsync()).Single().Instances.All(i => i.Generation != attached.Generation), "confirmed End removes the exact background generation and refreshes the results");
            static bool Stopped(int pid)
            {
                try { using var process = System.Diagnostics.Process.GetProcessById(pid); return process.HasExited; }
                catch (ArgumentException) { return true; }
            }
            Check(await TransferUntilAsync(() => attached.Tabs.All(t => t.ProcessId is { } id && Stopped(id))), "only the three reviewed shell processes actually exit");
            Check(reappeared == 0 && ending.Picked is null && first.AcceptsInput && !ending.OpenButton.IsEnabled, "End never reconnects, selects an unrelated result or displaces input in Main");
            ending.Close();

            // The same host operation is reachable from a tiled Hub even when
            // the inspector is folded away. An old review must not be reusable.
            var target = await Workspace(i => i.Generation == numbered.Generation && i.UiPid.HasValue && i.Tabs[0].ProcessId.HasValue);
            Check(await window.ManageAsync(InstanceRequest.ForWorkspace(null, target, InstanceOperation.Disconnect)) is null, "hide the second target for the narrow Hub");
            await Workspace(i => i.Generation == target.Generation && !i.UiPid.HasValue);
            var staleError = await window.ManageAsync(InstanceRequest.ForWorkspace(null, target, InstanceOperation.Terminate));
            Check(staleError?.Contains("workspace changed", StringComparison.OrdinalIgnoreCase) == true && !Stopped(target.Tabs[0].ProcessId!.Value),
                "the host rejects a stale review after the window's attachment changes");
            window.Commands.TryExecute("instances.background");
            var hub = await Dialog<WorkspaceHub>();
            hub.Width = 452;
            hub.Search.Text = $"{target.Name}:1";
            Check(await TransferUntilAsync(() => hub.EndHidden.IsVisible && hub.EndHidden.IsEnabled &&
                hub.Rows.SelectedItem is TerminalRow row && row.Tab.Address.Generation == target.Generation), "Background identifies exactly the reviewed workspace");
            Capture(hub, "workspace-hub-hidden.png");
            _ = hub.Dispatcher.BeginInvoke(() => hub.EndHidden.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
            Check(await TransferUntilAsync(() => hub.OwnedWindows.OfType<SessionPrompt>().Any()), "End opens a review on the Hub");
            var endReview = hub.OwnedWindows.OfType<SessionPrompt>().Single();
            Check(endReview.Details.Text.Contains(target.Tabs[0].ProcessId.ToString()!, StringComparison.Ordinal) && !endReview.Alternative.IsVisible,
                "review shows the real process being stopped and offers no reconnect");
            endReview.Proceed.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(await TransferUntilAsync(() => hub.Rows.Items.Count == 0 && !hub.OpenAction.IsEnabled && Stopped(target.Tabs[0].ProcessId!.Value)) &&
                (await window.InspectAsync()).Single().Instances.Any(i => i.Generation == independent.Generation) && first.AcceptsInput,
                "Hub ends just the reviewed hidden process and leaves the other window and Main usable");
            hub.Close();
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<Window>().ToArray()) dialog.Close();
            foreach (var space in (await window.InspectAsync()).SelectMany(h => h.Instances).Where(i => i.Name != "main"))
                await window.ManageAsync(InstanceRequest.ForWorkspace(null, space, InstanceOperation.Terminate));
        }
        Log("=== selftest (workspacemoves) result: ALL PASS ===");
    }
}
