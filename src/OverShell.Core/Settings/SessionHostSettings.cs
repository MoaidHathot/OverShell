namespace OverShell.Core.Settings;

/// <summary>Host policies are pool-wide; UI reconnect policy belongs to the calling window.</summary>
public sealed class SessionHostSettings
{
    public int CheckpointSeconds { get; init; } = 5;
    public int HeartbeatSeconds { get; init; } = 5;
    public bool Reconnect { get; init; } = true;
    public int ReconnectSeconds { get; init; } = 30;

    internal void Validate(List<string> problems)
    {
        if (CheckpointSeconds is < 1 or > 300) problems.Add("sessionHost.checkpointSeconds: expected 1–300 seconds; clamping");
        if (HeartbeatSeconds is < 2 or > 60) problems.Add("sessionHost.heartbeatSeconds: expected 2–60 seconds; clamping");
        if (ReconnectSeconds is < 5 or > 300) problems.Add("sessionHost.reconnectSeconds: expected 5–300 seconds; clamping");
    }
}
