using System.IO;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

internal sealed partial record InstanceRoots
{
    // Read from the same state pool, using its name mapping. Never enumerate
    // somebody else's isolated settings, parked work or temporary windows.
    private static bool OrdinaryDirectory(string path) => Directory.Exists(path) &&
        !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    private static bool Shared(string path) => OrdinaryDirectory(path) && !Directory.Exists(Path.Combine(path, "instance-config"));

    private IEnumerable<(string Name, string Path)> Neighbours(string current)
    {
        if (current != InstanceLaunch.Main && Shared(Root)) yield return (InstanceLaunch.Main, Root);
        var folder = Path.Combine(Root, "instances");
        if (!OrdinaryDirectory(folder)) yield break;
        var names = Names();
        var aliases = names.ToLookup(p => p.Value, p => p.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var dir in new DirectoryInfo(folder).EnumerateDirectories("id-*"))
        {
            var physical = dir.Name[3..];
            var name = aliases[physical].FirstOrDefault() ?? physical;
            if (names.TryGetValue(name, out var mapped) && !string.Equals(mapped, physical, StringComparison.OrdinalIgnoreCase)) continue;
            try { name = InstanceLaunch.CheckedName(name); } catch (ArgumentException) { continue; }
            if (name == current || name == InstanceLaunch.Main || name.StartsWith("temp-", StringComparison.Ordinal) ||
                name.StartsWith("park-", StringComparison.Ordinal) || !Shared(dir.FullName)) continue;
            yield return (name, dir.FullName);
        }
    }

    internal IReadOnlyList<HistoryEntry> ReadHistory(string current, string directory, bool localOnly, CancellationToken token)
    {
        var entries = new List<HistoryEntry>();
        void Read(string name, string path, bool local)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (OrdinaryDirectory(SessionHistory.Directory(path)))
                {
                    foreach (var archive in SessionHistory.List(path).Where(a => a.HasContent))
                        entries.Add(HistoryEntry.Snapshot(name, archive, local));
                    if (local && OrdinaryDirectory(SessionAutosaves.Directory(path)))
                        foreach (var copy in SessionAutosaves.List(path).Where(a => a.HasContent))
                            entries.Add(HistoryEntry.Snapshot(name, copy, true, autosave: true));
                }
                // Closing a last tab leaves an empty window. Its most recent
                // closed list still matters; never aggregate older copies of it.
                if (local) return;
                var file = Path.Combine(path, "session.json");
                if (File.Exists(file) && !File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint) &&
                    SessionSnapshot.Load(file, out _) is { CloseReason: not null } ended)
                    foreach (var tab in ended.RecentlyClosed.TakeLast(SessionSnapshot.RecentlyClosedLimit).Reverse())
                        if (tab.Lifetime?.History != false) entries.Add(HistoryEntry.Closed(name, tab, false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* A workspace can retire during the scan. */ }
        }

        Read(current, directory, true);
        if (!localOnly)
        {
            try { foreach (var (name, path) in Neighbours(current)) Read(name, path, false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { /* Keep local history available. */ }
        }
        return entries;
    }

    internal SessionSnapshot WindowSnapshot(InstanceLaunch.HistoryWindow request)
    {
        var directory = For(request.Workspace);
        var autosave = request.Reference.StartsWith("Autosave:", StringComparison.Ordinal);
        if (Shared(directory) && OrdinaryDirectory(SessionHistory.Directory(directory)) &&
            (!autosave || OrdinaryDirectory(SessionAutosaves.Directory(directory))))
        {
            var snapshots = autosave ? SessionAutosaves.List(directory) : SessionHistory.List(directory);
            var entry = snapshots.FirstOrDefault(a => a.HasContent && HistoryEntry.Snapshot(request.Workspace, a, false, autosave).WindowReference == request.Reference);
            if (entry != null && SessionSnapshot.Load(entry.Path, out _) is { } copy && copy.SavedAt == entry.SavedAt) return copy;
        }
        throw new InvalidOperationException("This snapshot is no longer available. Refresh History and choose another window.");
    }
}
