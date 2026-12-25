using System.Text.Json.Nodes;

namespace OverShell.Core.Integrations;

/// <summary>Bounded, window-local receipts. Stopping a wait does not own the underlying command.</summary>
public sealed class CommandRuns
{
    public sealed class Run(string tab, Guid controller)
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Tab { get; } = tab;
        internal Guid Controller { get; } = controller;
        internal readonly TaskCompletionSource<ControlResult> Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Size;
        internal long Completed;

        internal ControlResult Pending() => new(ControlStatus.Ok) { Data = new JsonObject
        {
            ["tab"] = Tab, ["runId"] = Id, ["completed"] = false, ["submitted"] = true, ["timedOut"] = true,
            ["message"] = "Still waiting for the result. Wait with this runId; do not submit the command again."
        } };
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Run> _active = [];
    private readonly Queue<Run> _results = [];
    private readonly Func<long> _ticks;
    private int _characters;
    public CommandRuns() : this(() => Environment.TickCount64) { }
    internal CommandRuns(Func<long> ticks) => _ticks = ticks;

    public Run? Reserve(string tab, Guid controller)
    {
        lock (_gate)
        {
            if (_active.Count >= 64) return null;
            var run = new Run(tab, controller);
            _active.Add(run.Id, run);
            return run;
        }
    }

    public void Complete(Run run, ControlResult result)
    {
        lock (_gate)
        {
            if (!_active.Remove(run.Id)) return;
            if (result.Data is { } data)
            {
                data["runId"] = run.Id;
                data["completed"] = true;
                data["timedOut"] = false;
                run.Size = data["output"]?.GetValue<string>()?.Length ?? 0;
            }
            run.Completed = _ticks();
            _characters += run.Size;
            _results.Enqueue(run);
            Trim();
            run.Finished.TrySetResult(result);
        }
    }

    public void Forget(string tab)
    {
        lock (_gate)
        {
            foreach (var run in _active.Values.Where(r => r.Tab == tab).ToArray())
            {
                _active.Remove(run.Id);
                run.Finished.TrySetResult(ControlResult.Refused("The terminal closed or moved. Check the original job before retrying."));
            }
            for (var remaining = _results.Count; remaining > 0; --remaining)
            {
                var item = _results.Dequeue();
                if (item.Tab == tab) _characters -= item.Size;
                else _results.Enqueue(item);
            }
        }
    }

    private void Trim()
    {
        while (_results.TryPeek(out var first) && (_results.Count > 64 || _characters > 4 * 1024 * 1024 || _ticks() - first.Completed >= 30 * 60 * 1000))
            _characters -= _results.Dequeue().Size;
    }

    public async Task<ControlResult> WaitAsync(string tab, string id, Guid controller, TimeSpan wait, CancellationToken stop)
    {
        Run? run;
        lock (_gate)
        {
            Trim();
            run = _active.GetValueOrDefault(id) ?? _results.FirstOrDefault(item => item.Id == id);
            if (run == null || run.Tab != tab || run.Controller != controller)
                return ControlResult.Refused("No retained result for this terminal and caller. Inspect the job; do not resubmit automatically.");
        }
        try { return await run.Finished.Task.WaitAsync(wait, stop).ConfigureAwait(false); }
        catch (TimeoutException) { return run.Pending(); }
    }
}
