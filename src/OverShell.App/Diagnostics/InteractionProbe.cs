using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Diagnostics;

/// <summary>Measures real handlers and their first subsequent WPF rendering callback.
/// No render subscription or timer runs while disabled. One frame may satisfy many operations.</summary>
internal sealed class InteractionProbe : IDisposable
{
    internal readonly record struct Scope(InteractionProbe? Probe, Interaction Kind, long Start, int Generation) : IDisposable
    {
        public void Dispose() => Probe?.Completed(this);
    }

    private readonly List<(Scope Event, double Work)> _pending = [];
    private readonly DispatcherTimer _pulse = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
    private long _last;
    private int _generation;
    private PerformanceSettings _settings = new();
    public InteractionMetrics Metrics { get; } = new();
    internal event Action<Interaction>? Measured;

    public InteractionProbe() => _pulse.Tick += Tick;
    public Scope Begin(Interaction kind) => !Metrics.Enabled ? default : new(this, kind, Stopwatch.GetTimestamp(), _generation);
    public void Configure(PerformanceSettings settings)
    {
        if (_settings.Enabled == settings.Enabled && _settings.WindowSize == settings.WindowSize &&
            _settings.StallMs == settings.StallMs && _settings.BudgetsMs.SequenceEqual(settings.BudgetsMs)) return;
        _settings = settings;
        Reset();
    }

    public void Reset()
    {
        _generation++;
        CompositionTarget.Rendering -= Rendered;
        _pending.Clear();
        Metrics.Configure(_settings);
        _last = Stopwatch.GetTimestamp();
        _pulse.IsEnabled = Metrics.Enabled;
    }

    private void Completed(Scope capture)
    {
        if (capture.Generation != _generation) return;
        var work = Stopwatch.GetElapsedTime(capture.Start).TotalMilliseconds;
        if (_pending.Count >= 128) { Metrics.Record(capture.Kind, work); return; }
        if (_pending.Count == 0) CompositionTarget.Rendering += Rendered;
        _pending.Add((capture, work));
    }

    private void Rendered(object? sender, EventArgs args)
    {
        var now = Stopwatch.GetTimestamp();
        foreach (var sample in _pending)
        {
            Metrics.Record(sample.Event.Kind, sample.Work, Stopwatch.GetElapsedTime(sample.Event.Start, now).TotalMilliseconds);
            Measured?.Invoke(sample.Event.Kind);
        }
        _pending.Clear();
        CompositionTarget.Rendering -= Rendered;
    }

    private void Tick(object? sender, EventArgs args)
    {
        var now = Stopwatch.GetTimestamp();
        Metrics.Record(Interaction.DispatcherDelay, Math.Max(0, (Stopwatch.GetElapsedTime(_last, now) - _pulse.Interval).TotalMilliseconds));
        _last = now;
        // A minimized window may receive no frame. Expire instead of retaining it indefinitely.
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var sample = _pending[i];
            if (Stopwatch.GetElapsedTime(sample.Event.Start, now).TotalSeconds < 2) continue;
            Metrics.Record(sample.Event.Kind, sample.Work);
            Measured?.Invoke(sample.Event.Kind);
            _pending.RemoveAt(i);
            if (_pending.Count == 0) CompositionTarget.Rendering -= Rendered;
        }
    }

    public void Dispose()
    {
        _generation++;
        _pulse.Stop();
        CompositionTarget.Rendering -= Rendered;
        _pending.Clear();
    }
}
