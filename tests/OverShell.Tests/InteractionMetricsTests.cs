using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public class InteractionMetricsTests
{
    [Fact]
    public void Rolling_samples_include_tail_latency_and_report_missing_frames_separately()
    {
        var metrics = new InteractionMetrics();
        metrics.Record(Interaction.TabSwitch, 900);
        Assert.All(metrics.Snapshot(), row => Assert.Equal(0, row.Work.Count));
        metrics.Configure(new PerformanceSettings { Enabled = true, WindowSize = 16, BudgetsMs = new() { ["tabSwitch"] = 12 } });
        metrics.Record(Interaction.TabSwitch, 999, 999);
        for (var i = 1; i <= 16; i++) metrics.Record(Interaction.TabSwitch, i, i == 1 ? null : i * 2);
        var summary = metrics.Snapshot().Single(s => s.Interaction == "TabSwitch");
        Assert.Equal(16, summary.Work.Count);
        Assert.Equal(16, summary.Work.P95Ms);
        Assert.Equal(4, summary.Work.OverBudget);
        Assert.Equal(15, summary.ToFrame.Count);
        Assert.Equal(1, summary.MissingFrames);
        Assert.Equal(32, summary.ToFrame.MaximumMs);
        metrics.Configure(new PerformanceSettings());
        Assert.All(metrics.Snapshot(), row => Assert.Equal(0, row.Work.Count));
    }
}
