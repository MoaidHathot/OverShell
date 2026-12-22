using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Shelf;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunShelfAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_STATE_DIR")) ||
            (IInstanceDirectory)window is not { CurrentName: "main", CurrentPool: null }) throw new InvalidOperationException("Requires a disposable private Main");
        Environment.SetEnvironmentVariable("OVERSHELL_SELFTEST", null);
        Log("=== selftest (shelf) start ===");
        void Check(bool ok, string what)
        {
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
            if (!ok) throw new InvalidOperationException(what);
        }
        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        static void Capture(Window dialog, string name)
        {
            dialog.UpdateLayout();
            SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)dialog.Content), name + ".png", dialog.Background);
        }
        async Task<T> Dialog<T>() where T : Window
        {
            if (!await TransferUntilAsync(() => Application.Current.Windows.OfType<T>().Any(w => w.IsVisible)))
                throw new InvalidOperationException($"Missing {typeof(T).Name}: {window.TxtMessage.Text}");
            return Application.Current.Windows.OfType<T>().Single(w => w.IsVisible);
        }
        try
        {
            var tab = window.AddTab(first.Profile with { StartingDirectory = AppPaths.StateRoot }, true, userLabel: "Investigate refresh failures");
            Check(await TransferUntilAsync(() => tab.AcceptsInput && tab.WorkingDirectory is not null), "the fixture shell owns input before saving");
            await WaitForPromptAsync(tab);
            var directory = tab.WorkingDirectory;
            tab.SendText("Write-Host 'saved-buffer-marker'; 1..100 | ForEach-Object { Write-Host ('fixture-line-' + $_) }; Write-Host 'last-output-line'\r");
            // Startup and command echo are also activity. Require the actual final row
            // before invoking Save so the scrollback comparison observes a complete buffer.
            Check(await TransferUntilAsync(() => { tab.RequestScreen(); return tab.ScreenRows.Any(r => r.Trim() == "last-output-line"); }),
                "the shell produced the complete scrollback fixture before saving");
            window.Commands.TryExecute("shelf.save");
            var cancel = await Dialog<SaveWorkWindow>();
            Check(cancel.End.IsChecked == true && cancel.Recovery.Text == "Context only", "save defaults to closing with explicit partial recovery");
            PreviewWindowKey(cancel, Key.Escape);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(tab.AcceptsInput && (await window.Shelf.ReadAsync()).Items.Length == 0, "cancelling creates no record and preserves the process");
            window.Commands.TryExecute("shelf.save");
            var dialog = await Dialog<SaveWorkWindow>();
            dialog.Tags.Text = "release, #Backend, Release";
            dialog.Collections.Text = "OverShell 1.0";
            dialog.Note.Text = "Check token refresh after the retry";
            dialog.Scrollback.IsChecked = true;
            Capture(dialog, "save-work");
            Click(dialog.Save);
            var confirm = await Dialog<SessionPrompt>();
            Check(confirm.Cancel.IsDefault && tab.AcceptsInput, "a shell requires confirmation before its live state is lost");
            Click(confirm.Proceed);
            Check(await TransferUntilAsync(() => !window.Tabs.Contains(tab)), "the verified save closes the selected tab");
            var saved = (await window.Shelf.ReadAsync()).Items.Single();
            var transcript = await window.Shelf.TextAsync(saved.Output!);
            var lines = transcript.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).ToHashSet();
            Check(Enumerable.Range(1, 100).All(i => lines.Contains($"fixture-line-{i}")),
                "protected scrollback survives closing and includes rows above the viewport");
            Check(saved.Tab.WorkingDirectory == directory && saved.Tags.SequenceEqual(["release", "Backend"]) && saved.Note == dialog.Note.Text,
                "directory, labels and next steps survive a fresh read");
            var id = await window.ResumeWorkAsync(saved);
            Check(await TransferUntilAsync(() => window.Tabs.Any(t => t.Id == id && t.AcceptsInput && t.WorkingDirectory == directory)), "resume opens a fresh shell in the original directory");
            Check(id != tab.Id && first.AcceptsInput, "a new terminal ID is used without disturbing other work");
            saved = (await window.Shelf.ReadAsync()).Items.Single();
            Check(await window.ResumeWorkAsync(saved) == id && window.Tabs.Count == 2, "a second resume finds the existing process instead of duplicating it");
            var now = DateTimeOffset.Now;
            var ideas = new[] { "Filter pending work", "Preview performance", "Prepare release notes", "Compare restored sessions" }
                .Select((title, i) => new SavedWork(Guid.NewGuid(), title, new Core.Settings.SavedTab { Id = "fixture" + i,
                    ProfileId = first.Profile.Id, ProfileName = first.Profile.Name, WorkingDirectory = AppPaths.StateRoot,
                    Harness = i == 3 ? null : "opencode", SessionId = i == 3 ? null : "ses_fixture" + i, Project = i == 3 ? "Terminal" : "OverShell" }, "main", now.AddDays(-3 - i))
                { Tags = ["investigation"], Pinned = i == 0, Collections = ["OverShell 1.0"], Note = "Check the keyboard flow and compare the narrow layout." }).ToArray();
            await window.Shelf.SaveAsync(ideas);
            await window.Shelf.SetSearchAsync("Agent reviews", "#investigation @opencode");
            window.Commands.TryExecute("shelf.manage");
            var hub = await Dialog<WorkspaceHub>();
            var manager = hub.Library;
            Check(await TransferUntilAsync(() => manager.Rows.Items.Count == 5) && manager.Search.IsKeyboardFocusWithin, "manager opens with a searchable, project-grouped library");
            Capture(hub, "saved-dark");
            Click(manager.Filters);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var collections = manager.Filters.ContextMenu!;
            SaveVisual(collections, "saved-collections.png");
            collections.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Agent reviews")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(await TransferUntilAsync(() => manager.Rows.Items.Count == 3 && manager.CollectionTitle.Text == "Agent reviews" && manager.Search.IsKeyboardFocusWithin),
                "the collections menu applies a saved search and returns focus to the library");
            Click((RadioButton)manager.Facets.Children[0]);
            Check(manager.Rows.Items.Count == 5, "All saved clears a collection without changing its contents");
            manager.Search.Text = "#investigation";
            manager.Rows.SelectedItems.Add(manager.Rows.Items[1]);
            var selection = manager.Rows.SelectedItems.Cast<WorkRow>().Select(r => r.Item.Id).ToHashSet();
            window.Commands.TryExecute("instances.dashboard");
            PreviewWindowKey(hub, Key.Escape);
            Check(await TransferUntilAsync(() => hub.Section == HubSection.Saved && manager.Search.IsKeyboardFocusWithin) &&
                manager.Search.Text == "#investigation" && selection.Count == 2 && selection.SetEquals(manager.Rows.SelectedItems.Cast<WorkRow>().Select(r => r.Item.Id)),
                "leaving and returning to saved work preserves the query and selected tasks");
            manager.Search.Text = "#Backend";
            Check(await TransferUntilAsync(() => manager.ReadOutput.IsVisible), "selecting the saved shell loads its protected preview");
            _ = manager.Dispatcher.BeginInvoke(() => Click(manager.ReadOutput));
            var output = await Dialog<SavedOutputWindow>();
            output.Query.Text = "fixture-line-99";
            Check(output.Output.IsReadOnly && output.Output.SelectedText == "fixture-line-99", "saved output is searchable and read only");
            Capture(output, "saved-output");
            output.Close();
            manager.Search.Text = "#investigation @opencode";
            Check(manager.Rows.Items.Count == 3, "combined filters show matching conversations only");
            _ = manager.Dispatcher.BeginInvoke(() => manager.Search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(manager), Environment.TickCount, Key.F2) { RoutedEvent = Keyboard.PreviewKeyDownEvent }));
            var edit = await Dialog<SaveWorkWindow>();
            edit.WorkTitle.Text = "Edited task";
            Click(edit.Save);
            Check(await TransferUntilAsync(() => manager.TaskTitle.Text == "Edited task"), "editing updates the selected item in place");
            window.ApplyAppearance("porcelain");
            hub.Width = 470;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture(hub, "saved-tiled-light");
            Click(manager.View);
            Check(hub.Back.IsVisible && manager.Card.IsVisible, "the narrow inspector uses the Hub's shared back button");
            Capture(hub, "saved-details-light");
            PreviewWindowKey(hub, Key.Escape);
            Check(manager.Rows.IsVisible && !hub.Back.IsVisible, "escape returns to results in narrow mode");
            manager.Search.Text = "#nonexistent";
            Check(!manager.ResumeAll.IsEnabled && !manager.View.IsEnabled, "no stale actions after filtering out all results");
            hub.Close();
            window.ApplyAppearance("rose");
            var live = window.Tabs.Single(t => t.Id == id);
            window.ActiveTab = live;
            var pid = live.Session.ProcessId;
            window.Commands.TryExecute("shelf.save");
            var park = await Dialog<SaveWorkWindow>();
            Check(park.Park.IsVisible && park.Note.Text == saved.Note, "saving a reopened task carries its metadata and offers explicit parking");
            park.Park.IsChecked = true;
            Click(park.Save);
            Check(await TransferUntilAsync(() => !window.Tabs.Contains(live)) && !live.AcceptsInput, "parking releases the controller without a second UI");
            var parked = (await window.SavedRowsAsync()).Rows.Single(r => r.Item.Id == saved.Id);
            Check(parked is { Background: true, Running: true } && parked.Live?.ProcessId == pid, "the library reports a parked process and its PID");
            var restored = await window.ResumeWorkAsync(parked.Item);
            Check(restored == id && window.Tabs.Single(t => t.Id == id) is { AcceptsInput: true } taken && taken.Session.ProcessId == pid,
                "resume collects the running terminal into this window with its exact ID, PID and input");
            var running = (await window.SavedRowsAsync()).Rows.Single(r => r.Item.Id == saved.Id);
            await window.StopSavedAsync([running]);
            Check(!window.Tabs.Any(t => t.Id == id) && first.AcceptsInput && (await window.Shelf.ReadAsync()).Items.Any(i => i.Id == saved.Id),
                "explicit close targets just the saved terminal and retains its record");
            window.Commands.TryExecute("palette.commands");
            var commands = window.Palette!;
            ProfileInput(commands).Text = ">saved #investigation @opencode";
            Check(await TransferUntilAsync(() => ProfileRows(commands).Count == 4) && ProfileRows(commands)[0].Title == "Edited task",
                "command palette resolves saved tag and agent filters directly");
            ProfileKey(commands, Key.Escape);
            window.Commands.TryExecute("instance.switch");
            var picker = await Dialog<LaunchPicker>();
            Check(await TransferUntilAsync(() => picker.Choices.Items.Cast<LaunchPicker.Choice>().Any(c => c.Action == LaunchPicker.Operation.Saved && c.Hint == "5")),
                "workspace switcher exposes the library and recent tasks");
            PreviewWindowKey(picker, Key.Escape);
            var group = (await window.SavedRowsAsync()).Rows.Where(r => r.Item.Id == saved.Id || r.Item.Id == ideas[^1].Id).ToArray();
            await window.ResumeTogetherAsync(group, true);
            var opened = (await window.InspectAsync()).Single().Instances.Single(i => i.Name != "main");
            Check(opened.Tabs.Count == 2 && opened.UiPid.HasValue && window.Tabs.Count == 1, "a collection opens in a new process with no unwanted shell");
            await window.ResumeWorkAsync((await window.Shelf.ReadAsync()).Items.Single(i => i.Id == saved.Id));
            Check(window.Tabs.Count == 1, "resume of an item now in another workspace reuses it");
            Check(await window.ManageAsync(InstanceRequest.ForWorkspace(null, opened, InstanceOperation.Terminate)) is null, "the disposable collection window closes cleanly");
            File.WriteAllText(Path.Combine(AppPaths.StateRoot, "fixture-saved.json"), Jsonc.Serialize(new { saved.Id, directory }));
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.OfType<Window>().ToArray()) owned.Close();
            foreach (var other in (await window.InspectAsync()).SelectMany(h => h.Instances).Where(i => i.Name != "main"))
                await window.ManageAsync(InstanceRequest.ForWorkspace(null, other, InstanceOperation.Terminate));
        }
        Log("=== selftest (shelf) result: ALL PASS ===");
    }
}
