using OverShell.Core.Agents;

namespace OverShell.Core.Input;

public enum DeliveryMode { WhenReady, SendNow, QueueNext, Draft }
public enum DeliveryState { Waiting, Editing, Submitting, Queued, Cancelling, Delivered, Sent, Drafted, Cancelled, Failed, Unconfirmed }
public enum DeliveryAction { Wait, Paste, Draft, Steer, Queue, Cancel, Reject }

/// <summary>Immutable route at submission. A renamed tab is still the same recipient;
/// changing conversations, leaving the harness, or restarting its bridge is not.</summary>
public sealed record PromptRecipient(string TabId, string Label, bool IsAgent, AgentState State, string? Harness,
    string? SessionId, long Revision, string? Bridge, bool Listening, bool AcceptsInput, bool RequestOpen,
    DateTimeOffset? StateSince)
{
    public bool Native => IsAgent && Bridge is { Length: > 0 } && SessionId is { Length: > 0 };
    public bool SameConversation(PromptRecipient other) => TabId == other.TabId && Revision == other.Revision &&
        IsAgent == other.IsAgent && Harness == other.Harness && SessionId == other.SessionId && Bridge == other.Bridge;

    public DeliveryAction Route(DeliveryMode mode)
    {
        if (!AcceptsInput || State == AgentState.Exited) return DeliveryAction.Reject;
        var blocked = RequestOpen || State == AgentState.Blocked;
        if (mode == DeliveryMode.Draft) return blocked ? DeliveryAction.Reject : DeliveryAction.Draft;
        if (mode == DeliveryMode.SendNow && blocked) return DeliveryAction.Reject;
        if (Native && !Listening) return mode == DeliveryMode.SendNow ? DeliveryAction.Reject : DeliveryAction.Wait;
        // Native queueing never types into the terminal, even if a form is visible.
        if (mode == DeliveryMode.QueueNext && Native) return DeliveryAction.Queue;
        if (mode != DeliveryMode.SendNow && (blocked || IsAgent && State is not (AgentState.Idle or AgentState.Done))) return DeliveryAction.Wait;
        if (Native) return mode == DeliveryMode.SendNow ? DeliveryAction.Steer : DeliveryAction.Queue;
        return DeliveryAction.Paste;
    }
}

public sealed class PromptDelivery(PromptRecipient recipient, PromptDraft draft, DeliveryMode mode, DateTimeOffset now)
{
    public string Id { get; } = "msg_" + Guid.NewGuid().ToString("N");
    public PromptRecipient Recipient { get; } = recipient;
    public PromptDraft Draft { get; internal set; } = draft;
    public DeliveryMode Mode { get; } = mode;
    public DateTimeOffset Created { get; } = now;
    public DateTimeOffset Updated { get; internal set; } = now;
    public DeliveryState State { get; internal set; } = DeliveryState.Waiting;
    public string Detail { get; internal set; } = "Waiting for an idle agent";
    public bool Pending => State is DeliveryState.Waiting or DeliveryState.Editing or DeliveryState.Submitting or DeliveryState.Queued or DeliveryState.Cancelling;
    public bool CanEdit => State is DeliveryState.Waiting or DeliveryState.Queued;
    internal PromptDraft? Replacement { get; set; }
}

/// <summary>One UI-owned outbox. No prompt contents are persisted. Local waits
/// and native inbox receipts are separate: losing an acknowledgement never causes
/// a second send. The caller serializes all operations on its dispatcher.</summary>
public sealed class PromptOutbox(Func<string, PromptRecipient?> resolve,
    Func<PromptDelivery, DeliveryAction, string?> deliver)
{
    public const int Limit = 128;
    private readonly List<PromptDelivery> _items = [];
    private readonly Dictionary<string, DateTimeOffset?> _awaitTurn = [];
    public IReadOnlyList<PromptDelivery> Items => _items;
    public int PendingCount => _items.Count(i => i.Pending);
    public event Action? Changed;
    public TimeSpan WaitLimit { get; set; } = TimeSpan.FromMinutes(30);
    private bool _changed, _pumping;

    public IReadOnlyList<PromptDelivery> Submit(IReadOnlyList<PromptRecipient> recipients, PromptDraft draft, DeliveryMode mode, DateTimeOffset now)
    {
        if (draft.IsEmpty || recipients.Count == 0) throw new ArgumentException("Choose a recipient and write a message");
        if (recipients.Count + PendingCount > Limit) throw new ArgumentException($"Outbox limit: {Limit} pending messages");
        var messages = recipients.Select(r => new PromptDelivery(r, draft, mode, now)).ToArray();
        _items.AddRange(messages);
        _changed = true;
        Pump(now);
        return messages;
    }

    private void Set(PromptDelivery item, DeliveryState state, string detail, DateTimeOffset now)
    {
        if (item.State == state && item.Detail == detail) return;
        item.State = state;
        item.Updated = now;
        item.Detail = detail;
        _changed = true;
    }

    private void Notify()
    {
        if (!_changed || _pumping) return;
        _changed = false;
        foreach (var old in _items.Where(i => !i.Pending).Reverse().Skip(100).ToArray()) _items.Remove(old);
        Changed?.Invoke();
    }

    public void Pump(DateTimeOffset now)
    {
        if (_pumping) return;
        _pumping = true;
        try
        {
            var held = new HashSet<string>();
            foreach (var item in _items.Where(i => i.Pending).ToArray())
            {
                var original = item.Recipient;
                var id = original.TabId;
                var target = resolve(id);
                var local = item.State is DeliveryState.Waiting or DeliveryState.Editing;
                if (target == null || !target.AcceptsInput || !original.SameConversation(target))
                {
                    Set(item, local ? DeliveryState.Cancelled : DeliveryState.Unconfirmed,
                        local ? "Tab closed, moved or changed conversation" : "Lost contact with the original session · check the agent inbox", now);
                    item.Replacement = null;
                    continue;
                }
                if (!local)
                {
                    if (item.State is DeliveryState.Submitting or DeliveryState.Cancelling && now - item.Updated >= TimeSpan.FromSeconds(45) ||
                        item.State == DeliveryState.Queued && now - item.Updated >= TimeSpan.FromHours(12))
                    {
                        item.Replacement = null;
                        Set(item, DeliveryState.Unconfirmed, "No receipt · check the original agent before retrying", now);
                    }
                    continue;
                }
                if (now - item.Created >= WaitLimit)
                {
                    Set(item, DeliveryState.Failed, "Expired while waiting · no input sent", now);
                    continue;
                }
                var action = target.Route(item.Mode);
                var ordered = item.Mode == DeliveryMode.WhenReady || item.Mode == DeliveryMode.QueueNext && !target.Native;
                if (item.State == DeliveryState.Editing) { held.Add(id); continue; }
                if (action == DeliveryAction.Wait || ordered && (held.Contains(id) || _awaitTurn.TryGetValue(id, out var since) && since == target.StateSince))
                {
                    var reason = held.Contains(id) ? "Behind an earlier message" : target.RequestOpen || target.State == AgentState.Blocked
                        ? "Waiting for a question or permission to close" : target.Native && !target.Listening
                        ? "Waiting for the agent bridge" : action != DeliveryAction.Wait ? "Waiting for the next turn" : "Waiting for an idle agent";
                    Set(item, DeliveryState.Waiting, reason, now);
                    held.Add(id);
                    continue;
                }
                if (action == DeliveryAction.Reject)
                {
                    Set(item, DeliveryState.Failed, target.RequestOpen || target.State == AgentState.Blocked
                        ? "Use the Inbox for questions and permissions, or choose When ready" : "The original input channel is unavailable", now);
                    continue;
                }
                if (deliver(item, action) is { } error) { Set(item, DeliveryState.Failed, error, now); continue; }
                if (action is DeliveryAction.Steer or DeliveryAction.Queue)
                    Set(item, DeliveryState.Submitting, "Waiting for OpenCode to acknowledge", now);
                else if (action == DeliveryAction.Draft)
                    Set(item, DeliveryState.Drafted, "Pasted into terminal input without Enter", now);
                else Set(item, DeliveryState.Sent, "Terminal input sent · agent receipt unavailable", now);
                if (ordered && target.IsAgent)
                {
                    // Never flush a backlog into the same idle transition.
                    _awaitTurn[id] = target.StateSince;
                    held.Add(id);
                }
            }
            foreach (var id in _awaitTurn.Keys.ToArray())
                if (!_items.Any(i => i.Recipient.TabId == id && i.State is DeliveryState.Waiting or DeliveryState.Editing)) _awaitTurn.Remove(id);
        }
        finally { _pumping = false; Notify(); }
    }

    public bool BeginEdit(PromptDelivery item, DateTimeOffset now)
    {
        if (!_items.Contains(item) || !item.CanEdit) return false;
        if (item.State == DeliveryState.Waiting) Set(item, DeliveryState.Editing, "Paused for editing", now);
        Notify();
        return true;
    }

    public bool EndEdit(PromptDelivery item, string? text, DateTimeOffset now)
    {
        if (!_items.Contains(item)) return false;
        var next = text == null ? null : new PromptDraft(text, item.Draft.Files);
        if (next?.IsEmpty == true) return false;
        if (item.State == DeliveryState.Queued)
            return next == null || next.SameAs(item.Draft) || CancelNative(item, next, now);
        if (item.State != DeliveryState.Editing) return false;
        if (next != null) item.Draft = next;
        Set(item, DeliveryState.Waiting, "Checking recipient", now);
        Pump(now);
        return true;
    }

    public bool Cancel(PromptDelivery item, DateTimeOffset now)
    {
        if (!_items.Contains(item) || !item.CanEdit) return false;
        if (item.State == DeliveryState.Queued) return CancelNative(item, null, now);
        Set(item, DeliveryState.Cancelled, "Cancelled before sending", now);
        Pump(now);
        return true;
    }

    private bool CancelNative(PromptDelivery item, PromptDraft? replacement, DateTimeOffset now)
    {
        var target = resolve(item.Recipient.TabId);
        if (target == null || !item.Recipient.SameConversation(target) || !target.Listening || deliver(item, DeliveryAction.Cancel) != null) return false;
        item.Replacement = replacement;
        Set(item, DeliveryState.Cancelling, replacement == null ? "Requesting cancellation" : "Removing the original before requeueing", now);
        Notify();
        return true;
    }

    public void Receipt(string tabId, string sessionId, string bridge, string messageId, string status, DateTimeOffset now)
    {
        var item = _items.FirstOrDefault(i => i.Id == messageId && i.Recipient.TabId == tabId && i.Recipient.SessionId == sessionId && i.Recipient.Bridge == bridge);
        if (item == null || !item.Pending || item.State is DeliveryState.Waiting or DeliveryState.Editing) return;
        switch (status)
        {
            case "queued" when item.State == DeliveryState.Submitting:
                Set(item, DeliveryState.Queued, "In the OpenCode inbox", now);
                break;
            case "delivered":
                Set(item, DeliveryState.Delivered, item.Replacement == null ? "In the original conversation" : "Already delivered · edit not sent", now);
                break;
            case "cancelled":
                Set(item, DeliveryState.Cancelled, "Removed from the OpenCode inbox", now);
                if (item.Replacement is { } next) _items.Add(new PromptDelivery(item.Recipient, next, item.Mode, now));
                break;
            case "rejected": Set(item, DeliveryState.Failed, "OpenCode rejected this request", now); break;
            case "stale": Set(item, DeliveryState.Cancelled, "OpenCode changed conversations before submission", now); break;
            case "unknown": Set(item, DeliveryState.Unconfirmed, "Delivery uncertain · check the original conversation", now); break;
            default: return;
        }
        if (!item.Pending) item.Replacement = null;
        Pump(now);
    }
}
