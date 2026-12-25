using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using OverShell.App.Terminal;
using OverShell.Core.Agents;
using OverShell.Core.Integrations;
using OverShell.Core.Extensibility;

namespace OverShell.App.Hosting;

/// <summary>One duplex connection per UI. Losing it releases the input lease, not the child processes.</summary>
internal sealed class LiveClient : IDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly Outbox _outbox;
    private readonly ConcurrentDictionary<string, RemoteSession> _sessions = new();
    private volatile HashSet<string>? _staged;
    private readonly Queue<string> _replays = [];
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _closing;
    private long _lastRead = Environment.TickCount64;
    public long QuietMilliseconds => Environment.TickCount64 - Interlocked.Read(ref _lastRead);
    public bool IsConnected => Volatile.Read(ref _closing) == 0 && _outbox.IsOpen;
    internal bool Staging(string id) => _staged?.Contains(id) == true;

    private LiveClient(NamedPipeClientStream pipe, Packet welcome)
    {
        Welcome = welcome;
        if (welcome.Ticket is not null) _staged = welcome.Tabs?.Select(tab => tab.Id).ToHashSet();
        _pipe = pipe;
        _outbox = new(pipe);
        _ = _outbox.Pump();
    }

    public Packet Welcome { get; }
    public InstanceLaunch Launch => Welcome.Launch!;
    private string? _renamed;
    public string Name => _renamed ?? Welcome.Id!;
    public event Action<Packet>? Received;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int pid);

    public static async Task<LiveClient> Open(InstanceRoots roots, InstanceLaunch launch, bool startHost = true,
        string? version = null, int protocol = LiveProtocol.Major, bool inventory = false, CancellationToken cancellation = default,
        InstanceRequest? management = null)
    {
        var passive = launch.Action is LaunchAction.Attach or LaunchAction.List or LaunchAction.Disconnect or LaunchAction.Upgrade || launch.Destination is not null;
        var pipe = new NamedPipeClientStream(".", roots.PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(inventory ? 2 : 12));
            try { await pipe.ConnectAsync(startHost ? (passive ? 350 : 100) : 3000, deadline.Token).ConfigureAwait(false); }
            catch (TimeoutException) when (startHost && !passive)
            {
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
                start.ArgumentList.Add("--session-host");
                if (roots.Pool is not null) start.ArgumentList.Add(roots.Pool);
                using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start the session host");
                await pipe.ConnectAsync(10000, deadline.Token).ConfigureAwait(false);
            }
            await LiveProtocol.Write(pipe, new("hello", Text: Environment.ProcessPath, Flag: inventory, Management: management, Launch: launch, Protocol: protocol, MoveReceipts: true,
                Pid: Environment.ProcessId, Version: version ?? App.InformationalVersion), deadline.Token).ConfigureAwait(false);
            var welcome = await LiveProtocol.Read(pipe, deadline.Token).ConfigureAwait(false);
            if (launch.MoveTicket is { } ticket && welcome.Kind != "error" && (welcome.Kind != "welcome" || welcome.Ticket != ticket ||
                welcome.Generation != launch.Expected || welcome.Id != launch.Name || welcome.Tabs is not { Length: > 0 }))
                throw new InvalidOperationException("The workspace transfer is no longer available");
            if (welcome.Kind == "route")
            {
                if (welcome.Pid is { } pid) _ = AllowSetForegroundWindow(pid);
                if (launch.Destination is not null) deadline.CancelAfter(TimeSpan.FromSeconds(60));
                await LiveProtocol.Write(pipe, new("deliver"), deadline.Token).ConfigureAwait(false);
                welcome = await LiveProtocol.Read(pipe, deadline.Token).ConfigureAwait(false);
            }
            if (welcome.Error is not null) throw new InvalidOperationException(welcome.Error);
            if (management is not null && welcome.Kind != "ok") throw new InvalidOperationException("This host does not support management");
            if (welcome.Kind is not ("welcome" or "ok" or "list") || welcome.Kind != "ok" && welcome.Protocol != LiveProtocol.Major)
                throw new InvalidDataException("Unexpected session host response");
            return new LiveClient(pipe, welcome);
        }
        catch { pipe.Dispose(); throw; }
    }

    public void Listen() => _ = Task.Run(Receive);

    private async Task Receive()
    {
        try
        {
            while (true)
            {
                var packet = await LiveProtocol.Read(_pipe).ConfigureAwait(false);
                Interlocked.Exchange(ref _lastRead, Environment.TickCount64);
                if (packet.Kind == "ok") break;
                if (packet.Kind == "renamed") _renamed = packet.Text;
                // Fence input on the transport thread, before the dispatcher
                // updates tab collections. A staged terminal is alive but read-only.
                if (packet.Kind == "offer") _staged = packet.Tabs?.Select(tab => tab.Id).ToHashSet();
                if (packet.Kind is "committed" or "aborted")
                {
                    if (packet.Kind == "aborted" && _staged is { } rejected)
                        foreach (var rejectedId in rejected) _sessions.GetValueOrDefault(rejectedId)?.CloseInput();
                    _staged = null;
                }
                if (packet.Kind == "replaced") foreach (var old in _sessions.Values) old.CloseInput();
                if (packet.Kind == "moved" && packet.Ids is { } moved)
                    foreach (var movedId in moved) _sessions.GetValueOrDefault(movedId)?.CloseInput();
                if (packet.Id is { } id)
                {
                    var accepted = _sessions.TryGetValue(id, out var session) && session.Accept(packet);
                    if (packet.Kind is "started" or "exited" or "error") NextReplay(id);
                    if (accepted) continue;
                }
                if (packet.Kind is "output" or "replay" or "started" or "exited" or "listening") continue;
                Received?.Invoke(packet);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A renderer callback can fail too. Release the pipe before asking the
            // recovery path to reconnect, or it will find its own zombie lease.
            _outbox.Complete();
            _pipe.Dispose();
            if (_closing == 0) Received?.Invoke(new("lost", Error: e.Message));
        }
        finally { _ended.TrySetResult(); }
    }

    public bool Send(Packet packet) => IsConnected && _outbox.Send(packet);
    public RemoteSession Session(string id, SessionDescriptor descriptor, bool attach)
    {
        var proxy = new RemoteSession(this, id, descriptor, attach);
        if (!_sessions.TryAdd(id, proxy)) throw new InvalidOperationException("This UI already presents the terminal");
        return proxy;
    }

    internal void Forget(string id) => _sessions.TryRemove(id, out _);

    // Read one history at a time. With dozens of long-running tabs, enqueuing every
    // journal at once would overflow even a fast UI's bounded outbound pipe queue.
    internal void Attach(string id)
    {
        lock (_replays)
        {
            _replays.Enqueue(id);
            if (_replays.Count == 1) Send(new("attach", id));
        }
    }

    private void NextReplay(string completed)
    {
        lock (_replays)
        {
            if (!_replays.TryPeek(out var first) || first != completed) return;
            _replays.Dequeue();
            while (_replays.TryPeek(out var next))
            {
                if (_sessions.ContainsKey(next)) { Send(new("attach", next)); break; }
                _replays.Dequeue();
            }
        }
    }

    public void Finish(bool keep)
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0) return;
        if (_outbox.Send(new(keep ? "detach" : "end"))) _ended.Task.Wait(TimeSpan.FromSeconds(3));
        Dispose();
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _closing, 1);
        _outbox.Complete();
        _pipe.Dispose();
    }
}

internal sealed class RemoteSession(LiveClient client, string id, SessionDescriptor descriptor, bool attach) : ITerminalSession
{
    private volatile bool _started, _exited, _closed, _requested;
    private readonly Lock _viewport = new();
    private Packet? _restoreSize;
    private bool? _trimmed;
    internal bool ReplayTrimmed => _trimmed == true;
    internal TerminalProgress? InitialProgress { get; private set; }
    internal ProgramStatus[]? InitialPrograms { get; private set; }
    internal DateTimeOffset? InitialCommand { get; private set; }
    private volatile string? _programTicket;
    internal string? ProgramTicket => _programTicket;
    public Func<LiveTab>? Describe { get; set; }
    public SessionDescriptor Descriptor => descriptor;
    public bool HasStarted => _started;
    public bool IsConnected => client.IsConnected;
    public bool IsRunning => IsConnected && _started && !_exited;
    public bool AcceptsInput => IsRunning && !_closed && !client.Staging(id);
    public bool Replaying => attach && !_started && !_exited;
    public bool Requested => _requested;
    public int? ExitCode { get; private set; }
    public int? ProcessId { get; private set; }
    public string EnvironmentSource { get; private set; } = "session host";
    private volatile bool _listening;
    public bool Listening => IsConnected && _listening;
    public event EventHandler? Started;
    public event EventHandler? Exited;
    public event EventHandler<string>? OutputReceived;

    public void Start(int columns, int rows)
    {
        if (_requested || _closed) return;
        _requested = true;
        if (attach) client.Attach(id);
        else client.Send(new("create", id, X: columns, Y: rows, Descriptor: descriptor, Tab: Describe!()));
    }

    internal bool Accept(Packet packet)
    {
        switch (packet.Kind)
        {
            case "replay":
                _trimmed ??= packet.Flag ?? TerminalJournal.IsLegacyCheckpoint(packet.Text!);
                goto case "output";
            case "output": OutputReceived?.Invoke(this, packet.Text!); break;
            case "started":
                ProcessId = packet.Pid;
                EnvironmentSource = packet.Text ?? "session host";
                InitialProgress = packet.Progress;
                InitialPrograms = packet.Programs;
                InitialCommand = packet.CommandStarted;
                _programTicket = packet.ProgramTicket;
                _started = true;
                Started?.Invoke(this, EventArgs.Empty);
                break;
            case "exited": ExitCode = packet.X; _exited = true; Exited?.Invoke(this, EventArgs.Empty); break;
            case "listening": _listening = packet.Flag == true; break;
            case "programTicket": _programTicket = packet.Text; break;
            default: return false;
        }
        return true;
    }

    // Enqueue the paste and optional Return together. Never send Return alone
    // if the input channel refused the payload.
    internal bool TryWritePrompt(string text) => AcceptsInput && client.Send(new("input", id, text));

    public void WriteInput(ReadOnlySpan<char> text)
    {
        while (text.Length > 0 && AcceptsInput)
        {
            var length = Math.Min(text.Length, 65536);
            if (length < text.Length && char.IsHighSurrogate(text[length - 1])) length--;
            if (!client.Send(new("input", id, text[..length].ToString()))) return;
            text = text[length..];
        }
    }

    public void Resize(int columns, int rows)
    {
        lock (_viewport)
        {
            if (!AcceptsInput || columns is < 1 or > short.MaxValue || rows is < 1 or > short.MaxValue) return;
            if (_restoreSize is { } pending && pending.X == columns && pending.Y == rows) return;
            _restoreSize = null; // A real layout change wins over a pending redraw.
            client.Send(new("resize", id, X: columns, Y: rows));
        }
    }

    // A full-screen app may have drawn its static rows hours before the oldest
    // retained VT block. A same-size resize doesn't ask it to draw them again.
    // Use existing protocol-1 resize messages, never a keystroke or a shell command.
    internal bool RequestRedraw(int columns, int rows)
    {
        lock (_viewport)
        {
            if (!AcceptsInput || columns is < 2 or > short.MaxValue || rows is < 3 or > short.MaxValue) return false;
            if (_restoreSize is not null) return true;
            if (!client.Send(new("resize", id, X: columns, Y: rows - 1))) return false;
            _restoreSize = new("resize", id, X: columns, Y: rows);
            _ = RestoreSizeAsync(_restoreSize);
            return true;
        }
    }

    private async Task RestoreSizeAsync(Packet size)
    {
        // Coalescing both resizes into a single window-size event is a no-op
        // for applications that read the current grid when the event arrives.
        await Task.Delay(150).ConfigureAwait(false);
        lock (_viewport)
            if (ReferenceEquals(size, _restoreSize)) RestoreSize();
    }

    private void RestoreSize()
    {
        if (_restoreSize is { } size && AcceptsInput) client.Send(size);
        _restoreSize = null;
    }

    public bool Reply(string kind, string? request, string text, PromptBinding? binding = null) => AcceptsInput && client.Send(new("reply", id,
        Command: new TabCommand(0, kind, request, text, DateTimeOffset.Now) { Prompt = binding }));

    public void CloseInput()
    {
        lock (_viewport)
        {
            RestoreSize();
            _closed = true;
        }
    }
    public void Dispose() { CloseInput(); client.Forget(id); }
}
