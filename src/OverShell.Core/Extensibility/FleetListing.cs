namespace OverShell.Core.Extensibility;

public enum FleetFilter { All, Waiting, Working, Done, Errors }
public enum FleetGrouping { State, Workspace, Project, Agent, None }

/// <summary>One directory snapshot, including counts for the available filters.
/// Labels are presentation only: navigation always uses the full live address.</summary>
public sealed record FleetListing(IReadOnlyList<DirectoryTab> Tabs, int Waiting, int Working, int Done, int Errors)
{
    public static FleetListing Search(IReadOnlyList<DirectoryHost> hosts, string text, string? localPool, bool inbox) =>
        Search(hosts, text, localPool, inbox, null);

    public static FleetListing Search(IReadOnlyList<DirectoryHost> hosts, string text, string? localPool, bool inbox, Func<DirectoryTab, string>? workspaceTitle)
    {
        var query = text.Trim();
        var matches = FleetSearch.IsAddress(query) && !query.Contains(":\\", StringComparison.Ordinal)
            ? FleetSearch.Find(hosts, query, localPool)
            : hosts.Tabs().Select(t => (Tab: t, Score: t.Score(query) ?? (workspaceTitle is null ? null : SearchScore(t)))).Where(m => m.Score.HasValue)
                .OrderByDescending(m => m.Score).Select(m => m.Tab);
        int? SearchScore(DirectoryTab tab) => Core.Search.FuzzyMatcher.Score(query, workspaceTitle!(tab));
        if (inbox) matches = matches.Where(t => t.Waiting || t.Attention);
        var found = matches.ToArray();
        return new(found, found.Count(t => t.State == "Blocked"), found.Count(t => t.State == "Working"),
            found.Count(t => t.State == "Done"), found.Count(t => t.State == "Error"));
    }

    public IEnumerable<DirectoryTab> Rows(FleetFilter filter, FleetGrouping group)
    {
        var filtered = Tabs.Where(t => filter switch
        {
            FleetFilter.Waiting => t.State == "Blocked",
            FleetFilter.Working => t.State == "Working",
            FleetFilter.Done => t.State == "Done",
            FleetFilter.Errors => t.State == "Error",
            _ => true,
        });
        return group switch
        {
            FleetGrouping.None => filtered,
            FleetGrouping.State => filtered.OrderBy(Rank).ThenBy(t => t.Waiting ? t.WaitingSince ?? DateTimeOffset.MaxValue : DateTimeOffset.MaxValue),
            _ => filtered.OrderBy(t => Section(t, group), StringComparer.OrdinalIgnoreCase).ThenBy(Rank),
        };
    }

    private static int Rank(DirectoryTab t) => t.Waiting ? 0 : t.State switch
    {
        "Working" => 1, "Done" => 2, "Exited" => 4, _ => 3,
    };

    public static string Section(DirectoryTab t, FleetGrouping group) => group switch
    {
        FleetGrouping.State => Rank(t) switch { 0 => "Needs attention", 1 => "Working", 2 => "Completed", 3 => "Other terminals", _ => "Exited" },
        FleetGrouping.Workspace => $"{t.Address.Pool ?? "default"}/{t.Address.Instance}",
        FleetGrouping.Project => t.Project ?? "No project",
        FleetGrouping.Agent => t.Harness ?? "Shells",
        _ => "",
    };
}
