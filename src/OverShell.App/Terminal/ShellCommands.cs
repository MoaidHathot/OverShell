namespace OverShell.App.Terminal;

internal readonly record struct ShellResult(long Id, int? ExitCode, TimeSpan Duration, DateTimeOffset Started = default, string? Directory = null);

/// <summary>OSC 133 is evidence from an interactive shell, not a timer or an agent state.</summary>
internal sealed class ShellCommands
{
    private DateTimeOffset? _started;
    private string? _directory;
    private bool _prompt;
    private long _sequence;
    internal long Revision { get; private set; }
    internal bool Ready { get; private set; }
    internal long Next => _sequence + 1;
    internal Guid Owner { get; set; }
    internal bool Pending { get; set; }
    internal event Action<ShellResult>? Finished;
    internal event Action? Interrupted;

    internal void TakeBack()
    {
        Owner = Guid.Empty;
        Input();
        Interrupted?.Invoke();
    }

    internal void Input()
    {
        _prompt = false;
        Ready = false;
        Revision++;
    }

    internal void Mark(TerminalSignal signal, string? directory = null)
    {
        Revision++;
        // A lone B was also emitted by the old directory-only integration.
        // It says nothing about whether a submitted command will report D.
        Ready = signal.Mark == 'B' && _prompt;
        _prompt = signal.Mark == 'A';
        switch (signal.Mark)
        {
            case 'A' or 'B':
                if (_started != null) Interrupted?.Invoke();
                _started = null;
                break;
            case 'C':
                if (_started != null) Interrupted?.Invoke();
                _started = signal.At;
                _directory = directory;
                _sequence++;
                break;
            case 'D' when _started is { } start:
                _started = null;
                Finished?.Invoke(new(_sequence, signal.ExitCode, signal.At > start ? signal.At - start : TimeSpan.Zero, start, _directory));
                break;
        }
    }
}
