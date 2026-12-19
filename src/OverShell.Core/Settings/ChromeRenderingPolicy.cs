namespace OverShell.Core.Settings;

public enum ChromeRenderMode { Adaptive, System, Software }

/// <summary>Only repeated, synchronous WPF window stalls justify a process-wide
/// fallback. No timer, persisted hardware guess or repeated switching.</summary>
public sealed class ChromeRenderingPolicy
{
    private readonly Queue<(long At, bool Slow)> _recent = new(4);
    public ChromeRenderMode Mode { get; private set; }
    public bool UseSoftware { get; private set; }

    public void Configure(ChromeRenderMode mode)
    {
        if (Mode == mode) return; // unrelated settings reloads must not reset a successful fallback
        _recent.Clear();
        Mode = mode;
        UseSoftware = mode == ChromeRenderMode.Software;
    }

    /// <returns>True only on the transition to software.</returns>
    public bool Observe(long nowMs, double showMs)
    {
        if (Mode != ChromeRenderMode.Adaptive || UseSoftware) return false;
        while (_recent.TryPeek(out var oldest) && nowMs - oldest.At > 60000) _recent.Dequeue();
        if (_recent.Count == 4) _recent.Dequeue();
        _recent.Enqueue((nowMs, showMs >= 100));
        if (_recent.Count(s => s.Slow) < 3) return false;
        UseSoftware = true;
        return true;
    }
}
