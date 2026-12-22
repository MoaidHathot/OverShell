using OverShell.App.Diagnostics;
using OverShell.Core.Agents;
using OverShell.Core.Settings;

namespace OverShell.App.Agents;

/// <summary>
/// What every tab needs to detect and track the agent inside it. One instance per
/// window; tabs share the rules, the tuning and the screen reader. Rules and tuning are
/// swapped in place on a configuration reload; tabs read them on their next heartbeat.
/// </summary>
internal sealed class AgentServices
{
    public required AgentRules Rules { get; set; }

    public required DetectionSettings Detection { get; set; }

    public bool DetectVim { get; set; }

    /// <summary>Windows Terminal-compatible behaviours; read when a tab is created, so a reload applies to the next tab.</summary>
    public CompatibilitySettings Compatibility { get; set; } = new();

    public ScreenReader Screen { get; } = new();

    public required Hosting.LiveClient Client { get; init; }

    /// <summary>The endpoint's command queue for the integrations (§12.17); null when the endpoint failed to start.</summary>
    public Core.Integrations.TabCommandQueue? Commands { get; init; }

    public TraceLog Trace => TraceLog.Agents;
}
