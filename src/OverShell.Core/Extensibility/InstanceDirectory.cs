using OverShell.Core.Search;

namespace OverShell.Core.Extensibility;

/// <summary>Stable addresses for the duration of a live workspace. Never substitute a label, hint or recycled name on navigation.</summary>
public sealed record TerminalAddress(string? Pool, string Instance, string Generation, string Id);
public sealed record DirectoryTab(TerminalAddress Address, string Hint, string Label, string? Alias, string? Project,
    string? Directory, string? Harness, string State, bool Attention, DateTimeOffset? WaitingSince, string? Message, int? ProcessId)
{
    public DateTimeOffset? WorkingSince { get; init; }
    public string? SessionId { get; init; }
    public bool HasSessionIdentity { get; init; }
    /// <summary>The running integration reported this conversation; a saved resume target alone is not confirmation.</summary>
    public bool? SessionReported { get; init; }
    /// <summary>Unknown until the shell supplies a prompt or command mark. Quiet output is not a prompt.</summary>
    public bool? AtPrompt { get; init; }
    /// <summary>The UI still owns a pending command, delivery or draft. Null when unreported.</summary>
    public bool? PendingInput { get; init; }
    public bool ControlDenied { get; init; }
    public string? NamingId { get; init; }
    public bool Waiting => State is "Blocked" or "Error";
    public int? Score(string text) => FuzzyMatcher.Score(text, Label, Alias, Project, Directory, Harness, State, Message, Address.Instance, Address.Pool, Address.Id);
}

public sealed record DirectoryInstance(string Name, string Generation, int? UiPid, string? Version, bool Temporary,
    bool Isolated, IReadOnlyList<DirectoryTab> Tabs, string? Executable = null, string? PreviousExecutable = null)
{
    public bool Parked { get; init; }
}
public sealed record DirectoryHost(string? Pool, HostHealth Health, IReadOnlyList<DirectoryInstance> Instances);
public enum InstanceOperation { Rename, Disconnect, Terminate, Retire, CancelRetirement, CloseSavedTab }
public sealed record InstanceRequest(string? Pool, string Generation, InstanceOperation Operation, string? Name = null)
{
    /// <summary>Optional snapshot of exactly what the operator approved. A live
    /// generation alone doesn't indicate new tabs, a rename or a new controller.</summary>
    public WorkspaceScope? Expected { get; init; }
    /// <summary>Extra checks at the point of a host restart, even if a tab switched conversations without changing its ID.</summary>
    public RestartTarget[]? HostUpgrade { get; init; }
    public sealed record RestartTarget(string Id, int? ProcessId, string? NamingId, string? Directory, string? Harness, string? SessionId)
    {
        public static RestartTarget For(DirectoryTab tab) => new(tab.Address.Id, tab.ProcessId, tab.NamingId, tab.Directory, tab.Harness, tab.SessionId);
    }

    public static InstanceRequest ForWorkspace(string? pool, DirectoryInstance instance, InstanceOperation operation) =>
        new(pool, instance.Generation, operation)
        {
            Expected = new(instance.Name, instance.UiPid, instance.Tabs.Select(t => t.Address.Id).ToArray()),
        };
}

public sealed record WorkspaceScope(string Name, int? UiPid, string[] TabIds)
{
    public bool Matches(string name, int? uiPid, IEnumerable<string> ids) =>
        Name == name && UiPid == uiPid && TabIds is not null && TabIds.ToHashSet(StringComparer.Ordinal).SetEquals(ids);
}

/// <summary>Read-only inventory and explicit, ID-bound presentation. No session descriptors or control credentials.</summary>
public interface IInstanceDirectory
{
    string CurrentName { get; }
    string? CurrentPool { get; }
    Task<IReadOnlyList<DirectoryHost>> InspectAsync(bool allPools = false, CancellationToken cancellation = default);
    void Present(TerminalAddress address, bool floating = false);
    Task<string?> ManageAsync(InstanceRequest request, CancellationToken cancellation = default);
}

public static class FleetSearch
{
    public static bool IsAddress(string query)
    {
        var separator = query.IndexOf(':');
        return separator > 0 && separator + 1 < query.Length && !char.IsWhiteSpace(query[separator + 1]) &&
            query[..separator].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '/' or '*');
    }

    public static IEnumerable<DirectoryTab> Find(IEnumerable<DirectoryHost> hosts, string query, string? localPool)
    {
        if (!IsAddress(query)) return [];
        var split = query.IndexOf(':');
        var name = query[..split];
        var text = query[(split + 1)..];
        bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        return hosts.Tabs().Where(t => name == "*" || Same(name, t.Address.Instance) ||
                Same(name, $"{t.Address.Pool ?? "default"}/{t.Address.Instance}"))
            .Select(t => (Tab: t, Score: Same(t.Hint, text) ? int.MaxValue : Same(t.Alias, text) ? int.MaxValue - 1 : t.Score(text)))
            .Where(x => x.Score.HasValue).OrderByDescending(x => x.Score).ThenByDescending(x => Same(x.Tab.Address.Pool, localPool))
            .Select(x => x.Tab);
    }

    public static IEnumerable<DirectoryTab> Tabs(this IEnumerable<DirectoryHost> hosts) =>
        hosts.SelectMany(h => h.Instances).SelectMany(i => i.Tabs);

    public static IEnumerable<DirectoryTab> Inbox(this IEnumerable<DirectoryTab> tabs) => tabs.Where(t => t.Attention || t.Waiting)
        .OrderByDescending(t => t.Waiting).ThenBy(t => t.WaitingSince ?? DateTimeOffset.MaxValue);
}
