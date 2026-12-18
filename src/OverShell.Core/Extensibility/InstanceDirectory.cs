using OverShell.Core.Search;

namespace OverShell.Core.Extensibility;

/// <summary>Stable addresses for the duration of a live workspace. Never substitute a label, hint or recycled name on navigation.</summary>
public sealed record TerminalAddress(string? Pool, string Instance, string Generation, string Id);
public sealed record DirectoryTab(TerminalAddress Address, string Hint, string Label, string? Alias, string? Project,
    string? Directory, string? Harness, string State, bool Attention, DateTimeOffset? WaitingSince, string? Message, int? ProcessId)
{
    public bool Waiting => State is "Blocked" or "Error";
    public int? Score(string text) => FuzzyMatcher.Score(text, Label, Alias, Project, Directory, Harness, State, Message, Address.Instance);
}

public sealed record DirectoryInstance(string Name, string Generation, int? UiPid, string? Version, bool Temporary,
    bool Isolated, IReadOnlyList<DirectoryTab> Tabs, string? Executable = null, string? PreviousExecutable = null);
public sealed record DirectoryHost(string? Pool, HostHealth Health, IReadOnlyList<DirectoryInstance> Instances);

/// <summary>Read-only inventory and explicit, ID-bound presentation. No session descriptors or control credentials.</summary>
public interface IInstanceDirectory
{
    string CurrentName { get; }
    string? CurrentPool { get; }
    Task<IReadOnlyList<DirectoryHost>> InspectAsync(bool allPools = false, CancellationToken cancellation = default);
    void Present(TerminalAddress address, bool floating = false);
}

public static class FleetSearch
{
    public static IEnumerable<DirectoryTab> Tabs(this IEnumerable<DirectoryHost> hosts) =>
        hosts.SelectMany(h => h.Instances).SelectMany(i => i.Tabs);

    public static IEnumerable<DirectoryTab> Inbox(this IEnumerable<DirectoryTab> tabs) => tabs.Where(t => t.Attention || t.Waiting)
        .OrderByDescending(t => t.Waiting).ThenBy(t => t.WaitingSince ?? DateTimeOffset.MaxValue);
}
