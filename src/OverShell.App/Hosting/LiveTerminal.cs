using System.Threading.Channels;
using OverShell.App.Agents;
using OverShell.App.Terminal;
using OverShell.App.Terminal.ConPty;
using OverShell.Core.Agents;
using OverShell.Core.Integrations;
using OverShell.Core.Notifications;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

/// <summary>Lives exclusively in the background process. A UI subscription owns no OS handles.</summary>
internal sealed partial class LiveTerminal : IDisposable
{
    private readonly Lock _gate = new();
    private readonly TerminalJournal _journal = new();
    private readonly HashSet<Outbox> _views = [];
    private readonly ConPtySession _session;
    private readonly Channel<Packet> _input = Channel.CreateBounded<Packet>(4096);
    private readonly IntegrationEndpoint _endpoint;
    private readonly TerminalStreamState _stream = new();
    private readonly AgentStateMachine _agent;
    private readonly AttentionLedger _notices = new();
    private readonly AgentRules _rules;
    private IntegrationReport? _latest;
    private bool _listening;
    private bool _disposed;
    private int _absentProbes;
    private bool _probing;
    private long _nextProbe;
    private Packet? _started, _exited;
    private LiveTab _tab;
    private bool _released;
    private bool? _atPrompt;
    public long JournalBytes => _journal.Bytes;
    public long DiskBytes => _journal.DiskBytes;
    public void Budget(int units, int diskMiB, string directory) { lock (_gate) _journal.Configure(units, diskMiB, directory); }
    private int _changed = 1;
    public bool TakeChange() => Interlocked.Exchange(ref _changed, 0) != 0;

    public LiveTerminal(LiveTab tab, SessionDescriptor descriptor, AgentRules rules, ProgramResumeStore? store = null)
    {
        _tab = tab;
        Id = tab.Id;
        _rules = rules;
        var rule = rules.Find(rules.DetectFromCommandline(descriptor.CommandLine));
        _agent = new AgentStateMachine(rule ?? rules.Generic, rule is not null);
        _agent.SetViewed(tab.Viewed, DateTimeOffset.Now);
        _stream.Signal += Signal;

        // A child keeps its original environment for life, even when moved to another instance.
        // Scope its report / command endpoint to this terminal; UI control stays with the window.
        _endpoint = new() { SourceBlock = Id };
        _endpoint.ReportReceived += Report;
        _endpoint.Start();
        string? token = null;
        if (store != null && descriptor.AllowProgramResume && !tab.OneShot && !tab.Controlled && ProgramResumeStore.Available)
        {
            token = ProgramResumeProtocol.CreateToken();
            _resumeProtocol = new(token);
            _resumeStore = store;
        }
        _session = new ConPtySession(descriptor with { Environment = _endpoint.EnvironmentFor(Id) }, token);
        if (descriptor.Preamble is { } text) _journal.Append(text);
        _session.Started += (_, _) =>
        {
            lock (_gate) Broadcast(_started = new("started", Id, _session.EnvironmentSource, Pid: _session.ProcessId));
        };
        _session.OutputReceived += (_, chunk) =>
        {
            lock (_gate)
            {
                if (_disposed) return;
                // The fixed 7501 reply must enter the input queue before any
                // view can see (and answer) a following DA1 in this same read.
                _stream.Observe(chunk);
                _journal.Append(chunk);
                Broadcast(new("output", Id, chunk));
                _agent.OnOutput(DateTimeOffset.Now);
            }
        };
        _session.Exited += (_, _) =>
        {
            lock (_gate)
            {
                _agent.OnExit(_session.ExitCode, DateTimeOffset.Now);
                Broadcast(_exited = new("exited", Id, X: _session.ExitCode));
                Interlocked.Exchange(ref _changed, 1);
            }
        };
    }

    public string Id { get; }
    public EndpointInfo? Control { set => _endpoint.AttachedWindow = value; }
    public Func<IReadOnlyList<TabSummary>>? Summary { set => _endpoint.TabsProvider = value; }
    public bool Running => _session.IsRunning;
    public bool Waiting
    {
        get
        {
            lock (_gate) return _agent.Authority != AgentAuthority.Detector || _views.Count == 0 || _exited is not null
                ? _agent.State is AgentState.Blocked or AgentState.Error : _tab.Status is "Blocked" or "Error";
        }
    }
    public void Start(int columns, int rows)
    {
        _session.Start(columns, rows);
        _ = Task.Run(ConsumeInput);
    }

    // Never block the session manager or output draining on synchronous ConPTY writes.
    private async Task ConsumeInput()
    {
        await foreach (var input in _input.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (input.Kind == "resize") _session.Resize(input.X!.Value, input.Y!.Value);
            else _session.WriteInput(input.Text);
        }
    }

    public bool Input(Packet packet)
    {
        // Invalidate a known prompt before dispatch. Shell built-ins can run
        // silently and never appear in a process-tree snapshot. Ignore terminal
        // replies and focus notices; a paste ending in Enter is still input.
        if (packet.Kind == "input" && packet.Text is { Length: > 0 } text &&
            (text[0] != '\u001b' || text.AsSpan().IndexOfAny('\r', '\n') >= 0 || text.StartsWith("\u001b[200~", StringComparison.Ordinal)))
        {
            lock (_gate) if (_atPrompt != null) _atPrompt = false;
        }
        return _input.Writer.TryWrite(packet);
    }

    public void Reply(TabCommand command) => _endpoint.Commands.Enqueue(Id, command.Kind, command.RequestId, command.Response, prompt: command.Prompt);

    public void Update(LiveTab tab)
    {
        lock (_gate)
        {
            if (_latest is null && tab.Saved.Harness != _tab.Saved.Harness)
                _agent.SetRules(_rules.Find(tab.Saved.Harness) ?? _rules.Generic, tab.Saved.Harness is not null, DateTimeOffset.Now);
            _agent.SetViewed(tab.Viewed, DateTimeOffset.Now);
            // A pre-shortcut UI has no such field. Only an explicit empty array
            // removes the live assignments. Nothing goes into SavedTab.
            _tab = tab.Shortcuts is null ? tab with { Shortcuts = _tab.Shortcuts } : tab;
        }
    }

    public LiveTab Describe()
    {
        lock (_gate) return _tab with
        {
            Saved = _tab.Saved.ProgramTicket == _programTicket ? _tab.Saved : _tab.Saved with { ProgramTicket = _programTicket },
            ProcessId = _session.ProcessId,
            Status = _agent.Authority != AgentAuthority.Detector || _views.Count == 0 || _exited is not null ? _agent.State.ToString() : _tab.Status,
        };
    }

    public SavedTab? Checkpoint()
    {
        lock (_gate)
        {
            var saved = _tab.Saved with { ProgramTicket = _programTicket };
            if (SessionSavePolicy.For(new(saved.Lifetime?.Restore ?? true, _started is not null, Running, _tab.OneShot, _session.ExitCode, null), false) == TabSave.Skip) return null;
            if (_latest is not { } report) return _released ? saved with { AgentRunning = false, ResumeCommand = null, Pending = null } : saved;
            return saved with
            {
                AgentRunning = !_tab.OneShot, Harness = report.Harness ?? saved.Harness,
                Pending = _agent.State == AgentState.Blocked ? new(report.Message, _agent.AttentionSince ?? DateTimeOffset.Now) : null,
                WorkingDirectory = report.WorkingDirectory ?? saved.WorkingDirectory,
                SessionId = report.SessionId, SessionTitle = report.SessionTitle,
                ResumeCommand = report.ResumeCommand ?? (saved.SessionId == report.SessionId ? saved.ResumeCommand : null),
            };
        }
    }

    public Core.Extensibility.DirectoryTab SummaryFor(Core.Extensibility.TerminalAddress address, string hint)
    {
        lock (_gate)
        {
            var saved = _tab.Saved;
            var detached = _views.Count == 0;
            var previous = _latest is null && !_released ? saved.Pending : null;
            return new(address, hint, saved.Label ?? _latest?.SessionTitle ?? saved.SessionTitle ?? saved.TerminalTitle ?? _tab.Profile.Name,
                _tab.Alias, saved.Project, _latest?.WorkingDirectory ?? saved.WorkingDirectory, _latest?.Harness ?? saved.Harness,
                Describe().Status ?? "Unknown", previous is not null || _agent.NeedsAttention || !detached && _tab.Attention,
                _agent.AttentionSince ?? previous?.Since ?? _tab.WaitingSince, previous is null ? _latest?.Message ?? _agent.Summary ?? _tab.Message : $"Before recovery: {previous.Title}", _session.ProcessId)
            {
                WorkingSince = _agent.WorkingSince, NamingId = saved.NamingId, HasSessionIdentity = true,
                SessionReported = _latest is { SessionId.Length: > 0, Harness.Length: > 0 },
                AtPrompt = _atPrompt,
                PendingInput = _tab.UnsentDraft ? true : _tab.PendingDelivery,
                ControlDenied = _tab.ControlDenied || saved.ControlDenied,
                SessionId = _latest?.SessionKnown == true ? _latest.SessionId : _latest?.SessionId ?? (_released ? null : saved.SessionId),
            };
        }
    }

    public NotificationEvent? Notice()
    {
        lock (_gate)
        {
            var saved = _tab.Saved;
            if (!_notices.Observe(_agent.State, _latest?.RequestId, _views.Count != 0, saved.Extra?.GetValueOrDefault("triage.muted") == "true")) return null;
            var title = _agent.State switch { AgentState.Blocked => "Needs your input", AgentState.Error => "Reported an error", _ => "Finished" };
            return new(NotificationEvent.KindFor(_agent.State), Id, saved.Label ?? _latest?.SessionTitle ?? saved.TerminalTitle ?? _tab.Profile.Name,
                _latest?.Harness ?? saved.Harness, null, saved.Project, null, title, null, DateTimeOffset.Now, false, false);
        }
    }

    public void Tick()
    {
        lock (_gate)
        {
            _agent.Tick(DateTimeOffset.Now);
            CheckProgramOwner();
            var listening = _endpoint.Commands.IsListening(Id, TimeSpan.FromSeconds(40));
            if (listening != _listening) Broadcast(new("listening", Id, Flag: _listening = listening));
            if (_views.Count == 0 && !_probing && Environment.TickCount64 >= _nextProbe && _session.IsRunning && _session.ProcessId is { } pid)
            {
                _nextProbe = Environment.TickCount64 + 2500;
                _probing = true;
                _ = Task.Run(() => ProbeWhileDetached(pid));
            }
        }
    }

    private void ProbeWhileDetached(int pid)
    {
        try
        {
            var images = ProcessTree.Descendants(pid);
            var processRule = images.Select(_rules.DetectFromProcess).FirstOrDefault(id => id is not null)
                ?? _rules.DetectFromCommandline(_session.Descriptor.CommandLine);
            lock (_gate)
            {
                if (_disposed || _views.Count != 0 || !_session.IsRunning) return;
                if (_latest is { } latest && _rules.Find(latest.Harness) is { Detect.Process.Length: > 0 } rule &&
                    latest.Harness != processRule && !images.Intersect(rule.Detect.Process, StringComparer.OrdinalIgnoreCase).Any())
                {
                    if (++_absentProbes >= 2) Report(latest with { Seq = null, Release = true, State = AgentState.Exited });
                }
                else _absentProbes = 0;
                if (_latest is null && processRule != (_agent.IsAgent ? _agent.Rules.Id : null))
                    _agent.SetRules(_rules.Find(processRule) ?? _rules.Generic, processRule is not null, DateTimeOffset.Now);
            }
        }
        finally { lock (_gate) _probing = false; }
    }

    private void Signal(TerminalSignal signal)
    {
        switch (signal.Kind)
        {
            case TerminalSignalKind.ProgramQuery:
                // Host only: one answer per live query, never on replay or
                // per view. Use the ordered writer, never block ConPTY reads.
                _input.Writer.TryWrite(new("input", Id, ProgramStatus.Reply));
                break;
            case TerminalSignalKind.Program: _agent.OnProgramStatus(signal.Program!, signal.At); break;
            case TerminalSignalKind.ProgramResume: ProgramReport(signal.Body!, signal.At, signal.State == 1); break;
            case TerminalSignalKind.Reset: _agent.OnTerminalReset(signal.At); break;
            case TerminalSignalKind.Bell: _agent.OnBell(signal.At); break;
            case TerminalSignalKind.Progress: _agent.OnProgress(signal.State, signal.Percent, signal.At); break;
            case TerminalSignalKind.PromptMark:
                _atPrompt = signal.Mark == 'B';
                _agent.OnPromptMark(signal.Mark, signal.At, signal.ExitCode);
                break;
            case TerminalSignalKind.Notification: _agent.OnNotification(signal.Title, signal.Body ?? "", signal.At); break;
        }
    }

    public void Report(IntegrationReport report)
    {
        if (!string.Equals(Id, report.TabId, StringComparison.OrdinalIgnoreCase)) return;
        lock (_gate)
        {
            // A receipt belongs to one dispatch, not the state machine. Do not
            // turn it into session evidence or replay it on a later connection.
            if (!_disposed && report.Receipt != null) { Broadcast(new("report", Id, Report: report)); return; }
            if (_disposed || !_agent.AcceptsReport(report.Source, report.Seq)) return;
            _absentProbes = 0;
            var now = DateTimeOffset.Now;
            if (report.Release)
            {
                if (_agent.AuthoritySource is { } owner && !owner.Equals(report.Source, StringComparison.OrdinalIgnoreCase)) return;
                _agent.OnRelease(report.Source, now);
                _latest = null;
                _released = true;
            }
            else
            {
                if (report.Advisory && _agent.Authority == AgentAuthority.Integration) return;
                if (report.Harness is { } harness && harness != _latest?.Harness)
                    _agent.SetRules(_rules.Find(harness) ?? _rules.Generic, true, now);
                if (report.Advisory) _agent.OnAdvisory(report.Source, report.State, report.Message, report.Summary, report.SessionId, now, report.SessionTitle, report.SessionKnown);
                else _agent.OnReport(report.Source, report.Seq, report.State, report.Message, report.Summary, report.SessionId, now, report.SessionTitle, report.SessionKnown, report.MetadataOnly);
                // Reconnect needs current evidence, not a replay of every historical notification.
                var same = _latest?.Source == report.Source && _latest.SessionId == _agent.SessionId;
                var previous = same ? _latest : null;
                _latest = (report.MetadataOnly && previous is not null ? previous : report) with
                {
                    Seq = report.Seq, SessionId = _agent.SessionId, SessionTitle = _agent.SessionTitle,
                    SessionKnown = report.SessionKnown || _agent.SessionId is not null,
                    WorkingDirectory = report.WorkingDirectory ?? previous?.WorkingDirectory,
                    ResumeCommand = report.ResumeCommand ?? previous?.ResumeCommand,
                    Harness = report.Harness ?? previous?.Harness,
                    PromptBridge = report.PromptBridge,
                };
            }
            Broadcast(new("report", Id, Report: report));
            Interlocked.Exchange(ref _changed, 1);
        }
    }

    public void Subscribe(Outbox view)
    {
        lock (_gate)
        {
            if (!_views.Add(view)) return;
            // One immutable snapshot of references, not one queued frame per block.
            // Large journal limits must not consume the live stream's queue allowance.
            var replay = _journal.Snapshot();
            if (replay is not null) view.Send(new Packet("replay", Id, Flag: _journal.Trimmed) { Overflow = replay });
            if (_latest is not null) view.Send(new("report", Id, Report: _latest, Flag: true));
            if (_listening) view.Send(new("listening", Id, Flag: true));
            // Capture the line at the same boundary as the journal and agent report.
            // The OSC that started it may have scrolled out of history hours ago.
            if (_started is not null) view.Send(_started with
            {
                Progress = _agent.CurrentProgress, Programs = _agent.ProgramSnapshot(), CommandStarted = _agent.CommandStarted,
                ProgramTicket = _programTicket
            });
            if (_exited is not null) view.Send(_exited);
        }
    }

    public void Unsubscribe(Outbox view)
    {
        lock (_gate) if (_views.Remove(view) && _views.Count == 0) _agent.SetViewed(false, DateTimeOffset.Now);
    }
    private void Broadcast(Packet packet) { foreach (var view in _views) view.Send(packet); }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _ownerProcess?.Dispose();
            _ownerProcess = null;
            _journal.Dispose();
            _views.Clear();
        }
        _input.Writer.TryComplete();
        _endpoint.Dispose();
        _session.Dispose();
    }
}
