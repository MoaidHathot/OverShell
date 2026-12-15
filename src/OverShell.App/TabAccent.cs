using System.Windows;
using System.Windows.Media;
using OverShell.Core.Appearance;

namespace OverShell.App;

/// <summary>
/// Deterministic accent colour per profile, so a given profile always gets the same dot
/// colour across restarts and tabs are told apart at a glance. The colour is one of the
/// palette's eight tab colours (<c>TabAccent.0</c>..<c>TabAccent.7</c>), the brush shared
/// application-wide, so a palette change repaints every dot at once.
/// </summary>
public static class TabAccent
{
    public static Brush For(string key) =>
        (Brush)Application.Current.FindResource(PaletteRoles.TabAccentKey(StableIndex(key, PaletteRoles.TabAccentCount)));

    /// <summary>FNV-1a — stable across processes, unlike string.GetHashCode.</summary>
    private static int StableIndex(string key, int modulo)
    {
        var hash = 2166136261u;
        foreach (var c in key)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return (int)(hash % (uint)modulo);
    }
}
