using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Agents;
using OverShell.App.Terminal;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;

namespace OverShell.App;

/// <summary>
/// The agent side of a tab: which harness is running, what it is doing, and whether the
/// user has seen the result. All decisions are made by <see cref="AgentStateMachine"/> on
/// the UI thread; this file only gathers the evidence — stream signals from the I/O
/// thread, screen snapshots and process probes from worker threads, reports from the
/// integration endpoint — and hands it over in order.
/// </summary>
public sealed partial class TerminalTab
{
    private readonly ConcurrentQueue<TerminalSignal> _signals = new();
    private TerminalProgress? _replayedProgress;
    private readonly Dictionary<string, string> _projectCache = new(StringComparer.OrdinalIgnoreCase);

    private AgentServices _agents = null!;
    private int _drainScheduled;
    private int _outputPending;
    private long _lastOutputTicks;
    private long _snapshotVersion = -1;
    private long _probeVersion = -1;
    private DateTimeOffset _lastSnapshotAt;
    private DateTimeOffset _lastProbeAt;
    private bool _snapshotBusy;
    private bool _probeBusy;
    private bool _lastProbedAlternate;
    private nint _hwnd;
    // Starts true, as the state machine's own flag does, so the first SetViewed(false) reaches it:
    // a mismatch here left background tabs counted as viewed until something toggled them (12.17).
    private bool _viewed = true;

    private string? _harnessFromCommandline;
    private string? _harnessFromProcess;
    private string? _harnessFromTitle;
    private string? _harnessFromIntegration;
    private bool? _userOverride;
    private string? _userLabel;
    private string? _group;
    private string? _pendingResume;
    private DateTimeOffset _resumeScheduledAt;
    private readonly List<AgentTransition> _history = [];
    private int _integrationMissingProbes;
    private IReadOnlyList<string> _lastImages = [];
    private long _cwdProbeVersion = -1;
    private DateTimeOffset _lastCwdProbeAt;
    private bool _cwdProbeBusy;
    private bool _cwdProbeDenied;

    /// <summary>Short stable id for this run: what integrations address and what the endpoint lists.</summary>
    public string Id { get; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>The native terminal's HWND, found on first use; the same for the tab's whole life (spike 2).</summary>
    public nint TerminalHwnd
    {
        get
        {
            if (_hwnd == 0)
            {
                _hwnd = MainWindow.FindTerminalHwnd(View);
            }

            return _hwnd;
        }
    }

    public AgentStateMachine Agent { get; private set; } = null!;

    /// <summary>Rule-set id of the harness detected in this tab, or null for a plain shell.</summary>
    public string? Harness { get; private set; }

    public bool IsAgent => Agent.IsAgent;

    public AgentState State => Agent.State;

    public bool NeedsAttention => Agent.NeedsAttention;

    public bool Unread => Agent.Unread;

    /// <summary>The name the user gave this tab, persisted on its own saved-tab entry.</summary>
    public string? UserLabel
    {
        get => _userLabel;
        set
        {
            var next = Core.Tabs.TabLabels.Clean(value) is { Length: > 0 } label ? label : null;
            if (next == _userLabel)
            {
                return;
            }

            _userLabel = next;
            Raise();
            RefreshLabelInputs();
            Raise(nameof(Detail));
            Raise(nameof(SidebarDetail));
        }
    }

    /// <summary>An explicit group the user put this tab in; null means "by project" wherever grouping applies.</summary>
    public string? Group
    {
        get => _group;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (next == _group)
            {
                return;
            }

            _group = next;
            Raise();
        }
    }

    /// <summary>The command that resumes this tab's agent session, filled in from the last report; null when unknown.</summary>
    public string? ResumeCommand { get; private set; }

    /// <summary>How this tab came back from a saved session, for the explain panel and the tooltip; null for a tab opened by hand.</summary>
    internal string? RestoreNote
    {
        get => _restoreNote;
        set
        {
            _restoreNote = value;
            Raise();
            Raise(nameof(Tooltip));
        }
    }

    private string? _restoreNote;

    /// <summary>The last state changes, oldest first, for the explain panel.</summary>
    public IReadOnlyList<AgentTransition> History => _history;

    /// <summary>Image names below the shell as of the last process probe, nearest first.</summary>
    public IReadOnlyList<string> LastProcessImages => _lastImages;

    /// <summary>
    /// Types <paramref name="command"/> into the shell once it has shown its first prompt
    /// and gone quiet — a restored agent tab picking up where it left off. One shot.
    /// </summary>
    internal void ScheduleResume(string command)
    {
        _pendingResume = command;
        _resumeScheduledAt = DateTimeOffset.Now;
        RefreshLabelInputs();
    }

    private string? _pendingPrompt;
    private DateTimeOffset _promptScheduledAt;

    /// <summary>
    /// A first prompt for an agent that is starting in this tab (12.18): delivered once the
    /// agent is detected and idle - not on output silence, which is the shell's prompt, not
    /// the agent's - through the integration when it listens, else pasted. Gives up after
    /// 90 s and says so.
    /// </summary>
    public void ScheduleFirstPrompt(string text)
    {
        _pendingPrompt = text;
        _promptScheduledAt = DateTimeOffset.Now;
    }

    /// <summary>The prompt waiting to be delivered, for diagnostics; null when none, delivered or abandoned.</summary>
    public string? PendingPrompt => _pendingPrompt;
    internal bool PendingDelivery => _pendingPrompt != null || _pendingResume != null || !string.IsNullOrEmpty(DeliveryHint) || OpenRequest != null;
    internal bool PendingInput => PendingDelivery || ShellCommands.Pending;

    /// <summary>True once a scheduled first prompt went out (as opposed to being given up on).</summary>
    public bool FirstPromptDelivered { get; private set; }
    /// <summary>
    /// What the saved session knew about this tab's agent, carried over so a restart
    /// before the integration speaks again does not lose the way back (`tab.resume`, the
    /// next session file). A later report overrides both.
    /// </summary>
    internal void SeedResume(string? sessionId, string? resumeCommand, string? sessionTitle = null)
    {
        Agent.SeedSession(sessionId, sessionTitle);
        if (ResumeCommand is null && !string.IsNullOrWhiteSpace(resumeCommand))
        {
            ResumeCommand = resumeCommand;
            Raise(nameof(ResumeCommand));
        }
        RefreshLabelInputs();
    }

    /// <summary>Runs the known resume command now, in this tab. False when there is none.</summary>
    internal bool Resume()
    {
        if (string.IsNullOrWhiteSpace(ResumeCommand) || _disposed)
        {
            return false;
        }

        SendText(ResumeCommand + "\r");
        _agents.Trace.Write($"[{Id}] resume: {ResumeCommand}");
        return true;
    }

    /// <summary>Second line: state and what the agent says it is doing, or the project. A detached tab is marked by an icon in the item, not in this text.</summary>
    public string Detail
    {
        get
        {
            if (Agent.Program != null) return Join(StateText, Agent.Summary, Project);
            if (NamingAsAgent) return AgentDetail();
            var state = StateText;
            var what = Project;
            var detail = state.Length == 0 ? what : what.Length == 0 ? state : $"{state} · {what}";
            return detail;
        }
    }

    /// <summary>The repository this tab works in (directory holding <c>.git</c>), else the directory's own name.</summary>
    public string Project
    {
        get
        {
            var cwd = WorkingDirectory;
            if (string.IsNullOrWhiteSpace(cwd))
            {
                return string.Empty;
            }

            if (_projectCache.TryGetValue(cwd, out var cached))
            {
                return cached;
            }

            var project = FindProjectName(cwd);
            _projectCache[cwd] = project;
            return project;
        }
    }

    public string StateText => !IsConnected ? "disconnected" : State switch
    {
        AgentState.Idle => "idle",
        AgentState.Working => "working",
        AgentState.Blocked => Agent.Program?.Kind switch
        {
            "permission" => "approval needed", "question" => "question", "auth" => "sign-in needed", _ => "needs you"
        },
        AgentState.Done => "done",
        AgentState.Error => "error",
        AgentState.Exited => "exited",
        _ => string.Empty,
    };

    /// <summary>One character for the harness, from its rule file; empty for shells.</summary>
    public string Glyph => IsAgent ? Agent.Rules.Glyph : string.Empty;

    /// <summary>
    /// The harness's vector icon (DESIGN.md §12.13): the rule file's own path data, else the
    /// theme's <c>Harness.Icon.&lt;id&gt;</c>, else <c>Harness.Icon.generic</c>; null for a
    /// shell, or when a rule's path data does not parse (the text glyph shows instead).
    /// </summary>
    public Geometry? IconGeometry
    {
        get
        {
            if (!IsAgent)
            {
                return null;
            }

            var rules = Agent.Rules;
            if (!string.IsNullOrWhiteSpace(rules.Icon))
            {
                try
                {
                    return Geometry.Parse(rules.Icon);
                }
                catch (FormatException)
                {
                    _agents.Trace.Write($"[{Id}] rule '{rules.Id}' has unparsable icon path data; using the text glyph");
                    return null;
                }
            }

            return Application.Current?.TryFindResource($"Harness.Icon.{rules.Id}") as Geometry
                   ?? Application.Current?.TryFindResource("Harness.Icon.generic") as Geometry;
        }
    }

    /// <summary>
    /// The second tone of a two-tone theme icon (<c>Harness.Icon.&lt;id&gt;.Muted</c>, drawn
    /// through the same transform at reduced opacity - the grey block of OpenCode's mark);
    /// null for a rule file's own icon, which has one tone, and for everything else.
    /// </summary>
    public Geometry? IconMutedGeometry
    {
        get
        {
            if (!IsAgent || !string.IsNullOrWhiteSpace(Agent.Rules.Icon))
            {
                return null;
            }

            return Application.Current?.TryFindResource($"Harness.Icon.{Agent.Rules.Id}.Muted") as Geometry;
        }
    }

    /// <summary>True when the text glyph should show: an agent tab without a usable vector icon.</summary>
    public bool ShowsTextGlyph => IsAgent && IconGeometry is null;

    /// <summary>
    /// What <c>settings.tabs</c> says about every tab item. Set by the window at start and on
    /// reload; static because the items are data templates over tabs, not over the window.
    /// </summary>
    internal static Core.Settings.TabSettings TabSettings { get; set; } = new();

    /// <summary>The harness mark shows on agent tabs unless <c>tabs.showHarnessGlyph</c> is off.</summary>
    public bool ShowsHarnessIcon => IsAgent && TabSettings.ShowHarnessGlyph;

    /// <summary>The second line (state · project) shows unless <c>tabs.twoLine</c> is off.</summary>
    public bool ShowsDetail => TabSettings.TwoLine;

    /// <summary>After display settings change: refresh names, details and visibility.</summary>
    internal void TabSettingsChanged()
    {
        Raise(nameof(ShowsHarnessIcon));
        Raise(nameof(ShowsDetail));
        RefreshLabelInputs();
        Raise(nameof(Detail));
        Raise(nameof(SidebarDetail));
    }

    /// <summary>The state's colour from the theme, for dots and badges.</summary>
    public Brush StateBrush => (Brush)Application.Current.FindResource(State switch
    {
        AgentState.Working => "State.Working",
        AgentState.Blocked => "State.Blocked",
        AgentState.Done => "State.Done",
        AgentState.Error => "State.Error",
        AgentState.Exited => "State.Exited",
        AgentState.Idle => "State.Idle",
        _ => "Text.Disabled",
    });

    /// <summary>Everything the hover should say: the shell's title, the directory, and why the state is what it is.</summary>
    public string Tooltip
    {
        get
        {
            var lines = new List<string> { Label };
            if (IsScratch) lines.Add($"Scratch terminal · restore: {Lifetime.Restore} · history: {Lifetime.History} · on exit: {Lifetime.OnExit}");
            if (IsOneShot) lines.Add(IsRunning ? "One-shot process" : $"One-shot process exited: {ExitCode?.ToString() ?? "launch failed"}");
            if (Floating) lines.Add("Shown floating — Hide keeps this tab running; Close tab terminates it");
            if (Alias is { } alias) lines.Add($"Alias: @{alias} (this open tab)");
            if (ShortcutHint.Length > 0) lines.Add($"Shortcuts: {ShortcutHint}");
            if (Badge?.Help is { Length: > 0 } help) lines.Add(help);
            if (!string.Equals(Title, Label, StringComparison.Ordinal)) lines.Add(Title);
            if (SessionTitle is { } sessionTitle && !string.Equals(sessionTitle, Label, StringComparison.Ordinal) && !string.Equals(sessionTitle, Title, StringComparison.Ordinal)) lines.Add(sessionTitle);
            if (!string.IsNullOrEmpty(WorkingDirectory))
            {
                lines.Add(WorkingDirectory);
            }

            if (IsMuted)
            {
                lines.Add("Muted: no notifications from this tab");
            }

            if (WatchText is { } watch)
            {
                lines.Add($"Watching for /{watch}/");
            }

            if (ChangesWhileAway is > 0 and var changed)
            {
                lines.Add($"{changed} file(s) changed while you were away (herd mode D lists them)");
            }

            if (IsAgent)
            {
                lines.Add($"{Agent.Rules.DisplayName} · {StateText} — {Agent.Explain}");
            }
            else if (State != AgentState.Unknown)
            {
                lines.Add($"{StateText} — {Agent.Explain}");
            }
            if (Agent.Program is { } program)
            {
                if (!string.IsNullOrEmpty(program.Title)) lines.Add(program.Title);
                if (!string.IsNullOrEmpty(program.Message)) lines.Add(program.Message);
            }

            if (_restoreNote is not null)
            {
                lines.Add(_restoreNote);
            }

            lines.Add($"Tab {NamingId[..8]}{(Agent.SessionId is { } session ? $" · session {session}" : string.Empty)}");

            return string.Join('\n', lines);
        }
    }

    /// <summary>The user says an agent runs here even though nothing recognised it. Cleared when a harness is detected.</summary>
    internal void MarkAsAgent()
    {
        _userOverride = true;
        ReevaluateHarness(DateTimeOffset.Now, "marked as agent by user");
    }

    /// <summary>The user says this is a plain shell; detection stays quiet until a different harness shows up.</summary>
    internal void MarkAsShell()
    {
        _userOverride = false;
        ReevaluateHarness(DateTimeOffset.Now, "marked as shell by user");
    }

    /// <summary>The rule files were reloaded: the same harness id now means the new rules; re-detect from what is known.</summary>
    internal void RulesReloaded()
    {
        var now = DateTimeOffset.Now;
        _harnessFromCommandline = _agents.Rules.DetectFromCommandline(Session.Descriptor.CommandLine);
        _harnessFromTitle = _agents.Rules.DetectFromTitle(_shellTitle);
        ReevaluateHarness(now, "rules reloaded", force: true);
        RaiseAgentProperties();
    }

    public double? Progress => Agent.Progress;

    public bool ProgressIndeterminate => Agent.ProgressIndeterminate;

    internal string ProgressEvidence
    {
        get
        {
            if (!IsConnected) return "unavailable · session host disconnected";
            var value = ProgressIndeterminate ? "animated" : Progress is { } fraction ? $"{fraction * 100:0}%" : "cleared";
            return Agent.ProgressSource switch
            {
                ProgressOrigin.LiveOutput => $"{value} · live output (OSC 9;4)",
                ProgressOrigin.Program => $"{value} · program status (OSC 7501)",
                ProgressOrigin.SessionHost => $"{(Agent.CurrentProgress == default ? "none" : value)} · session host",
                ProgressOrigin.History => $"{value} · retained history",
                ProgressOrigin.Reset => "none · reset by agent state or conversation change",
                _ when Session is Hosting.RemoteSession { ReplayTrimmed: true } => "none · history trimmed, no retained progress signal",
                _ => "none · no progress signal received",
            };
        }
    }

    public string? Summary => Agent.Summary;

    /// <summary>The viewport as last read through UI Automation, top to bottom; empty until the first snapshot.</summary>
    public IReadOnlyList<string> ScreenRows { get; private set; } = [];

    /// <summary>The last rows of <see cref="ScreenRows"/> joined, for the legacy text preview fallback.</summary>
    public string ScreenText { get; private set; } = string.Empty;

    /// <summary>
    /// Set while the legacy dashboard wants this tab's screen: snapshots then run for
    /// shells too, about once a second while output changes, regardless of settling.
    /// </summary>
    public bool ScreenWatched { get; set; }
    internal int TextPreviewReaders { get; private set; }
    internal void AddTextPreviewReader() => TextPreviewReaders++;
    internal void RemoveTextPreviewReader() => TextPreviewReaders = Math.Max(0, TextPreviewReaders - 1);

    /// <summary>"just now", "12 s ago", "3 min ago" — refreshed by the heartbeat.</summary>
    public string ActivityText { get; private set; } = string.Empty;

    /// <summary>Takes a snapshot as soon as possible, for a preview that cannot wait for the heartbeat.</summary>
    internal void RequestScreen()
    {
        if (!_disposed && !_snapshotBusy)
        {
            _ = SnapshotAsync(OutputVersion, DateTimeOffset.Now);
        }
    }

    /// <summary>Raised on the UI thread when the agent wants the user; the notification pipeline listens.</summary>
    public event Action<TerminalTab, AgentAttention>? AttentionRequested;

    /// <summary>Raised on the UI thread after every state transition.</summary>
    public event Action<TerminalTab, AgentTransition>? StateChanged;

    /// <summary>A scheduled first prompt was given up on (12.18); the window tells the user.</summary>
    public event Action<TerminalTab>? FirstPromptAbandoned;

    public TabSummary Summarize() => new(Id, Label, Harness, State.ToString(), Project, Agent.Explain);

    // ------------------------------------------------------------ ITab (12.16)

    /// <summary>The permission or question the integration says is open, with its id; null when none or unknown (12.17).</summary>
    public OpenRequest? OpenRequest { get; private set; }
    internal Core.Notifications.PendingAttention? RecoveredAttention { get; set; }

    /// <summary>An integration that has polled the command queue within this long is listening.</summary>
    private static readonly TimeSpan ListeningWindow = TimeSpan.FromSeconds(40);

    /// <summary>Whether the harness's integration is polling for commands right now - the exact channel.</summary>
    public bool IntegrationListening => IsConnected && (Session is Hosting.RemoteSession { Listening: true } || _agents.Commands?.IsListening(Id, ListeningWindow) == true);

    internal string? PromptBridge { get; private set; }
    internal long PromptRevision { get; private set; }
    internal event Action<string, PromptReceipt>? DeliveryReceipt;
    private string _deliveryHint = "";
    public string DeliveryHint
    {
        get => _deliveryHint;
        internal set { if (value != _deliveryHint) { _deliveryHint = value; Raise(nameof(DeliveryHint)); } }
    }

    private bool SendReply(string kind, string? request, string response, PromptBinding? binding = null)
    {
        if (!AcceptsInput) return false;
        if (Session is Hosting.RemoteSession { Listening: true } remote) return remote.Reply(kind, request, response, binding);
        return _agents.Commands?.Enqueue(Id, kind, request, response, prompt: binding) is not null;
    }

    internal bool SendComposerCommand(string kind, string id, string body, PromptBinding binding) =>
        binding.SessionId == SessionId && binding.Bridge == PromptBridge && IntegrationListening && SendReply(kind, id, body, binding);

    public ReplyChannel ReplyChannel
    {
        get
        {
            if (!IsAgent || !AcceptsInput || ProgramWaiting)
            {
                return ReplyChannel.None;
            }

            if (IntegrationListening)
            {
                return ReplyChannel.Integration;
            }

            return Agent.Rules.Answers is { Approve: not null } ? ReplyChannel.Keys : ReplyChannel.TypedText;
        }
    }

    /// <summary>
    /// Approve or deny (12.17): through the integration's queue when it listens (the plugin
    /// answers OpenCode's own permission API), else the rule file's keystrokes. False when
    /// neither can do it - the caller falls back to free text or to visiting the tab.
    /// </summary>
    public bool Answer(bool approve)
    {
        if (!IsAgent || !AcceptsInput || ProgramWaiting)
        {
            return false;
        }

        if (IntegrationListening)
        {
            var kind = OpenRequest?.Kind == "question" ? "question" : "permission";
            if (kind == "question")
            {
                // A question has no yes/no; the harness decides what an empty or "no" answer means.
                if (!SendReply("question", OpenRequest?.Id, approve ? "yes" : "no")) return false;
            }
            else
            {
                if (!SendReply("permission", OpenRequest?.Id, approve ? "approve" : "deny")) return false;
            }

            _agents.Trace.Write($"[{Id}] reply via integration: {(approve ? "approve" : "deny")} {OpenRequest?.Kind ?? "permission"} {OpenRequest?.Id}");
            return true;
        }

        var keys = approve ? Agent.Rules.Answers?.Approve : Agent.Rules.Answers?.Deny;
        if (string.IsNullOrEmpty(keys))
        {
            return false;
        }

        SendText(System.Text.RegularExpressions.Regex.Unescape(keys));
        _agents.Trace.Write($"[{Id}] reply via keys: {(approve ? "approve" : "deny")} -> {keys}");
        return true;
    }

    /// <summary>Free text as the reply (12.17): a question's answer or a prompt through the integration when it listens, else typed with Enter.</summary>
    public void Reply(string text)
    {
        if (!AcceptsInput) return;
        if (IntegrationListening)
        {
            var kind = OpenRequest?.Kind == "question" ? "question" : "prompt";
            if (!SendReply(kind, kind == "question" ? OpenRequest?.Id : null, text)) return;
            _agents.Trace.Write($"[{Id}] reply via integration ({kind}): {text.ReplaceLineEndings(" ")}");
            return;
        }

        Paste(text);
        SendText("\r");
        _agents.Trace.Write($"[{Id}] reply typed: {text.ReplaceLineEndings(" ")}");
    }
    /// <summary>The rule set in force: the harness's, or the generic one for a shell.</summary>
    public AgentRuleSet Rules => Agent.Rules;

    public DateTimeOffset? AttentionSince => Agent.AttentionSince;

    public DateTimeOffset? LastActivity => Agent.LastActivity;

    public string Explain => Agent.Explain;

    public string? SessionId => Agent.SessionId;

    /// <summary>Extension state carried by the tab and saved with the session (<see cref="Core.Extensibility.ITab.Properties"/>).</summary>
    public IDictionary<string, string> Properties { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Muted by the triage extension: its notifications are dropped (12.17). Read by the tab items for the glyph.</summary>
    public bool IsMuted => Properties.TryGetValue("triage.muted", out var muted) && muted == "true";

    /// <summary>The triage extension's watch pattern, for the tooltip; null when none.</summary>
    public string? WatchText => Properties.TryGetValue("triage.watch", out var watch) && watch.Length > 0 ? watch : null;

    /// <summary>Files the agent changed in its repository since the tab was last looked at (12.19), counted by the changes extension; 0 when none.</summary>
    public int ChangesWhileAway => Properties.TryGetValue("git.changes", out var count) && int.TryParse(count, out var n) ? n : 0;

    public bool HasChangesWhileAway => ChangesWhileAway > 0;

    /// <summary>An extension changed <see cref="Properties"/>; the derived properties re-read.</summary>
    internal void PropertiesChanged()
    {
        Raise(nameof(IsMuted));
        Raise(nameof(WatchText));
        Raise(nameof(ChangesWhileAway));
        Raise(nameof(HasChangesWhileAway));
        Raise(nameof(Tooltip));
    }
    void Core.Extensibility.ITab.RequestScreen() => RequestScreen();

    // ------------------------------------------------------------- lifecycle

    private void InitializeAgent(AgentServices agents, string commandLine)
    {
        _agents = agents;
        _harnessFromCommandline = agents.Rules.DetectFromCommandline(commandLine);

        var rules = agents.Rules.Find(_harnessFromCommandline) ?? agents.Rules.Generic;
        var isAgent = _harnessFromCommandline is not null || agents.Detection.TreatUnknownAsAgent;
        Harness = _harnessFromCommandline;

        Agent = new AgentStateMachine(rules, isAgent);
        Agent.Transitioned += OnTransition;
        Agent.AttentionRequested += a => AttentionRequested?.Invoke(this, a);

        _stream.Signal += OnSignal;

        agents.Trace.Write($"[{Id}] tab created profile='{Profile.Name}' commandline='{commandLine}' harness={Harness ?? "-"} agent={isAgent}");
    }

    /// <summary>Whether the user can see this tab right now: it is the active tab and the window is in the foreground.</summary>
    public bool IsFocused => _viewed;

    internal void SetViewed(bool viewed)
    {
        if (_viewed == viewed)
        {
            return;
        }

        _viewed = viewed;
        Raise(nameof(IsFocused));
        Agent.SetViewed(viewed, DateTimeOffset.Now);
        RaiseAgentProperties();
    }

    /// <summary>
    /// The window's 500 ms heartbeat: lets the quiet timer run, takes a screen snapshot when
    /// output has settled, and asks the process tree what is running when output changed.
    /// </summary>
    internal void Heartbeat(DateTimeOffset now)
    {
        if (_disposed)
        {
            return;
        }

        var before = Agent.State;
        Agent.Tick(now);
        if (Agent.State != before)
        {
            RaiseAgentProperties();
        }

        var activity = Agent.LastActivity is { } last ? Ago(now - last) : string.Empty;
        if (activity != ActivityText)
        {
            ActivityText = activity;
            Raise(nameof(ActivityText));
        }

        var version = OutputVersion;

        if (_pendingResume is { } resume)
        {
            // The shell has printed its prompt (first output happened) and has been quiet for a
            // second: typing now lands on the prompt, not into a banner mid-print. If the shell
            // never says anything, give up rather than type into the void - after 45 s, because
            // the shell that matters most here is the one starting right after a sign-in, when
            // profiles load slowly behind a dozen other start-ups.
            var lastOutputTicks = Volatile.Read(ref _lastOutputTicks);
            var quiet = lastOutputTicks != 0 && now - new DateTimeOffset(lastOutputTicks, TimeSpan.Zero) >= TimeSpan.FromSeconds(1);
            var waited = now - _resumeScheduledAt;
            if (HasStarted && IsRunning && quiet && waited >= TimeSpan.FromSeconds(1.5))
            {
                _pendingResume = null;
                SendText(resume + "\r");
                RefreshLabelInputs();
                _agents.Trace.Write($"[{Id}] resumed after {waited.TotalSeconds:F1}s: {resume}");
            }
            else if (waited > TimeSpan.FromSeconds(45) || (HasStarted && !IsRunning))
            {
                _pendingResume = null;
                _agents.Trace.Write($"[{Id}] resume abandoned: shell not ready in time");
            }
        }

        if (_pendingPrompt is { } prompt && _pendingResume is null)
        {
            // Ready for a prompt: the agent is detected and not busy. Done says so outright. Idle
            // does too - unless the harness's rules know what idle looks like (opencode's composer,
            // copilot's "? for shortcuts"), in which case only that evidence or the integration's
            // report counts, not "quiet for a while": a TUI's boot has quiet gaps between its
            // splash and its composer (measured: 2 s or more at +2.5 s, composer at +8 s), and a
            // prompt appended into the gap is dropped - the plugin polls from the moment the
            // server loads, so "the integration is listening" is no readiness signal either. The
            // marker is looked for on the whole screen, not the rules' bottom rows: OpenCode's
            // home screen centres its composer, 35 rows up on a tall terminal. A harness with no
            // idle rules says nothing while it waits for input (Unknown): there, two quiet
            // seconds of its own output is the best there is. Never into a Working or Blocked agent.
            var waited = now - _promptScheduledAt;
            var promptLastOutput = Volatile.Read(ref _lastOutputTicks);
            var quietFor = promptLastOutput == 0 ? TimeSpan.Zero : now - new DateTimeOffset(promptLastOutput, TimeSpan.Zero);
            var knowsIdle = Agent.Rules.KnowsIdle;
            var markerOnScreen = knowsIdle && Agent.Rules.Screen.MatchingLine(ScreenRows, AgentState.Idle) is not null;
            var settled = State == AgentState.Done
                          || (State == AgentState.Idle && (!knowsIdle || Agent.ExplicitIdle || markerOnScreen))
                          || (State == AgentState.Unknown && (knowsIdle ? markerOnScreen : quietFor >= TimeSpan.FromSeconds(2)));
            if (IsAgent && IsRunning && settled && waited >= TimeSpan.FromSeconds(1))
            {
                _pendingPrompt = null;
                FirstPromptDelivered = true;
                Reply(prompt);
                _agents.Trace.Write($"[{Id}] first prompt delivered after {waited.TotalSeconds:F1}s via {(IntegrationListening ? "integration" : "paste")} (state {State})");
            }
            else if (waited > TimeSpan.FromSeconds(90) || (HasStarted && !IsRunning))
            {
                _pendingPrompt = null;
                _agents.Trace.Write($"[{Id}] first prompt abandoned: the agent did not become idle in time");
                FirstPromptAbandoned?.Invoke(this);
            }
        }

        if (!_snapshotBusy && version != _snapshotVersion)
        {            var sinceOutput = now - new DateTimeOffset(Volatile.Read(ref _lastOutputTicks), TimeSpan.Zero);
            var sinceSnapshot = now - _lastSnapshotAt;

            // Agents: wait for output to settle, so a prompt is read whole. Watched screens
            // (cards, previews): a steady once-a-second refresh while output flows.
            var agentDue = IsAgent &&
                           sinceOutput >= TimeSpan.FromMilliseconds(_agents.Detection.SnapshotDebounceMs) &&
                           sinceSnapshot >= TimeSpan.FromMilliseconds(_agents.Detection.SnapshotMinIntervalMs);
            var watchedDue = (ScreenWatched || TextPreviewReaders > 0) && sinceSnapshot >= TimeSpan.FromSeconds(1);

            if (agentDue || watchedDue)
            {
                _ = SnapshotAsync(version, now);
            }
        }

        // Probe when output changed — a new program is the usual reason — and periodically
        // while an integration is authoritative, because the release rule needs to notice
        // a harness process that has gone without any further output.
        // Notice a nested Vim entering or leaving the alternate screen on the
        // next heartbeat. Keep process enumeration off the keyboard input path.
        var watchEditor = _agents.DetectVim && _viewed && !_vimRoot;
        var editorChange = watchEditor && AlternateScreen != _lastProbedAlternate;
        var probeDue = version != _probeVersion || _integrationMissingProbes > 0 || _harnessFromIntegration is not null || watchEditor && _vimChild;
        if (!_probeBusy && (_harnessFromCommandline is null || watchEditor) && IsRunning &&
            (editorChange || probeDue && now - _lastProbeAt >= TimeSpan.FromMilliseconds(_agents.Detection.ProcessProbeIntervalMs)) &&
            Session.ProcessId is { } pid)
        {
            _ = ProbeProcessesAsync(pid, version, now);
        }

        // The directory, from the shell process itself, when the shell never says (§12.14):
        // two seconds after output (a `cd` prints a prompt), ten seconds otherwise.
        if (_agents.Detection.CwdFromProcess && !_directory.HasSessionDirectory && !_cwdProbeBusy && !_cwdProbeDenied && IsRunning && Session.ProcessId is { } shellPid)
        {
            var interval = version != _cwdProbeVersion ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(10);
            if (now - _lastCwdProbeAt >= interval)
            {
                _ = ProbeCwdAsync(shellPid, version, now);
            }
        }
    }

    private async Task ProbeCwdAsync(int pid, long version, DateTimeOffset now)
    {
        _cwdProbeBusy = true;
        _cwdProbeVersion = version;
        _lastCwdProbeAt = now;
        var revision = _directory.Revision;
        try
        {
            var rootImage = RootImageName();
            var target = await Task.Run(() =>
            {
                var entries = ProcessTree.DescendantEntries(pid);
                return ShellCwdTarget.Pick((uint)pid, rootImage, entries.Select(e => (e.Pid, e.ParentPid, e.Image)).ToList());
            });

            if (_disposed)
            {
                return;
            }

            // The root shell announces its own directory: nothing to probe for it. (A nested
            // shell below it is another matter - it is probed as long as it is the deepest.)
            var aboutRoot = target.Pid == (uint)pid;
            if (aboutRoot && AnnouncesDirectory)
            {
                return;
            }

            string? cwd;
            string via;
            if (target.Source == CwdSource.Prompt)
            {
                // PowerShell: the process directory never moves; the prompt line on screen does.
                var rows = await _agents.Screen.ReadRowsAsync(TerminalHwnd);
                if (_disposed || rows is null)
                {
                    return;
                }

                cwd = PromptPath.FromScreen(rows);
                via = $"prompt line of {target.Image} ({target.Pid})";
                if (cwd is not null && !Directory.Exists(cwd))
                {
                    // A prompt-looking row naming a directory that is not there is not a prompt.
                    return;
                }
            }
            else
            {
                cwd = await Task.Run(() => ProcessCwd.Read(target.Pid));
                via = $"process {target.Image} ({target.Pid})";
                if (_disposed || revision != _directory.Revision)
                {
                    return;
                }

                if (cwd is null && aboutRoot)
                {
                    // The root shell could not be read: elevated, or gone. No point asking again
                    // every two seconds; a shell that announces itself still works.
                    _cwdProbeDenied = true;
                    _agents.Trace.Write($"[{Id}] cwd: cannot read the shell process's directory (elevated?); giving up on the probe for this tab");
                    return;
                }
            }

            if (cwd is not null)
            {
                ApplyProbedWorkingDirectory(cwd, via, aboutRoot, revision);
            }
        }
        finally
        {
            _cwdProbeBusy = false;
        }
    }

    /// <summary>The shell's image name from the launch command line (<c>pwsh</c> from <c>"C:\…\pwsh.exe" -NoLogo</c>).</summary>
    private string RootImageName()
    {
        var program = Core.Settings.SessionRestore.FirstToken(Session.Descriptor.CommandLine).Trim('"');
        var name = Path.GetFileNameWithoutExtension(program);
        return name.Length == 0 ? "shell" : name;
    }

    /// <summary>A hook or plugin spoke about this tab. Called on the UI thread.</summary>
    internal void ApplyReport(IntegrationReport report)
    {
        if (report.Receipt is { } receipt)
        {
            if (report.PromptBridge is { } bridge) DeliveryReceipt?.Invoke(bridge, receipt);
            return;
        }
        var now = DateTimeOffset.Now;
        // Stale reports must not change titles, resume targets, requests or harness rules.
        if (!report.Advisory && !Agent.AcceptsReport(report.Source, report.Seq)) return;
        if (report.Advisory && (Agent.State == AgentState.Exited || Agent.Authority == AgentAuthority.Integration)) return;
        if (!report.MetadataOnly) RecoveredAttention = null;

        if (report.Release || report.State == AgentState.Exited && !report.MetadataOnly)
        {
            if (Agent.AuthoritySource is { } owner && !string.Equals(owner, report.Source, StringComparison.OrdinalIgnoreCase)) return;
            PromptBridge = null;
            PromptRevision++;
            OpenRequest = null;
            Agent.OnRelease(report.Source, now);
            ReleaseDirectory(report.Source);
            if (report.State == AgentState.Exited && _harnessFromIntegration is not null)
            {
                // The harness said goodbye: the tab is a shell again once its process is gone; the
                // probe confirms.
                _harnessFromIntegration = null;
                ReevaluateHarness(now, $"released by {report.Source}");
            }
        }
        else
        {
            var previousSession = Agent.SessionId;
            if (report.Harness is { } harness && harness != _harnessFromIntegration)
            {
                _harnessFromIntegration = harness;
                ReevaluateHarness(now, $"reported by {report.Source}");
            }

            if (report.Advisory)
            {
                Agent.OnAdvisory(report.Source, report.State, report.Message, report.Summary, report.SessionId, now, report.SessionTitle, report.SessionKnown);
            }
            else
            {
                Agent.OnReport(report.Source, report.Seq, report.State, report.Message, report.Summary, report.SessionId, now, report.SessionTitle, report.SessionKnown, report.MetadataOnly);
            }

            var previousDirectory = WorkingDirectory;
            _directory.Report(report.Source, Agent.SessionId, report.WorkingDirectory);
            DirectoryObservationCompleted(previousDirectory, report.Source);

            if (previousSession != Agent.SessionId) { OpenRequest = null; PromptRevision++; }
            if (!report.Advisory && PromptBridge != report.PromptBridge) { PromptBridge = report.PromptBridge; PromptRevision++; }

            // The request a reply would name (12.17): kept while the integration says blocked, gone when it moves on.
            if (!report.MetadataOnly) OpenRequest = report.State == AgentState.Blocked && report.RequestId is { Length: > 0 }
                ? new OpenRequest(report.RequestId, report.RequestKind ?? "permission", report.Message, now)
                : report.State == AgentState.Blocked ? OpenRequest : null;
            // Whatever resumes this session: the integration's own command, else the rule file's
            // pattern with the id filled in. Kept for restore and for `tab.resume`.
            var sessionId = Agent.SessionId;
            var resume = report.ResumeCommand
                ?? (sessionId is not null && Agent.Rules.ResumeCommand is { } pattern ? pattern.Replace("{sessionId}", sessionId, StringComparison.Ordinal) : null);
            if ((resume is not null || report.SessionKnown) && resume != ResumeCommand)
            {
                ResumeCommand = resume;
                Raise(nameof(ResumeCommand));
            }
        }

        _agents.Trace.Write($"[{Id}] report source={report.Source} seq={report.Seq} state={report.State} -> {Agent.State} ({Agent.Explain})");
        RaiseAgentProperties();
    }

    // -------------------------------------------------------------- evidence

    internal ShellCommands ShellCommands { get; } = new();
    internal bool ProgramWaiting => Agent.Program?.State == AgentState.Blocked;

    /// <summary>I/O thread: a chunk arrived. Coalesced into one UI-thread drain per burst.</summary>
    private void NoteOutput()
    {
        Volatile.Write(ref _lastOutputTicks, DateTime.UtcNow.Ticks);
        Volatile.Write(ref _outputPending, 1);
        ScheduleDrain();
    }

    /// <summary>I/O thread: a bell, notification, progress or prompt mark.</summary>
    private void OnSignal(TerminalSignal signal)
    {
        if (signal.Kind is TerminalSignalKind.ProgramQuery or TerminalSignalKind.ProgramResume) return; // host only
        if (Session is Hosting.RemoteSession { Replaying: true })
        {
            // Older hosts have no progress snapshot. Fold just the last OSC
            // into display state, including a clear. Never enqueue old events.
            if (signal.Kind == TerminalSignalKind.Progress)
                _replayedProgress = TerminalProgress.FromOsc(signal.State, signal.Percent);
            return;
        }
        _signals.Enqueue(signal);
        ScheduleDrain();
    }

    private void SessionStarted()
    {
        if (_disposed) return;
        // The pipe orders this callback after the restored conversation and
        // before new live output. A host snapshot (even a clear) always wins.
        if (Session is Hosting.RemoteSession { IsRunning: true } remote)
        {
            if (remote.InitialProgress is { } current) RestoreProgress(current, ProgressOrigin.SessionHost);
            else if (_replayedProgress is { } retained) RestoreProgress(retained, ProgressOrigin.History);
            if (remote.InitialPrograms != null || remote.InitialCommand != null)
            {
                Agent.RestorePrograms(remote.InitialPrograms, remote.InitialCommand, DateTimeOffset.Now);
                RaiseAgentProperties();
            }
        }
        Raise(nameof(IsRunning));
        InputAvailabilityChanged();
    }

    private void RestoreProgress(TerminalProgress line, ProgressOrigin source)
    {
        if (!Agent.RestoreProgress(line, source)) return;
        Raise(nameof(Progress));
        Raise(nameof(ProgressIndeterminate));
        _agents.Trace.Write($"[{Id}] progress: {ProgressEvidence}");
    }

    private void ScheduleDrain()
    {
        if (Interlocked.Exchange(ref _drainScheduled, 1) == 0)
        {
            _dispatcher.BeginInvoke(Drain, DispatcherPriority.Background);
        }
    }

    private void Drain()
    {
        Volatile.Write(ref _drainScheduled, 0);
        if (_disposed)
        {
            return;
        }

        var before = (Agent.State, Agent.Progress, Agent.ProgressIndeterminate, Agent.Summary, Agent.Program);
        if (Interlocked.Exchange(ref _outputPending, 0) == 1)
        {
            Agent.OnOutput(new DateTimeOffset(Volatile.Read(ref _lastOutputTicks), TimeSpan.Zero).ToLocalTime());
        }

        while (_signals.TryDequeue(out var signal))
        {
            switch (signal.Kind)
            {
                case TerminalSignalKind.Program:
                    Agent.OnProgramStatus(signal.Program!, signal.At);
                    break;
                case TerminalSignalKind.Reset:
                    Agent.OnTerminalReset(signal.At);
                    break;
                case TerminalSignalKind.Bell:
                    Agent.OnBell(signal.At);
                    break;
                case TerminalSignalKind.Notification:
                    Agent.OnNotification(signal.Title, signal.Body ?? string.Empty, signal.At);
                    break;
                case TerminalSignalKind.Progress:
                    Agent.OnProgress(signal.State, signal.Percent, signal.At);
                    break;
                case TerminalSignalKind.PromptMark:
                    ShellCommands.Mark(signal, WorkingDirectory);
                    Agent.OnPromptMark(signal.Mark, signal.At, signal.ExitCode);
                    break;
            }

            _agents.Trace.Write($"[{Id}] signal {signal.Kind}{(signal.Kind == TerminalSignalKind.Progress ? $" state={signal.State} pct={signal.Percent}" : signal.Kind == TerminalSignalKind.PromptMark ? $" mark={signal.Mark}" : string.Empty)} -> {Agent.State}");
        }

        if (before != (Agent.State, Agent.Progress, Agent.ProgressIndeterminate, Agent.Summary, Agent.Program))
        {
            RaiseAgentProperties();
        }
    }

    /// <summary>UI thread: the OSC title changed. Both a harness clue and a state clue.</summary>
    private void OnTitleChanged(string title)
    {
        var now = DateTimeOffset.Now;
        var fromTitle = _agents.Rules.DetectFromTitle(title);
        if (fromTitle != _harnessFromTitle)
        {
            _harnessFromTitle = fromTitle;
            ReevaluateHarness(now, $"title '{title}'");
        }

        Agent.OnTitle(title, now);
        if (IsAgent && (fromTitle is not null || TerminalTaskTitle is not null)) Agent.ClearSeededTitle();
        RaiseAgentProperties();
    }

    private async Task SnapshotAsync(long version, DateTimeOffset now)
    {
        _snapshotBusy = true;
        _snapshotVersion = version;
        _lastSnapshotAt = now;
        try
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var rows = await _agents.Screen.ReadRowsAsync(TerminalHwnd);
            if (_disposed || rows is null)
            {
                return;
            }

            ScreenRows = rows;
            ScreenText = string.Join('\n', rows.Skip(Math.Max(0, rows.Count - 14)));
            Raise(nameof(ScreenRows));
            Raise(nameof(ScreenText));

            if (!IsAgent)
            {
                return;
            }

            var before = Agent.State;
            Agent.OnScreen(rows, DateTimeOffset.Now);
            _agents.Trace.Write($"[{Id}] snapshot {rows.Count} rows in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms -> {Agent.State}{(Agent.State != before ? $" ({Agent.Explain})" : string.Empty)}");
            RaiseAgentProperties();
        }
        finally
        {
            _snapshotBusy = false;
        }
    }

    private async Task ProbeProcessesAsync(int pid, long version, DateTimeOffset now)
    {
        _probeBusy = true;
        _lastProbedAlternate = AlternateScreen;
        _probeVersion = version;
        _lastProbeAt = now;
        try
        {
            var images = await Task.Run(() => ProcessTree.Descendants(pid));
            if (_disposed)
            {
                return;
            }

            string? found = null;
            foreach (var image in images)
            {
                if (_agents.Rules.DetectFromProcess(image) is { } id)
                {
                    found = id;
                    break;
                }
            }

            if (!images.SequenceEqual(_lastImages, StringComparer.OrdinalIgnoreCase))
            {
                _lastImages = images;
                _vimChild = images.Any(Core.Input.KeyProfile.IsVim);
                _agents.Trace.Write($"[{Id}] processes below shell: [{string.Join(", ", images)}] -> {found ?? "-"}");
            }

            // An explicit agent launch used this probe only for editor detection.
            if (_harnessFromCommandline is not null) return;
            if (found != _harnessFromProcess)
            {
                _harnessFromProcess = found;
                ReevaluateHarness(DateTimeOffset.Now, $"processes [{string.Join(", ", images)}]");
            }

            ReleaseIntegrationIfGone(images);
        }
        finally
        {
            _probeBusy = false;
        }
    }

    /// <summary>
    /// An integration has no exit event we can rely on (<c>opencode run</c> just ends; a TUI
    /// is quit), so its word — and the harness identity it gave the tab — stands only while
    /// a process of its harness still runs below the shell. Two consecutive probes without
    /// one (five seconds) hand the tab back to the detector; an unseen Done survives that.
    /// </summary>
    private void ReleaseIntegrationIfGone(IReadOnlyList<string> images)
    {
        if (_harnessFromIntegration is null || _agents.Rules.Find(_harnessFromIntegration) is not { Detect.Process.Length: > 0 } rules)
        {
            _integrationMissingProbes = 0;
            return;
        }

        var present = images.Any(image => rules.Detect.Process.Any(p => string.Equals(p, image, StringComparison.OrdinalIgnoreCase)));
        if (present)
        {
            _integrationMissingProbes = 0;
            return;
        }

        if (++_integrationMissingProbes < 2)
        {
            return;
        }

        _integrationMissingProbes = 0;
        var now = DateTimeOffset.Now;
        if (Agent.Authority == AgentAuthority.Integration && Agent.AuthoritySource is { } source)
        {
            Agent.OnRelease(source, now);
            PromptBridge = null;
            PromptRevision++;
            OpenRequest = null;
            _agents.Trace.Write($"[{Id}] released {source}: no {rules.Id} process below the shell");
        }

        _harnessFromIntegration = null;
        ReleaseDirectory();
        ReevaluateHarness(now, $"{rules.Id} process gone");
        RaiseAgentProperties();
    }

    /// <summary>
    /// The harness in force is the most trustworthy clue available: an integration's own
    /// word, then the launch command line, then a known process below the shell, then the
    /// title. Switching rules clears agent evidence when the tab becomes a shell again.
    /// </summary>
    private void ReevaluateHarness(DateTimeOffset now, string trigger, bool force = false)
    {
        var id = _harnessFromIntegration ?? _harnessFromCommandline ?? _harnessFromProcess ?? _harnessFromTitle;

        // A detected harness outranks the user's earlier "this is a shell"; the override is
        // for tabs detection cannot read, not a way to silence a recognised agent.
        if (id is not null && id != Harness)
        {
            _userOverride = null;
        }

        var isAgent = _userOverride ?? (id is not null || _agents.Detection.TreatUnknownAsAgent);

        if (!force && id == Harness && isAgent == IsAgent)
        {
            return;
        }

        if (id != Harness || isAgent != IsAgent) { PromptRevision++; PromptBridge = null; }
        if (!isAgent || Harness is not null && id != Harness) ReleaseDirectory();
        Harness = id;
        var rules = _agents.Rules.Find(id) ?? _agents.Rules.Generic;
        Agent.SetRules(rules, isAgent, now);

        if (isAgent && _shellTitle is { } title)
        {
            // Title rules never ran while this was a shell; the current title is evidence now.
            Agent.OnTitle(title, now);
        }

        _agents.Trace.Write($"[{Id}] harness={id ?? "-"} agent={isAgent} rules={rules.Id} via {trigger}");
        Raise(nameof(Harness));
        Raise(nameof(IsAgent));
        Raise(nameof(Glyph));
        Raise(nameof(IconGeometry));
        Raise(nameof(ShowsTextGlyph));
        Raise(nameof(ShowsHarnessIcon));
        RaiseAgentProperties();
    }

    private void OnTransition(AgentTransition transition)
    {
        _agents.Trace.Write($"[{Id}] {transition.From} -> {transition.To}: {transition.Reason}");
        if (_history.Count >= 40)
        {
            _history.RemoveAt(0);
        }

        _history.Add(transition);
        StateChanged?.Invoke(this, transition);
    }

    private string? _reportedSession;
    private void RaiseAgentProperties()
    {
        if (_reportedSession != SessionId)
        {
            _reportedSession = SessionId;
            Raise(nameof(SessionId));
        }
        Raise(nameof(State));
        Raise(nameof(StateText));
        Raise(nameof(StateBrush));
        Raise(nameof(NeedsAttention));
        Raise(nameof(Unread));
        RefreshLabelInputs();
        Raise(nameof(SessionTitle));
        Raise(nameof(Detail));
        Raise(nameof(SidebarDetail));
        Raise(nameof(Tooltip));
        Raise(nameof(Progress));
        Raise(nameof(ProgressIndeterminate));
        Raise(nameof(Summary));
    }

    internal static string FindProjectName(string cwd)
    {
        try
        {
            if (Core.Git.GitRepository.FindRoot(cwd) is { } root)
            {
                return new DirectoryInfo(root).Name;
            }

            var dir = new DirectoryInfo(cwd);
            return dir.Name.Length > 0 ? dir.Name : cwd;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return cwd;
        }
    }

    private static string Ago(TimeSpan age)
    {
        if (age < TimeSpan.FromSeconds(3))
        {
            return "just now";
        }

        if (age < TimeSpan.FromMinutes(1))
        {
            return $"{(int)age.TotalSeconds} s ago";
        }

        if (age < TimeSpan.FromHours(1))
        {
            return $"{(int)age.TotalMinutes} min ago";
        }

        return age < TimeSpan.FromDays(1) ? $"{(int)age.TotalHours} h ago" : $"{(int)age.TotalDays} d ago";
    }
}
