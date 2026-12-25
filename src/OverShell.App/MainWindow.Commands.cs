using System.Text.Json.Nodes;
using System.Windows;
using OverShell.App.Chrome;
using OverShell.App.Terminal;
using OverShell.App.Terminal.WindowsTerminal;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    private InputReviewWindow? _reviewInput;
    internal CommandJournal RecentCommands { get; } = new();
    internal CommandBlocksWindow? CommandBlocks { get; private set; }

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
        RecordEvent(tab, "command.finished", result.ExitCode, (long)result.Duration.TotalMilliseconds);
        var publish = _modes?.Listens("command.finished") == true;
        if (!publish && !_settings.Terminal.CommandBlocks) return;
        // The renderer consumes the chunk on the I/O thread. Never read the
        // buffer on that thread and never run a handler for a replayed mark.
        PostBlockEvent(() =>
        {
            if (!Tabs.Contains(tab) || tab.ShellCommands.Next != result.Id + 1) return;
            var last = NativeShellMarks.Last(tab.TerminalHwnd);
            if (_settings.Terminal.CommandBlocks && last != null && last.ExitCode == result.ExitCode && tab.Lifetime.History)
            {
                RecentCommands.Add(tab.Id, tab.DisplayLabel, result.Directory ?? "", result.Started, result.Duration, last.ExitCode, last.Command, last.Output);
                CommandBlocks?.Refresh();
            }
            if (!publish) return;
            QueueBlockEvent(tab.Id, "command.finished", new()
            {
                ["command"] = last?.ExitCode == result.ExitCode && last?.Command is { Length: <= 8192 } command ? command : null,
                ["exitCode"] = result.ExitCode, ["durationMs"] = (long)result.Duration.TotalMilliseconds
            });
        });
    }

    private void ShowCommandBlocks(bool every)
    {
        if (CommandBlocks is { IsVisible: true } current) { current.Activate(); return; }
        if (!_settings.Terminal.CommandBlocks) { ShowStatusMessage("Turn on ‘Keep command blocks in memory’ to collect new results"); return; }
        if ((TargetTab ?? ActiveTab) is not { } tab) return;
        var owner = OwnerForTab(tab);
        var view = CommandBlocks = new CommandBlocksWindow(owner, RecentCommands, tab.Id, every);
        view.Closed += (_, _) =>
        {
            CommandBlocks = null;
            if (_closingBlocks || !owner.IsVisible) return;
            if (view.AskAbout != null) Dispatcher.BeginInvoke(() => AskFailure(view.AskAbout));
            else RefocusOwner(owner);
        };
        ChromeRendering.Show(view);
    }

    private void ClearCommandBlocks()
    {
        RecentCommands.Clear();
        CommandBlocks?.Refresh();
    }

    private async void AskFailure(CommandBlock? result)
    {
        if (result is not { Failed: true }) { ShowStatusMessage("No recent failure in this terminal"); return; }
        var choices = Tabs.Where(t => t.IsAgent && t.AcceptsInput && !t.ProgramWaiting && t.OpenRequest == null && t.Id != result.TabId)
            .Select(t => new PickItem(t.DisplayLabel, $"{t.HarnessName} · {t.Project} · {t.StateText}", "Draft", Tag: DescribeRecipient(t))).ToArray();
        if (choices.Length == 0) { ShowStatusMessage("Open an agent tab to ask about this failure"); return; }
        var choice = await _shell.Ui.PickAsync("?", "Choose an agent for this failure", choices);
        if (choice?.Tag is not Core.Input.PromptRecipient selected) return;
        if (!_tabsById.TryGetValue(selected.TabId, out var target) || !selected.SameConversation(DescribeRecipient(target)) ||
            !target.AcceptsInput || target.OpenRequest != null || target.ProgramWaiting || !RecentCommands.Items.Contains(result))
        { ShowStatusMessage("The command or conversation changed. Choose again."); return; }
        ShowBlock(target.Id, true);
        var owner = OwnerForTab(target);
        WindowChromeInterop.ActivateLocal(owner);
        var bar = FloatFor(target)?.Panel.PromptBar ?? (owner is TearOffWindow detached ? detached.PromptBar : Prompt);
        if (bar.HasDraft) { ShowStatusMessage("Keep or clear the existing draft before asking about a failure"); return; }
        bar.SelectedDelivery = _settings.Prompts.Mode;
        bar.Visibility = Visibility.Visible;
        bar.PrepareQuestion(selected, result.Question);
        _ = Dispatcher.BeginInvoke(bar.FocusInput, System.Windows.Threading.DispatcherPriority.Input);
        ShowStatusMessage("Review the command and output before sending");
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
        if (run && !tab.PromptReady)
            return ControlResult.Refused("Choose a fresh integrated shell prompt with no pending input");
        if (request.Text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')) || request.Text.Length > 131072)
            return ControlResult.BadRequest("Send plain text up to 131072 characters");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(request.WaitSeconds ?? 60));
        var token = timeout.Token;
        var sent = false;
        var interrupted = false;
        var completion = new TaskCompletionSource<ShellResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Interrupted()
        {
            interrupted = true;
            if (sent) completion.TrySetCanceled();
            else timeout.Cancel();
        }
        void Finished(ShellResult result) => completion.TrySetResult(result);
        void Release()
        {
            state.Finished -= Finished;
            state.Interrupted -= Interrupted;
            state.Pending = false;
        }
        // The operation, unlike an individual wait, lives through a request
        // timeout. Only actual marks for this dispatch can yield a result.
        async Task CollectAsync(CommandRuns.Run receipt, long expected)
        {
            ControlResult outcome;
            try
            {
                var result = await completion.Task.WaitAsync(TimeSpan.FromHours(24), stop);
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if (interrupted || stop.IsCancellationRequested || !Available() || result.Id != expected || state.Next != expected + 1 ||
                    NativeShellMarks.Last(tab.TerminalHwnd) is not { } rendered || rendered.ExitCode != result.ExitCode ||
                    !string.Equals(rendered.Command.Trim(), request.Text.Trim(), StringComparison.Ordinal))
                    outcome = ControlResult.Refused("Command submitted; result could not be verified. Inspect the terminal before retrying.");
                else outcome = new(ControlStatus.Ok) { Data = new JsonObject { ["tab"] = tab.Id, ["exitCode"] = rendered.ExitCode,
                    ["durationMs"] = (long)result.Duration.TotalMilliseconds, ["output"] = rendered.Output } };
            }
            catch (Exception e) when (e is OperationCanceledException or TimeoutException or InvalidOperationException)
            {
                outcome = ControlResult.Refused("Command tracking interrupted. Inspect the terminal; do not resubmit automatically.");
            }
            finally { Release(); }
            endpoint!.Runs.Complete(receipt, outcome);
        }
        CommandRuns.Run? tracked = null;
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
                _reviewInput.Kicker.Text = ClientActivity.SourceName(request.Client, request.Controller) + "  ·  INPUT REQUEST";
                try
                {
                    if (!await _reviewInput.AskAsync(token)) return ControlResult.Refused("Input declined");
                }
                finally { _reviewInput = null; }
            }
            if (!Available() || revision != state.Revision || token.IsCancellationRequested || run && tab.PendingDelivery)
                return ControlResult.Refused("The terminal changed before submission");
            var expected = state.Next;
            if (run)
            {
                tracked = endpoint!.Runs.Reserve(tab.Id, request.Controller);
                if (tracked == null) return ControlResult.Refused("Too many commands are still running. No input sent.");
                state.Finished += Finished;
            }
            sent = tab.WriteComposerInput(request.Text, request.Enter, fromController: true);
            if (!sent) return ControlResult.Refused("Input was refused");
            if (tracked != null) _ = CollectAsync(tracked, expected);
            RecordInput(tab, request);
            if (tracked == null) return ControlResult.Ok;
            return await endpoint!.Runs.WaitAsync(tab.Id, tracked.Id, request.Controller, Timeout.InfiniteTimeSpan, token);
        }
        catch (OperationCanceledException)
        {
            if (sent && tracked != null && !stop.IsCancellationRequested)
                return await endpoint!.Runs.WaitAsync(tab.Id, tracked.Id, request.Controller, TimeSpan.Zero, stop);
            return ControlResult.Refused(sent ? "Stopped waiting. The command may still be running; do not resubmit." : "Input cancelled before submission");
        }
        finally
        {
            if (!sent || tracked == null) Release();
            if (!sent && tracked != null) endpoint!.Runs.Complete(tracked, ControlResult.Refused("No input sent"));
        }
    }
}
