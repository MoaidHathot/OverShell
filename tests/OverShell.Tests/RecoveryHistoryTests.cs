using OverShell.App.Hosting;
using OverShell.Core.Blocks;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public class RecoveryHistoryTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("overshell-history-");
    private static readonly DateTimeOffset Time = new(2026, 5, 10, 10, 33, 0, TimeSpan.Zero);
    public void Dispose() => _temp.Delete(true);
    private static SavedTab Terminal(string id) => new() { Id = id, Label = "Server", WorkingDirectory = "C:\\demo", ClosedAt = Time };
    private static SessionSnapshot Snapshot(int n) => new() { SavedAt = Time.AddMilliseconds(n), CloseReason = SessionCloseReason.Closed,
        Tabs = [Terminal(n.ToString()) with { Label = $"Server {n}" }], RecentlyClosed = [Terminal("previous")] };

    [Fact]
    public void Picking_across_revisions_prefers_latest_identity_without_collapsing_similar_shells()
    {
        var first = Terminal("a") with { Harness = "opencode", SessionId = "abc" };
        var latest = first with { Id = "new", ClosedAt = Time.AddMinutes(1), Label = "New title" };
        var prior = new ArchivedSession("window.json", Time, null, false, SessionCloseReason.Closed,
            [first, Terminal("b"), Terminal("c"), Terminal("d"), first with { Harness = "other", Id = "e" }]);
        var batch = HistoryBatch.Plan([new(HistoryEntry.Snapshot("work", prior, false)), new(HistoryEntry.Closed("main", latest, true))],
            [Terminal("different") with { NamingId = "b" }]);
        Assert.Equal(1, batch.AlreadyOpen);
        Assert.Equal(1, batch.Duplicates);
        Assert.Equal(["new", "c", "d", "e"], batch.Steps.SelectMany(s => s.Tabs.Select(t => t.Id!)).ToArray());
        Assert.False(batch.Steps.Last().IncludeContent);
    }

    [Fact]
    public void Explicit_subsets_do_not_revive_other_tabs_or_panels()
    {
        var source = new ArchivedSession("window.json", Time, null, false, SessionCloseReason.Closed, [Terminal("a"), Terminal("b"), Terminal("c")])
        {
            Blocks = new([new SavedBlock("notes", "builtin.preview", "preview")], [], null, [], [])
        };
        var entry = HistoryEntry.Snapshot("main", source, true);
        Assert.Equal(4, HistoryBatch.Plan([new(entry)], []).Count);
        var subset = HistoryBatch.Plan([new(entry, new HashSet<int> { 2, 0 })], []);
        Assert.Equal(2, subset.Count);
        Assert.Equal(["a", "c"], subset.Steps.Single().Tabs.Select(t => t.Id!).ToArray());
        Assert.Empty(HistoryBatch.Plan([new(entry, new HashSet<int>())], []).Steps);
    }

    [Fact]
    public void Shared_history_follows_renames_and_excludes_isolated_temporary_and_other_pools()
    {
        var roots = new InstanceRoots(_temp.FullName, null);
        foreach (var name in new[] { "main", "work", "private", "temp-one", "park-disposable" })
            Assert.NotNull(SessionHistory.Archive(roots.For(name), Snapshot(1), out _));
        Directory.CreateDirectory(Path.Combine(roots.For("private"), "instance-config"));
        Assert.NotNull(SessionHistory.Archive(new InstanceRoots(_temp.FullName, "other").Root, Snapshot(3), out _));
        Assert.NotNull(SessionAutosaves.Write(roots.Root, Snapshot(2), 7, out _));
        Assert.True(Snapshot(1).Save(Path.Combine(roots.For("work"), "session.json"), out _));
        roots.Rename("work", "tools");
        var history = roots.ReadHistory("main", roots.Root, false, default);
        Assert.Equal(4, history.Count);
        Assert.Equal("tools", history.Single(e => e.Kind == HistoryKind.Tab).Workspace);
        Assert.Single(history, e => e.Kind == HistoryKind.Autosave);
        var window = history.Single(e => e.Workspace == "tools" && e.Kind == HistoryKind.Window);
        var request = InstanceLaunch.Parse(["--reopen-window", "tools", window.WindowReference!]);
        Assert.True(request.Independent);
        Assert.Equal("1", roots.WindowSnapshot(request.ReopenWindow!).Tabs.Single().Id);
        Assert.Throws<InvalidOperationException>(() => roots.WindowSnapshot(new("private", window.WindowReference!)));
        Assert.Throws<InvalidOperationException>(() => roots.WindowSnapshot(new("tools", "../session.json")));
        Assert.Throws<ArgumentException>(() => InstanceLaunch.Parse(["--reopen-window", "tools", window.WindowReference!, "--instance", "main"]));
        Assert.Single(roots.ReadHistory("private", roots.For("private"), true, default));
        File.Delete(window.Archive!.Path);
        Assert.Throws<InvalidOperationException>(() => roots.WindowSnapshot(request.ReopenWindow!));
    }

    [Fact]
    public void Rapid_closures_retain_the_newest_ten_even_in_one_second()
    {
        for (var n = 0; n < 15; n++) Assert.NotNull(SessionHistory.Archive(_temp.FullName, Snapshot(n), out _));
        Assert.Equal(Enumerable.Range(5, 10).Reverse().Select(n => n.ToString()), SessionHistory.List(_temp.FullName).Select(a => a.Tabs.Single().Id));
    }
}
