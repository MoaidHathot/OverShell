using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Wpf;
using OverShell.App.Blocks;
using OverShell.App.Chrome;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    // Run the shipped sample client on the private desktop, including the real
    // stdio MCP server, WebView2 checkout, declarative form and both mode engines.
    private static async Task RunBrewdayAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")))
            throw new InvalidOperationException("Use tools/Capture-Brewday.ps1");
        Log($"=== selftest ({Mode}) start ===");
        window.WindowState = WindowState.Normal;
        window.Width = 1100;
        window.Height = 670;
        var pid = first.Session.ProcessId;
        var keep = Environment.GetEnvironmentVariable("OVERSHELL_BREWDAY_KEEP") == "1";
        var total = keep ? "$46.00" : "$42.00";
        IEnumerable<LiveBlock> Visible() => window.Blocks.Values.Where(b => b.View.IsVisible);
        async Task Wait(Func<bool> condition, string description)
        {
            if (!await TransferUntilAsync(condition))
            {
                Log("  " + string.Join(" | ", window.Blocks.Values.Select(b => b.Title + ":" + b.Host)));
                Log("  " + string.Concat(first.Surface.CapturePreview()?.Runs.Select(r => r.Text) ?? []));
                throw new InvalidOperationException(description);
            }
            Log("  PASS  " + description);
        }
        async Task Checkout(string value)
        {
            await Wait(() => Visible().Any(b => b.Content is BrowserBlock { Core.DocumentTitle: "Brewday · Checkout" }), "MCP opens the live checkout");
            var page = (BrowserBlock)Visible().Single(b => b.Content is BrowserBlock).Content!;
            var displayed = await page.Core!.ExecuteScriptAsync("document.querySelector('p:last-of-type b').innerText");
            if (displayed != $"\"{value}\"") throw new InvalidOperationException($"Unexpected checkout total: {displayed}");
            Log("  PASS  Browser total " + value);
        }
        if (Mode == "brewday-prompt")
        {
            // The cut is at Enter: --demo opens a separate workspace. The second
            // capture pass uses start.mjs's own prepare() and launches that window.
            first.UserLabel = "PowerShell";
            const string prompt = @"PS Dev:\Brewday>";
            string Screen() => string.Concat(first.Surface.CapturePreview()?.Runs.Select(r => r.Text) ?? []);
            await Wait(() => Screen().Contains(prompt), "PowerShell is ready in the sample directory");
            first.SendText("dir | Format-Table Name, Length\r");
            await Wait(() => Screen().Contains("Shipping.md") && Screen().TrimEnd().EndsWith(prompt, StringComparison.Ordinal), "sample file listing");
            first.SendText("Get-Content Shipping.md -Tail 3\r");
            await Wait(() => Screen().Contains("new total in the checkout") && Screen().TrimEnd().EndsWith(prompt, StringComparison.Ordinal),
                "the delivery criteria and a new prompt are visible");
            await Scene("00-prompt");
            const string command = "overshell --demo";
            for (var i = 0; i < command.Length; i++)
            {
                first.SendText(command[i].ToString());
                var typed = command[..(i + 1)];
                await Wait(() => Screen().TrimEnd().EndsWith(prompt + " " + typed.TrimEnd(), StringComparison.Ordinal), "echo: " + typed);
                if (Screen().Contains(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Temporary path visible in terminal");
                await Scene(i == command.Length - 1 ? "00-demo" : $"typing-{i + 1:00}", 50);
            }
            Log("=== selftest (brewday-prompt) result: ALL PASS ===");
            return;
        }
        first.UserLabel = "Brewday";
        await Checkout("$46.00");
        await Scene("01-checkout");
        first.SendText("\r");
        await Wait(() => Visible().Any(b => b.Title == "Shipping brief"), "JSONC policy beside the original shell");
        await Scene("02-policy");
        first.SendText("\r");
        var caption = keep ? "Keep the $50 threshold" : "Try the $40 threshold";
        Button? Choice() => Visible().Where(b => b.Host == "ui").SelectMany(b => FindAll<Button>(b.View)).FirstOrDefault(b => Equals(b.Content, caption));
        await Wait(() => Choice() != null && !first.View.IsVisible, "MCP publishes an independent decision tab");
        await Scene("03-choice");
        Choice()!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => window.Blocks.Values.Any(b => b.Host == "tests"), "the selected rule runs the Lua Review mode");
        await Checkout(total);
        await Scene("04-review");
        var results = window.Blocks.Values.Single(b => b.Host == "tests");
        window.BlockRequest("manage", new() { ["block"] = results.Id, ["action"] = "focus" });
        await Wait(() => FindAll<DataGrid>(results.View).Any(g => g.Items.Count == 3), "the actual JUnit report has three cases");
        await Scene("05-tests");
        window.BlockRequest("manage", new() { ["block"] = first.Id, ["action"] = "focus" });
        first.SendText("\r");
        await Wait(() => Visible().Any(b => b.Host == "ui" && FindAll<TextBlock>(b.View).Any(t => t.Text == total)), "Lua publishes the chosen total in a tab");
        await Scene("06-receipt");
        await Wait(() => first.IsRunning && first.Session.ProcessId == pid, "the original terminal process stays live");
        Log("=== selftest (brewday) result: ALL PASS ===");

        // RenderTargetBitmap cannot see child HWNDs. Composite the terminal's
        // actual styled viewport and WebView2's live capture at their WPF bounds.
        async Task Scene(string name, int settle = 420)
        {
            window.UpdateLayout();
            await Task.Delay(settle);
            var root = (FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)window.Content);
            var bitmap = RenderVisual(root, (Brush)window.FindResource("Surface.Base"))!;
            var layer = new DrawingVisual();
            using (var context = layer.RenderOpen())
            {
                void Paint(FrameworkElement element, ImageSource image)
                {
                    var bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
                    context.DrawImage(image, bounds);
                }
                if (first.Surface.View.IsVisible)
                {
                    var frame = first.Surface.CapturePreview() ?? throw new InvalidOperationException("No viewport for " + name);
                    Paint(first.Surface.View, PreviewDrawing.Build(frame, first.Profile.FontFace ?? "Consolas", 0.86 * frame.PixelHeight / frame.Rows, default));
                }
                foreach (var block in Visible().ToArray())
                    if (block.Content is BrowserBlock browser)
                        Paint(FindAll<WebView2>(block.View).Single(), await browser.CaptureAsync() ?? throw new InvalidOperationException("No browser capture for " + name));
            }
            bitmap.Render(layer);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(Path.GetTempPath(), name + ".png"));
            encoder.Save(output);
        }
    }
}
