using System.Windows;
using System.Windows.Media;
using OverShell.App.Chrome;
using OverShell.Core.Integrations;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    // Exercise the real command and dialog. Selecting a client only previews
    // the command; installation belongs in isolated, per-client CLI fixtures.
    private static async Task RunConnectAiAsync(MainWindow window, TerminalTab first)
    {
        var pid = first.Session.ProcessId;
        var command = window.Commands.Find("integrations.connect");
        if (command?.Title != "Connect your AI…" || !command.IsEnabled) throw new InvalidOperationException("Missing setup command");
        var checks = window.Dispatcher.InvokeAsync<Task>(async () =>
        {
            var dialog = window.OwnedWindows.OfType<ConnectAiWindow>().SingleOrDefault();
            try
            {
                if (dialog is null) throw new InvalidOperationException("Missing setup window");
                await Task.Delay(180);
                if (!dialog.Agents.IsKeyboardFocusWithin || dialog.Agents.Items.Count != 4) throw new InvalidOperationException("Agent list focus");
                Log("  PASS  Connect your AI opens with focus on the four clients");
                var viewport = (FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)dialog.Content);
                SaveVisual(viewport, "connect-ai.png", dialog.Background);
                foreach (McpRegistration agent in dialog.Agents.Items)
                {
                    dialog.Agents.SelectedItem = agent;
                    if (dialog.Preview.Text != agent.Command || dialog.Setup.IsEnabled != (agent.Executable != null) || !dialog.Copy.IsEnabled)
                        throw new InvalidOperationException("Wrong client selection: " + agent.Id);
                    Log("  PASS  preview and setup availability: " + agent.Id);
                }
                dialog.Width = dialog.MinWidth;
                await Task.Delay(180);
                SaveVisual(viewport, "connect-ai-narrow.png", dialog.Background);
                if (!dialog.Preview.IsReadOnly || dialog.Preview.ExtentWidth > dialog.Preview.ViewportWidth + 1 ||
                    dialog.Setup.TranslatePoint(new Point(dialog.Setup.ActualWidth, 0), dialog).X > dialog.ActualWidth)
                    throw new InvalidOperationException("Setup command or action clipped");
                Log("  PASS  command wraps and actions fit at minimum width");
            }
            finally { dialog?.Close(); }
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        window.Commands.TryExecute(command.Id);
        await checks.Task.Unwrap();
        if (!first.IsRunning || first.Session.ProcessId != pid || window.OwnedWindows.OfType<ConnectAiWindow>().Any())
            throw new InvalidOperationException("Unexpected terminal or window lifetime");
        Log("  PASS  closing setup returns to the running shell");
        Log("=== selftest (connectai) result: ALL PASS ===");
    }
}
