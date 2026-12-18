using OverShell.Core.Agents;

namespace OverShell.Core.Notifications;

/// <summary>Historical context only. A recovered question is never authority to answer an agent.</summary>
public sealed record PendingAttention(string? Title, DateTimeOffset Since);

/// <summary>One ledger per running terminal. A move or reconnect does not renew the event.</summary>
public sealed class AttentionLedger
{
    private (AgentState State, string? Request)? _last;

    public bool Observe(AgentState state, string? requestId, bool attached, bool muted)
    {
        if (state is not (AgentState.Blocked or AgentState.Done or AgentState.Error))
        {
            _last = null;
            return false;
        }
        var key = (state, state == AgentState.Blocked ? requestId : null);
        if (_last == key) return false;
        _last = key;
        return !attached && !muted;
    }
}
