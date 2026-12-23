using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Integrations;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunLuaExamplesAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR")))
            throw new InvalidOperationException("Use a private self-test configuration and desktop");
        Log("=== selftest (luaexamples) start ===");
        void Check(bool ok, string description) => Log($"  {(ok ? "PASS" : "FAIL")}  {description}");
        bool Chord(Key key) => window.DispatchChord(Key.OemSemicolon, ModifierKeys.Control | ModifierKeys.Shift) &&
            window.DispatchChord(Key.V, ModifierKeys.None) && window.DispatchChord(key, ModifierKeys.None);
        async Task Install(string id)
        {
            Check(window.Commands.TryExecute("modes.examples"), "open Lua example picker");
            var picker = window.Palette!;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (id == "tab-flow")
            {
                Check(ProfileRows(picker).Count == 4 && picker.TxtPreview.Text.Contains("s.tabs.placement"), "four editable examples with source preview");
                picker.UpdateLayout();
                SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)picker.Content), "lua-example-picker.png");
            }
            ProfileInput(picker).Text = id;
            ProfileKey(picker, Key.Return);
            var name = id + ".lua";
            var ready = await TransferUntilAsync(() => window.TxtMessage.Text.Contains(name) && File.Exists(Path.Combine(AppPaths.ModesDir, name)));
            Check(ready && window.ModeProblem == null, "installed " + name + " · " + window.TxtMessage.Text);
        }
        window.WindowState = WindowState.Normal;
        window.Width = 1220;
        window.Height = 542;
        var pid = first.Session.ProcessId;
        first.UserLabel = "Checkout";
        await Install("tab-flow");
        await Install("tab-tools");
        await Install("pulse");
        Check(File.Exists(Path.Combine(AppPaths.ConfigRoot, "sdk", "overshell.lua")), "example installs LuaLS support");
        var last = window.OpenTabFor(new(Label: "Release notes", Activate: false))!;
        var work = window.OpenTabFor(new(Label: "Build", Activate: false))!;
        Check(window.DisplayOrder.SequenceEqual([first, work, last]), "installed policy puts the new shell beside the active tab");
        Check(Chord(Key.N) && await TransferUntilAsync(() => window.DisplayOrder[1].UserLabel == "Sidecar"), "leader V N dispatches a script from the installed file");
        var sidecar = window.DisplayOrder[1];
        Check(window.ActiveTab == first && sidecar.WorkingDirectory == first.WorkingDirectory, "the sidecar inherits the directory and leaves focus here");
        window.ActiveTab = work;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.ActiveTab = first;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(Chord(Key.B) && await TransferUntilAsync(() => window.ActiveTab == work), "previous page uses live focus events");
        window.ActiveTab = first;
        work.ApplyReport(new IntegrationReport(work.Id, "fixture", 1, AgentState.Working, "fixture", "Running tests", null, "build-1", null, false));
        last.ApplyReport(new IntegrationReport(last.Id, "fixture", 1, AgentState.Blocked, "fixture", "Choose a release target", null, "notes-1", null, false));
        Check(Chord(Key.P) && await TransferUntilAsync(() => window.Blocks.Values.Any(b => b.Host == "ui")), "leader V P runs the workspace dashboard");
        var pulse = window.Blocks.Values.Single(b => b.Host == "ui");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        bool Text(string value) => FindAll<TextBlock>(pulse.View).Any(t => t.Text == value);
        Check(pulse.View.IsVisible && Text("Your move.") && Text("Release notes"), "real panel points out the waiting tab");
        SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)window.Content), "lua-workspace-pulse.png", (Brush)window.FindResource("Surface.Base"));
        window.OpenTabFor(new(Label: "Smoke test", Activate: false));
        FindAll<Button>(pulse.View).Single(b => Equals(b.Content, "Refresh snapshot")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(await TransferUntilAsync(() => Text("5")) && window.CurrentBlock == pulse.Id && window.Blocks.Values.Count(b => b.Host == "ui") == 1,
            "Refresh reads a new snapshot into the same panel without a focus change");
        Check(first.Session.ProcessId == pid && first.AcceptsInput, "installing and executing all three scripts preserved the invoking shell");
        Log($"=== selftest (luaexamples) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
