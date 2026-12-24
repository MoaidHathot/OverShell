using System.Globalization;

namespace OverShell.Core.Settings;

/// <summary>One archived session file, as listed for the history picker.</summary>
public sealed record ArchivedSession(string Path, DateTimeOffset SavedAt, DateTimeOffset? StartedAt, bool Interrupted, SessionCloseReason? CloseReason, IReadOnlyList<SavedTab> Tabs)
{
    public Blocks.SavedBlocks? Blocks { get; init; }
    public bool HasContent => Tabs.Count > 0 || Blocks?.Blocks is { Length: > 0 };
}

/// <summary>
/// Earlier sessions, kept under <c>sessions\</c> in the state root the way a browser keeps
/// "recently closed windows" (DESIGN.md §12.13): a copy of the live file is archived when
/// the window closes cleanly, and at start when the live file turns out to be interrupted —
/// so a session lost to a crash is never overwritten by the run that follows it before the
/// user had a chance to bring it back. The newest <see cref="Keep"/> are kept. Autosaves
/// (<see cref="SessionAutosaves"/>, §12.31) have a folder of their own below this one and are
/// neither listed nor pruned here.
/// </summary>
public static class SessionHistory
{
    public const int Keep = 10;

    private const string TimestampFormat = "yyyyMMdd-HHmmss";

    public static string Directory(string stateRoot) => Path.Combine(stateRoot, "sessions");

    /// <summary>
    /// Archives <paramref name="snapshot"/> unless it is empty or its tabs are the same as the
    /// newest archive's and no crash-history boundary would be lost. Repeated clean
    /// sessions collapse; distinct interrupted runs and clean closes after a crash must
    /// remain distinguishable for the restore-loop policy.
    /// Returns the archive path, or null when nothing was written.
    /// </summary>
    public static string? Archive(string stateRoot, SessionSnapshot snapshot, out string? error)
    {
        error = null;
        var directory = Directory(stateRoot);
        try
        {
            var history = List(stateRoot);
            var newest = history.FirstOrDefault();
            // Closing the final tab is a clean run boundary as well. Keep that
            // marker after an interrupted run, even though it has no tabs to reopen.
            if (snapshot.Tabs.Count == 0 && snapshot.Blocks?.Blocks is not { Length: > 0 } && newest?.Interrupted != true) return null;
            System.IO.Directory.CreateDirectory(directory);
            if (newest is not null && newest.Interrupted == snapshot.Interrupted &&
                (!snapshot.Interrupted || newest.StartedAt == snapshot.StartedAt) &&
                SameContents(newest, snapshot))
            {
                return null;
            }

            var stamp = snapshot.SavedAt.ToLocalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture);
            var name = $"{stamp}{(snapshot.Interrupted ? "-interrupted" : string.Empty)}.json";
            var path = Path.Combine(directory, name);
            for (var i = 2; File.Exists(path); i++)
            {
                path = Path.Combine(directory, $"{stamp}{(snapshot.Interrupted ? "-interrupted" : string.Empty)}-{i}.json");
            }

            // The archive says how the run ended even when the live file could not: a copy
            // of an interrupted file keeps its missing close reason, which is the point.
            if (!snapshot.Save(path, out error))
            {
                return null;
            }

            Prune(history, Keep - 1);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = e.Message;
            return null;
        }
    }

    /// <summary>Every archive that still parses, newest first.</summary>
    public static IReadOnlyList<ArchivedSession> List(string stateRoot) => ListDirectory(Directory(stateRoot));

    /// <summary>Every session file directly in <paramref name="directory"/> that still parses, newest first.</summary>
    internal static IReadOnlyList<ArchivedSession> ListDirectory(string directory)
    {
        if (!System.IO.Directory.Exists(directory))
        {
            return [];
        }

        var result = new List<ArchivedSession>();
        foreach (var path in System.IO.Directory.EnumerateFiles(directory, "*.json", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (SessionSnapshot.Load(path, out _) is { } snapshot)
            {
                result.Add(new ArchivedSession(path, snapshot.SavedAt, snapshot.StartedAt, snapshot.Interrupted, snapshot.CloseReason, snapshot.Tabs) { Blocks = snapshot.Blocks });
            }
        }

        return result.OrderByDescending(s => s.SavedAt).ThenByDescending(s => Sequence(s.Path)).ToList();
    }

    // The second archive in one clock second is named "…-2.json". Lexical
    // order puts the first file ahead of the second and -9 ahead of -10.
    private static int Sequence(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var dash = stem.LastIndexOf('-');
        return dash > 8 && int.TryParse(stem.AsSpan(dash + 1), out var index) ? index : 1;
    }

    /// <summary>The tabs as identity: what they run and where, not where their windows sat or when they closed.</summary>
    internal static string TabsJson(IReadOnlyList<SavedTab> tabs) =>
        System.Text.Json.JsonSerializer.Serialize(tabs.Select(t => new { t.ProfileId, t.WorkingDirectory, t.Label, t.SessionTitle, t.TerminalTitle, t.Group, t.Harness, t.AgentRunning, t.SessionId, t.ResumeCommand, t.Detached, t.ControlDenied }), Jsonc.SerializerOptions);

    internal static bool SameContents(ArchivedSession previous, SessionSnapshot snapshot) =>
        TabsJson(previous.Tabs) == TabsJson(snapshot.Tabs) && (previous.Blocks == null && snapshot.Blocks == null ||
            System.Text.Json.JsonSerializer.Serialize(previous.Blocks, Jsonc.SerializerOptions) == System.Text.Json.JsonSerializer.Serialize(snapshot.Blocks, Jsonc.SerializerOptions));

    /// <summary>Apply the same retention bound to a verified copy written directly into History.</summary>
    public static void Trim(string stateRoot) => Prune(List(stateRoot), Keep);

    private static void Prune(IReadOnlyList<ArchivedSession> previous, int retain)
    {
        // The list is already in snapshot order, even when several filenames share a second.
        foreach (var file in previous.Skip(retain))
        {
            try
            {
                File.Delete(file.Path);
            }
            catch (IOException)
            {
                // Someone has it open; next time.
            }
        }
    }
}
