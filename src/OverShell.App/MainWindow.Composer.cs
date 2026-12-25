using System.IO;
using System.Windows;
using System.Windows.Input;
using OverShell.App.Chrome;
using OverShell.Core.Herd;
using OverShell.Core.Input;
using OverShell.Core.Integrations;

namespace OverShell.App;

public partial class MainWindow
{
    internal PromptOutbox MessageQueue { get; private set; } = null!;
    private MessageOutbox? _outboxWindow;
    private DeliveryMode? _configuredDelivery;
    private bool _hasDraft, _hasPendingInput;
    private bool HasComposerDraft => _configuredPrompts.Any(p => p.Key.HasDraft);

    private void InitializeComposer()
    {
        MessageQueue = new(id => _tabsById.TryGetValue(id, out var tab) ? DescribeRecipient(tab) : null, DispatchMessage);
        _configuredPrompts.Add(Prompt, new object());
        WireComposer(Prompt, null);
        ConfigureDelivery();
        MessageQueue.Changed += () =>
        {
            _liveDirty = true;
            var counts = MessageQueue.Items.Where(m => m.Pending).CountBy(m => m.Recipient.TabId).ToDictionary();
            foreach (var tab in Tabs) tab.DeliveryHint = counts.TryGetValue(tab.Id, out var n) ? $"{n} pending" : "";
            foreach (var pair in _configuredPrompts) pair.Key.SetPending(MessageQueue.PendingCount);
        };
        _commands.Register("prompt.outbox", "Message outbox…", "Prompt", OpenMessageOutbox,
            description: "Check delivery by recipient, edit queued prompts or cancel a pending message");
    }

    private void ConfigureDelivery()
    {
        MessageQueue.WaitLimit = TimeSpan.FromMinutes(Math.Clamp(_settings.Prompts.WaitMinutes, 1, 1440));
        if (_configuredDelivery == _settings.Prompts.Mode) return;
        _configuredDelivery = _settings.Prompts.Mode;
        foreach (var pair in _configuredPrompts) pair.Key.SelectedDelivery = _settings.Prompts.Mode;
    }

    private void WireComposer(PromptBar bar, TerminalTab? owner)
    {
        bar.SelectedDelivery = _settings.Prompts.Mode;
        bar.SetPending(MessageQueue.PendingCount);
        bar.PreviewRequested = (text, target) => ComposerRoute(text, target, owner);
        bar.TargetCount = target => ResolvePromptTargets(target, owner).Count(t => t.AcceptsInput);
        bar.DeliveryRequested = (draft, target, mode, expected) => SubmitComposer(draft, target, mode, owner, expected) > 0;
        bar.OutboxRequested = OpenMessageOutbox;
    }

    private void TickComposer(DateTimeOffset now)
    {
        if (_closingBlocks || _superseded || _handoff != null) return;
        if (MessageQueue.PendingCount != 0) MessageQueue.Pump(now);
        foreach (var pair in _configuredPrompts)
            if (pair.Key.IsVisible) pair.Key.RefreshPreview();
        var state = (HasComposerDraft, Tabs.Any(t => t.PendingInput));
        if ((_hasDraft, _hasPendingInput) != state)
        {
            (_hasDraft, _hasPendingInput) = state;
            _liveDirty = true;
        }
    }

    private static PromptRecipient DescribeRecipient(TerminalTab tab) => new(tab.Id, tab.DisplayLabel, tab.IsAgent,
        tab.State, tab.Harness, tab.SessionId, tab.PromptRevision, tab.PromptBridge, tab.IntegrationListening,
        tab.AcceptsInput, tab.OpenRequest != null, tab.Agent.StateSince);

    private ComposerPreview ComposerRoute(string text, PromptTarget target, TerminalTab? owner)
    {
        var route = PromptAddress.Parse(text, AddressableTabs(), (owner ?? TargetTab)?.Id);
        var tabs = route.Addressed ? route.Targets.Select(t => _tabsById[t.Id]) : ResolvePromptTargets(target, owner);
        var recipients = tabs.Where(t => t.AcceptsInput).Select(DescribeRecipient).ToArray();
        var error = route.Unmatched.Count > 0 ? $"No match: {string.Join(", ", route.Unmatched)}" :
            route.Addressed && route.Targets.Count != recipients.Length ? "An addressed tab cannot accept input" :
            recipients.Length == 0 ? "No available recipients" : null;
        return new(route.Addressed ? route.Body : text, PromptAddress.Describe(route), recipients, error);
    }

    private int SubmitComposer(PromptDraft draft, PromptTarget target, DeliveryMode mode, TerminalTab? owner, PromptRecipient[]? expected)
    {
        try
        {
            var preview = ComposerRoute(draft.Text, target, owner);
            if (preview.Error != null) throw new ArgumentException(preview.Error);
            // A clipboard read or attachment materialization may have taken time.
            // Recheck the exact audience instead of silently retargeting the draft.
            if (expected != null && (expected.Length != preview.Recipients.Length || expected.Where((t, i) => !t.SameConversation(preview.Recipients[i])).Any()))
                throw new ArgumentException("Recipients changed · review the preview and send again");
            var body = new PromptDraft(preview.Body, draft.Files);
            if (body.IsEmpty) throw new ArgumentException("Nothing to send after the address");
            if (MissingFile(body) is { } missing) throw new ArgumentException(missing);
            // Validate quoting for the whole audience up front. A queued item is
            // also validated at dispatch, as files may disappear while waiting.
            foreach (var recipient in preview.Recipients)
            {
                var tab = _tabsById[recipient.TabId];
                var payload = body.Compose(tab.FormatFiles);
                if (PayloadProblem(tab, mode, payload) is { } problem) throw new ArgumentException(problem);
            }
            var deliveries = MessageQueue.Submit(preview.Recipients, body, mode, DateTimeOffset.Now);
            var failed = deliveries.Count(d => d.State is DeliveryState.Failed or DeliveryState.Cancelled);
            var waiting = deliveries.Count(d => d.Pending);
            var accepted = deliveries.Count - failed;
            _trace.Write($"composer: mode={mode} recipients={deliveries.Count} pending={waiting} failed={failed}");
            if (accepted == 0) throw new ArgumentException(deliveries[0].Detail);
            var feedback = mode == DeliveryMode.Draft ? $"Drafted in {accepted} tab(s)" :
                waiting == 0 ? $"Sent to {accepted} tab(s)" : $"{accepted - waiting} sent · {waiting} pending";
            ShowStatusMessage(feedback + (failed == 0 ? "" : $" · {failed} failed · see Message outbox"));
            return accepted;
        }
        catch (ArgumentException ex)
        {
            if (expected != null) throw;
            ShowStatusMessage(ex.Message);
            return 0;
        }
    }

    private static string? MissingFile(PromptDraft draft) => draft.Files.FirstOrDefault(path => !File.Exists(path) && !Directory.Exists(path)) is { } missing
        ? $"Attachment is no longer available: {missing}" : null;

    private static string? PayloadProblem(TerminalTab tab, DeliveryMode mode, string payload)
    {
        if (tab.ProgramWaiting) return $"Respond in {tab.DisplayLabel} directly. Program status alone cannot receive replies.";
        if (payload.Length > 65500) return "Message too long · attach a file instead";
        if (mode == DeliveryMode.Draft && !tab.SupportsMultilineDraft && payload.IndexOfAny(['\r', '\n']) >= 0)
            return $"{tab.DisplayLabel} cannot safely paste a multiline draft · use one line";
        return null;
    }

    private string? DispatchMessage(PromptDelivery item, DeliveryAction action)
    {
        if (!HostConnected || _handoff != null || _superseded || _closingBlocks || !_tabsById.TryGetValue(item.Recipient.TabId, out var tab) ||
            !item.Recipient.SameConversation(DescribeRecipient(tab))) return "The original conversation is no longer available";
        try
        {
            var payload = "";
            if (action != DeliveryAction.Cancel)
            {
                if (MissingFile(item.Draft) is { } missing) return missing;
                payload = item.Draft.Compose(tab.FormatFiles);
                if (PayloadProblem(tab, item.Mode, payload) is { } problem) return problem;
            }
            if (action is DeliveryAction.Draft or DeliveryAction.Paste)
                return tab.WriteComposerInput(payload, action == DeliveryAction.Paste) ? null : "Terminal input was refused";
            var kind = action switch { DeliveryAction.Queue => "prompt.queue", DeliveryAction.Steer => "prompt.steer", _ => "prompt.cancel" };
            var binding = new PromptBinding(item.Recipient.SessionId!, item.Recipient.Bridge!);
            return tab.SendComposerCommand(kind, item.Id, payload, binding) ? null : "The agent bridge is unavailable";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException) { return ex.Message; }
    }

    private void OpenMessageOutbox()
    {
        if (_outboxWindow is { IsVisible: true } current) { current.Activate(); return; }
        var owner = CommandOwner();
        var focus = Keyboard.FocusedElement;
        var view = _outboxWindow = new MessageOutbox(owner, MessageQueue);
        TrackInputWindow(view, routeCommands: false);
        view.Closed += (_, _) =>
        {
            _outboxWindow = null;
            if (!owner.IsVisible || _closingBlocks) return;
            WindowChromeInterop.ActivateLocal(owner);
            RefocusOwner(owner, focus);
        };
        ChromeRendering.Show(view);
    }
}
