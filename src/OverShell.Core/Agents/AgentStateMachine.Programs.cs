namespace OverShell.Core.Agents;

public sealed partial class AgentStateMachine
{
    private ProgramRecords? _programs;
    private DateTimeOffset? _lastProgramNotice;
    public ProgramStatus? Program => _programs?.Primary;
    public ProgramStatus[]? ProgramSnapshot() => _programs?.Snapshot();

    public void OnProgramStatus(ProgramStatus report, DateTimeOffset now)
    {
        if (State == AgentState.Exited || Authority == AgentAuthority.Integration) return;
        var previous = Program;
        (_programs ??= new()).Apply(report);
        if (Program == previous) return;
        LastActivity = now;
        PresentProgram(now, silent: false);
    }

    public void OnTerminalReset(DateTimeOffset now)
    {
        if (_programs == null) return;
        var active = Program != null;
        _programs = null;
        if (active) PresentProgram(now, silent: true);
    }

    /// <summary>Host snapshot at the replay boundary. No notifications, probes or automation.</summary>
    public void RestorePrograms(ProgramStatus[]? records, DateTimeOffset? commandStarted, DateTimeOffset now)
    {
        if (State == AgentState.Exited) return;
        _commandStarted = commandStarted;
        if (records is not { Length: > 0 } || Authority == AgentAuthority.Integration) return;
        _programs = new();
        foreach (var item in records) _programs.Apply(item);
        PresentProgram(now, silent: true, snapshot: true);
    }

    private void EndProgramJob(DateTimeOffset now)
    {
        if (_programs == null) return;
        var previous = Program;
        _programs.EndJob();
        if (Program != previous) PresentProgram(now, silent: true);
    }

    private void ForgetPrograms()
    {
        if (Program != null) { Summary = null; ResetProgress(); }
        _programs = null;
    }

    private void PresentProgram(DateTimeOffset now, bool silent, bool snapshot = false)
    {
        if (State == AgentState.Exited || _authoritySource != null) return;
        _fromProgress = _fromScreen = _fromTitle = null;
        _lastOutput = _firstOutputInBurst = null;
        if (Program is not { State: { } state } task)
        {
            Summary = null;
            ResetProgress();
            _workingSince = null;
            Set(AgentState.Unknown, "program status cleared", now, !snapshot);
            return;
        }

        CurrentProgress = state is AgentState.Working or AgentState.Blocked
            ? new(task.Progress / 100.0, task.Progress == null && state == AgentState.Working) : default;
        ProgressSource = snapshot ? ProgressOrigin.SessionHost : ProgressOrigin.Program;
        var description = task.Message is { Length: > 0 } ? task.Message : task.Title is { Length: > 0 } ? task.Title : task.App ?? task.Id;
        Summary = description.Length > 0 ? Truncate(description) : null;
        var who = task.App ?? "program";
        var detail = task.Kind == null ? "" : $" · {task.Kind}";
        var reason = $"{who} reported {state}{detail} (OSC 7501)";
        if (state != AgentState.Working) _workingSince = null;
        var notify = state != State;
        Set(state, reason, now, !snapshot);
        if (state is not (AgentState.Blocked or AgentState.Error or AgentState.Done)) return;
        Unread = !_viewed;
        AttentionSince ??= now;
        if (silent || !notify || _viewed && state == AgentState.Done ||
            _lastProgramNotice is { } last && now - last < BellDebounce) return;
        _lastProgramNotice = now;
        AttentionRequested?.Invoke(new(state, reason, string.IsNullOrWhiteSpace(Summary) ? null : Summary, now));
    }
}
