using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunProgramsAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            Environment.GetEnvironmentVariable("OVERSHELL_TEST_PROGRAM") is not { } script ||
            Environment.GetEnvironmentVariable("OVERSHELL_TEST_PYTHON") is not { } python)
            throw new InvalidOperationException("Use Invoke-QuickAccessTests on an isolated desktop.");
        static void Check(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException(what);
            Log("  PASS  " + what);
        }
        static string Ps(string value) => value.Replace("'", "''", StringComparison.Ordinal);
        var pid = first.Session.ProcessId;
        Check(await TransferUntilAsync(() => first.PromptReady), "initial prompt ready");
        first.UserLabel = "PowerShell";
        first.SendText("cd $env:WINDIR\r");
        Check(await TransferUntilAsync(() => first.PromptReady && first.WorkingDirectory == Environment.GetFolderPath(Environment.SpecialFolder.Windows)), "sample directory ready");
        var tab = window.AddTab(first.Profile with { StartingDirectory = Environment.SystemDirectory }, false, userLabel: "Checkout");
        try
        {
            Check(await TransferUntilAsync(() => tab.PromptReady), "new integrated prompt");
            tab.SendText($"& '{Ps(python)}' -B '{Ps(script)}'\r");
            if (!await TransferUntilAsync(() => tab.Progress == 0.63))
            {
                tab.RequestScreen();
                await Task.Delay(500);
                throw new InvalidOperationException("Program did not finish its probes: " + tab.ScreenText);
            }
            Check(tab.State == AgentState.Working && tab.Agent.Authority == AgentAuthority.Program && !tab.IsAgent &&
                tab.Detail.Contains("Running checkout tests") && tab.ProgressEvidence.Contains("7501"),
                "five ordered replies before DA1; shell remains a shell with live progress");
            tab.SendText("\r");
            Check(await TransferUntilAsync(() => tab.State == AgentState.Blocked && tab.Progress == 0.8) &&
                tab.OpenRequest == null && tab.ReplyChannel == ReplyChannel.None && !tab.Answer(true) && tab.Summary == "Publish the test report?",
                "permission status has no reply authority");
            Check(!window.ResolvePromptTargets(PromptTarget.Blocked).Contains(tab) && window.SendPrompt("@blocked yes", PromptTarget.Active) == 0,
                "an unsolicited status cannot opt a shell into addressed or broadcast replies");
            window.ActiveTab = tab;
            var job = tab.Session.ProcessId;
            MainWindow.AutoConfirmClose = false;
            foreach (var palette in new[] { "rose", "porcelain" })
            {
                window.ApplyAppearance(palette);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                SaveVisual(window.Strip, "program-" + palette + ".png", (Brush)window.FindResource("Surface.Base"));
                window.Commands.TryExecute("tab.explain");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if (window.Explain is { } panel)
                {
                    Check(panel.Text.Contains("program status (OSC 7501)") && panel.Text.Contains("respond in the terminal"), "Explain identifies the signal and response channel");
                    SaveVisual((FrameworkElement)panel.Content, "program-detail-" + palette + ".png", (Brush)window.FindResource("Surface.Base"));
                    panel.Close();
                }
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                _ = window.Dispatcher.BeginInvoke(() => window.DispatchChord(Key.W, ModifierKeys.Control | ModifierKeys.Shift));
                Check(await TransferUntilAsync(() => window.OwnedWindows.OfType<SessionPrompt>().Any(d => d.IsLoaded)), "Ctrl+Shift+W asks before interrupting work");
                var prompt = window.OwnedWindows.OfType<SessionPrompt>().Single();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(prompt.Cancel.IsDefault && prompt.Cancel.IsKeyboardFocused && prompt.Details.Text.Contains("approval needed"), "Keep open is the keyboard default");
                SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)prompt.Content), "close-busy-" + palette + ".png", prompt.Background);
                prompt.Close();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(window.Tabs.Contains(tab) && tab.IsRunning && tab.Session.ProcessId == job, "cancel leaves the original process alive");
                var review = new ProgramReviewWindow(new(@"C:\Tools\copilot.exe",
                    new(["copilot", "--resume=d58975d7-5513-4b18-acdc-59023439bb2d"], @"C:\Work\Brewday")), "Checkout") { Owner = window };
                review.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)review.Content), "review-program-" + palette + ".png", review.Background);
                review.Width = review.MinWidth;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(review.Skip.IsDefault && review.Skip.IsCancel && review.Resume.TranslatePoint(new Point(review.Resume.ActualWidth, 0), review).X <= review.Width,
                    "the narrow program review fits both actions and defaults to Start fresh");
                SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)review.Content), "review-narrow-" + palette + ".png", review.Background);
                review.Close();
            }
            window.ActiveTab = first;
            tab.SendText("\r");
            Check(await TransferUntilAsync(() => tab.State == AgentState.Done && tab.ShellCommands.Ready) && tab.Unread && tab.Summary == "Report ready",
                "the final report survives the prompt");
            window.ActiveTab = tab;
            window.Activate();
            Check(await TransferUntilAsync(() => tab.IsFocused && !tab.NeedsAttention && tab.Agent.Program == null), "viewing a result acknowledges it");
            window.ActiveTab = first;
            tab.SendText("cmd /c exit 17\r");
            Check(await TransferUntilAsync(() => tab.State == AgentState.Error && tab.PromptReady) && tab.Explain.Contains("exit 17"),
                "a failed background command is not a success");
            window.ActiveTab = tab;
            Check(await TransferUntilAsync(() => tab.IsFocused && !tab.NeedsAttention), "viewing a failed command clears the alert");
            tab.SendText("[Threading.Thread]::Sleep(60000)\r");
            Check(await TransferUntilAsync(() => tab.Agent.CommandStarted != null), "silent command is active");
            _ = window.Dispatcher.BeginInvoke(() => window.Commands.TryExecute("tab.close"));
            Check(await TransferUntilAsync(() => window.OwnedWindows.OfType<SessionPrompt>().Any(p => p.IsLoaded)), "silent commands are protected too");
            window.OwnedWindows.OfType<SessionPrompt>().Single().Proceed.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await TransferUntilAsync(() => !window.Tabs.Contains(tab)) && first.IsRunning && first.Session.ProcessId == pid,
                "confirmation ends only the selected terminal");
        }
        finally
        {
            MainWindow.AutoConfirmClose = true;
            foreach (var prompt in window.OwnedWindows.OfType<SessionPrompt>().ToArray()) prompt.Close();
            if (window.Tabs.Contains(tab)) window.CloseTab(tab);
        }
        Log("=== selftest (programs) result: ALL PASS ===");
    }
}
