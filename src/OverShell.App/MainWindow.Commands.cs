using System.Text.Json.Nodes;
using System.Windows;
using OverShell.App.Chrome;
using OverShell.App.Terminal;
using OverShell.App.Terminal.WindowsTerminal;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;

namespace OverShell.App;

public partial class MainWindow
{
    private InputReviewWindow? _reviewInput;

    private void JumpPrompt(int direction)
    {
        if (TargetTab is not { } tab || !NativeShellMarks.Jump(tab.TerminalHwnd, direction))
            ShowStatusMessage(direction < 0 ? "No earlier prompt in scrollback" : "No later prompt");
    }

    private void CopyCommand(bool output)
    {
        var last = TargetTab is { } tab ? NativeShellMarks.Last(tab.TerminalHwnd) : null;
        if (last == null) { ShowStatusMessage("No completed command in scrollback. Check shell integration."); return; }
        var value = output ? last.Output : last.Command;
        if (value.Length == 0) { ShowStatusMessage("Nothing to copy"); return; }
        QueueClipboard(async () =>
        {
            await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(value); return true; });
            ShowStatusMessage(output ? $"Output copied  ·  exit {last.ExitCode}" : "Command copied");
        });
    }

    private void PublishCommand(TerminalTab tab, ShellResult result)
    {
        if (_modes?.Listens("command.finished") != true) return;
        // The renderer consumes the chunk on the I/O thread. Never read the
        // buffer on that thread and never run a handler for a replayed mark.
        PostBlockEvent(() =>
        {
            if (!Tabs.Contains(tab) || tab.ShellCommands.Next != result.Id + 1) return;
            var last = NativeShellMarks.Last(tab.TerminalHwnd);
            QueueBlockEvent(tab.Id, "command.finished", new()
            {
                ["command"] = last?.ExitCode == result.ExitCode && last?.Command is { Length: <= 8192 } command ? command : null,
                ["exitCode"] = result.ExitCode, ["durationMs"] = (long)result.Duration.TotalMilliseconds
            });
        });
    }

    private async Task<ControlResult> ReviewInputAsync(ITab target, InputRequest request, CancellationToken stop)
    {
        if (target is not TerminalTab tab) return ControlResult.Refused("Unsupported terminal");
        var state = tab.ShellCommands;
        if (state.Pending) return ControlResult.Refused("Another input request is pending in this terminal");
        var run = request.WaitSeconds.HasValue;
        var session = tab.SessionId;
        var agent = tab.IsAgent;
        var revision = state.Revision;
        var endpoint = _endpoint?.Control;
        bool Available() => endpoint != null && endpoint == _endpoint?.Control && !_closingBlocks && !_superseded && _handoff == null &&
            tab.AcceptsInput && _tabsById.GetValueOrDefault(tab.Id) == tab && _blocks.TryGetValue(tab.Id, out var block) && Controllable(block) &&
            session == tab.SessionId && agent == tab.IsAgent;
        if (!Available()) return ControlResult.Refused("Terminal is unavailable or changing owners");
        if (run && (tab.IsAgent || tab.IsOneShot || tab.PendingInput || !state.Ready))
            return ControlResult.Refused("Choose a fresh integrated shell prompt with no pending input");
        if (request.Text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')) || request.Text.Length > 131072)
            return ControlResult.BadRequest("Send plain text up to 131072 characters");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(request.WaitSeconds ?? 60));
        var token = timeout.Token;
        var sent = false;
        var completion = new TaskCompletionSource<ShellResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Interrupted() => timeout.Cancel();
        void Finished(ShellResult result) => completion.TrySetResult(result);
        state.Pending = true;
        state.Interrupted += Interrupted;
        try
        {
            if (_settings.Endpoint.ConfirmInput && (request.Controller == Guid.Empty || state.Owner != request.Controller))
            {
                if (_reviewInput != null) return ControlResult.Refused("Review the pending input first");
                var note = run ? "Runs once and shares the command’s output with the caller."
                    : request.Enter ? "Pastes this text and presses Enter." : "Pastes this text without adding Enter.";
                if (!run && !tab.SupportsMultilineDraft && request.Text.IndexOfAny(['\r', '\n']) >= 0)
                    note += " Line breaks may run commands immediately.";
                _reviewInput = new(Window.GetWindow(tab.View) ?? this, tab, request.Text, note + " Typing in that terminal takes back control.");
                try
                {
                    if (!await _reviewInput.AskAsync(token)) return ControlResult.Refused("Input declined");
                }
                finally { _reviewInput = null; }
            }
            if (!Available() || revision != state.Revision || token.IsCancellationRequested || run && tab.PendingDelivery)
                return ControlResult.Refused("The terminal changed before submission");
            var expected = state.Next;
            if (run) state.Finished += Finished;
            sent = tab.WriteComposerInput(request.Text, request.Enter, fromController: true);
            if (!sent) return ControlResult.Refused("Input was refused");
            if (!run) return ControlResult.Ok;
            var result = await completion.Task.WaitAsync(token);
            // Drain any pending renderer work before reading, and verify both
            // identity and text. Never substitute a viewport or a previous run.
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if (token.IsCancellationRequested || !Available() || result.Id != expected || state.Next != expected + 1 ||
                NativeShellMarks.Last(tab.TerminalHwnd) is not { } rendered || rendered.ExitCode != result.ExitCode ||
                !string.Equals(rendered.Command.Trim(), request.Text.Trim(), StringComparison.Ordinal))
                return ControlResult.Refused("Command submitted; result could not be verified. Inspect the terminal before retrying.");
            return new(ControlStatus.Ok) { Data = new JsonObject { ["tab"] = tab.Id, ["exitCode"] = rendered.ExitCode,
                ["durationMs"] = (long)result.Duration.TotalMilliseconds, ["output"] = rendered.Output } };
        }
        catch (OperationCanceledException)
        {
            return ControlResult.Refused(sent ? "Stopped waiting. The command may still be running; do not resubmit." : "Input cancelled before submission");
        }
        finally
        {
            state.Finished -= Finished;
            state.Interrupted -= Interrupted;
            state.Pending = false;
        }
    }
}
