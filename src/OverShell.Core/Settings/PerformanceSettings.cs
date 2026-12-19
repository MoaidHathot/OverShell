using OverShell.Core.Extensibility;

namespace OverShell.Core.Settings;

public sealed record PerformanceSettings
{
    public bool Enabled { get; init; }
    public int WindowSize { get; init; } = 512;
    public int StallMs { get; init; } = 100;
    public Dictionary<string, double> BudgetsMs { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public double Budget(Interaction kind)
    {
        if (kind == Interaction.DispatcherDelay) return Math.Clamp(StallMs, 10, 10000);
        foreach (var pair in BudgetsMs)
            if (string.Equals(kind.ToString(), pair.Key, StringComparison.OrdinalIgnoreCase) && pair.Value is > 0 and <= 60000) return pair.Value;
        return kind switch
        {
            Interaction.TabSwitch or Interaction.DashboardNavigation => 50,
            Interaction.PaletteFilter => 30,
            Interaction.GlobalDashboard => 200,
            _ => 100,
        };
    }
}
