using System.Text.Json.Nodes;

namespace OverShell.Core.Integrations;

/// <summary>Metadata only, never terminal or prompt text. One cursor per control endpoint lifetime.</summary>
public sealed class TerminalEvents
{
    private sealed record Change(long Id, string Tab, string Kind, DateTimeOffset At, string? State, int? ExitCode, long? Duration);
    private readonly Lock _gate = new();
    private readonly Queue<Change> _entries = [];
    private readonly string _stream = Guid.NewGuid().ToString("N");
    private TaskCompletionSource? _next;
    private long _cursor;

    public void Publish(string tab, string kind, string? state = null, int? exitCode = null, long? duration = null)
    {
        lock (_gate)
        {
            if (_entries.Count == 512) _entries.Dequeue();
            _entries.Enqueue(new(++_cursor, tab, kind, DateTimeOffset.UtcNow, state, exitCode, duration));
            _next?.TrySetResult();
            _next = null;
        }
    }

    public async Task<JsonObject> ReadAsync(long after, string? stream, TimeSpan wait, CancellationToken stop)
    {
        Task? changed = null;
        lock (_gate)
        {
            if (stream != null && stream != _stream || after > _cursor) return new() { ["error"] = "The event stream changed. Start a new subscription." };
            if (_cursor == after && wait > TimeSpan.Zero) changed = (_next ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
        if (changed != null)
        {
            try { await changed.WaitAsync(wait, stop).ConfigureAwait(false); }
            catch (TimeoutException) { }
        }
        Change[] entries;
        long through;
        bool trimmed;
        lock (_gate)
        {
            through = _cursor;
            trimmed = _entries.TryPeek(out var first) && after < first.Id - 1;
            entries = _entries.Where(e => e.Id > after).ToArray();
        }
        var events = new JsonArray();
        foreach (var e in entries) events.Add(new JsonObject
        {
            ["id"] = e.Id, ["tab"] = e.Tab, ["kind"] = e.Kind, ["at"] = e.At.ToString("o"),
            ["state"] = e.State, ["exitCode"] = e.ExitCode, ["durationMs"] = e.Duration
        });
        return new() { ["stream"] = _stream, ["cursor"] = through, ["trimmed"] = trimmed, ["events"] = events };
    }
}
