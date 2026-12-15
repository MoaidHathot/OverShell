using System.Windows;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>
/// The style and density in force (DESIGN.md §12.32): <c>Theme/Style.Modern.xaml</c> or
/// <c>Theme/Style.Classic.xaml</c>, and <c>Theme/Density.Compact.xaml</c> when asked for, merged
/// into the application's resources after the tokens they override and before a skin, which
/// overrides them in turn. A swap is live: whatever sizes itself by <c>DynamicResource</c>
/// follows at once, and the window re-takes the templates (MainWindow.ApplyAppearance).
/// </summary>
internal static class StyleManager
{
    private static ResourceDictionary? _style;
    private static ResourceDictionary? _density;

    /// <summary><c>modern</c> or <c>classic</c>; empty before the first <see cref="Apply"/>.</summary>
    public static string Current { get; private set; } = string.Empty;

    public static bool Compact { get; private set; }

    /// <summary>Puts the settings' style and density in place. True when either changed.</summary>
    public static bool Apply(AppSettings settings)
    {
        var style = settings.ClassicStyle ? "classic" : "modern";
        var compact = settings.CompactDensity;
        if (_style is not null && style == Current && compact == Compact)
        {
            return false;
        }

        var merged = Application.Current.Resources.MergedDictionaries;
        var next = Load(style == "classic" ? "Theme/Style.Classic.xaml" : "Theme/Style.Modern.xaml");
        if (_style is not null && merged.IndexOf(_style) is var at and >= 0)
        {
            merged[at] = next;
        }
        else
        {
            // At start, before any skin: a skin's dictionary is added after it and wins.
            merged.Add(next);
        }

        _style = next;

        if (_density is not null)
        {
            merged.Remove(_density);
            _density = null;
        }

        if (compact)
        {
            _density = Load("Theme/Density.Compact.xaml");
            merged.Insert(merged.IndexOf(_style) + 1, _density);
        }

        Current = style;
        Compact = compact;
        return true;
    }

    private static ResourceDictionary Load(string path) =>
        (ResourceDictionary)Application.LoadComponent(new Uri(path, UriKind.Relative));
}
