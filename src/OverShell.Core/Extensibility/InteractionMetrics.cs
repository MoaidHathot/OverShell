namespace OverShell.Core.Extensibility;

public enum Interaction { TabSwitch, PaletteOpen, PaletteFilter, ViewChange, DashboardNavigation, GlobalDashboard, DispatcherDelay }

public sealed record TimingSummary(int Count, double MedianMs, double P95Ms, double MaximumMs, int OverBudget)
{
    /// <summary>Nearest rank, including small sample sets. Never treat a missing frame as a fast one.</summary>
    public static TimingSummary From(IEnumerable<double> milliseconds, double budget)
    {
        var sorted = milliseconds.Order().ToArray();
        if (sorted.Length == 0) return new(0, 0, 0, 0, 0);
        double At(double fraction) => Math.Round(sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1], 3);
        return new(sorted.Length, At(.5), At(.95), At(1), sorted.Count(ms => ms > budget));
    }
}

public sealed record InteractionSummary(string Interaction, double BudgetMs, TimingSummary Work, TimingSummary ToFrame, int MissingFrames);

/// <summary>Opt-in, read-only rolling window. No text, paths, IDs or input are captured.</summary>
public interface IInteractionMetrics
{
    bool Enabled { get; }
    IReadOnlyList<InteractionSummary> Snapshot();
}

public sealed class InteractionMetrics : IInteractionMetrics
{
    private readonly record struct Sample(double Work, double? Frame);
    private readonly Lock _gate = new();
    private readonly Dictionary<Interaction, Queue<Sample>> _history = [];
    private volatile Settings.PerformanceSettings _settings = new();
    public bool Enabled => _settings.Enabled;

    public void Configure(Settings.PerformanceSettings settings)
    {
        lock (_gate)
        {
            _settings = settings;
            _history.Clear();
        }
    }

    public void Record(Interaction kind, double workMs, double? frameMs = null)
    {
        if (!Enabled) return;
        lock (_gate)
        {
            if (!Enabled) return;
            if (!_history.TryGetValue(kind, out var samples)) _history[kind] = samples = new();
            if (samples.Count >= Math.Clamp(_settings.WindowSize, 16, 4096)) samples.Dequeue();
            samples.Enqueue(new(workMs, frameMs));
        }
    }

    public IReadOnlyList<InteractionSummary> Snapshot()
    {
        Settings.PerformanceSettings settings;
        Dictionary<Interaction, Sample[]> copy;
        lock (_gate)
        {
            settings = _settings;
            copy = _history.ToDictionary(x => x.Key, x => x.Value.ToArray());
        }
        return Enum.GetValues<Interaction>().Select(kind =>
        {
            var samples = copy.GetValueOrDefault(kind) ?? [];
            var budget = settings.Budget(kind);
            var work = TimingSummary.From(samples.Select(s => s.Work), budget);
            var frames = TimingSummary.From(samples.Where(s => s.Frame.HasValue).Select(s => s.Frame!.Value), budget);
            return new InteractionSummary(kind.ToString(), budget, work, frames, kind == Interaction.DispatcherDelay ? 0 : work.Count - frames.Count);
        }).ToList();
    }
}
