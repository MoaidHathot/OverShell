using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task CheckDirectoryLaunchAsync(MainWindow window, TerminalTab first)
    {
        var folder = Environment.GetEnvironmentVariable("OVERSHELL_TEST_DIRECTORY");
        if (folder == null || OnInputDesktop) throw new InvalidOperationException("Run the isolated Explorer fixture");
        var ready = await TransferUntilAsync(() => first.PromptReady && first.AnnouncesDirectory && first.WorkingDirectory == folder);
        if (!ready || window.Tabs.Count != 1 || first.ShellCommands.Next != 1)
            throw new InvalidOperationException("Expected one integrated terminal in the literal Explorer folder");
        Log("  PASS  first launch opens a single tab in the requested directory without typing");
        Log("=== selftest (openhere) result: ALL PASS ===");
    }

    private static async Task CheckTerminalCliAsync(MainWindow window, TerminalTab first, Action<bool, string> check)
    {
        static async Task<JsonObject> Cli(int expectedExit, params string[] args)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            foreach (var key in new[] { "OVERSHELL_TAB_ID", "OVERSHELL_BLOCK_ID", "OVERSHELL_ENDPOINT", "OVERSHELL_TOKEN", "OVERSHELL_SELFTEST" })
                start.Environment.Remove(key);
            start.Environment["OVERSHELL_STATE_DIR"] = AppPaths.StateRoot;
            using var process = Process.Start(start)!;
            var reading = process.StandardOutput.ReadToEndAsync();
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25)); }
            catch (TimeoutException) { if (!process.HasExited) process.Kill(); throw; }
            var text = await reading;
            if (process.ExitCode != expectedExit) throw new InvalidOperationException($"{args[0]} exited {process.ExitCode}: {text}");
            return string.IsNullOrWhiteSpace(text) ? new() : JsonNode.Parse(text)!.AsObject();
        }

        var pid = first.Session.ProcessId;
        var list = await Cli(0, "tabs");
        check(list["tabs"]!.AsArray().Any(t => t!["id"]!.ToString() == first.Id), "CLI tabs discovers this fixture");
        var cursor = (await Cli(0, "events"))["cursor"]!.ToString();
        var waiting = await Cli(0, "wait", first.Id, "--prompt", "--timeout", "2");
        check(waiting["promptReady"]!.GetValue<bool>(), "CLI waits for an integrated prompt");
        var run = Cli(3, "run", first.Id, "--timeout", "1", "--", "$once++; Start-Sleep 4; Write-Host ('receipt-' + $once); cmd /c exit 11");
        await DecideInputAsync(window, true);
        var pending = await run;
        check(pending["submitted"]?.GetValue<bool>() == true && pending["timedOut"]?.GetValue<bool>() == true, "CLI returns a pending receipt after approval");
        var outcome = await Cli(4, "wait", first.Id, "--run", pending["runId"]!.ToString(), "--timeout", "10");
        check(outcome["exitCode"]?.GetValue<int>() == 11 && outcome["output"]?.ToString() == "receipt-1", "a second CLI invocation retrieves this result without running twice");
        var input = Cli(0, "send", first.Id, "--", "Write-Host ('typed-' + 305)");
        await DecideInputAsync(window, true);
        check((await input)["ok"]?.GetValue<bool>() == true, "CLI send uses the input review");
        var screen = await Cli(0, "capture", first.Id);
        check(screen["text"]?.ToString().Contains("typed-305") == true, "CLI capture reads the real viewport");
        var again = await Cli(4, "wait", first.Id, "--run", pending["runId"]!.ToString(), "--timeout", "0");
        check(again["output"]?.ToString() == "receipt-1", "an intervening command cannot replace the retained result");
        var events = await Cli(0, "events", "--after", cursor);
        check(events["events"]!.AsArray().Any(e => e!["kind"]!.ToString() == "command.finished" && e["exitCode"]?.GetValue<int>() == 11) &&
            !events.ToJsonString().Contains("receipt-"), "event cursor sees completion metadata without output");

        window.Commands.TryExecute("terminal.activity");
        if (!await TransferUntilAsync(() => window.ActivityWindow?.Rows.Items.Count > 2)) throw new InvalidOperationException("No activity entries");
        var activity = window.ActivityWindow!;
        activity.Query.Text = "selftest";
        check(activity.Rows.Items.Count != 0 && activity.Detail.Text.Contains("Start-Sleep 3"), "activity identifies the MCP client and its submitted command");
        activity.Query.Clear();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)activity.Content), "client-activity.png", activity.Background);
        activity.Width = 410;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)activity.Content), "client-activity-narrow.png", activity.Background);
        activity.Close();

        var path = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "Open & review + %USERNAME%"));
        await Cli(0, "--open-directory", path.FullName, "--no-detach");
        check(await TransferUntilAsync(() => window.ActiveTab is { PromptReady: true } t && t.WorkingDirectory == path.FullName) && first.Session.ProcessId == pid,
            "Explorer opens a literal directory in the existing workspace without typing");
        if (window.ActiveTab is { } created && created != first && created.WorkingDirectory == path.FullName) window.CloseTab(created);
        window.ActiveTab = first;
    }
}
