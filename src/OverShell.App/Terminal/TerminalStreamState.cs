using System.Buffers;
using System.Text;
using OverShell.App.Terminal.Hyperlinks;
using OverShell.Core.Agents;

namespace OverShell.App.Terminal;

/// <summary>What kind of out-of-band signal the application in the terminal sent.</summary>
internal enum TerminalSignalKind
{
    /// <summary>A bare BEL, not one terminating an OSC string.</summary>
    Bell,

    /// <summary>OSC 9 (ConEmu/WT), OSC 99 (kitty) or OSC 777 (rxvt-unicode) desktop notification.</summary>
    Notification,

    /// <summary>OSC 9;4 taskbar progress: <see cref="TerminalSignal.State"/> 0–4, <see cref="TerminalSignal.Percent"/> 0–100.</summary>
    Progress,

    /// <summary>OSC 133 shell-integration mark: <see cref="TerminalSignal.Mark"/> is A, B, C or D.</summary>
    PromptMark,
    Program,
    ProgramQuery,
    ProgramResume,
    Reset,
}

/// <summary>One signal, in stream order. Timestamps are taken when the chunk arrived.</summary>
internal readonly record struct TerminalSignal(
    TerminalSignalKind Kind,
    DateTimeOffset At,
    string? Title = null,
    string? Body = null,
    int State = 0,
    int Percent = 0,
    char Mark = '\0',
    int? ExitCode = null,
    ProgramStatus? Program = null);

/// <summary>
/// The little bit of terminal state OverShell needs to know about but the native control
/// does not expose: which private modes the application has switched on, which OSC 8
/// hyperlinks it has printed, and the out-of-band signals — bells, notifications,
/// progress, shell-integration marks — that say what the program in the tab is doing.
/// Fed with every output chunk, in order, on the I/O thread.
/// <para>
/// Modes are tracked incrementally rather than by re-scanning a tail buffer: a shell
/// enables bracketed paste once at startup, and that sequence has long scrolled out of
/// any tail by the time the user pastes.
/// </para>
/// </summary>
internal sealed class TerminalStreamState
{
    // Keep framing even after the limit. An arbitrarily long clipboard write
    // can span many reads: its final BEL is still a terminator, never a bell.
    private const int MaxBody = 8192;
    private const int LedgerCapacity = 128;
    private static readonly SearchValues<char> StringEnds = SearchValues.Create("\a\u001b\u0018\u001a");
    private enum Phase { Text, Escape, Csi, Osc, OscEscape, Ignore }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _ledger = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _ledgerOrder = new();
    private Phase _phase;
    private readonly StringBuilder _body = new();
    private bool _discard;
    private string? _link;
    private readonly StringBuilder _label = new();

    private volatile bool _bracketedPaste;
    private volatile bool _mouseTracking;
    private volatile bool _focusEvents;
    private volatile bool _alternate;
    public bool Alternate => _alternate;

    /// <summary>DECSET 2004: the application wants pasted text wrapped in ESC[200~ … ESC[201~.</summary>
    public bool BracketedPaste => _bracketedPaste;

    /// <summary>DECSET 1000/1002/1003: the application consumes mouse clicks itself.</summary>
    public bool MouseTracking => _mouseTracking;

    /// <summary>DECSET 1004: the application wants ESC[I / ESC[O when the terminal gains or loses focus.</summary>
    public bool FocusEvents => _focusEvents;

    /// <summary>
    /// Raised on the I/O thread for every bell, notification, progress report and prompt
    /// mark, in stream order. Handlers must be cheap; the tab queues them for the UI thread.
    /// </summary>
    public event Action<TerminalSignal>? Signal;

    public (string? Title, string? Directory) Observe(string chunk)
    {
        (string? Title, string? Directory) announcements = default;
        List<TerminalSignal>? signals = null;
        lock (_gate)
        {
            var input = chunk.AsSpan();
            var now = DateTimeOffset.Now;
            while (!input.IsEmpty)
            {
                if (_phase is Phase.Text or Phase.Osc or Phase.Ignore)
                {
                    var end = _phase == Phase.Text ? input.IndexOfAny('\u001b', '\a') : input.IndexOfAny(StringEnds);
                    var run = end < 0 ? input : input[..end];
                    if (_phase == Phase.Osc && !_discard)
                    {
                        if (run.Length > MaxBody - _body.Length) _discard = true;
                        else _body.Append(run);
                    }
                    else if (_phase == Phase.Text && _link != null)
                    {
                        if (run.Length > MaxBody - _label.Length) _link = null;
                        else _label.Append(run);
                    }
                    if (end < 0) break;
                    input = input[end..];
                }

                var c = input[0];
                input = input[1..];
                if (_phase == Phase.OscEscape)
                {
                    if (c == '\\')
                    {
                        EndOsc(now, ref signals, ref announcements);
                        continue;
                    }
                    _phase = Phase.Escape; // previous OSC was aborted by a new escape
                }
                if (c == '\u001b')
                {
                    _phase = _phase == Phase.Osc ? Phase.OscEscape : Phase.Escape;
                    continue;
                }
                if (c is '\u0018' or '\u001a') { _phase = Phase.Text; continue; }
                if (c == '\a')
                {
                    if (_phase == Phase.Osc) EndOsc(now, ref signals, ref announcements);
                    else if (_phase != Phase.Ignore) (signals ??= []).Add(new(TerminalSignalKind.Bell, now));
                    continue;
                }
                if (_phase == Phase.Escape)
                {
                    _phase = c switch
                    {
                        ']' => Phase.Osc, '[' => Phase.Csi,
                        'P' or '_' or '^' or 'X' => Phase.Ignore,
                        _ => Phase.Text
                    };
                    _body.Clear();
                    _discard = false;
                    if (c == 'c')
                    {
                        _bracketedPaste = _mouseTracking = _focusEvents = _alternate = false;
                        _link = null;
                        _ledger.Clear();
                        _ledgerOrder.Clear();
                        (signals ??= []).Add(new(TerminalSignalKind.Reset, now));
                    }
                }
                else if (_phase == Phase.Csi)
                {
                    if (c is >= '@' and <= '~')
                    {
                        if (!_discard && c is 'h' or 'l' && _body.Length > 1) PrivateModes(_body.ToString().AsSpan(1), c == 'h');
                        _phase = Phase.Text;
                    }
                    else if (!_discard)
                    {
                        if (_body.Length >= 256 || (_body.Length == 0 ? c != '?' : !char.IsAsciiDigit(c) && c != ';')) _discard = true;
                        else _body.Append(c);
                    }
                }
            }
        }

        if (signals is not null && Signal is { } handler)
            foreach (var signal in signals) handler(signal);
        return announcements;
    }

    private void PrivateModes(ReadOnlySpan<char> modes, bool enable)
    {
        foreach (var part in modes.Split(';'))
        {
            switch (modes[part])
            {
                case "47" or "1047" or "1049": _alternate = enable; break;
                case "2004": _bracketedPaste = enable; break;
                case "1000" or "1002" or "1003": _mouseTracking = enable; break;
                case "1004": _focusEvents = enable; break;
            }
        }
    }

    private void EndOsc(DateTimeOffset now, ref List<TerminalSignal>? signals, ref (string? Title, string? Directory) announcements)
    {
        var bel = _phase == Phase.Osc;
        _phase = Phase.Text;
        if (_discard) return;
        var text = _body.ToString();
        var split = text.IndexOf(';');
        if (split < 1) return;
        var payload = text[(split + 1)..];
        switch (text.AsSpan(0, split))
        {
            case "7501" when payload == "?":
                (signals ??= []).Add(new(TerminalSignalKind.ProgramQuery, now));
                break;
            case "7501" when ProgramStatus.Parse(payload, bel) is { } program:
                (signals ??= []).Add(new(TerminalSignalKind.Program, now, Program: program));
                break;
            case "7577" when payload != "?":
                (signals ??= []).Add(new(TerminalSignalKind.ProgramResume, now, Body: payload, State: bel ? 1 : 0));
                break;
            case "0" or "2": announcements.Title = payload; break;
            case "7" when payload.StartsWith("file://", StringComparison.Ordinal) && payload.IndexOf('/', 7) is >= 7 and var start:
                announcements.Directory = Uri.UnescapeDataString(payload[start..]).TrimStart('/').Replace('/', '\\');
                break;
            case "8" when payload.IndexOf(';') is >= 0 and var separator:
                if (_link != null && _label.ToString().Trim() is { Length: > 0 } label) Remember(label, _link);
                _label.Clear();
                _link = separator + 1 < payload.Length ? payload[(separator + 1)..] : null;
                break;
            case "9" when payload.StartsWith("9;", StringComparison.Ordinal):
                announcements.Directory = payload[2..].Trim('"');
                break;
            case "9":
                // ConEmu family: 9;4;<state>;<percent> is progress, 9;9;<cwd> is the working
                // directory (above), other non-numeric payloads are notifications.
                if (payload.StartsWith("4;", StringComparison.Ordinal) || payload == "4")
                {
                    var parts = payload.Split(';');
                    var state = parts.Length > 1 && int.TryParse(parts[1], out var s) ? s : 0;
                    var percent = parts.Length > 2 && int.TryParse(parts[2], out var p) ? p : 0;
                    (signals ??= []).Add(new TerminalSignal(TerminalSignalKind.Progress, now, State: state, Percent: percent));
                }
                else if (!payload.StartsWith("9;", StringComparison.Ordinal) && payload.Length > 0 && !char.IsAsciiDigit(payload[0]))
                {
                    (signals ??= []).Add(new TerminalSignal(TerminalSignalKind.Notification, now, Body: payload));
                }

                break;

            case "99":
                // kitty: 99;<key=value:key=value>;<payload>. Never alert on probes.
                {
                    var boundary = payload.IndexOf(';');
                    if (boundary < 0) break;
                    var metadata = payload[..boundary].Split(':');
                    if (metadata.Any(k => k.StartsWith("p=", StringComparison.Ordinal) && k is not ("p=title" or "p=body"))) break;
                    var body = payload[(boundary + 1)..];
                    var isTitle = !metadata.Contains("p=body");
                    if (body.Length > 0)
                    {
                        (signals ??= []).Add(isTitle
                            ? new TerminalSignal(TerminalSignalKind.Notification, now, Title: body, Body: string.Empty)
                            : new TerminalSignal(TerminalSignalKind.Notification, now, Body: body));
                    }
                }

                break;

            case "777":
                // rxvt-unicode: 777;notify;<title>;<body>
                {
                    var parts = payload.Split(';', 3);
                    if (parts.Length >= 2 && parts[0] == "notify")
                    {
                        (signals ??= []).Add(new TerminalSignal(TerminalSignalKind.Notification, now, Title: parts[1], Body: parts.Length > 2 ? parts[2] : string.Empty));
                    }
                }

                break;

            case "133":
                // FinalTerm marks: A prompt start, B prompt end / command start, C command output start, D;<exit> command end.
                if (payload.Length > 0 && payload[0] is 'A' or 'B' or 'C' or 'D')
                {
                    int? exit = payload[0] == 'D' && payload.Length > 2 && int.TryParse(payload.AsSpan(2), out var code) ? code : null;
                    (signals ??= []).Add(new TerminalSignal(TerminalSignalKind.PromptMark, now, Mark: payload[0], ExitCode: exit));
                }

                break;
        }
    }

    /// <summary>
    /// Finds an OSC 8 link whose visible text covers <paramref name="offset"/> in
    /// <paramref name="line"/>. Most recent link wins when several share the same text.
    /// </summary>
    public LinkMatch? FindOsc8Link(string line, int offset)
    {
        lock (_gate)
        {
            foreach (var text in _ledgerOrder)
            {
                var start = 0;
                while ((start = line.IndexOf(text, start, StringComparison.Ordinal)) >= 0)
                {
                    if (offset >= start && offset < start + text.Length)
                    {
                        return new LinkMatch(_ledger[text], start, text.Length);
                    }

                    start += 1;
                }
            }
        }

        return null;
    }

    private void Remember(string text, string uri)
    {
        if (_ledger.ContainsKey(text))
        {
            _ledgerOrder.Remove(text);
        }
        else if (_ledger.Count >= LedgerCapacity)
        {
            var oldest = _ledgerOrder.Last!.Value;
            _ledgerOrder.RemoveLast();
            _ledger.Remove(oldest);
        }

        _ledger[text] = uri;
        _ledgerOrder.AddFirst(text);
    }
}
