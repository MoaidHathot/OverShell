using System.IO;
using System.Windows;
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
            var directory = tab.WorkingDirectory;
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
            Capture(dialog, "save-work");
            Click(dialog.Save);
            var confirm = await Dialog<SessionPrompt>();
            Check(confirm.Cancel.IsDefault && tab.AcceptsInput, "a shell requires confirmation before its live state is lost");
            Click(confirm.Proceed);
            Check(await TransferUntilAsync(() => !window.Tabs.Contains(tab)), "the verified save closes the selected tab");
            var saved = (await window.Shelf.ReadAsync()).Items.Single();
            Check(saved.Tab.WorkingDirectory == directory && saved.Tags.SequenceEqual(["release", "Backend"]) && saved.Note == dialog.Note.Text,
                "directory, labels and next steps survive a fresh read");
            var id = await window.ResumeWorkAsync(saved);
            Check(await TransferUntilAsync(() => window.Tabs.Any(t => t.Id == id && t.AcceptsInput && t.WorkingDirectory == directory)), "resume opens a fresh shell in the original directory");
            Check(id != tab.Id && first.AcceptsInput, "a new terminal ID is used without disturbing other work");
            saved = (await window.Shelf.ReadAsync()).Items.Single();
            Check(await window.ResumeWorkAsync(saved) == id && window.Tabs.Count == 2, "a second resume finds the existing process instead of duplicating it");
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.OfType<Window>().ToArray()) owned.Close();
        }
        Log("=== selftest (shelf) result: ALL PASS ===");
    }
}
