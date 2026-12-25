using System.Data;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Integrations;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunProvidersAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (providers) start ===");
        void Check(bool ok, string description) => Log($"  {(ok ? "PASS" : "FAIL")}  {description}");
        var folder = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "studio")).FullName;
        var endpoint = EndpointInfo.Current(window.Endpoint!.BaseUrl, window.Endpoint.Token);
        string Write(string file, string data)
        {
            var path = Path.GetFullPath(file, folder);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, data);
            return path;
        }
        LiveBlock Open(string file, string? location = null)
        {
            var result = window.Shell.Blocks!.Execute("smart", new() { ["cwd"] = folder, ["source"] = first.Id, ["target"] = file + location });
            return window.Blocks[result["id"]?.ToString() ?? throw new IOException(result.ToString())];
        }
        void Close(LiveBlock b) => window.BlockRequest("manage", new() { ["block"] = b.Id, ["action"] = "close" });
        async Task<DataGrid?> Grid(LiveBlock b, int rows)
        {
            window.UpdateLayout();
            await TransferUntilAsync(() => FindAll<DataGrid>(b.View).Any(g => g.Items.Count >= rows));
            return FindAll<DataGrid>(b.View).FirstOrDefault();
        }
        static string Body(RichTextBox box) => new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancel = new CancellationTokenSource();
        var server = ServeCheckout(listener, cancel.Token);
        var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/checkout";
        try
        {
            var code = Open(Write("sample.cs", "// first\nreturn 12;\n"), ":2:8");
            Check(await TransferUntilAsync(() => FindAll<RichTextBox>(code.View).Any(b => b.Selection.Text == "1")), "a real file:line:column selects the requested character in the source viewer");
            Close(code);
            var md = Open(Write("notes.md", "# Plan\n\n**Fix** pricing\n\n| Cart | Ready |\n| ---- | ----- |\n| Total | Yes |\n\n```cs\nreturn 12;\n```"));
            Check(await TransferUntilAsync(() => FindAll<RichTextBox>(md.View).Any(b => b.Document.Blocks.OfType<Table>().Count() == 1 && Body(b).Contains("Fix pricing"))),
                "Markdown produces native text and a native table");
            File.WriteAllText(Path.Combine(folder, "notes.md"), "# Changed by editor\n");
            Check(await TransferUntilAsync(() => FindAll<RichTextBox>(md.View).Any(b => Body(b).Contains("Changed by editor"))), "file watcher refreshes the active document");
            Close(md);
            var json = Open(Write("sample.json", """{"Cart":1,"cart":2,"items":[true,null]}"""));
            Check(await TransferUntilAsync(() => FindAll<TreeView>(json.View).Any(v => v.Items.OfType<TreeViewItem>().FirstOrDefault()?.Items.Count == 3)), "case-distinct JSON keys are preserved");
            Close(json);
            var yaml = Open(Write("sample.yaml", "jobs:\n  build:\n    cmd: compile\n  verify:\n    cmd: test\n"));
            Check(await TransferUntilAsync(() => FindAll<TreeViewItem>(yaml.View).Any(v => v.ToolTip?.ToString() == "$.jobs" && v.Items.Count == 2)), "YAML parser keeps sibling nodes separate");
            Close(yaml);
            var book = Open(Write("demo.ipynb", """{"cells":[{"cell_type":"markdown","source":["# Totals"]},{"cell_type":"code","source":["amount = 1"]}]}"""));
            Check(await TransferUntilAsync(() => FindAll<RichTextBox>(book.View).Count() == 2), "notebook displays Markdown and code as separate read-only cells");
            Close(book);
            var csv = Open(Write("sample.csv", "Name,Value\n\"Blue, green\",2\nRed,1\n"));
            var table = await Grid(csv, 2);
            Check(table?.Items.Count == 2 && (string)((DataRowView)table.Items[0])[0] == "Blue, green", "CSV preserves quoted separators");
            csv.Content!.Invoke("find", new() { ["text"] = "Red" });
            Check(table?.Items.Count == 1, "inspector search narrows the actual data");
            Close(csv);
            var db = Path.Combine(folder, "data.sqlite");
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE cart (id INTEGER PRIMARY KEY, name TEXT); INSERT INTO cart(name) VALUES('Coffee'), ('Tea')";
                command.ExecuteNonQuery();
            }
            var database = Open(db);
            var schema = await Grid(database, 1);
            Check(schema?.Items.Count == 1 && (string)((DataRowView)schema.Items[0])[0] == "cart", "SQLite inspector reads the fixture schema");
            schema!.SelectedIndex = 0;
            FindAll<Button>(database.View).Single(b => Equals(b.Content, "View rows")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await TransferUntilAsync(() => schema.Items.Count == 2 && (string)((DataRowView)schema.Items[0])[1] == "Coffee") && schema.IsReadOnly,
                "SQLite selection opens actual read-only rows");
            window.UpdateLayout();
            SaveVisual(database.View, "sqlite.png", (Brush)window.FindResource("Surface.Base"));
            FindAll<Button>(database.View).Single(b => Equals(b.Content, "Tables")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await TransferUntilAsync(() => schema.Items.Count == 1 && (string)((DataRowView)schema.Items[0])[0] == "cart"), "Tables returns to the schema");
            Close(database);
            var trx = Open(Write("suite.trx", """<TestRun xmlns="urn:trx"><Results><UnitTestResult testName="pricing" outcome="Failed" duration="00:00:00.04"><Output><ErrorInfo>Mismatch</ErrorInfo></Output></UnitTestResult></Results></TestRun>"""));
            var results = await Grid(trx, 1);
            Check(results?.Items.Count == 1 && (string)((DataRowView)results.Items[0])[3] == "Mismatch", "TRX inspector handles namespaces and failure detail");
            Close(trx);
            var log = Open(Write("dev.log", "first entry"));
            var rows = await Grid(log, 1);
            File.AppendAllText(Path.Combine(folder, "dev.log"), "\nsecond entry");
            Check(await TransferUntilAsync(() => rows?.Items.Count == 2), "active log tails an appended entry");
            Close(log);
            var http = window.BlockRequest("open", new() { ["intent"] = "http.request", ["input"] = new JsonObject { ["url"] = url } });
            var request = window.Blocks[http["id"]!.ToString()];
            window.UpdateLayout();
            FindAll<Button>(request.View).Single(b => Equals(b.Content, "Send")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await TransferUntilAsync(() => FindAll<TextBox>(request.View).Any(t => t.IsReadOnly && t.Text.Contains("Checkout fixture"))), "explicit HTTP Send shows the local response");
            Close(request);
            var resources = window.Blocks[window.BlockRequest("open", new() { ["intent"] = "resources.view" })["id"]!.ToString()];
            var usage = await Grid(resources, 4);
            Check(usage?.Items.Cast<DataRowView>().Any(r => r["PID"].ToString() == first.Session.ProcessId.ToString()) == true, "resource monitor includes a real ConPTY process");
            Close(resources);
            var chart = Open(Write("flow.mmd", "flowchart LR\n  A[Order] --> B[Delivery] --> C[Done]"));
            var diagram = (WebDocument)chart.Content!;
            var ready = await TransferUntilAsync(() => diagram.Core?.DocumentTitle is "Diagram ready" or "Diagram error");
            var info = diagram.Core == null ? "No controller" : await diagram.Core.ExecuteScriptAsync("[document.title,typeof mermaid,document.body?.innerText?.slice(0,160)]");
            Log($"  Diagram: {string.Join(" | ", FindAll<TextBlock>(chart.View).Select(t => t.Text))} · {diagram.Core?.Source} · {info}");
            Check(ready && await diagram.Core!.ExecuteScriptAsync("document.querySelectorAll('main svg .node').length") == "3", $"embedded offline Mermaid creates the three SVG nodes ({info})");
            Close(chart);
            var inline = window.Blocks[window.BlockRequest("open", new() { ["app"] = "browser", ["activate"] = true,
                ["input"] = new JsonObject { ["html"] = "<title>Quick mockup</title><h1>Checkout</h1>" } }, controlled: true)["id"]!.ToString()];
            Check(await TransferUntilAsync(() => ((BrowserBlock)inline.Content!).Core?.DocumentTitle == "Quick mockup"), "controlled inline HTML loads through NavigateToString");
            var update = await BlockClient.Send(endpoint, "manage", new() { ["block"] = inline.Id, ["action"] = "html.update", ["html"] = "<title>Revised mockup</title>" });
            Check(update["error"] == null && await TransferUntilAsync(() => ((BrowserBlock)inline.Content!).Core?.DocumentTitle == "Revised mockup"), "a second HTML publication updates the existing private browser");
            Close(inline);
            var browser = Open(url);
            var web = (BrowserBlock)browser.Content!;
            Check(await TransferUntilAsync(() => web.Core?.DocumentTitle == "Checkout fixture"), "Smart Open routes a URL to the configured browser");
            var pdf = Path.Combine(folder, "sample.pdf");
            Check(await web.Core!.PrintToPdfAsync(pdf), "WebView2 printed the local checkout to a real PDF");
            Close(browser);
            var pdfDoc = Open(pdf);
            var viewer = (WebDocument)pdfDoc.Content!;
            Check(await TransferUntilAsync(() => viewer.Core?.Source == new Uri(pdf).AbsoluteUri && !viewer.Core.Settings.IsScriptEnabled), "the PDF host loads only the requested file with document scripting disabled");
            Close(pdfDoc);

            Write(".overshell/apps/explain.jsonc", """{"host":"ui","content":{"type":"text","text":"{context.project}"}}""");
            Write(".overshell/apps/locked.jsonc", """{"host":"ui","allowControl":false,"content":{"type":"text","text":"Local"}}""");
            using var failingHost = window.Shell.Blocks!.RegisterHost("fixture.error", _ => throw new InvalidOperationException("Fixture rejected content"));
            Write(".overshell/apps/reject.jsonc", """{"host":"fixture.error"}""");
            Write(".overshell/tasks.jsonc", """
                {"show":{"app":"explain"},"local":{"app":"locked","allowControl":false},
                 "broken":{"app":"explain","companion":{"app":"reject"}}}
                """);
            Write(".overshell/workspaces/browse.jsonc", """{"tabs":[{"app":"explain"},{"intent":"files.browse"}]}""");
            Write(".overshell/workspaces/broken.jsonc", """{"tabs":[{"app":"explain"},{"app":"reject"}]}""");
            var task = new JsonObject { ["id"] = "show", ["source"] = first.Id, ["cwd"] = folder };
            Check((await BlockClient.Send(endpoint, "task", task))["error"] != null && window.Blocks.Count == 1, "a project task cannot start before a local trust decision");
            var project = ProjectTools.Discover(folder)!;
            project.SetApproved(AppPaths.StateRoot, true);
            var added = await BlockClient.Send(endpoint, "task", task);
            Check(added["app"]?.ToString() == "explain" && window.CurrentBlock == first.Id, "approved project task resolves a project app without stealing focus");
            var local = await BlockClient.Send(endpoint, "task", new() { ["id"] = "local", ["cwd"] = folder });
            Check(local["error"] != null && window.Blocks.Count == 2, "per-task control opt-out is respected");
            var workspace = await BlockClient.Send(endpoint, "project", new() { ["id"] = "browse", ["cwd"] = folder });
            Check(workspace["blocks"]?.AsArray().Count == 2 && window.Blocks.Values.Count(b => b.AppId == "explain") == 2, "trusted local workspace resolves project and personal providers");
            foreach (var operation in new[] { "task", "project" })
            {
                var before = window.Blocks.Keys.ToHashSet();
                var failed = await BlockClient.Send(endpoint, operation, new() { ["id"] = "broken", ["cwd"] = folder, ["source"] = first.Id, ["activate"] = true });
                Check(failed["error"]?.ToString() == "Fixture rejected content" && before.SetEquals(window.Blocks.Keys) && window.CurrentBlock == first.Id,
                    $"a {operation} host failure retires only the partial launch and restores the original focus");
            }
            Write(".overshell/workspaces/browse.jsonc", """{"tabs":[{"app":"browser"}]}""");
            Check((await BlockClient.Send(endpoint, "task", task))["error"] != null, "the same endpoint refuses a modified project revision");
            project.SetApproved(AppPaths.StateRoot, false);
        }
        finally
        {
            cancel.Cancel();
            await server;
            foreach (var b in window.Blocks.Values.Where(b => b.Id != first.Id).ToArray()) Close(b);
        }
        Log($"=== selftest (providers) result: {(_failed > 0 ? "FAILED" : "ALL PASS")} ===");
    }
}
