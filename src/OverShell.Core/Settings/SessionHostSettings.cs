namespace OverShell.Core.Settings;

/// <summary>Host policies are pool-wide; UI reconnect policy belongs to the calling window.</summary>
public sealed class SessionHostSettings
{
    public int CheckpointSeconds { get; init; } = 5;
    public int HeartbeatSeconds { get; init; } = 5;
    public bool Reconnect { get; init; } = true;
    public int ReconnectSeconds { get; init; } = 30;
    public int HistoryMiB { get; init; } = 8;
    public int MemoryMiB { get; init; } = 128;
    public int DiskMiB { get; init; }

    /// <summary>Capacity in UTF-16 code units. Bound text, independently of process/renderer overhead.</summary>
    public int HistoryCapacity(int terminals) => (int)Math.Min((long)Math.Clamp(HistoryMiB, 1, 256) << 19,
        ((long)Math.Clamp(MemoryMiB, 4, 4096) << 19) / Math.Max(1, terminals));

    internal void Validate(List<string> problems)
    {
        if (CheckpointSeconds is < 1 or > 300) problems.Add("sessionHost.checkpointSeconds: expected 1–300 seconds; clamping");
        if (HeartbeatSeconds is < 2 or > 60) problems.Add("sessionHost.heartbeatSeconds: expected 2–60 seconds; clamping");
        if (ReconnectSeconds is < 5 or > 300) problems.Add("sessionHost.reconnectSeconds: expected 5–300 seconds; clamping");
        if (HistoryMiB is < 1 or > 256) problems.Add("sessionHost.historyMiB: expected 1–256 MiB; clamping");
        if (MemoryMiB is < 4 or > 4096) problems.Add("sessionHost.memoryMiB: expected 4–4096 MiB; clamping");
        if (DiskMiB is < 0 or > 128) problems.Add("sessionHost.diskMiB: expected 0–128 MiB; clamping");
    }
}
