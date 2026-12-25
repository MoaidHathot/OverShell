namespace OverShell.Core.Agents;

/// <summary>A state change, with the evidence that caused it.</summary>
public sealed record AgentTransition(AgentState From, AgentState To, string Reason, DateTimeOffset At);

/// <summary>Something the user should hear about, with the agent's own words when it had any.</summary>
public sealed record AgentAttention(AgentState State, string Reason, string? Message, DateTimeOffset At);

/// <summary>Where the current progress display (including a clear) came from.</summary>
public enum ProgressOrigin { None, LiveOutput, SessionHost, History, Reset, Program }

/// <summary>Display state of the OSC 9;4 line. The default is an explicit clear,
/// distinct from both zero percent and an indeterminate task.</summary>
public readonly record struct TerminalProgress(double? Value, bool Indeterminate)
{
    public static TerminalProgress FromOsc(int state, int percent) => state switch
    {
        0 => default,
        3 => new(null, true),
        _ => new(Math.Clamp(percent, 0, 100) / 100.0, false),
    };
}

/// <summary>
/// Decides what one tab's agent is doing from whatever evidence arrives, in the order it
/// arrives. Pure: every input carries its own timestamp, so the same sequence always gives
/// the same answer — and a test can replay a recorded session.
/// <para>
/// While an integration is reporting for this tab its word is final. OSC 7501 reports
/// take precedence over the detector, which weighs titles, screen text, progress sequences,
/// notifications and output activity. <b>Blocked is strict</b>: it comes only from an
/// explicit match or an integration, never from silence, because a false "needs you" is
/// a false alarm every time.
/// </para>
/// </summary>
public sealed partial class AgentStateMachine
{
    /// <summary>Output must keep coming for this long before activity alone means "working".</summary>
    public static readonly TimeSpan ActivityWorkingAfter = TimeSpan.FromMilliseconds(400);

    /// <summary>A heuristic Working→Idle counts as "done" only after this much work; a banner is not a turn.</summary>
    public static readonly TimeSpan MinimumWorkForDone = TimeSpan.FromSeconds(3);

    /// <summary>Shell commands shorter than this do not deserve a "done" mark.</summary>
    public static readonly TimeSpan MinimumCommandForDone = TimeSpan.FromSeconds(5);

    /// <summary>Repeated bells inside this window are one bell.</summary>
    public static readonly TimeSpan BellDebounce = TimeSpan.FromSeconds(2);

    private AgentRuleSet _rules;
    private bool _isAgent;
    private bool _viewed = true;

    // Detector evidence, each a *state* that stays until replaced.
    private (AgentState State, string Why)? _fromTitle;
    private (AgentState State, string Why)? _fromScreen;
    private (AgentState State, string Why)? _fromProgress;
    private DateTimeOffset? _firstOutputInBurst;
    private DateTimeOffset? _lastOutput;
    private DateTimeOffset? _workingSince;
    private DateTimeOffset? _lastBell;
    private DateTimeOffset? _lastNotification;
    private DateTimeOffset? _commandStarted;
    public DateTimeOffset? CommandStarted => _commandStarted;

    // Integration evidence.
    private string? _authoritySource;
    private readonly Dictionary<string, long> _reportSequences = new(StringComparer.OrdinalIgnoreCase);

    public AgentStateMachine(AgentRuleSet rules, bool isAgent)
    {
        _rules = rules;
        _isAgent = isAgent;
    }

    public AgentState State { get; private set; } = AgentState.Unknown;

    /// <summary>When the current state began. Unlike LastActivity, output and repeat reports do not advance it.</summary>
    public DateTimeOffset? StateSince { get; private set; }

    public AgentAuthority Authority => _authoritySource != null ? AgentAuthority.Integration :
        Program != null && State != AgentState.Exited ? AgentAuthority.Program : AgentAuthority.Detector;

    public string? AuthoritySource => _authoritySource;

    /// <summary>The evidence behind the current state — herdr's <c>agent explain</c>.</summary>
    public string Explain { get; private set; } = "no signal yet";

    /// <summary>True while a Done/Blocked/Error has not been looked at.</summary>
    public bool Unread { get; private set; }

    /// <summary>
    /// Whether the current Idle rests on evidence - an integration's report, or a title, screen
    /// or progress rule that names idle - rather than on output having gone quiet. A first prompt
    /// (12.18) for a harness whose rules know what idle looks like waits for this: a TUI's boot
    /// has quiet gaps too, and a prompt sent into one is lost.
    /// </summary>
    public bool ExplicitIdle =>
        State == AgentState.Idle &&
        (Authority == AgentAuthority.Integration ||
         _fromTitle?.State == AgentState.Idle || _fromScreen?.State == AgentState.Idle || _fromProgress?.State == AgentState.Idle);

    public DateTimeOffset? AttentionSince { get; private set; }

    public DateTimeOffset? WorkingSince => State == AgentState.Working ? _workingSince : null;

    public bool NeedsAttention => State is AgentState.Blocked or AgentState.Error || (State == AgentState.Done && Unread);

    /// <summary>0–1 when a determinate progress is known.</summary>
    public double? Progress => CurrentProgress.Value;

    public bool ProgressIndeterminate => CurrentProgress.Indeterminate;

    public TerminalProgress CurrentProgress { get; private set; }
    public ProgressOrigin ProgressSource { get; private set; }

    /// <summary>One line describing what the agent is doing, from the integration or the screen.</summary>
    public string? Summary { get; private set; }

    /// <summary>Session identity an integration reported, for resume.</summary>
    public string? SessionId { get; private set; }

    /// <summary>A session's name, distinct from transient progress or tool summaries.</summary>
    public string? SessionTitle { get; private set; }
    public bool SessionTitleKnown { get; private set; }

    public bool SessionTitleIsSeeded { get; private set; }

    /// <summary>
    /// A session id carried over from the saved session, so a restored tab can be resumed
    /// again before its integration has spoken. Never overrides one that was reported.
    /// </summary>
    public void SeedSession(string? sessionId, string? title = null)
    {
        if (SessionId is null && !string.IsNullOrWhiteSpace(sessionId))
        {
            SessionId = sessionId;
            SessionTitle = Tabs.TabLabels.SessionName(title);
            SessionTitleIsSeeded = SessionTitle is not null;
        }
    }

    public void ClearSeededTitle()
    {
        if (!SessionTitleIsSeeded) return;
        SessionTitle = null;
        SessionTitleIsSeeded = false;
    }

    public DateTimeOffset? LastActivity { get; private set; }

    public bool IsAgent => _isAgent;

    public AgentRuleSet Rules => _rules;

    public event Action<AgentTransition>? Transitioned;

    /// <summary>Raised once per attention-worthy event, with the message the agent gave if any.</summary>
    public event Action<AgentAttention>? AttentionRequested;

    // ------------------------------------------------------------------ configuration

    /// <summary>Switches harness rules (e.g. the title revealed OpenCode). Evidence is re-read against the new rules lazily.</summary>
    public void SetRules(AgentRuleSet rules, bool isAgent, DateTimeOffset now)
    {
        var becameAgent = isAgent && !_isAgent;
        var changedHarness = isAgent && _isAgent && !string.Equals(rules.Id, _rules.Id, StringComparison.OrdinalIgnoreCase);
        _rules = rules;
        _isAgent = isAgent;

        if (!isAgent || changedHarness)
        {
            // Back to a plain shell: the agent's evidence no longer applies — except an
            // unseen Done, which is the whole point of the mark; viewing clears it.
            _fromTitle = _fromScreen = _fromProgress = null;
            if (Program == null) { ResetProgress(); Summary = null; }
            _authoritySource = null;
            SessionId = null;
            SessionTitle = null;
            SessionTitleKnown = false;
            SessionTitleIsSeeded = false;
            if (!isAgent) _reportSequences.Clear();
            if (Program == null && (changedHarness || State is not (AgentState.Exited or AgentState.Done or AgentState.Error)))
            {
                Set(AgentState.Unknown, isAgent ? "harness changed" : "shell", now);
            }
        }
        else if (becameAgent)
        {
            Evaluate(now, "harness detected");
        }
    }

    /// <summary>Whether the tab is on screen and active. Done clears on viewing; nothing else changes.</summary>
    public void SetViewed(bool viewed, DateTimeOffset now)
    {
        var changed = viewed != _viewed;
        _viewed = viewed;
        if (changed && Program != null)
        {
            var previous = Program;
            _programs!.Acknowledge();
            if (previous != Program) PresentProgram(now, silent: true);
        }
        if (viewed)
        {
            Unread = false;
            if (State == AgentState.Done || !_isAgent && State == AgentState.Error)
            {
                // A shell has no "idle"; its resting state is Unknown.
                Set(_isAgent ? AgentState.Idle : AgentState.Unknown, "viewed", now);
            }
            else if (State is not (AgentState.Blocked or AgentState.Error))
            {
                AttentionSince = null;
            }
        }
    }

    // ------------------------------------------------------------------ detector inputs

    public void OnTitle(string title, DateTimeOffset now)
    {
        if (!_isAgent)
        {
            return;
        }

        var match = _rules.Title.Compiled.Match(title);
        var next = match is { } m ? (m.State, $"title matched /{m.Pattern}/") : ((AgentState, string)?)null;
        if (next?.Item1 != _fromTitle?.State || next?.Item2 != _fromTitle?.Why)
        {
            _fromTitle = next;
            Evaluate(now, "title");
        }
    }

    /// <summary>A reattached view needs the line, not a new detector observation.
    /// Historical progress must not change authority, recency or attention.</summary>
    public void RestoreProgress(TerminalProgress progress) => RestoreProgress(progress, ProgressOrigin.History);

    public bool RestoreProgress(TerminalProgress progress, ProgressOrigin origin)
    {
        if (State is AgentState.Idle or AgentState.Done or AgentState.Exited || ProgressSource is ProgressOrigin.LiveOutput or ProgressOrigin.Program) return false;
        CurrentProgress = progress;
        ProgressSource = origin;
        return true;
    }

    private void ResetProgress()
    {
        CurrentProgress = default;
        ProgressSource = ProgressOrigin.Reset;
    }

    /// <summary>OSC 9;4 progress: state 0 clear, 1 normal, 2 error, 3 indeterminate, 4 paused/warning.</summary>
    public void OnProgress(int state, int percent, DateTimeOffset now)
    {
        if (State == AgentState.Exited || Authority == AgentAuthority.Program) return;
        CurrentProgress = TerminalProgress.FromOsc(state, percent);
        ProgressSource = ProgressOrigin.LiveOutput;
        if (!_isAgent)
        {
            return;
        }

        // State 0 clears; a state the rules do not map keeps the previous opinion.
        var mapped = _rules.Progress.TryGetValue(state.ToString(), out var s) ? s : (AgentState?)null;
        _fromProgress = state == 0 ? null : mapped is { } ms ? (ms, $"progress state {state}") : _fromProgress;

        Evaluate(now, "progress");
    }

    public void OnBell(DateTimeOffset now)
    {
        LastActivity = now;
        if (Authority != AgentAuthority.Detector) return;
        if (_lastBell is { } last && now - last < BellDebounce)
        {
            return;
        }

        _lastBell = now;

        if (!_isAgent)
        {
            // A shell rang: something finished. Worth a mark when nobody is looking.
            if (!_viewed && State is not (AgentState.Exited or AgentState.Error or AgentState.Blocked))
            {
                Set(AgentState.Done, "bell", now);
                Unread = true;
                AttentionSince ??= now;
                AttentionRequested?.Invoke(new AgentAttention(AgentState.Done, "bell", null, now));
            }

            return;
        }

        if (!_viewed && State is not (AgentState.Blocked or AgentState.Error or AgentState.Exited))
        {
            Set(AgentState.Done, "bell", now);
            Unread = true;
            AttentionSince ??= now;
            AttentionRequested?.Invoke(new AgentAttention(AgentState.Done, "bell", null, now));
        }
    }

    /// <summary>OSC 9 (body), OSC 99 (kitty title/body), OSC 777 (title;body).</summary>
    public void OnNotification(string? title, string body, DateTimeOffset now)
    {
        LastActivity = now;
        if (Authority != AgentAuthority.Detector || State == AgentState.Exited)
        {
            return;
        }

        if (!_isAgent)
        {
            // A notification is informational. Never guess an approval or
            // register an agent from untrusted text printed by a shell command.
            if (_viewed || State is AgentState.Error or AgentState.Blocked ||
                _lastNotification is { } last && now - last < BellDebounce) return;
            var line = ProgramText.Display(string.IsNullOrEmpty(title) ? body : string.IsNullOrEmpty(body) ? title : $"{title} · {body}");
            if (string.IsNullOrWhiteSpace(line)) return;
            _lastNotification = now;
            Set(AgentState.Done, "program notification", now);
            Unread = true;
            AttentionSince ??= now;
            AttentionRequested?.Invoke(new(AgentState.Done, Explain, Truncate(line), now));
            return;
        }

        var text = string.IsNullOrEmpty(title) ? body : title + "\n" + body;
        var match = _rules.Notification.Compiled.Match(text);
        var state = match?.State ?? AgentState.Done;
        var reason = match is { } m ? $"notification matched /{m.Pattern}/" : "notification";

        if (state == AgentState.Blocked || state == AgentState.Error)
        {
            Set(state, reason, now);
            Unread = true;
            AttentionSince ??= now;
            AttentionRequested?.Invoke(new AgentAttention(state, reason, body, now));
        }
        else if (!_viewed)
        {
            Set(AgentState.Done, reason, now);
            Unread = true;
            AttentionSince ??= now;
            AttentionRequested?.Invoke(new AgentAttention(AgentState.Done, reason, body, now));
        }
    }

    /// <summary>OSC 133 shell-integration marks: A prompt start, B prompt end, C command start, D command end.</summary>
    public void OnPromptMark(char mark, DateTimeOffset now) => OnPromptMark(mark, now, null);

    public void OnPromptMark(char mark, DateTimeOffset now, int? exitCode)
    {
        LastActivity = now;
        switch (mark)
        {
            case 'C':
                _commandStarted = now;
                if (_viewed && Program?.State is AgentState.Done or AgentState.Error)
                {
                    _programs!.Acknowledge();
                    PresentProgram(now, silent: true);
                }
                if (!_isAgent && Authority == AgentAuthority.Detector && State is AgentState.Done or AgentState.Error) Set(AgentState.Unknown, "new command", now);
                break;

            case 'D':
                EndProgramJob(now);
                var failed = exitCode is not (null or 0);
                if (!_isAgent && Authority == AgentAuthority.Detector && _commandStarted is { } started && !_viewed &&
                    (failed || now - started >= MinimumCommandForDone) && State != AgentState.Exited)
                {
                    var reason = failed ? $"Command failed · exit {exitCode}" : exitCode is null ? "Command finished" : "Command finished · exit 0";
                    Set(failed ? AgentState.Error : AgentState.Done, reason, now);
                    Unread = true;
                    AttentionSince ??= now;
                    AttentionRequested?.Invoke(new AgentAttention(State, reason, reason, now));
                }

                _commandStarted = null;
                break;

            case 'A':
                // A fresh shell prompt: whatever agent was here has returned to the shell.
                _commandStarted = null;
                EndProgramJob(now);
                break;
        }
    }

    public void OnOutput(DateTimeOffset now)
    {
        LastActivity = now;
        if (!_isAgent || Authority != AgentAuthority.Detector)
        {
            return;
        }

        if (_lastOutput is null || now - _lastOutput.Value > TimeSpan.FromMilliseconds(Math.Max(_rules.IdleAfterMs, 500)))
        {
            _firstOutputInBurst = now;
        }

        _lastOutput = now;
        Evaluate(now, "output");
    }

    /// <summary>The last rows of the viewport, oldest first, as the terminal reports them.</summary>
    public void OnScreen(IReadOnlyList<string> bottomRows, DateTimeOffset now)
    {
        if (!_isAgent)
        {
            return;
        }

        var rows = bottomRows.Count > _rules.ScreenRows ? bottomRows.Skip(bottomRows.Count - _rules.ScreenRows).ToList() : bottomRows;
        var joined = string.Join('\n', rows.Select(r => r.TrimEnd()));

        // The screen's summary tracks the screen: when the status line goes, so does the summary.
        if (Authority == AgentAuthority.Detector && _rules.SummaryRegex is not null)
        {
            Summary = ExtractSummary(rows);
        }

        if (Authority != AgentAuthority.Detector)
        {
            return;
        }

        var match = _rules.Screen.Compiled.Match(joined);
        var next = match is { } m ? (m.State, $"screen matched /{m.Pattern}/") : ((AgentState, string)?)null;
        if (next?.Item1 != _fromScreen?.State || next?.Item2 != _fromScreen?.Why)
        {
            _fromScreen = next;
        }

        // Re-evaluate even on unchanged evidence: time has passed and the quiet timer may have run out.
        Evaluate(now, "screen");
    }

    public void OnExit(int? code, DateTimeOffset now)
    {
        EndProgramJob(now);
        _commandStarted = null;
        LastActivity = now;
        _authoritySource = null;
        ResetProgress();
        Set(AgentState.Exited, code is { } c ? $"process exited with code {c}" : "session ended", now);
        if (!_viewed)
        {
            Unread = true;
            AttentionSince ??= now;
        }

        AttentionRequested?.Invoke(new AgentAttention(AgentState.Exited, Explain, null, now));
    }

    /// <summary>
    /// The heartbeat: lets the quiet timer turn Working into Idle without new output - and
    /// Unknown too, for a TUI that drew its screen and then said nothing (OpenCode's home screen
    /// before a session: without this it read Unknown until the next output, 68 s in one run).
    /// </summary>
    public void Tick(DateTimeOffset now)
    {
        if (_isAgent && Authority == AgentAuthority.Detector && State is AgentState.Working or AgentState.Unknown)
        {
            Evaluate(now, "tick");
        }
    }

    // ------------------------------------------------------------------ integration inputs

    /// <summary>
    /// A hook or plugin speaks. Out-of-order reports from the same source are dropped by
    /// <paramref name="seq"/>; a different source simply takes over.
    /// </summary>
    public bool AcceptsReport(string source, long? seq) => State != AgentState.Exited &&
        (seq is null || !_reportSequences.TryGetValue(source, out var previous) || seq > previous);

    public bool OnReport(string source, long? seq, AgentState state, string? message, string? summary, string? sessionId, DateTimeOffset now,
        string? sessionTitle = null, bool sessionKnown = false, bool metadataOnly = false)
    {
        if (!AcceptsReport(source, seq))
        {
            // The process is gone; a hook that fires late (sessionEnd racing the exit) is stale.
            // A restarted tab gets a fresh machine.
            return false;
        }

        if (seq is { } sequence) _reportSequences[source] = sequence;
        UpdateSession(sessionId, sessionTitle, sessionKnown, now);
        if (metadataOnly) return true;

        // Whether the Working this report may be ending was the detector's guess rather than an
        // earlier report: the integration's first word decides nothing about a turn it never saw.
        var guessedWorking = Authority != AgentAuthority.Integration;
        ForgetPrograms();
        _authoritySource = source;
        LastActivity = now;

        if (summary is not null)
        {
            Summary = summary;
        }

        var reason = $"{source} reported {state}{(message is null ? string.Empty : ": " + message)}";
        switch (state)
        {
            case AgentState.Blocked or AgentState.Error:
                Set(state, reason, now);
                Unread = true;
                AttentionSince ??= now;
                AttentionRequested?.Invoke(new AgentAttention(state, reason, message, now));
                break;

            case AgentState.Working:
                _workingSince ??= now;
                Set(AgentState.Working, reason, now);
                break;

            case AgentState.Idle or AgentState.Done:
                ResetProgress();
                _fromProgress = null;
                if (State == AgentState.Done && !_viewed)
                {
                    // Still unseen: a second "idle" (OpenCode sends session.status and
                    // session.idle for one turn) must not clear the mark.
                    Explain = reason;
                    break;
                }

                // A turn the integration itself reported ends in Done however short it was. One the
                // detector only guessed at (output activity while a spawned TUI drew its screen,
                // then the plugin's first report: "idle: session started") needs the same minimum
                // as the heuristic path - a banner is not a turn, and neither is a render burst.
                var wasWorking = State is AgentState.Working or AgentState.Blocked;
                var workedEnough = !guessedWorking || (_workingSince is { } since && now - since >= MinimumWorkForDone);
                if (!_viewed && ((wasWorking && workedEnough) || state == AgentState.Done))
                {
                    Set(AgentState.Done, reason, now);
                    Unread = true;
                    AttentionSince ??= now;
                    AttentionRequested?.Invoke(new AgentAttention(AgentState.Done, reason, message, now));
                }
                else
                {
                    Set(AgentState.Idle, reason, now);
                }

                _workingSince = null;
                break;

            case AgentState.Exited:
                OnRelease(source, now);
                break;

            default:
                Set(state, reason, now);
                break;
        }
        return true;
    }

    private void UpdateSession(string? id, string? title, bool known, DateTimeOffset now)
    {
        if (known || id is not null)
        {
            var next = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
            if (next != SessionId)
            {
                var previous = SessionId;
                SessionId = next;
                SessionTitle = null;
                SessionTitleKnown = known && next is null;
                SessionTitleIsSeeded = false;
                Summary = null;
                if (previous is not null)
                {
                    ForgetPrograms();
                    _fromTitle = _fromScreen = _fromProgress = null;
                    _lastOutput = _firstOutputInBurst = _workingSince = null;
                    _authoritySource = null;
                    ResetProgress();
                    Set(AgentState.Unknown, "session changed", now);
                }
            }
        }
        if (title is not null)
        {
            SessionTitle = Tabs.TabLabels.SessionName(title);
            SessionTitleKnown = true;
            SessionTitleIsSeeded = false;
        }
    }

    /// <summary>The integration is gone; the detector decides again.</summary>
    public void OnRelease(string source, DateTimeOffset now)
    {
        if (!string.Equals(source, _authoritySource, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _authoritySource = null;
        ResetProgress();
        _fromProgress = null;
        _reportSequences.Remove(source);
        SessionTitleIsSeeded = SessionTitleKnown || SessionTitleIsSeeded;
        SessionTitleKnown = false;
        if (State != AgentState.Exited)
        {
            Evaluate(now, "integration released");
        }
    }

    /// <summary>
    /// A one-shot report with no continuing authority (Codex's <c>notify</c> fires once per
    /// turn and never says "working"). Applied like a notification the detector trusts:
    /// it marks the moment and remembers the session, and the detector goes on deciding.
    /// Ignored while a real integration holds authority — it knows better.
    /// </summary>
    public void OnAdvisory(string source, AgentState state, string? message, string? summary, string? sessionId, DateTimeOffset now,
        string? sessionTitle = null, bool sessionKnown = false)
    {
        LastActivity = now;
        if (State == AgentState.Exited || Authority == AgentAuthority.Integration)
        {
            return;
        }

        UpdateSession(sessionId, sessionTitle, sessionKnown, now);
        if (Authority == AgentAuthority.Program) return;
        if (summary is not null)
        {
            Summary = summary;
        }

        var reason = $"{source} said {state}{(message is null ? string.Empty : ": " + message)}";
        switch (state)
        {
            case AgentState.Blocked or AgentState.Error:
                Set(state, reason, now);
                Unread = true;
                AttentionSince ??= now;
                AttentionRequested?.Invoke(new AgentAttention(state, reason, message, now));
                break;

            case AgentState.Working:
                _workingSince ??= now;
                Set(AgentState.Working, reason, now);
                break;

            case AgentState.Idle or AgentState.Done:
                ResetProgress();
                if (State == AgentState.Done && !_viewed)
                {
                    Explain = reason;
                    break;
                }

                // The turn ended: what the detector inferred from output is superseded, and the
                // quiet timer must not turn a fresh Done back into Idle.
                _fromTitle = _fromScreen = _fromProgress = null;
                _lastOutput = null;
                _firstOutputInBurst = null;
                if (!_viewed)
                {
                    _workingSince = null;
                    Set(AgentState.Done, reason, now);
                    Unread = true;
                    AttentionSince ??= now;
                    AttentionRequested?.Invoke(new AgentAttention(AgentState.Done, reason, message ?? summary, now));
                }
                else
                {
                    _workingSince = null;
                    Set(AgentState.Idle, reason, now);
                }

                break;
        }
    }

    // ------------------------------------------------------------------ evaluation

    private void Evaluate(DateTimeOffset now, string trigger)
    {
        if (!_isAgent || State == AgentState.Exited || Authority != AgentAuthority.Detector)
        {
            return;
        }

        var (state, why) = Decide(now);
        if (state is null)
        {
            return;
        }

        if (state == AgentState.Working)
        {
            _workingSince ??= now;
        }

        if (state == AgentState.Idle)
        {
            var wasWorking = State is AgentState.Working or AgentState.Blocked;
            var workedEnough = _workingSince is { } since && now - since >= MinimumWorkForDone;
            var explicitIdle = _fromTitle?.State == AgentState.Idle || _fromScreen?.State == AgentState.Idle || _fromProgress?.State == AgentState.Idle;

            if (!_viewed && wasWorking && (workedEnough || explicitIdle))
            {
                _workingSince = null;
                Set(AgentState.Done, why + " (while not viewed)", now);
                Unread = true;
                AttentionSince ??= now;
                AttentionRequested?.Invoke(new AgentAttention(AgentState.Done, why, Summary, now));
                return;
            }

            if (State == AgentState.Done && !_viewed)
            {
                // Stay Done until viewed; nothing new to say.
                return;
            }

            _workingSince = null;
        }

        if (state is AgentState.Blocked or AgentState.Error)
        {
            var isNew = State != state;
            Set(state.Value, why, now);
            if (isNew)
            {
                Unread = true;
                AttentionSince ??= now;
                AttentionRequested?.Invoke(new AgentAttention(state.Value, why, Summary, now));
            }

            return;
        }

        if (state == AgentState.Done && State != AgentState.Done)
        {
            Set(AgentState.Done, why, now);
            Unread = true;
            AttentionSince ??= now;
            AttentionRequested?.Invoke(new AgentAttention(AgentState.Done, why, Summary, now));
            return;
        }

        Set(state.Value, why, now);
    }

    /// <summary>The detector's verdict from current evidence, or null for "no opinion".</summary>
    private (AgentState? State, string Why) Decide(DateTimeOffset now)
    {
        // Explicit signals first, strictest first. A blocked match anywhere wins.
        foreach (var source in new[] { _fromScreen, _fromTitle, _fromProgress })
        {
            if (source is { State: AgentState.Blocked } b)
            {
                return (AgentState.Blocked, b.Why);
            }
        }

        foreach (var source in new[] { _fromTitle, _fromScreen, _fromProgress })
        {
            if (source is { State: AgentState.Error } e)
            {
                return (AgentState.Error, e.Why);
            }
        }

        foreach (var source in new[] { _fromTitle, _fromProgress })
        {
            if (source is { State: AgentState.Working } w)
            {
                return (AgentState.Working, w.Why);
            }
        }

        foreach (var source in new[] { _fromTitle, _fromProgress })
        {
            if (source is { State: AgentState.Done } d)
            {
                return (AgentState.Done, d.Why);
            }
        }

        // A live title/progress completion is stronger than a lingering "working" word
        // in the viewport (including welcome text). Explicit busy and blocked/error
        // evidence above still wins; screen-only evidence remains the fallback.
        if (_fromScreen is { State: AgentState.Working or AgentState.Done } screen)
            return (screen.State, screen.Why);

        foreach (var source in new[] { _fromTitle, _fromScreen, _fromProgress })
        {
            if (source is { State: AgentState.Idle } i)
            {
                return (AgentState.Idle, i.Why);
            }
        }

        // No explicit opinion: activity decides.
        if (_lastOutput is { } last)
        {
            var quiet = now - last;
            if (quiet >= TimeSpan.FromMilliseconds(_rules.IdleAfterMs))
            {
                return State == AgentState.Working || State == AgentState.Unknown
                    ? (AgentState.Idle, $"quiet for {quiet.TotalSeconds:F1}s")
                    : (null, string.Empty);
            }

            if (_firstOutputInBurst is { } first && last - first >= ActivityWorkingAfter)
            {
                return (AgentState.Working, "output activity");
            }
        }

        return (null, string.Empty);
    }

    /// <summary>
    /// A one-line summary from the screen, only when the rules say where it is. Without a
    /// pattern the bottom row is usually a prompt or an input box — noise, not a summary.
    /// </summary>
    private string? ExtractSummary(IReadOnlyList<string> rows)
    {
        if (_rules.SummaryRegex is not { } regex)
        {
            return null;
        }

        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var m = regex.Match(rows[i]);
            if (m.Success)
            {
                var value = (m.Groups.Count > 1 ? m.Groups[1].Value : m.Value).Trim();
                return value.Length > 0 ? Truncate(value) : null;
            }
        }

        return null;
    }

    private static string Truncate(string s) => s.Length <= 120 ? s : s[..(char.IsHighSurrogate(s[116]) ? 116 : 117)] + "…";

    private void Set(AgentState state, string reason, DateTimeOffset now, bool announce = true)
    {
        Explain = reason;
        if (state == State)
        {
            return;
        }

        var from = State;
        State = state;
        StateSince = now;

        if (state is not (AgentState.Blocked or AgentState.Error or AgentState.Done))
        {
            Unread = false;
            AttentionSince = null;
        }

        if (state == AgentState.Working)
        {
            _workingSince ??= now;
        }

        if (announce) Transitioned?.Invoke(new AgentTransition(from, state, reason, now));
    }
}
