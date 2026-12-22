using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Input;
using OverShell.Core.Settings;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunShortcutMapAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")))
            throw new InvalidOperationException("Use a private desktop and disposable configuration");
        Log("=== selftest (keymap) start ===");
        void Check(bool ok, string label) => Log($"  {(ok ? "PASS" : "FAIL")}  {label}");
        const ModifierKeys ctrlShift = ModifierKeys.Control | ModifierKeys.Shift;
        bool KeyPress(Key key, ModifierKeys modifiers = ModifierKeys.None) => window.DispatchChord(key, modifiers);
        static void Click(ToggleButton item)
        {
            item.IsChecked = true;
            item.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        var original = File.ReadAllText(AppPaths.SettingsFile);
        var keys = File.Exists(AppPaths.KeybindingsFile) ? File.ReadAllText(AppPaths.KeybindingsFile) : null;
        try
        {
            Check(KeyPress(Key.OemQuestion, ctrlShift), "Ctrl+Shift+/ opens the in-app map");
            var map = Application.Current.Windows.OfType<ShortcutMap>().Single();
            Check(await TransferUntilAsync(() => map.Search.IsKeyboardFocused && map.Rows.Items.Count > 100), "search has keyboard focus and includes the effective extension layers");
            IEnumerable<ShortcutMap.Row> Rows() => map.Rows.Items.Cast<ShortcutMap.Row>();
            void Capture(string filename)
            {
                map.UpdateLayout();
                SaveVisual((FrameworkElement)map.Content, filename, (Brush)window.FindResource("Surface.Base"));
            }
            Check(!Rows().Any(r => r.Problem), $"default shortcuts are reachable ({string.Join(", ", Rows().Where(r => r.Problem).Select(r => r.Id))})");
            Check(Rows().Count(r => r.UsesAlt) == 18, "the map accounts for all 18 legacy Alt bindings");
            Capture("shortcuts-default.png");
            map.Search.Text = "ctrl+shift+semicolon";
            Check(Rows().Any() && Rows().All(r => r.Workspace), "search understands the configuration spelling of the leader");
            map.Search.Text = "<leader>lg";
            Check(map.Rows.SelectedItem is ShortcutMap.Row { Id: "app.toggle.lazygit" }, "search follows symbolic leader sequences");
            map.Search.Text = "mode.review";
            Check(Rows().SingleOrDefault()?.Keys == "Ctrl+Shift+; E", "search by command ID resolves bundled Lua bindings");
            Click(map.AltFree);
            Check(await TransferUntilAsync(() => window.Keybindings.Profile.AltFree && !window.Keybindings.Bindings.Keys.Any(k => k.First.Modifiers.HasFlag(ChordModifiers.Alt))),
                "Alt-free mode releases default Alt shortcuts on live reload");
            Click(map.Vim);
            Check(await TransferUntilAsync(() => window.Keybindings.Profile.VimNavigation && window.Keybindings.Problems.Count == 0), "Vim motions load without shadowing LazyGit");
            Check(map.Search.Text == "mode.review" && map.Search.IsKeyboardFocused, "the live map retains its filter and focus");
            var leaderKnob = SettingsCatalog.Find("keys.leader")!;
            Check(!window.ApplySetting(leaderKnob, "\"ctrl+shift+p\"") && !window.ApplySetting(leaderKnob, "\"alt+h\"") &&
                !window.ApplySetting(leaderKnob, "\"ctrl+shift+k\""), "the picker rejects command, Alt-free and other-leader collisions before writing");
            map.Workspace.IsChecked = true;
            map.Search.Text = "block.focus";
            Check(await TransferUntilAsync(() => Rows().Count() == 8), "Vim and arrow mappings are searchable for all four directions");
            Capture("shortcuts-vim.png");
            map.Search.Text = "mode.review";
            Check(window.ApplySetting(SettingsCatalog.Find("keys.leader")!, "\"ctrl+shift+period\"") &&
                window.ApplySetting(SettingsCatalog.Find("extensions.herd.mode.leader")!, "\"ctrl+shift+f10\""), "the settings editor saves both leader choices");
            Check(await TransferUntilAsync(() => Rows().SingleOrDefault()?.Keys == "Ctrl+Shift+. E" && window.HintFor("sidebar.focus") == "Ctrl+Shift+F10 S"),
                "both leader families migrate together including extension-owned bindings");
            map.Search.Clear();
            map.Workspace.IsChecked = true;
            Check(Rows().All(r => r.Workspace) && Rows().Any(r => r.Keys == "Ctrl+Shift+. L" && r.Stay) && Rows().Any(r => r.Id == "app.toggle.lazygit" && r.Keys.EndsWith(" G")),
                "the workspace filter shows effective motions and an unambiguous LazyGit shortcut");
            Capture("shortcuts-workspace.png");
            map.Search.Text = "block.focus";
            map.Width = 495;
            map.Height = 570;
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Capture("shortcuts-narrow.png");
            Check(Rows().Count() == 8, "the narrow layout preserves the result set");
            map.Search.Clear();
            File.WriteAllText(AppPaths.KeybindingsFile, """[{"keys":"<leader> v","command":"tab.new"},{"keys":"<leader> v m","command":"tab.rename"}]""");
            map.Issues.IsChecked = true;
            Check(await TransferUntilAsync(() => Rows().Any(r => r.Id == "tab.rename" && r.Problem)), "an unreachable sequence appears under Issues immediately");
            Check(Rows().Count() == 1 && Rows().First().Detail.Contains("tab.new"), "each shadowed sequence is explained once with the conflicting command");
            File.Delete(AppPaths.KeybindingsFile);
            Check(await TransferUntilAsync(() => !Rows().Any() && window.Keybindings.Problems.Count == 0), "fixing user bindings clears the issues in the open window");
            var previous = window.Keybindings;
            SettingsFiles.WriteDefault(AppPaths.KeybindingsFile, "keybindings.jsonc", "tests");
            Check(await TransferUntilAsync(() => window.Keybindings != previous) && window.Keybindings.Bindings.Values.All(b => b.Source != "keybindings.jsonc"),
                "opening the starter file keeps defaults inherited, including Vim's Ctrl+V");
            PreviewWindowKey(map, Key.Escape);
            Check(await TransferUntilAsync(() => !map.IsVisible && ShortcutRouter.FocusedWindow() == first.TerminalHwnd), "Escape restores native terminal focus");
            Check(!KeyPress(Key.OemSemicolon, ctrlShift) && !KeyPress(Key.K, ctrlShift), "previous leader keys are released");
            Check(!KeyPress(Key.Space) && !KeyPress(Key.H) && !KeyPress(Key.J) && !KeyPress(Key.K) && !KeyPress(Key.L), "normal typing is never a navigation gesture");
            var width = window.Width;
            var height = window.Height;
            window.Width = 540;
            window.Height = 410;
            window.UpdateLayout();
            KeyPress(Key.OemPeriod, ctrlShift);
            window.UpdateLayout();
            var bar = window.Extensions.Loaded.OfType<Extensions.HerdModeExtension>().Single().Bar!;
            SaveVisual(bar, "shortcuts-hints.png", (Brush)window.FindResource("Surface.Base"));
            Check(bar.IsVisible && bar.ActualHeight < window.ActualHeight / 2 && first.View.ActualHeight > 100,
                $"the leader hint bar leaves room to work at tiled width (bar {bar.ActualHeight:F0}, terminal {first.View.ActualHeight:F0})");
            window.Commands.TryExecute("help.keys");
            var reopened = Application.Current.Windows.OfType<ShortcutMap>().Single();
            Check(await TransferUntilAsync(() => reopened.Search.IsKeyboardFocused) && !window.BlockChordPending, "switching input windows drops a pending leader");
            reopened.Close();
            window.Width = width;
            window.Height = height;
            await TransferUntilAsync(() => ShortcutRouter.FocusedWindow() == first.TerminalHwnd);
            if (window.BlockChordPending) KeyPress(Key.Escape);
            var shell = window.BlockRequest("open", new() { ["app"] = "terminal", ["presentation"] = new System.Text.Json.Nodes.JsonObject { ["mode"] = "split" } });
            var right = window.Blocks[shell["id"]!.ToString()].Terminal!;
            await WaitForPromptAsync(right);
            Check(KeyPress(Key.OemPeriod, ctrlShift) && KeyPress(Key.H) && window.CurrentBlock == first.Id && KeyPress(Key.L) && window.CurrentBlock == right.Id,
                "leader H L navigates two native terminals without repeating the prefix");
            Check(KeyPress(Key.H, ModifierKeys.Shift) && window.WorkspaceLayout.Page(right.Id).Root.First!.Contains(right.Id), "Shift+H swaps the pane while navigation is active");
            KeyPress(Key.Escape);
            window.Commands.TryExecute("layout.undo");
            Check(KeyPress(Key.OemPeriod, ctrlShift) && KeyPress(Key.D1) && window.WorkspaceLayout.Page(first.Id).Root.Visible().Count() == 2,
                "leader 1 routes to an existing tab without Alt");
            if (Environment.GetEnvironmentVariable("OVERSHELL_TEST_TUIS") == "1")
            {
                window.BlockRequest("manage", new() { ["block"] = right.Id, ["action"] = "focus" });
                right.SendText("nvim -u NONE -i NONE -n\r");
                Check(await TransferUntilAsync(() => right.IsVim && right.AlternateScreen), "a real nested Neovim process was detected in the focused shell");
                Check(!KeyPress(Key.OemPeriod, ctrlShift) && !KeyPress(Key.F10, ctrlShift) && !KeyPress(Key.Space) && !KeyPress(Key.J)
                    && !KeyPress(Key.V, ModifierKeys.Control) && !KeyPress(Key.Enter, ModifierKeys.Shift) && window.PendingChords.Count == 0 && window.CurrentBlock == right.Id,
                    "both leaders, Space, motions and visual-block input pass through in Vim");
                window.BlockRequest("manage", new() { ["block"] = first.Id, ["action"] = "focus" });
                Check(KeyPress(Key.OemPeriod, ctrlShift) && KeyPress(Key.L) && window.CurrentBlock == right.Id && !KeyPress(Key.J) && window.PendingChords.Count == 0,
                    "a background editor never blocks navigation and landing in it releases the repeat prefix");
                Check(window.RouteHintKeyForDiagnostics(right.TerminalHwnd, Key.L, repeat: true) &&
                    window.RouteHintKeyForDiagnostics(right.TerminalHwnd, Key.L, released: true) && !window.RouteHintKeyForDiagnostics(right.TerminalHwnd, Key.L),
                    "holding the motion that landed in Vim cannot type into it; the next fresh press belongs to Vim");
                right.SendText("\u001b:qa!\r");
                Check(await TransferUntilAsync(() => !right.IsVim && !right.AlternateScreen) && KeyPress(Key.OemPeriod, ctrlShift) && KeyPress(Key.H) && window.CurrentBlock == first.Id,
                    "workspace navigation returns when the nested editor exits");
                KeyPress(Key.Escape);
            }
            var inline = window.Blocks[window.BlockRequest("open", new() { ["app"] = "browser", ["activate"] = true,
                ["input"] = new System.Text.Json.Nodes.JsonObject { ["html"] = "<title>Shortcuts</title><input autofocus>" } }, controlled: true)["id"]!.ToString()];
            try
            {
                Check(await TransferUntilAsync(() => ((Blocks.BrowserBlock)inline.Content!).Core?.DocumentTitle == "Shortcuts"), "the browser has a live page with an input");
                window.ApplySetting(SettingsCatalog.Find("keys.leader")!, "\"f12\"");
                Check(await TransferUntilAsync(() => window.Keybindings.Profile.Leader.Key == "F12"), "a function key leader reloads in a live browser");
                var web = FindAll<Microsoft.Web.WebView2.Wpf.WebView2>(inline.View).Single();
                bool PageKey(Key key)
                {
                    var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(web), Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent };
                    web.RaiseEvent(e);
                    return e.Handled;
                }
                Check(!PageKey(Key.J) && PageKey(Key.F12) && window.BlockChordPending && !PageKey(Key.LeftShift) && window.BlockChordPending && PageKey(Key.Escape),
                    "the WebView2 route preserves typing and accepts non-Ctrl leaders, ignoring bare modifiers");
                Check(PageKey(Key.F12) && KeyPress(Key.OemQuestion, ctrlShift) && Application.Current.Windows.OfType<ShortcutMap>().Any() && !window.BlockChordPending,
                    "the shortcut map can be opened while exploring a prefix");
                foreach (var popup in Application.Current.Windows.OfType<ShortcutMap>().ToArray()) popup.Close();
            }
            finally { window.BlockRequest("manage", new() { ["block"] = inline.Id, ["action"] = "close" }); }
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Check(await TransferUntilAsync(() => window.IsActive && window.FocusedTerminalTab is { } tab && ShortcutRouter.FocusedWindow() == tab.TerminalHwnd),
                "closing the preview and map returns focus to the terminal before the next sequence");
            var count = window.Tabs.Count;
            Check(KeyPress(Key.F12) && window.BlockChordPending && KeyPress(Key.Space) &&
                await TransferUntilAsync(() => window.OwnedWindows.OfType<LaunchPicker>().Any(p => p.Search.IsKeyboardFocused && p.Choices.Items.Count > 0)),
                $"the workspace leader opens the quick switcher without Alt ({window.HintFor("instance.switch")}, connected={window.HostConnected})");
            var picker = window.OwnedWindows.OfType<LaunchPicker>().Single();
            PreviewWindowKey(picker, Key.F12);
            Check(picker.LeaderHint.IsVisible && picker.LeaderHint.Text.Contains("Workspace Hub") && !window.BlockChordPending,
                "the switcher offers navigation only and never arms the terminal dispatcher");
            PreviewWindowKey(picker, Key.I);
            Check(await TransferUntilAsync(() => Application.Current.Windows.OfType<WorkspaceHub>().Any(w => w.Section == HubSection.Workspace)),
                "the current workspace opens from the quick switcher with the configured leader");
            var hub = Application.Current.Windows.OfType<WorkspaceHub>().Single();
            Check(hub.Filters.ToolTip.ToString()!.StartsWith("Ctrl+Shift+") && !hub.Back.ToolTip.ToString()!.Contains("Alt"),
                "Hub filter and Back hints respect Alt-free mode");
            PreviewWindowKey(hub, Key.F12);
            PreviewWindowKey(hub, Key.R);
            Check(!hub.LeaderHint.IsVisible && hub.IsVisible && window.Tabs.Count == count && !window.BlockChordPending,
                "a pane shortcut cannot split a terminal while in the Hub");
            PreviewWindowKey(hub, Key.F12);
            PreviewWindowKey(hub, Key.Escape);
            Check(!hub.LeaderHint.IsVisible && hub.IsVisible, "Escape dismisses the local leader without leaving the Hub");
            hub.Close();
        }
        finally
        {
            foreach (var map in Application.Current.Windows.OfType<ShortcutMap>().ToArray()) map.Close();
            foreach (var tab in window.Tabs.Where(t => t != first).ToArray()) window.CloseTab(tab);
            if (keys == null) File.Delete(AppPaths.KeybindingsFile); else File.WriteAllText(AppPaths.KeybindingsFile, keys);
            File.WriteAllText(AppPaths.SettingsFile, original);
        }
        Log($"=== selftest (keymap) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
