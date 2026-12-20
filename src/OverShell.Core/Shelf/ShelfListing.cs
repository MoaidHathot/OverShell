using System.Text.RegularExpressions;
using OverShell.Core.Extensibility;
using OverShell.Core.Search;
using OverShell.Core.Settings;

namespace OverShell.Core.Shelf;

public enum WorkGroup { Project, Directory, Branch, Workspace, Agent, Recovery, Activity, Date, None }

public sealed record WorkRow(SavedWork Item, RecoveryKind Kind, DirectoryTab? Live, bool Background, string? Problem = null)
{
    public string Title => Item.Title;
    public string Project => Item.Tab.Project ?? Item.Tab.WorkingDirectory?.TrimEnd('\\', '/').Split('\\', '/').LastOrDefault() ?? "Other";
    public string Agent => Item.Tab.Harness ?? Item.Tab.ProfileName ?? "Shell";
    public string Readiness => Kind switch
    {
        RecoveryKind.Conversation => "Resumable",
        RecoveryKind.Context => "Context saved",
        RecoveryKind.Snapshot => "Snapshot only",
        _ => "Needs attention",
    };
    public string Activity => Background ? "Background" : Live is null ? "Closed" : "Open";
    public string Status => Live is null ? Readiness : Background ? "Background" : "Live";
    public string Detail => $"{Agent}  ·  {Project}  ·  {Item.SavedAt.LocalDateTime:MMM d, HH:mm}";
    public string Labels => string.Join("  ", Item.Tags.Select(t => "#" + t));
    public string Section { get; init; } = "";
    public bool Running => Live is not null && Live.State != "Exited";
    public override string ToString() => $"{Title} · {Detail} · {Status}";

    public string Group(WorkGroup by) => by switch
    {
        WorkGroup.Project => Project,
        WorkGroup.Directory => Item.Tab.WorkingDirectory ?? "Unknown directory",
        WorkGroup.Branch => Item.Branch ?? "No branch",
        WorkGroup.Workspace => new InstanceBadge().ListTitle(Item.Workspace),
        WorkGroup.Agent => Agent,
        WorkGroup.Recovery => Readiness,
        WorkGroup.Activity => Activity,
        WorkGroup.Date => Item.SavedAt.LocalDateTime.ToString("yyyy-MM-dd"),
        _ => "",
    };
}

/// <summary>Library, command palette and MCP use the same filter semantics. Never search terminal output implicitly.</summary>
public static partial class ShelfListing
{
    [GeneratedRegex("(?:[^\\s\"]+|\"[^\"]*\")+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Terms { get; }

    public static WorkRow[] Search(IEnumerable<WorkRow> rows, string? query, DateTimeOffset now, WorkGroup group = WorkGroup.None)
    {
        var terms = Terms.Matches(query ?? "").Select(m => m.Value.Replace("\"", "", StringComparison.Ordinal)).ToArray();
        var archive = terms.Any(t => t.Equals("status:archived", StringComparison.OrdinalIgnoreCase));
        var matching = rows.Where(row => row.Item.Archived == archive && terms.All(term => Matches(row, term, now)))
            .OrderByDescending(r => r.Item.Pinned).ThenByDescending(r => r.Item.SavedAt);
        return matching.Select(r => r with { Section = r.Group(group) }).ToArray();
    }

    private static bool Matches(WorkRow row, string term, DateTimeOffset now)
    {
        var item = row.Item;
        var tab = item.Tab;
        static bool Has(string? text, string fragment) => text?.Contains(fragment, StringComparison.OrdinalIgnoreCase) == true;
        if (term.StartsWith('#')) return item.Tags.Contains(term[1..], StringComparer.OrdinalIgnoreCase);
        if (term.StartsWith('@')) return Has(row.Agent, term[1..]);
        var i = term.IndexOf(':');
        var value = term[(i + 1)..];
        switch (i <= 0 ? "" : term[..i].ToLowerInvariant())
        {
            case "project": return Has(row.Project, value);
            case "branch": return Has(item.Branch, value);
            case "agent": return Has(row.Agent, value);
            case "directory": return Has(tab.WorkingDirectory, value);
            case "workspace": return Has(item.Workspace, value);
            case "collection": return item.Collections.Contains(value, StringComparer.OrdinalIgnoreCase);
            case "tag": return item.Tags.Contains(value, StringComparer.OrdinalIgnoreCase);
            case "status": return value.ToLowerInvariant() switch
            {
                "archived" => item.Archived, "pinned" => item.Pinned, "background" => row.Background,
                "running" or "live" => row.Running, "open" => row.Live is not null && !row.Background,
                "closed" => row.Live is null, "resumable" => row.Kind == RecoveryKind.Conversation,
                "attention" => row.Kind == RecoveryKind.Attention, "context" => row.Kind == RecoveryKind.Context,
                "snapshot" => row.Kind == RecoveryKind.Snapshot,
                "forgotten" => now - (item.LastOpened > item.SavedAt ? item.LastOpened.Value : item.SavedAt) >= TimeSpan.FromDays(30),
                "recent" => now - item.SavedAt <= TimeSpan.FromDays(7), _ => false,
            };
        }
        return FuzzyMatcher.Score(term, item.Title, item.Note, item.Branch, row.Project, tab.WorkingDirectory, row.Agent,
            tab.Group, item.Workspace, item.Handoff?.Summary, row.Labels, string.Join(' ', item.Collections)) is not null;
    }
}
