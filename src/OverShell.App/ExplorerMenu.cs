using System.IO;
using Microsoft.Win32;

namespace OverShell.App;

/// <summary>Opt-in per-user Explorer verbs. Explorer supplies a directory as data, without a command interpreter.</summary>
internal static class ExplorerMenu
{
    private const string Root = @"Software\Classes";
    private const string Owner = "OverShell.OpenDirectory.1";
    private static readonly (string Path, string Placeholder)[] Entries =
    [(@"Directory\shell\OverShell.OpenHere", "%1"), (@"Directory\Background\shell\OverShell.OpenHere", "%V")];

    internal static string Apply(string action, string executable, string root = Root)
    {
        if (action is not ("register" or "unregister" or "status")) throw new ArgumentException("Use explorer register|unregister|status");
        if (!Path.IsPathFullyQualified(executable) || executable.Contains('"')) throw new ArgumentException("Expected an absolute executable path");
        // Check both before touching either verb, so a foreign key cannot
        // leave the folder and background commands pointing to different apps.
        foreach (var entry in Entries)
        {
            var path = root + "\\" + entry.Path;
            using var key = Registry.CurrentUser.OpenSubKey(path);
            if (key != null && key.GetValue("OverShellOwner") as string != Owner)
                throw new InvalidOperationException("Another program owns the Explorer menu key: " + path);
        }
        var ready = 0;
        foreach (var entry in Entries)
        {
            var path = root + "\\" + entry.Path;
            using var existing = Registry.CurrentUser.OpenSubKey(path);
            // Keep the final quote out of reach of a drive root's trailing backslash.
            var command = $"\"{executable}\" --open-directory \"{entry.Placeholder}\\.\"";
            if (action == "status")
            {
                using var value = existing?.OpenSubKey("command");
                if (string.Equals(value?.GetValue(null) as string, command, StringComparison.OrdinalIgnoreCase)) ready++;
            }
            else if (action == "unregister")
            {
                if (existing != null) Registry.CurrentUser.DeleteSubKeyTree(path, false);
            }
            else
            {
                using var key = Registry.CurrentUser.CreateSubKey(path);
                key.SetValue("OverShellOwner", Owner);
                key.SetValue(null, "Open in OverShell");
                key.SetValue("Icon", $"\"{executable}\",0");
                key.SetValue("MultiSelectModel", "Single");
                using var cmd = key.CreateSubKey("command");
                cmd.SetValue(null, command);
                ready++;
            }
        }
        return action == "unregister" ? "Removed Open in OverShell for this user" :
            ready == Entries.Length ? $"Open in OverShell · registered for {executable}" : "Open in OverShell · not registered for this executable";
    }
}
