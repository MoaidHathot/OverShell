using System.Globalization;

namespace OverShell.Core.Settings;

/// <summary>
/// Autosaves (DESIGN.md §12.31): a copy of the session taken every few minutes while the window
/// runs and its tabs change, kept under <c>sessions\autosaves\</c> in the state root the way a
/// game keeps autosaves - so tabs lost to anything at all (a restart that ended them first, a
/// restore held after crashes, a start with <c>--fresh</c>, a mistake) can be opened again from
/// a few minutes before. Kept: every autosave of the last hour, the newest of each hour for a
/// day, the newest of each day for <c>session.autosaveDays</c>.
/// </summary>
public static class SessionAutosaves
{
    private const string TimestampFormat = "yyyyMMdd-HHmmss";

    public static string Directory(string stateRoot) => Path.Combine(SessionHistory.Directory(stateRoot), "autosaves");

    /// <summary>Every autosave that still parses, newest first.</summary>
    public static IReadOnlyList<ArchivedSession> List(string stateRoot) => SessionHistory.ListDirectory(Directory(stateRoot));

    /// <summary>
    /// Writes <paramref name="snapshot"/> as an autosave - unless it has no tabs, or the same tabs
    /// as the newest autosave - then lets go of the autosaves <see cref="Expired"/> names as of its
    /// <see cref="SessionSnapshot.SavedAt"/>. Returns the file written, or null.
    /// </summary>
    public static string? Write(string stateRoot, SessionSnapshot snapshot, int keepDays, out string? error)
    {
        error = null;
        if (snapshot.Tabs.Count == 0 && snapshot.Blocks?.Blocks is not { Length: > 0 })
        {
            return null;
        }

        var directory = Directory(stateRoot);
        try
        {
            var existing = List(stateRoot);
            if (existing.Count > 0 && SessionHistory.SameContents(existing[0], snapshot))
            {
                return null;
            }

            System.IO.Directory.CreateDirectory(directory);
            var stamp = snapshot.SavedAt.ToLocalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture);
            var path = Path.Combine(directory, stamp + ".json");
            for (var i = 2; File.Exists(path); i++)
            {
                path = Path.Combine(directory, $"{stamp}-{i}.json");
            }

            // What reopening needs: the tabs, the view, where the windows were. The closed-tab list
            // belongs to the live file, and a copy taken while running has no close reason.
            var copy = new SessionSnapshot
            {
                Version = snapshot.Version,
                SavedAt = snapshot.SavedAt,
                StartedAt = snapshot.StartedAt,
                View = snapshot.View,
                ActiveIndex = snapshot.ActiveIndex,
                Window = snapshot.Window,
                Tabs = snapshot.Tabs,
                Blocks = snapshot.Blocks,
                LayoutOverrides = snapshot.LayoutOverrides,
            };
            if (!copy.Save(path, out error))
            {
                return null;
            }

            var written = new ArchivedSession(path, copy.SavedAt, copy.StartedAt, copy.Interrupted, copy.CloseReason, copy.Tabs);
            foreach (var old in Expired([.. existing, written], copy.SavedAt, keepDays))
            {
                try
                {
                    File.Delete(old.Path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Someone has it open; the next autosave lets it go.
                }
            }

            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = e.Message;
            return null;
        }
    }

    /// <summary>
    /// The autosaves to let go as of <paramref name="now"/>: every one younger than an hour stays;
    /// older, the newest of each clock hour for a day, then the newest of each day for
    /// <paramref name="keepDays"/> days (one at least); anything older goes. Hours and days are
    /// read off the clock each autosave was written by.
    /// </summary>
    public static IReadOnlyList<ArchivedSession> Expired(IEnumerable<ArchivedSession> autosaves, DateTimeOffset now, int keepDays)
    {
        var horizon = TimeSpan.FromDays(Math.Max(1, keepDays));
        var hours = new HashSet<DateTime>();
        var days = new HashSet<DateTime>();
        var expired = new List<ArchivedSession>();
        foreach (var autosave in autosaves.OrderByDescending(a => a.SavedAt))
        {
            var age = now - autosave.SavedAt;
            var clock = autosave.SavedAt.DateTime;
            var keep = age < TimeSpan.FromHours(1)
                || (age < TimeSpan.FromDays(1) ? hours.Add(clock.Date.AddHours(clock.Hour)) : age < horizon && days.Add(clock.Date));
            if (!keep)
            {
                expired.Add(autosave);
            }
        }

        return expired;
    }
}
