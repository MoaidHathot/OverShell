using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunModesAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (modes) start ===");
        void Check(bool ok, string description) => Log($"  {(ok ? "PASS" : "FAIL")}  {description}");
        var sdk = window.Shell.Blocks!;
        var layout = window.WorkspaceLayout;
        var root = Path.Combine(AppPaths.StateRoot, "test-project");
        Directory.CreateDirectory(root);
        var git = Path.Combine(AppPaths.StateRoot, "review-worktree");
        Directory.CreateDirectory(git);
        async Task Git(params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = git, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            if (process.ExitCode != 0) throw new IOException(await process.StandardError.ReadToEndAsync());
        }
        await Git("init", "-q");
        await File.WriteAllTextAsync(Path.Combine(git, "checkout.lua"), "return 1\n");
        await Git("add", "checkout.lua");
        await Git("-c", "user.name=QA", "-c", "user.email=fixture@example.invalid", "-c", "commit.gpgSign=false", "commit", "-q", "-m", "Local fixture");
        await File.WriteAllTextAsync(Path.Combine(git, "checkout.lua"), "return 2\n");
        var report = Path.Combine(root, "tests.xml");
        File.WriteAllText(report, "<testsuite><testcase name='Updates total'/><testcase name='Delivery'><failure message='stale price'/></testcase></testsuite>");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancel = new CancellationTokenSource();
        var server = ServeCheckout(listener, cancel.Token);
        var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/checkout";
        var endpoint = EndpointInfo.Current(window.Endpoint!.BaseUrl, window.Endpoint.Token);
        JsonObject Call(string op, object body)
        {
            var value = sdk.Execute(op, JsonNode.Parse(Jsonc.Serialize(body))!.AsObject());
            if (value["error"] != null) throw new InvalidOperationException(value.ToString());
            return value;
        }
        void Action(string id, string action) => Call("manage", new { block = id, action });
        try
        {
            await window.ModeLoad;
            Check(window.ModeProblem is null && window.Commands.Find("mode.review") != null, "bundled Lua registers through the live command registry");
            window.Commands.TryExecute("app.manage");
            var manager = Application.Current.Windows.OfType<Chrome.AppManager>().Single();
            manager.UpdateLayout();
            Check(manager.Items.Items.Count > 10, "apps and modes share the live searchable manager");
            manager.Search.Text = "mode.review";
            Check(manager.Items.Items.Count == 1 && manager.Items.SelectedItem is Chrome.AppManager.Entry { Id: "mode.review" }, "search finds exactly the registered mode");
            manager.Search.Clear();
            manager.Items.SelectedIndex = 1;
            manager.UpdateLayout();
            SaveVisual((FrameworkElement)manager.Content, "mode-manager.png", (Brush)window.FindResource("Surface.Base"));
            manager.ConfigureButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await TransferUntilAsync(() => Application.Current.Windows.OfType<Chrome.ModeInputs>().Any(w => w.IsVisible)), "Run with… opens a contract-driven form");
            if (Application.Current.Windows.OfType<Chrome.ModeInputs>().FirstOrDefault() is { } form)
            {
                form.UpdateLayout();
                Check(FindAll<TextBox>(form).Count() == 5 && FindAll<Button>(form).Count(b => b.ToolTip?.ToString()?.StartsWith("Choose ") == true) == 3,
                    "the generated form exposes typed paths for the test report and two images");
                SaveVisual((FrameworkElement)form.Content, "mode-inputs.png", (Brush)window.FindResource("Surface.Base"));
                form.Close();
            }
            Check(window.Blocks.Count == 1, "cancelling mode parameters launches no blocks");
            var request = new JsonObject { ["source"] = first.Id, ["id"] = "review", ["cwd"] = git, ["input"] = new JsonObject
                { ["url"] = url, ["plan"] = "Check **discounts** and delivery.", ["tests"] = report } };
            var watch = Stopwatch.StartNew();
            var client = McpServer.OverHttp(() => endpoint, "fixture");
            async Task<JsonNode> Invoke(McpServer caller, string name, JsonObject arguments) => (await caller.HandleAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "overshell_" + name, ["arguments"] = arguments.DeepClone() }
            }, cancel.Token))!["result"]!;
            var reply = await Invoke(client, "mode", request);
            var response = JsonNode.Parse(reply["content"]![0]!["text"]!.ToString())!.AsObject();
            if (response["error"] != null) throw new InvalidOperationException(response.ToString());
            Check(response["blocks"]?.AsArray().Count == 4 && window.Blocks.Count == 5, $"real HTTP invocation published four companion blocks in {watch.ElapsedMilliseconds}ms including first host allocation");
            var initial = window.Blocks.Keys.ToHashSet();
            var again = await sdk.ExecuteAsync("mode", request);
            Check(again["error"] == null && initial.SetEquals(window.Blocks.Keys), "review is idempotent per conversation");
            var web = window.Blocks.Values.Single(b => b.Host == "browser");
            var browser = (BrowserBlock)web.Content!;
            Check(await TransferUntilAsync(() => browser.Core?.DocumentTitle == "Checkout fixture"), "WebView2 shows the local application from the Lua mode");
            Check(window.CurrentBlock == first.Id && first.View.IsVisible, "publishing leaves the terminal selected");
            await browser.SetViewport(new() { ["width"] = 390, ["height"] = 844 });
            var width = await browser.Core!.ExecuteScriptAsync("innerWidth");
            Check(width == "390", $"responsive emulation changes the real page viewport to 390 (observed {width})");
            var invalid = await BlockClient.Send(endpoint, "manage", new() { ["block"] = web.Id, ["action"] = "viewport", ["width"] = 5, ["height"] = 844 });
            Check(invalid["error"] != null && await browser.Core!.ExecuteScriptAsync("window.innerWidth") == "390", "an invalid viewport is rejected by the API without changing the page");
            await browser.SetViewport(new());
            await browser.Core.ExecuteScriptAsync("document.getElementById('draft').value = 'keep me'; console.error('fixture only'); document.body.style.height='1750px'");
            Check(await TransferUntilAsync(() => browser.ErrorCount > 0), "the browser reports a console error without forwarding page text");
            await browser.Core.ExecuteScriptAsync("document.querySelector('button').onclick=()=>document.title='Clicked';fetch('/missing?hidden=yes')");
            await TransferUntilAsync(() => browser.ErrorCount >= 2);
            Task<JsonNode> Browser(string action, string? selector = null, string? text = null) => Invoke(client, "browser",
                new() { ["block"] = web.Id, ["action"] = action, ["selector"] = selector, ["text"] = text });
            var reportText = (await Browser("diagnostics")).ToJsonString();
            Log("  fixture browser diagnostics: " + reportText);
            Check(reportText.Contains("fixture only") && reportText.Contains("404") && !reportText.Contains("hidden=yes") && !reportText.Contains("keep me"), "diagnostics include errors and omit URL query and form data");
            var capture = await Browser("screenshot");
            Check(capture["content"]?[0]?["mimeType"]?.ToString() == "image/png" && capture["content"]?[0]?["data"]?.ToString().StartsWith("iVBOR") == true, "private preview supplies an MCP image");
            Check((await Invoke(McpServer.OverHttp(() => endpoint, "other"), "browser", new() { ["block"] = web.Id, ["action"] = "screenshot" }))["isError"] != null,
                "another MCP session cannot read the preview");
            Check((await Browser("type", "#draft", "'quoted' ☕"))["isError"] == null && JsonSerializer.Deserialize<string>(await browser.Core.ExecuteScriptAsync("document.querySelector('#draft').value")) == "'quoted' ☕", "text is delivered as data");
            Check((await Browser("click", "button"))["isError"] == null && await TransferUntilAsync(() => browser.Core.DocumentTitle == "Clicked"), "click activates the selected control");
            await Browser("type", "#draft", "keep me");
            browser.ReleaseController();
            Check((await Browser("click", "button"))["isError"] != null, "revoking access stops new actions");
            var png = BitmapFrame.Create(new MemoryStream(await browser.CaptureFullPage()), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Check(png.PixelHeight >= 1750, $"full-page capture includes content below the fold ({png.PixelHeight}px)");
            var terminalParent = first.View.Parent;
            Action(web.Id, "focus");
            Check(ReferenceEquals(terminalParent, first.View.Parent), "switching visible pane focus does not reparent the terminal");
            Action(web.Id, "return");
            var changes = window.Blocks.Values.Single(b => b.Host == "diff");
            Action(changes.Id, "focus");
            Check(await TransferUntilAsync(() => FindAll<RichTextBox>(changes.View).Any(b => new TextRange(b.Document.ContentStart, b.Document.ContentEnd).Text.Contains("+return 2"))),
                "Review renders the actual unstaged change from the requested worktree");
            Action(web.Id, "suspend");
            Check(await TransferUntilAsync(() => browser.Suspended && browser.Core.IsSuspended), "a background browser suspends through WebView2");
            Action(web.Id, "focus");
            Check(!browser.Suspended && !browser.Core.IsSuspended && await browser.Core.ExecuteScriptAsync("document.getElementById('draft').value") == "\"keep me\"",
                "resume keeps browser form state");
            var results = window.Blocks.Values.Single(b => b.Host == "tests");
            Action(results.Id, "focus");
            Check(await TransferUntilAsync(() => FindAll<DataGrid>(results.View).Any(g => g.Items.Count == 2)), "JUnit results rendered in the Tests companion");
            var review = window.Blocks.Values.Single(b => b.Host == "ui");
            Action(review.Id, "focus"); window.UpdateLayout();
            var draft = "Keep discount codes visible on mobile.";
            var editor = FindAll<TextBox>(review.View).Single();
            editor.Text = draft;
            editor.Focus();
            editor.Select(5, 8);
            request["input"]!["plan"] = "Check **discounts** and delivery.\n\n- Verify the order total\n- Try a narrow viewport";
            var refreshed = await BlockClient.Send(endpoint, "mode", request);
            window.UpdateLayout();
            Check(refreshed["error"] == null && FindAll<TextBox>(review.View).Single().Text == draft && window.CurrentBlock == review.Id,
                "a real refresh preserves the in-progress review and selected pane");
            Check(FindAll<TextBox>(review.View).Single() is { IsKeyboardFocused: true, SelectedText: "discount" },
                "a changed review plan preserves text focus and the exact selection inside the draft");
            Check(window.Commands.TryExecute("modes.toggle") && window.CurrentBlock == first.Id &&
                window.Blocks.Values.Where(b => b.Id != first.Id).All(b => layout.Page(b.Id).Hidden), "the generic toggle puts the whole mode away from a linked pane");
            var restoreMode = await BlockClient.Send(endpoint, "mode", new() { ["id"] = "review", ["action"] = "show", ["source"] = first.Id });
            Check(restoreMode["hidden"]?.GetValue<bool>() == false && initial.SetEquals(window.Blocks.Keys) && layout.Page(first.Id).Root.Visible().Count() == 2,
                "HTTP restores all panes as one stack with their original addresses");
            Action(review.Id, "focus");
            window.UpdateLayout();
            Check(FindAll<TextBox>(review.View).Single().Text == draft, "the mode retains unsent text while hidden");
            SaveVisual((FrameworkElement)window.Content, "mode-review.png", (Brush)window.FindResource("Surface.Base"));
            var button = FindAll<Button>(review.View).Single(b => b.Content?.ToString() == "Request changes");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Window? Dialog() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title.StartsWith("Feedback ·", StringComparison.Ordinal));
            Check(await TransferUntilAsync(() => Dialog() != null), "Lua submit handler routes an editable, user-confirmed feedback request");
            Check(review.Result == null && Dialog() != null && FindAll<TextBox>(Dialog()!).Single().Text.Contains(draft),
                "a private mode submit populates the editor but does not publish a draft result");
            if (Dialog() is { } feedback)
            {
                FindAll<Button>(feedback).Single(b => Equals(b.Content, "Prepare prompt")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(window.PromptBarView.Text.Contains(draft) && window.CurrentBlock == first.Id, "confirmed decision prepares an editable prompt on the originating shell");
                window.PromptBarView.Text = "";
                if (window.PromptBarView.IsVisible) window.Commands.TryExecute("prompt.toggle");
                Action(review.Id, "focus");
                window.UpdateLayout();
                FindAll<Button>(review.View).Single(b => Equals(b.Content, "History")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(await TransferUntilAsync(() => Application.Current.Windows.OfType<Chrome.PaletteWindow>().Any(w => w.IsVisible &&
                    FindAll<TextBlock>(w).Any(t => t.Text.Contains(draft)))), "history button shows this conversation's confirmed note");
                Application.Current.Windows.OfType<Chrome.PaletteWindow>().FirstOrDefault(w => w.IsVisible)?.Close();
            }
            Action(web.Id, "focus");
            window.UpdateLayout();
            var beforePng = Path.Combine(git, "before.png");
            var afterPng = Path.Combine(git, "after.png");
            await File.WriteAllBytesAsync(beforePng, await browser.CaptureFullPage());
            await browser.Core.ExecuteScriptAsync("document.body.style.backgroundColor='#eef'; document.querySelector('h1').textContent='Updated order'");
            await File.WriteAllBytesAsync(afterPng, await browser.CaptureFullPage());
            request["input"]!["before"] = beforePng;
            request["input"]!["after"] = afterPng;
            var comparison = await sdk.ExecuteAsync("mode", request);
            Check(comparison["blocks"]?.AsArray().Count == 5 && initial.IsSubsetOf(window.Blocks.Keys), "Review adds one comparison without duplicating the live previews");
            var visual = window.Blocks.Values.Single(b => b.Host == "compare");
            Action(visual.Id, "focus");
            var compared = await TransferUntilAsync(() => FindAll<TextBlock>(visual.View).Any(t => t.Text.Contains("changed pixels") && !t.Text.StartsWith("0 changed")));
            Check(compared, $"comparison identifies changed pixels in two real browser captures ({string.Join(" · ", FindAll<TextBlock>(visual.View).Select(t => t.Text))})");
            FindAll<Button>(visual.View).Single(b => Equals(b.Content, "Slider")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var slider = FindAll<Slider>(visual.View).Single();
            slider.Value = .72;
            Check(slider.IsVisible && FindAll<Image>(visual.View).Any(i => i.Clip is RectangleGeometry { Rect.Width: > 0 }), "comparison slider clips the baseline");
            Action(visual.Id, "close");
            var moved = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "other-worktree")).FullName;
            await Git("-C", moved, "init", "-q");
            await File.WriteAllTextAsync(Path.Combine(moved, "other.lua"), "return 1\n");
            await Git("-C", moved, "add", "other.lua");
            await Git("-C", moved, "-c", "user.name=QA", "-c", "user.email=fixture@example.invalid", "-c", "commit.gpgSign=false", "commit", "-q", "-m", "Other fixture");
            await File.WriteAllTextAsync(Path.Combine(moved, "other.lua"), "return 9\n");
            Directory.CreateDirectory(Path.Combine(moved, "TestResults"));
            File.WriteAllText(Path.Combine(moved, "TestResults", "next.xml"), "<testsuite><testcase name='Other'/></testsuite>");
            await BlockClient.Send(endpoint, "mode", new() { ["id"] = "review", ["source"] = first.Id, ["cwd"] = moved });
            Action(changes.Id, "focus");
            Check(changes.Directory == moved && await TransferUntilAsync(() => FindAll<RichTextBox>(changes.View).Any(b => new TextRange(b.Document.ContentStart, b.Document.ContentEnd).Text.Contains("+return 9"))),
                "the same changes pane reads the new worktree after changing directories");
            Action(results.Id, "focus");
            Check(results.Directory == moved && await TransferUntilAsync(() => FindAll<DataGrid>(results.View).Any(g => g.Items.Count == 1)),
                "a reused test inspector discovers TestResults in the new directory rather than showing a stale report");
            foreach (var b in window.Blocks.Keys.Where(id => id != first.Id).ToList()) Action(b, "close");

            // A deterministic, real ConPTY consumer. It reads one line as data and
            // exits, never evaluates the text or contacts a model service.
            var receipt = Path.Combine(git, "received.txt");
            var script = Path.Combine(git, "collect.ps1");
            File.WriteAllText(script, "param([string]$File)\nWrite-Host 'Waiting for review'\n[IO.File]::WriteAllText($File,[Console]::ReadLine())\n");
            var agent = window.OpenTabFor(new TabRequest(Profile: first.Profile.Id, Label: "Fixture agent", WorkingDirectory: git,
                Process: new("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, receipt]),
                Scratch: true, OnExit: Core.Tabs.TabExitBehavior.Keep))!;
            Check(await TransferUntilAsync(() => { agent.RequestScreen(); return agent.ScreenRows.Any(row => row.Contains("Waiting for review")); }), "the fixture agent is reading its real pseudoconsole");
            void Session(int sequence, string? session) => agent.ApplyReport(new IntegrationReport(agent.Id, "selftest", sequence,
                AgentState.Idle, "selftest", "Ready", "Review delivery", session, null, Release: false, SessionKnown: true));
            Session(1, "ship");
            var forAgent = new JsonObject { ["id"] = "review", ["source"] = agent.Id };
            var published = await BlockClient.Send(endpoint, "mode", forAgent);
            var decision = published["blocks"]!.AsArray().Select(i => window.Blocks[i!.ToString()]).Single(b => b.Host == "ui");
            async Task<Window> Decide()
            {
                Action(decision.Id, "focus");
                window.UpdateLayout();
                FindAll<TextBox>(decision.View).Single().Text = "Ship the new checkout";
                FindAll<Button>(decision.View).Single(b => Equals(b.Content, "Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!await TransferUntilAsync(() => Dialog() != null)) throw new IOException("No feedback dialog");
                return Dialog()!;
            }
            var stale = await Decide();
            Session(2, "other");
            FindAll<Button>(stale).Single(b => Equals(b.Content, "Send feedback")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(stale.IsVisible && FindAll<TextBlock>(stale).Any(t => t.Text.Contains("conversation changed")) && !File.Exists(receipt),
                "a session switch refuses a stale feedback confirmation");
            stale.Close();
            Check(await TransferUntilAsync(() => layout.Page(decision.Id).Hidden), "all first-conversation Review panes park after switching conversations");
            var other = await sdk.ExecuteAsync("mode", forAgent);
            Check(other["blocks"]!.AsArray().All(i => layout.Links[i!.ToString()].Session == "other"), "a second review on the same terminal cannot inherit the first conversation's notes");
            Session(3, null);
            Check(await TransferUntilAsync(() => layout.Page(agent.Id).Root.Stack?.Length == 1), "returning to an agent home screen parks the previous conversation");
            Session(4, "ship");
            Check(await TransferUntilAsync(() => layout.Page(decision.Id) == layout.Page(agent.Id)), "switching back restores exactly the first Review stack");
            var confirmed = await Decide();
            Action(first.Id, "focus");
            FindAll<Button>(confirmed).Single(b => Equals(b.Content, "Send feedback")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await TransferUntilAsync(() => File.Exists(receipt) && File.ReadAllText(receipt) == "Accepted: Ship the new checkout"),
                "explicit confirmation delivers the Lua decision to the correct real process even after a focus change");
            foreach (var id in window.Blocks.Keys.Where(id => id != first.Id && id != agent.Id).ToArray()) Action(id, "close");
            Action(agent.Id, "close");
            var firstPid = first.Session.ProcessId;
            var second = Call("open", new { app = "terminal", presentation = new { mode = "split" } })["id"]!.ToString();
            Check(await TransferUntilAsync(() => window.Blocks[second].Terminal!.AcceptsInput), "split shell accepts input");
            var secondPid = window.Blocks[second].Terminal!.Session.ProcessId;
            window.Commands.TryExecute("block.focus.left");
            Check(window.CurrentBlock == first.Id, "directional navigation follows geometry");
            Call("manage", new { block = second, action = "stack", to = first.Id });
            Check(layout.Page(second).Root.Stack?.Length == 2, "ordinary shells can be stacked");
            window.Commands.TryExecute("layout.undo");
            Check(layout.Page(first.Id).Root.Visible().Count() == 2, "undo restores the split");
            window.Commands.TryExecute("layout.redo");
            Check(layout.Page(second).Root.Stack?.Length == 2 && first.Session.ProcessId == firstPid && window.Blocks[second].Terminal!.Session.ProcessId == secondPid,
                "redo restores the stack with the same PIDs");
            Action(second, "close");
            var pending = sdk.ExecuteAsync("pick", new() { ["intent"] = "files.pick", ["cwd"] = root, ["timeoutSeconds"] = 5 });
            var picker = window.Blocks.Values.Single(b => b.Host == "files");
            window.UpdateLayout();
            var list = FindAll<ListBox>(picker.View).First();
            Check(await TransferUntilAsync(() => list.Items.Count == 1), "file picker receives the correct directory");
            list.SelectedIndex = 0;
            FindAll<Button>(picker.View).Single(b => b.Content?.ToString() == "Choose selected files").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var result = await pending;
            Check(result["path"]?.ToString() == report && result["requestId"] != null && !window.Blocks.ContainsKey(picker.Id), "pick returns the real selection and releases its UI");
            var wait = sdk.ExecuteAsync("pick", new() { ["cwd"] = root });
            Action(window.Blocks.Values.Single(b => b.Host == "files").Id, "hide");
            Check((await wait)["cancelled"]?.GetValue<bool>() == true, "picker dismissal resolves the correct pending request");
            var timedOut = await BlockClient.Send(endpoint, "pick", new() { ["source"] = first.Id, ["cwd"] = root, ["timeoutSeconds"] = 1 });
            Check(timedOut["cancelled"]?.GetValue<bool>() == true && window.Blocks.Count == 1, "real HTTP picker timeout releases the surface");
            var abandoned = Call("open", new { app = "terminal" })["id"]!.ToString();
            var waitingForUser = sdk.ExecuteAsync("pick", new() { ["cwd"] = root, ["source"] = abandoned, ["timeoutSeconds"] = 5 });
            Action(abandoned, "close");
            Check((await waitingForUser.WaitAsync(TimeSpan.FromSeconds(2)))["cancelled"]?.GetValue<bool>() == true && window.Blocks.Count == 1,
                "closing the requesting source also cancels the picker promptly");
            using (var quit = new CancellationTokenSource())
            {
                var waiting = sdk.ExecuteAsync("pick", new() { ["cwd"] = root }, cancellation: quit.Token);
                quit.Cancel();
                Check((await waiting)["cancelled"]?.GetValue<bool>() == true && window.Blocks.Count == 1, "client cancellation retires the picker without stale views");
            }
            Check((await BlockClient.Send(endpoint, "open", new() { ["app"] = "builtin.files", ["input"] = new JsonObject { ["chooser"] = report } }))["error"] != null,
                "picker paths are reserved to the host");
            Directory.CreateDirectory(AppPaths.ModesDir);
            var file = Path.Combine(AppPaths.ModesDir, "custom.lua");
            var json = Path.Combine(AppPaths.ModesDir, "notes.jsonc");
            File.WriteAllText(json, """{"id":"notes","name":"Notes","open":[{"intent":"ui.show","title":"{input.name}","content":{"type":"text","text":"{context.cwd}"}}]}""");
            File.WriteAllText(file, """
                local o = overshell
                o.mode.register{id='desk',run=function(c) o.ui{title='Studio',content={type='text',text=c.title}} end}
                o.mode.register{id='broken',run=function(c)
                  o.open{app='terminal',presentation={mode='split'}}
                  o.open{app='no-such-app'}
                end}
                o.mode.register{id='rollback',run=function(c)
                  o.open{app='terminal',presentation={mode='split'}}
                  o.manage{action='bad-action'}
                end}
                o.mode.register{id='manual',allowControl=false,run=function(c) o.app.open('browser') end}
                o.app.register{id='personal-shell',host='terminal',allowControl=false}
                o.mode.register{id='choice',run=function(c) o.pick{intent='files.pick',key='task-document'} end}
                o.on('pick.result',function(e)
                  if e.data.key=='task-document' and e.data.path then o.companion.open{key='chosen',intent='files.preview',input={path=e.data.path}} end
                end)
                o.on('opened',function(e)
                  if e.title == 'Bounce' then o.ui{title='Bounce',content={type='text',text=e.id}} end
                end)
                """);
            Check(await TransferUntilAsync(() => window.Commands.Find("mode.desk") != null), "dotfile mode discovered without restarting");
            var local = Call("open", new { app = "personal-shell", activate = false })["id"]!.ToString();
            var controller = new ShellControl(window.Shell);
            Check(await controller.DescribeAsync(local) == null && !(await controller.ListAsync()).Any(t => t?["id"]?.ToString() == local) &&
                (await controller.CloseAsync(local)).Status != ControlStatus.Ok && window.Blocks.ContainsKey(local), "a Lua app's control opt-out carries through legacy terminal endpoints");
            await TransferUntilAsync(() => window.Blocks[local].Terminal!.IsRunning);
            Action(local, "close");
            var reopened = window.ReopenClosedTab();
            Check(reopened != null && await controller.DescribeAsync(reopened.Id) == null,
                "reopening a local-only terminal keeps it out of remote control");
            if (reopened != null) Action(reopened.Id, "close");
            var choice = sdk.ExecuteAsync("mode", new() { ["id"] = "choice", ["source"] = first.Id, ["cwd"] = root });
            Check(await TransferUntilAsync(() => window.Blocks.Values.Any(b => b.Picker)), "Lua can await a user picker through a keyed event");
            var active = window.Blocks.Values.Single(b => b.Picker);
            // Editors and sync providers can emit a second write notification
            // for identical content while a picker is awaiting a real answer.
            var loaded = window.ModeLoad;
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(1));
            Check(await TransferUntilAsync(() => loaded != window.ModeLoad), "a duplicate module write reaches the watcher while picking");
            await window.ModeLoad;
            window.UpdateLayout();
            var choices = FindAll<ListBox>(active.View).First();
            await TransferUntilAsync(() => choices.Items.Count > 0);
            choices.SelectedIndex = 0;
            FindAll<Button>(active.View).Single(b => Equals(b.Content, "Choose selected files")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await choice;
            Check(await TransferUntilAsync(() => layout.Links.Any(p => p.Value.Key == "chosen" && p.Value.Source == first.Id && window.Blocks[p.Key].Plan!.Input["path"]?.ToString() == report)),
                "the picker result triggers the second Lua callback with the original block ID and actual selection");
            Action(layout.Links.Single(p => p.Value.Key == "chosen").Key, "close");
            var hot = await BlockClient.Send(endpoint, "mode", new() { ["id"] = "notes", ["input"] = new JsonObject { ["name"] = "Warm reload" } });
            var card = hot["blocks"]![0]!.ToString();
            Check(window.Blocks[card].Title == "Warm reload" && window.CurrentBlock == first.Id, "hot-loaded JSONC mode accepts input over the HTTP transport");
            Action(card, "close");
            foreach (var failed in new[] { "broken", "rollback", "manual" })
            {
                var answer = await BlockClient.Send(endpoint, "mode", new() { ["id"] = failed });
                Check(answer["error"] != null && window.Blocks.Count == 1 && layout.Pages.Count == 1 && first.Session.ProcessId == firstPid,
                    $"{failed} mode refuses or rolls back without an orphaned block");
            }
            Call("open", new { intent = "ui.show", title = "Bounce", content = new { type = "text", text = "Root" } });
            Check(await TransferUntilAsync(() => window.Blocks.Count >= 3), "Lua receives the public opened event");
            await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var barrier = await sdk.ExecuteAsync("mode", new() { ["id"] = "notes", ["source"] = first.Id, ["input"] = new JsonObject { ["name"] = "Barrier" } });
            Check(barrier["error"] == null && window.Blocks.Values.Count(b => b.Title == "Bounce") == 2, "reentrant opened callbacks cannot recursively create a tree");
            foreach (var b in window.Blocks.Keys.Where(id => id != first.Id).ToArray()) Action(b, "close");
            File.Delete(json);
            File.WriteAllText(file, "this is not valid lua");
            Check(await TransferUntilAsync(() => window.ModeProblem is not null), "broken edit is diagnosed");
            window.Commands.TryExecute("mode.desk");
            Check(await TransferUntilAsync(() => window.Blocks.Values.Any(b => b.Title == "Studio")), "last good mode remains callable");
            File.Delete(file);
            Check(await TransferUntilAsync(() => window.Commands.Find("mode.desk") is null), "deleting a package removes its command");
        }
        finally
        {
            cancel.Cancel();
            await server;
            foreach (var id in window.Blocks.Keys.Where(id => id != first.Id).ToArray()) Action(id, "close");
        }
        Log($"=== selftest (modes) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
