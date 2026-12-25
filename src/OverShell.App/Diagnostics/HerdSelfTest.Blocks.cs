using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Integrations;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private sealed class ProbeContent : IBlockContent
    {
        public object View { get; } = new TextBox { Text = "unsaved value" };
        public int Disposals { get; private set; }
        public void Focus() => ((TextBox)View).Focus();
        public void Dispose() => Disposals++;
    }

    private static async Task RunBlocksRestoreAsync(MainWindow window, TerminalTab first)
    {
        Log($"=== selftest ({Mode}) start ===");
        void Check(bool ok, string description) => Log($"  {(ok ? "PASS" : "FAIL")}  {description}");
        if (Mode == "blockrestore1")
        {
            var second = window.BlockRequest("open", new() { ["app"] = "terminal", ["presentation"] = new JsonObject { ["mode"] = "split" } });
            var path = Path.Combine(AppPaths.StateRoot, "readme.md");
            File.WriteAllText(path, "# Restored\n\nLayout saved.");
            var preview = window.BlockRequest("open", new() { ["intent"] = "files.preview", ["input"] = new JsonObject { ["path"] = path },
                ["companion"] = new JsonObject { ["of"] = first.Id, ["key"] = "test" } });
            Check(second["id"] is not null && preview["id"] is not null && await TransferUntilAsync(() => window.Tabs.Count == 2 && window.Tabs.All(t => t.IsRunning)), "two running shells with a mixed preview");
            var mode = await window.Shell.Blocks!.ExecuteAsync("mode", new() { ["id"] = "inspect", ["source"] = first.Id });
            Check(mode["blocks"]?.AsArray().Count == 1, "a local mode opens an eligible companion before saving");
            window.BlockRequest("manage", new() { ["action"] = "focus", ["block"] = preview["id"]!.ToString() });
            window.SaveSession(force: true);
            Check(File.ReadAllText(AppPaths.SessionFile).Contains("builtin.preview"), "safe descriptor saved to the real session");
        }
        else
        {
            var preview = window.Blocks.Values.Single(b => b.Host == "preview");
            Check(window.WorkspaceLayout.Pages.Count == 1 && window.WorkspaceLayout.Page(preview.Id).Root.Visible().Count() == 3, "two-level split restored on cold start");
            Check(window.Tabs.All(t => t.View.IsVisible && t.IsRunning) && preview.View.IsVisible, "restored surfaces are live and visible");
            Check(window.WorkspaceLayout.Links[preview.Id].Source == first.Id, "companion remapped to fresh terminal ID");
            var mode = await window.Shell.Blocks!.ExecuteAsync("mode", new() { ["id"] = "inspect", ["source"] = first.Id, ["action"] = "hide" });
            Check(mode["hidden"]?.GetValue<bool>() == true && preview.View.IsVisible && window.Blocks.Values.Single(b => b.Host == "files").View.IsVisible == false,
                "cold restore retains local mode ownership without claiming the existing preview");
            await window.Shell.Blocks!.ExecuteAsync("mode", new() { ["id"] = "inspect", ["source"] = first.Id, ["action"] = "show" });
            window.SaveWorkspace("Block fixture");
            var saved = window.Workspaces.Find("Block fixture")!;
            window.OpenWorkspace(saved);
            var second = window.Blocks.Values.Single(b => b.Host == "preview" && b.Id != preview.Id);
            var cloned = window.WorkspaceLayout.Page(second.Id);
            Check(cloned.Root.Visible().Count() == 3 && !cloned.Root.Contains(first.Id) && cloned.Root.Contains(window.WorkspaceLayout.Links[second.Id].Source),
                "workspace.save and workspace.open preserve the layout and scope links to the newly opened copy");
        }
        Log($"=== selftest ({Mode}) result: {(_failed > 0 ? "FAILED" : "ALL PASS")} ===");
    }

    private static async Task RunBlocksAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (blocks) start ===");
        void Check(bool ok, string description) => Log($"  {(ok ? "PASS" : "FAIL")}  {description}");
        var layout = window.WorkspaceLayout;
        var initial = window.Blocks.Keys.ToHashSet();
        var work = Path.Combine(AppPaths.StateRoot, "Project with spaces");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "sample.md"), "# Checkout\n\nA **working** preview.");
        File.WriteAllText(Path.Combine(work, "sample.json"), "{\"items\":[1,2]}");
        var apps = Path.Combine(AppPaths.ConfigRoot, "apps");
        Directory.CreateDirectory(apps);
        File.WriteAllText(Path.Combine(apps, "native.jsonc"), """{"host":"test.wpf","allowControl":false}""");
        File.WriteAllText(Path.Combine(apps, "fixture.jsonc"), """
            {"name":"Project explorer","host":"layout","layout":{"split":"vertical","children":[
                {"id":"files","intent":"files.browse","size":"45%"},{"id":"preview","intent":"files.preview"}]},
             "connections":[{"from":"files","event":"selection.changed","to":"preview","action":"preview.open"}]}
            """);
        File.WriteAllText(Path.Combine(apps, "console.jsonc"), """
            {"host":"terminal","name":"Tool","process":{"executable":"cmd.exe","arguments":["/d","/q"]},
             "instance":{"scope":"directory"},"presentation":{"mode":"floating"}}
            """);
        window.ReloadConfiguration(all: true);
        var endpoint = window.Endpoint!;
        var info = EndpointInfo.Current(endpoint.BaseUrl, endpoint.Token);
        var mainHwnd = first.TerminalHwnd;
        var mainPid = first.Session.ProcessId;
        JsonObject Request(string op, object request)
        {
            var result = window.Shell.Blocks!.Execute(op, JsonNode.Parse(Jsonc.Serialize(request))!.AsObject());
            if (result["error"] is not null) throw new InvalidOperationException($"{op}: {result["error"]}");
            return result;
        }
        string Open(object request) => Request("open", request)["id"]!.ToString();
        void Run(string id, string action) => Request("manage", new { block = id, action });
        try
        {
            Check(initial.SetEquals([first.Id]) && first.IsRunning, "terminal-only startup is a one-block tab");
            var probe = new ProbeContent();
            using (window.Shell.Blocks!.RegisterHost("test.wpf", _ => probe))
            {
                var native = Open(new { app = "native", source = first.Id, presentation = new { mode = "split" } });
                Check(Window.GetWindow((TextBox)probe.View) == window && window.Tabs.Count == 1, "extension-provided WPF content has no pseudoconsole");
                var denied = await BlockClient.Send(info, "manage", new() { ["block"] = native, ["action"] = "close" });
                Check(denied["error"] is not null && window.Blocks.ContainsKey(native), "opted-out extension rejects remote control");
                Run(native, "float"); Run(native, "promote");
                Check(((TextBox)probe.View).Text == "unsaved value" && probe.Disposals == 0, "a live native view survives float and promotion");
                Run(native, "close");
            }
            Check(probe.Disposals == 1 && window.BlockRequest("open", new() { ["app"] = "native" })["error"] is not null, "host release and registration removal have independent lifetimes");
            var toggle = new { app = "console", cwd = work, source = first.Id };
            var tool = Request("toggle", toggle)["id"]!.ToString();
            var terminal = window.Blocks[tool].Terminal!;
            Check(await TransferUntilAsync(() => terminal.IsRunning && terminal.View.IsVisible && terminal.TerminalHwnd != 0), "configured process starts inside an interactive inset");
            var pid = terminal.Session.ProcessId;
            var hwnd = terminal.TerminalHwnd;
            Request("toggle", toggle);
            Check(!terminal.View.IsVisible && terminal.IsRunning && layout.Page(tool).Hidden, "toggle hides without closing");
            Request("toggle", toggle);
            Check(await TransferUntilAsync(() => terminal.View.IsVisible && terminal.Session.ProcessId == pid && terminal.TerminalHwnd == hwnd), "reuse keeps PID and native control");
            Run(tool, "close");
            Check(await TransferUntilAsync(() => first.View.IsVisible && window.ActiveTab == first), "closing tool returns to the original terminal");

            var shell = Open(new { app = "terminal", source = first.Id, presentation = new { mode = "split", direction = "right" } });
            var other = window.Blocks[shell].Terminal!;
            Check(await TransferUntilAsync(() => first.View.IsVisible && other.View.IsVisible && other.IsRunning), "two real native terminal controls are simultaneously visible");
            Check(layout.Page(first.Id) == layout.Page(shell) && first.Grid.Columns > 0 && other.Grid.Columns > 0 && first.TerminalHwnd == mainHwnd, "one tab owns both terminals, each with a nonzero grid");
            var owns = await TransferUntilAsync(() => ShortcutRouter.FocusedWindow() == other.TerminalHwnd);
            Check(owns, $"the second pane owns native keyboard input ({ShortcutRouter.FocusedWindow():X} vs {other.TerminalHwnd:X}, selected {window.CurrentBlock} vs {other.Id})");
            var otherHwnd = other.TerminalHwnd;
            Run(shell, "previous");
            Check(await TransferUntilAsync(() => ShortcutRouter.FocusedWindow() == first.TerminalHwnd), "pane navigation returns native focus");
            var files = Open(new { app = "fixture", cwd = work, source = shell, presentation = new { mode = "split", direction = "below" } });
            var preview = window.Blocks.Values.Single(b => b.Host == "preview");
            Check(layout.Page(files).Root.Visible().Count() == 4 && window.Blocks[files].View.IsVisible, "nested app recipe shares a tab with both shells");
            var list = Descendant<ListBox>(window.Blocks[files].View)!;
            Check(await TransferUntilAsync(() => list.Items.Count == 2), "directory browser loaded its two files");
            list.SelectedIndex = 1;
            Check(await TransferUntilAsync(() => preview.Plan?.Input["path"]?.ToString().EndsWith("sample.md") == true), "real file selection updates the linked preview");
            window.UpdateLayout();
            SaveVisual((FrameworkElement)window.Content, "blocks-explorer.png", (Brush)window.FindResource("Surface.Base"));
            Run(files, "maximize");
            Check(!first.View.IsVisible && window.Blocks[files].View.IsVisible, "maximize hides other native surfaces");
            Run(files, "maximize");
            Check(other.View.IsVisible && first.View.IsVisible, "restore returns the split tree");
            Run(files, "hide");
            Check(layout.Page(files).Hidden && !window.Blocks[files].View.IsVisible && other.View.IsVisible, "hide one split child independently of its siblings");
            Run(files, "show");
            Check(layout.Page(files) == layout.Page(first.Id) && window.Blocks[files].View.IsVisible, "re-show docks the child in the original tab");
            Run(files, "close");
            Run(preview.Id, "close");
            Run(shell, "promote");
            Check(other.TerminalHwnd == otherHwnd && layout.Pages.Count == 2, "promote creates an independent tab without restarting the shell");
            var output = Path.Combine(work, "cli.json");
            first.SendText($"& '{Environment.ProcessPath!.Replace("'", "''")}' open files.browse --path '{work.Replace("'", "''")}' --companion cli --background | Set-Content -Encoding utf8 '{output.Replace("'", "''")}'\r");
            Check(await TransferUntilAsync(() => File.Exists(output) && new FileInfo(output).Length > 0), "CLI invoked through the terminal returned a response");
            var published = JsonNode.Parse(File.ReadAllText(output))!["id"]!.ToString();
            Check(layout.Links[published].Source == first.Id && layout.Page(published) == layout.Page(first.Id) && window.CurrentBlock == shell &&
                !window.Blocks[published].View.IsVisible, "background caller remains the source while another terminal has focus");
            Run(published, "close");
            Run(first.Id, "focus");

            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var cancel = new CancellationTokenSource();
            var server = ServeCheckout(listener, cancel.Token);
            var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/checkout";
            var checkout = new JsonObject
            {
                ["intent"] = "web.browse", ["title"] = "Checkout", ["source"] = first.Id,
                ["input"] = new JsonObject { ["url"] = url }, ["companion"] = new JsonObject { ["key"] = "app-preview" }
            };
            var result = await BlockClient.Send(info, "open", checkout);
            if (result["error"] is not null) throw new InvalidOperationException(result.ToString());
            var web = result["id"]!.ToString();
            var browser = (BrowserBlock)window.Blocks[web].Content!;
            Check(await TransferUntilAsync(() => browser.Core?.DocumentTitle == "Checkout fixture"), "real loopback site loaded in WebView2");
            Check(window.CurrentBlock == first.Id && ShortcutRouter.FocusedWindow() == mainHwnd, "background preview does not steal input");
            if (browser.Core is not { } core) throw new InvalidOperationException("Missing WebView2 controller");
            await core.ExecuteScriptAsync("document.getElementById('draft').value='keep me'");
            var again = await BlockClient.Send(info, "open", checkout);
            Check(again["id"]?.ToString() == web && layout.Links[web].Source == first.Id, "same companion request returns the same address");
            var capture = await browser.CaptureAsync();
            Check(capture is { PixelWidth: > 100, PixelHeight: > 100 }, "feedback uses a nonempty browser capture");
            var blocked = await BlockClient.Send(info, "manage", new() { ["block"] = web, ["action"] = "navigate", ["url"] = "https://example.com" });
            Check(blocked["error"] is not null && browser.Url == url, "controlled navigation rejects external sites by default");
            Run(web, "focus");
            window.Commands.TryExecute("block.feedback");
            Window? FeedbackDialog() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title.StartsWith("Feedback ·", StringComparison.Ordinal));
            Check(await TransferUntilAsync(() => FeedbackDialog() is { IsVisible: true }), "the companion feedback editor opens with the captured source");
            if (FeedbackDialog() is { } dialog)
            {
                dialog.UpdateLayout();
                var input = FindAll<TextBox>(dialog).First();
                input.Text = "Make the checkout button wider";
                foreach (var option in FindAll<CheckBox>(dialog).Where(c => c.Content?.ToString()?.StartsWith("Include", StringComparison.Ordinal) == true)) option.IsChecked = true;
                dialog.UpdateLayout();
                SaveVisual((FrameworkElement)dialog.Content, "blocks-feedback.png", (Brush)window.FindResource("Surface.Base"));
                FindAll<Button>(dialog).Single(b => Equals(b.Content, "Prepare prompt")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var prompt = window.PromptBarView;
                Check(window.CurrentBlock == first.Id && prompt.Text.Contains(url) && prompt.Text.Contains("wider") &&
                    prompt.Attachments.Count == 1 && File.Exists(prompt.Attachments[0].Path), "a non-agent receives an editable draft with the selected URL and screenshot");
                prompt.Text = "";
                foreach (var file in prompt.Attachments.ToArray()) prompt.RemoveAttachment(file);
                if (prompt.IsVisible) window.Commands.TryExecute("prompt.toggle");
                if (dialog.IsVisible) dialog.Close();
            }
            var panel = Open(new { intent = "ui.show", source = first.Id, companion = new { key = "plan" }, title = "Plan", content = new { type = "form", title = "Release checklist", fields = new[] { new { type = "checkbox", id = "ready", label = "Ready" } } } });
            Check(layout.Page(panel) == layout.Page(web) && !window.Blocks[web].View.IsVisible && window.Blocks[panel].View.IsVisible, "companions share a selectable stack");
            var form = (FrameworkElement)window.Blocks[panel].Content!.View;
            window.UpdateLayout();
            var submit = Descendant<Button>(form) ?? throw new InvalidOperationException("The form submit button did not render");
            SaveVisual((FrameworkElement)window.Content, "blocks-form.png", (Brush)window.FindResource("Surface.Base"));
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await TransferUntilAsync(() => window.Blocks[panel].Result?["ready"]?.GetValue<bool>() == false), "submitted fields are available on the originating UI block");
            Request("manage", new { action = "ui.update", block = panel, content = new { type = "heading", text = "Ship it" } });
            window.UpdateLayout();
            Check(Descendant<TextBlock>(form)?.Text == "Ship it", "panel content is replaced in place");
            Run(web, "focus");
            Run(web, "float");
            Check(await TransferUntilAsync(() => window.Blocks[web].View.IsVisible), "browser can float");
            Run(web, "detach");
            Check(Window.GetWindow(window.Blocks[web].View) != window, "the same web block detaches to another HWND");
            Run(web, "follow");
            Check(await core.ExecuteScriptAsync("document.getElementById('draft').value") == "\"keep me\"", "edited form survives pane / float / window / pane");
            Run(web, "pin");
            Run(shell, "focus");
            Check(window.Blocks[web].View.IsVisible && !window.Blocks[panel].View.IsVisible, "only the pinned companion follows a different source");
            Run(web, "unpin");
            Run(web, "close");
            void Session(int number, string session) => first.ApplyReport(new IntegrationReport(first.Id, "selftest", number,
                Core.Agents.AgentState.Idle, "selftest", "ready", null, session, null, Release: false));
            Session(1, "checkout");
            Check(await TransferUntilAsync(() => layout.Links[panel].Session == "checkout"), "a companion published before session detection adopts the conversation");
            Session(2, "backend");
            Check(await TransferUntilAsync(() => layout.Page(panel).Hidden), "changing conversations parks the previous preview");
            Session(3, "checkout");
            Check(await TransferUntilAsync(() => layout.Page(panel) == layout.Page(first.Id)) && window.CurrentBlock == shell,
                "a background conversation can regain its companion without changing the selected tab");
            Run(first.Id, "focus");
            Check(await TransferUntilAsync(() => window.Blocks[panel].View.IsVisible), "returning to the original conversation restores its own preview");
            Run(panel, "close");
            Run(shell, "close");
            cancel.Cancel();
            await server;
            if (Environment.GetEnvironmentVariable("OVERSHELL_TEST_TUIS") == "1")
            {
                var gitRoot = Path.Combine(work, "repo");
                var config = Path.Combine(work, "lg");
                Directory.CreateDirectory(gitRoot); Directory.CreateDirectory(config);
                using var git = Process.Start(new ProcessStartInfo("git") { WorkingDirectory = gitRoot, ArgumentList = { "init", "-q" }, UseShellExecute = false, CreateNoWindow = true })!;
                await git.WaitForExitAsync();
                File.WriteAllText(Path.Combine(apps, "qa-lg.jsonc"), Jsonc.Serialize(new
                {
                    host = "terminal", process = new { executable = "lazygit", arguments = new[] { "--use-config-dir", config } },
                    presentation = new { mode = "floating" }, instance = new { scope = "worktree" }
                }));
                window.ReloadConfiguration(all: true);
                var lg = new JsonObject { ["cwd"] = gitRoot };
                window.Commands.TryExecute("app.toggle.qa-lg", lg);
                var lazygit = window.Blocks.Values.Single(b => b.AppId == "qa-lg").Terminal!;
                Check(await TransferUntilAsync(() => lazygit.IsRunning && lazygit.OutputVersion > 1), "real LazyGit produced terminal output in an isolated repository");
                var gitPid = lazygit.Session.ProcessId;
                window.Commands.TryExecute("app.toggle.qa-lg", lg);
                window.Commands.TryExecute("app.toggle.qa-lg", lg);
                Check(lazygit.IsRunning && lazygit.Session.ProcessId == gitPid && lazygit.View.IsVisible, "app.toggle command reopens the same live LazyGit instance");
                Run(lazygit.Id, "close");
                string? eventPath = null;
                window.Shell.Blocks!.Changed += signal => { if (signal.Name == "selection.changed") eventPath = signal.Data["path"]?.ToString(); };
                var yazi = Open(new { app = "yazi", cwd = work });
                var y = window.Blocks[yazi].Terminal!;
                var ready = await TransferUntilAsync(() => eventPath is not null || y.HasStarted && !y.IsRunning);
                await TransferUntilAsync(() => { y.RequestScreen(); return y.ScreenRows.Any(r => r.Contains("sample.md")) || !y.IsRunning; });
                Log($"  Yazi: exit={y.ExitCode} output={y.OutputVersion} selection={eventPath} rows={string.Join(" | ", y.ScreenRows.Take(5))}");
                Check(ready && eventPath is not null && y.IsRunning && y.ScreenRows.Any(r => r.Contains("sample.md")), "Yazi draws its TUI and publishes separate structured selection events");
                Run(yazi, "close");
                var chosenPath = Path.Combine(work, "sample.md");
                var chosen = window.Shell.Blocks!.ExecuteAsync("pick", new() { ["intent"] = "files.pick", ["app"] = "yazi", ["cwd"] = work,
                    ["source"] = first.Id, ["input"] = new JsonObject { ["path"] = chosenPath }, ["timeoutSeconds"] = 15 });
                var chooser = window.Blocks.Values.Single(b => b.Picker).Terminal!;
                var interactive = await TransferUntilAsync(() => { chooser.RequestScreen(); return chooser.ScreenRows.Any(r => r.Contains("sample.md")); });
                if (interactive) chooser.SendText("\r");
                var selection = await chosen;
                Check(selection["path"]?.ToString() == chosenPath && !window.Blocks.ContainsKey(chooser.Id) &&
                    !Directory.EnumerateFiles(AppPaths.StateRoot, "pick-*.txt").Any(), "a real Yazi chooser returns the selected file and its private result file is removed");
            }
            Check(first.Session.ProcessId == mainPid && first.TerminalHwnd == mainHwnd && layout.Pages.Count == 1 && first.View.IsVisible, "all temporary content released; initial process, renderer and tab preserved");
            var readOnly = Open(new { intent = "files.browse", title = "Project", cwd = work });
            var report = Open(new { intent = "ui.show", source = readOnly, companion = new { key = "tests" }, title = "Test results", content = JsonNode.Parse("""
                {"type":"stack","children":[{"type":"heading","text":"Checkout"},{"type":"text","text":"Build #17 · 4 checks remaining"},
                 {"type":"card","children":[{"type":"text","text":"Integration tests"},{"type":"progress","value":84},
                 {"type":"table","columns":["Suite","Status"],"items":[["Cart","Passed"],["Pricing","Passed"],["Payment","In progress"]]}]},
                 {"type":"button","text":"Browse artifacts","intent":"files.browse","style":"primary"}]}
                """) });
            window.UpdateLayout();
            Check(await TransferUntilAsync(() => Descendant<ListBox>(window.Blocks[readOnly].View)?.Items.Count > 0), "standalone file list renders on a pure content tab");
            window.UpdateLayout();
            Check(window.ActiveTab is null && !first.View.IsVisible && window.Tabs.Count == 1, "a nonterminal tab never creates a shell or targets a hidden terminal");
            SaveVisual((FrameworkElement)window.Content, "blocks-content.png", (Brush)window.FindResource("Surface.Base"));
            window.Commands.TryExecute("tab.previous");
            Check(window.CurrentBlock == first.Id, "terminal and pure content tabs share navigation");
            Run(report, "close");
            Run(readOnly, "close");
            var forbidden = window.BlockRequest("open", new() { ["intent"] = "ui.show", ["content"] = new JsonObject { ["type"] = "xaml" } });
            Check(forbidden["error"] is not null && window.Blocks.Count == 1, "invalid UI is rejected without an orphaned block");
        }
        finally
        {
            foreach (var id in window.Blocks.Keys.Where(id => !initial.Contains(id)).ToList()) Run(id, "close");
            window.ActiveTab = first;
        }
        Log($"=== selftest (blocks) result: {(_failed > 0 ? "FAILED" : "ALL PASS")} ===");

        static T? Descendant<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent is T match) return match;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) if (Descendant<T>(VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
            return null;
        }
    }

    private static async Task ServeCheckout(TcpListener server, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var client = await server.AcceptTcpClientAsync(token);
                using var stream = client.GetStream();
                var buffer = new byte[4096];
                var count = await stream.ReadAsync(buffer, token);
                if (count == 0) continue;
                const string page = "<title>Checkout fixture</title><h1>Order summary</h1><input id='draft'><button>Checkout</button>";
                var status = Encoding.ASCII.GetString(buffer, 0, count).StartsWith("GET /missing") ? "404 Not Found" : "200 OK";
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html\r\nContent-Length: {page.Length}\r\nConnection: close\r\n\r\n{page}"), token);
            }
        }
        catch (OperationCanceledException) { }
    }
}
