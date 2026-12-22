namespace OverShell.Core.Settings;

/// <summary>A closure in this workspace, or a point-in-time copy. Copies are
/// reusable. Only successfully reopened local closures leave the undo stack.</summary>
public enum HistoryKind { Tab, App, Window, Autosave }

public sealed record HistoryEntry(HistoryKind Kind, string Workspace, bool Local, DateTimeOffset When,
    IReadOnlyList<SavedTab> Tabs, ArchivedSession? Archive = null, string? ContentId = null,
    string? ContentTitle = null, string? Directory = null, string? App = null)
{
    public int ContentCount => Kind == HistoryKind.App ? 1 :
        Archive?.Blocks?.Blocks?.Count(b => b is { Host: not "terminal", Controlled: false }) ?? 0;

    public static HistoryEntry Closed(string workspace, SavedTab tab, bool local) =>
        new(HistoryKind.Tab, workspace, local, tab.ClosedAt ?? DateTimeOffset.MinValue, [tab]);

    public static HistoryEntry Snapshot(string workspace, ArchivedSession archive, bool local, bool autosave = false) =>
        new(autosave ? HistoryKind.Autosave : HistoryKind.Window, workspace, local, archive.SavedAt, archive.Tabs, archive);

    // The receiver resolves this against the allowed archive list. No absolute
    // directory, tab data, resume command or arbitrary filename travels on argv.
    public string? WindowReference => Archive == null ? null :
        $"{Kind}:{Path.GetFileNameWithoutExtension(Archive.Path)}:{Archive.SavedAt.UtcTicks}";
}

/// <summary>Null means a whole entry, including its layout. An explicit subset
/// restores just those terminals and never pulls in unselected content.</summary>
public sealed record HistoryChoice(HistoryEntry Entry, IReadOnlySet<int>? Indices = null);

public sealed record HistoryStep(HistoryEntry Entry, IReadOnlyList<SavedTab> Tabs, bool IncludeContent);

public sealed record HistoryBatch(IReadOnlyList<HistoryStep> Steps, int AlreadyOpen, int Duplicates)
{
    public int TabCount => Steps.Sum(step => step.Tabs.Count);
    public int ContentCount => Steps.Sum(step => step.IncludeContent ? step.Entry.ContentCount : 0);
    public int Count => TabCount + ContentCount;

    // Names and directories are not identities: two shells often share both.
    // An integration session ID only has meaning within its harness.
    private sealed class Identities
    {
        private readonly HashSet<string> _tabs = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<(string Harness, string Session)> _agents = [];

        public bool Contains(SavedTab tab) =>
            (tab.NamingId ?? tab.Id) is { Length: > 0 } id && _tabs.Contains(id) ||
            tab.SessionId is { Length: > 0 } session && _agents.Contains((tab.Harness?.ToLowerInvariant() ?? "", session));

        public void Add(SavedTab tab)
        {
            if ((tab.NamingId ?? tab.Id) is { Length: > 0 } id) _tabs.Add(id);
            if (tab.SessionId is { Length: > 0 } session) _agents.Add((tab.Harness?.ToLowerInvariant() ?? "", session));
        }
    }

    public static HistoryBatch Plan(IEnumerable<HistoryChoice> choices, IEnumerable<SavedTab> open)
    {
        var current = new Identities();
        foreach (var tab in open) current.Add(tab);
        var batch = new Identities();
        var steps = new List<HistoryStep>();
        int already = 0, duplicates = 0;
        foreach (var choice in choices.OrderByDescending(c => c.Entry.When))
        {
            var entry = choice.Entry;
            var tabs = new List<SavedTab>();
            for (var i = 0; i < entry.Tabs.Count; i++)
            {
                if (choice.Indices != null && !choice.Indices.Contains(i)) continue;
                var tab = entry.Tabs[i];
                if (current.Contains(tab)) { already++; continue; }
                if (batch.Contains(tab)) { duplicates++; continue; }
                batch.Add(tab);
                tabs.Add(tab);
            }
            var whole = choice.Indices == null && tabs.Count == entry.Tabs.Count;
            if (tabs.Count > 0 || whole && entry.ContentCount > 0) steps.Add(new(entry, tabs, whole));
        }
        return new(steps, already, duplicates);
    }
}
