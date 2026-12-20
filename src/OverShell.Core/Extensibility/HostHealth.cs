namespace OverShell.Core.Extensibility;

/// <summary>Host counters in bytes; the journal is a subset of process memory.</summary>
public sealed record HostHealth(int ProcessId, string Version, int Protocol, string Executable, DateTimeOffset Started,
    long WorkingSetBytes, long PrivateBytes, int Windows, int Terminals, long JournalBytes,
    long PendingBytes, string? CheckpointError, bool Retiring = false, long DiskBytes = 0)
{
    /// <summary>Current combined text budget, not a limit on total host memory. Unknown on older hosts.</summary>
    public long? HistoryLimitBytes { get; init; }
    /// <summary>Null means the host predates capability reporting.</summary>
    public HostCapabilities? Capabilities { get; init; }
    /// <summary>Notification area status; null for hosts without tray reporting.</summary>
    public string? TrayStatus { get; init; }
    public int? BackgroundWorkspaces { get; init; }
}

public sealed record HostCapabilities(bool LiveShortcuts, bool LiveFloats, bool PanelGeometry, bool MoveReceipts)
{
    /// <summary>Can stage a new workspace directly from a live selection, without starting a default shell.</summary>
    public bool MoveToNewWindow { get; init; }
    public bool SavedTerminals { get; init; }
}
