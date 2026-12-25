using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.App.Chrome;
using OverShell.App.Terminal.WindowsTerminal;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task DecideInputAsync(MainWindow window, bool approve)
    {
        // Only interact with an isolated test's own review window.
        if (OnInputDesktop || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")))
            throw new InvalidOperationException("Run this scenario on a private desktop");
        if (!await TransferUntilAsync(() => window.OwnedWindows.OfType<InputReviewWindow>().Any(d => d.IsLoaded)))
            throw new InvalidOperationException("Missing input review");
        var dialog = window.OwnedWindows.OfType<InputReviewWindow>().Single();
        if (!approve) SaveVisual((FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent((FrameworkElement)dialog.Content),
            dialog.Preview.Text.StartsWith("dotnet") ? "command-review.png" : dialog.ShowActivated ? "paste-review.png" : "takeover.png", dialog.Background);
        (approve ? dialog.Allow : dialog.Reject).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task CheckCommandsAsync(MainWindow window, TerminalTab first, Func<int, string, object, Task<JsonNode?>> tool, Action<bool, string> check)
    {
        static string? Text(JsonNode? value) => value?["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        static bool Error(JsonNode? value) => value?["result"]?["isError"]?.GetValue<bool>() == true;
        var request = tool(21, "run", new { tab = first.Id, command = "dotnet test --no-build" });
        await DecideInputAsync(window, false);
        check(Error(await request) && first.ShellCommands.Ready, "denying a command leaves the original shell ready");
        var result = await tool(22, "spawn", new { label = "Command fixture", activate = false });
        var id = JsonNode.Parse(Text(result)!)!["id"]!.ToString();
        var tab = window.Tabs.Single(t => t.Id == id);
        var ready = await tool(27, "wait", new { tab = id, untilPrompt = true, timeoutSeconds = 15 });
        check(!Error(ready) && JsonNode.Parse(Text(ready)!)?["promptReady"]?.GetValue<bool>() == true && tab.PromptReady,
            "MCP waits for a shell prompt independently of agent states");
        var run = await tool(23, "run", new { tab = id, command = "1..120 | ForEach-Object { 'item-' + $_ }; cmd /c exit 17", timeoutSeconds = 12 });
        if (Error(run)) throw new InvalidOperationException($"{Text(run)} / latest: {NativeShellMarks.Last(tab.TerminalHwnd)}");
        var body = JsonNode.Parse(Text(run)!)!;
        var rows = body["output"]!.ToString().ReplaceLineEndings("\n").Split('\n');
        check(body["exitCode"]!.GetValue<int>() == 17 && rows.SequenceEqual(Enumerable.Range(1, 120).Select(i => "item-" + i)),
            $"MCP returns exactly 120 rows across scrollback with nonzero status (got {rows.Length}, {rows.First()}–{rows.Last()})");
        check(NativeShellMarks.Jump(tab.TerminalHwnd, -1) && NativeShellMarks.Jump(tab.TerminalHwnd, 1), "prompt jumps in both directions");
        var quiet = await tool(24, "run", new { tab = id, command = "$x = 123", timeoutSeconds = 10 });
        check(!Error(quiet) && JsonNode.Parse(Text(quiet)!)!["output"]!.ToString() == "", "silent command has its own empty output");
        var longRun = await tool(91, "run", new { tab = id, command = "Start-Sleep 3; $x++; Write-Host $x; cmd /c exit 9", timeoutSeconds = 1 });
        if (Error(longRun)) throw new InvalidOperationException(Text(longRun));
        var pending = JsonNode.Parse(Text(longRun)!)!;
        var runId = pending["runId"]?.ToString();
        check(pending["timedOut"]?.GetValue<bool>() == true && pending["submitted"]?.GetValue<bool>() == true && tab.ShellCommands.Pending && runId != null,
            "a timed-out request returns a receipt and keeps tracking the original job");
        var collected = await tool(92, "wait", new { tab = id, runId, timeoutSeconds = 12 });
        if (Error(collected)) throw new InvalidOperationException(Text(collected));
        var answer = JsonNode.Parse(Text(collected)!)!;
        check(answer["output"]?.ToString() == "124" && answer["exitCode"]?.GetValue<int>() == 9 && answer["completed"]?.GetValue<bool>() == true && !tab.ShellCommands.Pending,
            "wait collects the exact rendered result once without resubmitting");
        var repeat = await tool(93, "wait", new { tab = id, runId, timeoutSeconds = 0 });
        check(Text(repeat) == Text(collected), "repeated result reads are stable");
        window.RouteHintKeyForDiagnostics(tab.TerminalHwnd, Key.A);
        var send = tool(25, "send", new { tab = id, text = "echo taken" });
        await DecideInputAsync(window, false);
        check(tab.ShellCommands.Owner == Guid.Empty && Error(await send), "local key takes back input even from the original controller");
        window.ActiveTab = tab;
        window.Activate();
        check(await TransferUntilAsync(() => tab.IsFocused && !tab.NeedsAttention), "the caller's failed command is reviewed");
        check(!Error(await tool(26, "close", new { tab = id })), "control closes the reviewed fixture");
        window.ActiveTab = first;
        await CheckTerminalCliAsync(window, first, check);
    }
}
