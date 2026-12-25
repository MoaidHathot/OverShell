using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Integrations;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunOutputAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")))
            throw new InvalidOperationException("Run the output fixture on an isolated desktop");
        static void Check(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException(what);
            Log("  PASS  " + what);
        }
        static void Capture(Window view, string name) => SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)view.Content), name + ".png", view.Background);
        static void Press(UIElement element, Key key) => element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(element), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        const ModifierKeys keys = ModifierKeys.Control | ModifierKeys.Shift;
        first.UserLabel = "Build";
        var pid = first.Session.ProcessId;
        var project = Path.Combine(Environment.CurrentDirectory, "examples", "brewday");
        if (!Directory.Exists(project)) project = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "Checkout")).FullName;
        var second = window.AddTab(first.Profile with { StartingDirectory = project }, false, userLabel: "Checkout");
        try
        {
            Check(await TransferUntilAsync(() => first.PromptReady && second.PromptReady), "both real PowerShell prompts are ready");
            first.SendText("1..150 | ForEach-Object { 'Receipt ' + $_ }\r");
            second.SendText("Write-Host ('Receipt ' + 704)\r");
            Check(await TransferUntilAsync(() => window.RecentCommands.Count == 2 && first.PromptReady && second.PromptReady), "one marked result in each terminal");
            second.SendText("function Test-Delivery { Write-Host 'Checkout · Delivery'; Write-Host 'PASS  Free delivery at 50.00'; Write-Host 'FAIL  Delivery rate mismatch: expected 5.00, got 0.00' }\r");
            Check(await TransferUntilAsync(() => second.PromptReady && window.RecentCommands.Count == 3), "sample command installed in the test process");
            window.RecentCommands.Clear();
            first.SendText("Get-Date -Format s\r");
            second.SendText("Write-Host ('Receipt ' + 704)\r");
            Check(await TransferUntilAsync(() => window.RecentCommands.Count == 2 && first.PromptReady && second.PromptReady), "history records only commands after clear");
            // Windows PowerShell reports success for a function even if its
            // last native command failed. Return the exit code at the prompt.
            second.SendText("Test-Delivery; cmd /c exit 17\r");
            Check(await TransferUntilAsync(() => window.RecentCommands.Items.First().ExitCode == 17), "retains status and the failed command's own output");
            var position = first.ShellCommands.Revision;
            var bar = Terminal.WindowsTerminal.WindowsTerminalSurface.FindDescendant<System.Windows.Controls.Primitives.ScrollBar>(first.View)!;
            Check(bar.Maximum > 1 && window.DispatchChord(Key.Home, keys), "scroll to top chord");
            first.RequestScreen();
            Check(await TransferUntilAsync(() => bar.Value == 0 && first.ScreenRows.Any(r => r.Trim() == "Receipt 1")), "keyboard scroll moves the actual terminal viewport");
            Check(window.DispatchChord(Key.PageDown, keys) && bar.Value > 0 && window.DispatchChord(Key.End, keys) && bar.Value == bar.Maximum,
                "page and end scroll without shell input");
            foreach (var palette in new[] { "rose", "porcelain" })
            {
                window.ApplyAppearance(palette);
                Check(window.DispatchChord(Key.M, keys), "Ctrl+Shift+M opens copy mode");
                Check(await TransferUntilAsync(() => window.Scrollback is { Output.IsKeyboardFocused: true } v && v.Output.Text.Contains("Receipt 1")), "copy mode includes retained rows and owns the keyboard");
                var view = window.Scrollback!;
                view.Output.CaretIndex = view.Output.Text.IndexOf("Receipt 105", StringComparison.Ordinal);
                Press(view.Output, Key.V);
                Press(view.Output, Key.L);
                Check(view.Output.SelectedText == "R", "v then l selects the first character");
                Press(view.Output, Key.F6);
                view.Pattern.IsChecked = true;
                view.Query.Text = "[";
                Check(await TransferUntilAsync(() => view.Status.Text.Contains("Invalid pattern")), "bad pattern stays inside the view");
                view.Across.IsChecked = true;
                view.Across.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                view.Query.Text = @"Receipt (10[0-2]|704)\b";
                Check(await TransferUntilAsync(() => view.Results.Items.Count == 5), $"regex finds three scrolled rows and two hidden-tab rows: {view.Status.Text}");
                view.Results.SelectedIndex = 3;
                Check(view.Output.SelectedText == "Receipt 704" && window.ActiveTab == first, "preview selects the correct text without switching tabs");
                view.Results.SelectedIndex = 1;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Capture(view, "scrollback-" + palette);
                view.Width = 460;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Capture(view, "scrollback-narrow-" + palette);
                Check(view.Results.ActualWidth > 300 && view.Output.ActualWidth > 285, "narrow results stack over the text");
                view.Close();
                window.Activate();
                Check(window.DispatchChord(Key.L, keys) && await TransferUntilAsync(() => window.CommandBlocks?.Rows.Items.Count == 1), "command blocks start at the focused terminal");
                var blocks = window.CommandBlocks!;
                blocks.AllTabs.IsChecked = true;
                blocks.Refresh();
                Check(blocks.Rows.Items.Count == 3, "history includes both tabs");
                blocks.Rows.SelectedIndex = 0;
                Check(blocks.Output.Text.Contains("Delivery rate mismatch") && blocks.Ask.IsEnabled, "the failed row offers a question");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Capture(blocks, "commands-" + palette);
                blocks.Width = 460;
                blocks.Failures.IsChecked = true;
                blocks.Query.Text = "Checkout";
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Capture(blocks, "commands-narrow-" + palette);
                Check(blocks.Rows.Items.Count == 1 && blocks.Output.ActualWidth > 285, "filter by failure and folder in a narrow window");
                blocks.Close();
                window.Activate();
            }
            Check(first.ShellCommands.Revision == position && first.Session.ProcessId == pid && first.PromptReady, "scroll, copy and search left the shell untouched");
            Check(window.DispatchChord(Key.F, keys), "the live find bar still opens");
            window.FindBarView.Text = "Receipt";
            window.FindBarView.Pattern.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await TransferUntilAsync(() => window.Scrollback is { Pattern.IsChecked: true, Query.Text: "Receipt" } v && v.Results.Items.Count > 0),
                "expanding Find carries the query into regex search");
            window.Scrollback!.Close();
            window.Activate();
            var agent = window.AddTab(first.Profile, false, userLabel: "Reviewer");
            Check(await TransferUntilAsync(() => agent.PromptReady), "reviewer fixture is ready");
            agent.ApplyReport(new IntegrationReport(agent.Id, "fixture", 1, AgentState.Idle, "selftest", "idle", null, "review-42", null, false));
            window.ActiveTab = second;
            Check(window.Commands.TryExecute("terminal.askFailure") && await TransferUntilAsync(() => window.OwnedWindows.OfType<PaletteWindow>().Any(p => p.IsLoaded)), "failure opens a conversation picker");
            var pick = window.OwnedWindows.OfType<PaletteWindow>().Single();
            ProfileKey(pick, Key.Return);
            Check(await TransferUntilAsync(() => window.PromptBarView.Text.Contains("Exit: 17")) && window.ActiveTab == agent && window.PromptBarView.Text.Contains("Delivery rate mismatch") && agent.ShellCommands.Ready,
                "the chosen conversation has an editable draft and nothing was sent");
            window.ActiveTab = first;
            await window.PromptBarView.SendAsync();
            Check(first.ShellCommands.Revision == position && window.PromptBarView.HasDraft && !window.PromptBarView.BtnSend.IsEnabled,
                "changing tabs cannot send a question into a shell");
            window.PromptBarView.Text = "";
            window.CloseTab(agent);
            window.CloseTab(second);
            Check(window.RecentCommands.Items.All(b => b.TabId == first.Id), "closing a tab forgets its command blocks");
        }
        finally
        {
            foreach (Window dialog in window.OwnedWindows.OfType<Window>().ToArray()) dialog.Close();
            foreach (var tab in window.Tabs.Where(t => t != first).ToArray()) window.CloseTab(tab);
        }
        Log("=== selftest (output) result: ALL PASS ===");
    }
}
