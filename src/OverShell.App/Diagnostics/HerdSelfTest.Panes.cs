using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.App.Blocks;
using OverShell.Core;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunPanesAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (panes) start ===");
        void Check(bool ok, string description) => Log($"  {(ok ? "PASS" : "FAIL")}  {description}");
        var sdk = window.Shell.Blocks!;
        var layout = window.WorkspaceLayout;
        JsonObject Call(string op, object body)
        {
            var result = sdk.Execute(op, JsonNode.Parse(Jsonc.Serialize(body))!.AsObject());
            if (result["error"] != null) throw new IOException(result.ToString());
            window.UpdateLayout();
            return result;
        }
        void Act(string id, string action) => Call("manage", new { block = id, action });
        string Open(string name, string mode) => Call("open", new { app = "builtin.files", source = first.Id, title = name,
            cwd = AppPaths.StateRoot, presentation = new { mode } })["id"]!.ToString();
        var mainPid = first.Session.ProcessId;
        try
        {
            var one = Open("Design", "floating");
            var a = window.Blocks[one];
            var two = Open("Build", "floating");
            var b = window.Blocks[two];
            Check(window.FloatTray.Children.Count == 4 && b.View.IsVisible && !a.View.IsVisible && FindAll<BlockFloat>(window).Count() == 2,
                "two overlapping floats expose both handles and only one live foreground surface");
            Act(one, "focus");
            Check(window.CurrentBlock == one && a.View.IsVisible && !b.View.IsVisible, "focusing the lower float raises the original instance");
            Act(one, "roll");
            Check(window.CurrentBlock == two && b.View.IsVisible, "rolling the top panel gives the next one focus");
            Act(two, "sticky");
            Act(first.Id, "focus");
            Check(window.CurrentBlock == first.Id && !layout.Page(two).Hidden && !FindAll<BlockFloat>(window).Any() && first.View.IsVisible,
                "a sticky panel stays available on the tray while the user works in the native terminal");
            Act(two, "show");
            Act(two, "hide");
            Check(layout.Page(two).Hidden && window.CurrentBlock == first.Id, "explicit dismissal also hides sticky panels");
            Act(one, "close");
            Act(two, "close");
            Check(window.FloatTray.Visibility == Visibility.Collapsed, "closing the last float restores the original client area");
            var file = Open("Project files", "split");
            var panel = window.Blocks[file];
            var centre = first.View.PointToScreen(new Point(first.View.ActualWidth * .5, first.View.ActualHeight * .5));
            var left = first.View.PointToScreen(new Point(5, first.View.ActualHeight * .5));
            var stacked = window.DockTarget(file, centre);
            var split = window.DockTarget(file, left);
            Check(stacked?.Zone == "stack" && stacked.Destination == first.Id && split?.Zone == "left" && split.Bounds.Width < stacked.Bounds.Width,
                "real native pane screen geometry identifies centre and split-edge drop zones");
            window.ApplyDrop(file, split!);
            window.UpdateLayout();
            Check(layout.Page(file).Root.First!.Contains(file), "edge drop moves an existing pane without cloning it");
            window.ApplyDrop(file, stacked!);
            window.UpdateLayout();
            Check(layout.Page(first.Id).Root.Stack?.Length == 2, "centre drop builds an ordinary stack");
            window.Commands.TryExecute("layout.undo");
            window.UpdateLayout();
            Check(layout.Page(first.Id).Root.Visible().Count() == 2, "one undo restores the previous dock geometry");
            var tab = Open("References", "tab");
            Act(file, "focus");
            var presenter = FindAll<ContentPresenter>(window.Strip).First(p => p.Content is Chrome.BlockHeader h && h.Id == layout.Page(tab).Id);
            var header = presenter.PointToScreen(new Point(presenter.ActualWidth / 2, presenter.ActualHeight / 2));
            Check(window.Strip.IndexAt(window.Strip.PointFromScreen(header)) == 1, "drag reorder recognizes a content-only target on the real strip");
            Check(window.Commands.TryExecute("tab.moveRight") && layout.Pages.First(p => p.IsTab) == layout.Page(tab) && layout.Page(file) == layout.Page(first.Id),
                "keyboard move from a focused document carries the entire split page");
            Check(window.Commands.TryExecute("tab.moveLeft") && layout.Pages.First(p => p.IsTab) == layout.Page(file), "move the live split back across a document tab");
            window.UpdateLayout();
            var tabDrop = window.DockTarget(file, header);
            Check(tabDrop?.Destination == tab && tabDrop.Zone == "stack", "the real tab strip accepts a stack drop into a background tab");
            window.ApplyDrop(file, tabDrop!);
            Check(layout.Page(file) == layout.Page(tab) && window.CurrentBlock == file, "tab-strip drop preserves the transferred block address");
            var outside = window.DockTarget(file, window.PointToScreen(new Point(window.ActualWidth + 15, window.ActualHeight / 2)));
            Check(outside?.Zone == "detach", "a drop beyond the host uses the detached-window presentation");
            window.ApplyDrop(file, outside!);
            var detached = Window.GetWindow(panel.View);
            Check(detached is not null && detached != window && detached.IsVisible, "detached content owns a routable window");
            detached!.Close();
            Check(await TransferUntilAsync(() => !detached.IsVisible && Window.GetWindow(panel.View) == window), "closing the detached window returns its same live surface to a tab");
            Act(file, "close");
            var fresh = Open("Opened later", "tab");
            window.Commands.TryExecute("tab.reopenClosed");
            Check(layout.Page(fresh).IsTab && window.Blocks.Values.Any(b => b.Title == "Project files" && b.Id != file), "reopening a closed block preserves unrelated later work");
            Act(first.Id, "focus");
            var firstPath = Path.Combine(AppPaths.StateRoot, "mode-cli-result.json");
            first.SendText($"& '{Environment.ProcessPath!.Replace("'", "''")}' mode inspect | Set-Content -Encoding UTF8 '{firstPath.Replace("'", "''")}'\r");
            var received = await TransferUntilAsync(() => File.Exists(firstPath) && new FileInfo(firstPath).Length > 0);
            var result = received ? JsonNode.Parse(File.ReadAllText(firstPath)) : null;
            Check(result?["source"]?.ToString() == first.Id && result["blocks"]?.AsArray().Count == 1 && layout.Links.Values.Any(l => l.Source == first.Id && l.Key == "tree"),
                "a real shell CLI mode call uses its inherited source and the shipped Lua API");
            if (Environment.GetEnvironmentVariable("OVERSHELL_TEST_TUIS") == "1" && Environment.GetEnvironmentVariable("OVERSHELL_TEST_NVIM_BRIDGE") is { } bridge)
            {
                var path = Path.Combine(AppPaths.StateRoot, "invoke.lua");
                var receipt = Path.Combine(AppPaths.StateRoot, "nvim-mode.json");
                File.WriteAllText(path, $$"""
                    local shell = dofile([=[{{bridge}}]=])
                    shell.setup({exe=[=[{{Environment.ProcessPath}}]=]})
                    local done = false
                    shell.mode('inspect', nil, function(answer)
                      vim.fn.writefile({vim.json.encode(answer)}, [=[{{receipt}}]=])
                      done = true
                    end)
                    assert(vim.wait(8000, function() return done end))
                    """);
                first.SendText($"& nvim --headless -u NONE -i NONE -n -l '{path.Replace("'", "''")}'\r");
                var ready = await TransferUntilAsync(() => File.Exists(receipt) && new FileInfo(receipt).Length > 0);
                var answer = ready ? JsonNode.Parse(File.ReadAllText(receipt)) : null;
                Check(ready && answer?["source"]?.ToString() == first.Id && answer["blocks"]?[0]?.ToString() == result?["blocks"]?[0]?.ToString(),
                    "the documented Neovim adapter calls Lua through the inherited CLI relay and reuses the exact companion");
            }
            Check(window.DispatchChord(Key.OemSemicolon, ModifierKeys.Control | ModifierKeys.Shift) && window.DispatchChord(Key.E, ModifierKeys.None) &&
                await TransferUntilAsync(() => layout.Links.Values.Any(l => l.Source == first.Id && l.Key == "review")), "the shipped Review shortcut runs through the actual sequence dispatcher");
            var inspected = layout.Links.First(p => p.Value.Key == "tree").Key;
            var originalView = window.Blocks[inspected].View;
            Act(inspected, "focus");
            var same = await sdk.ExecuteAsync("mode", new() { ["id"] = "review", ["source"] = inspected });
            Check(same["error"] == null && layout.Links.Values.All(l => l.Source == first.Id) && ReferenceEquals(window.Blocks[inspected].View, originalView),
                "invoking Review from another companion updates its owning conversation instead of nesting a new one");
            var hide = await sdk.ExecuteAsync("mode", new() { ["id"] = "review", ["source"] = first.Id, ["action"] = "hide" });
            Check(hide["hidden"]?.GetValue<bool>() == true && originalView.IsVisible && layout.Page(inspected) == layout.Page(first.Id),
                "hiding one mode leaves another mode's companion in place");
            Act(inspected, "promote");
            window.Commands.TryExecute("layout.undo");
            var putAway = await sdk.ExecuteAsync("mode", new() { ["id"] = "inspect", ["source"] = first.Id, ["action"] = "hide" });
            Check(putAway["hidden"]?.GetValue<bool>() == true && layout.Page(inspected).Hidden,
                "undoing promotion restores the link and its mode ownership together");
            await sdk.ExecuteAsync("mode", new() { ["id"] = "inspect", ["source"] = first.Id, ["action"] = "show" });
            var changeId = layout.Links.Single(p => p.Value.Key == "changes").Key;
            await sdk.ExecuteAsync("mode", new() { ["id"] = "review", ["source"] = first.Id, ["action"] = "show" });
            Act(changeId, "close");
            window.Commands.TryExecute("tab.reopenClosed");
            var replacement = layout.Links.SingleOrDefault(p => p.Value.Key == "changes").Key;
            var hiddenAgain = await sdk.ExecuteAsync("mode", new() { ["id"] = "review", ["source"] = first.Id, ["action"] = "hide" });
            Check(replacement != null && replacement != changeId && layout.Page(replacement).Hidden &&
                hiddenAgain["blocks"]!.AsArray().Any(b => b!.ToString() == replacement), "a reopened local diff rejoins its original mode");
        }
        finally
        {
            foreach (var id in window.Blocks.Keys.Where(id => id != first.Id).ToArray()) Act(id, "close");
        }
        Check(first.Session.ProcessId == mainPid && layout.Pages.Count == 1 && first.View.IsVisible, "all transitions preserve the original shell and renderer");
        Log($"=== selftest (panes) result: {(_failed > 0 ? "FAILED" : "ALL PASS")} ===");
    }
}
