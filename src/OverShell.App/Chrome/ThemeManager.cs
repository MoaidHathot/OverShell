using System.Windows;
using System.Windows.Media;
using OverShell.Core;
using OverShell.Core.Appearance;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>
/// Decides and applies the colours (DESIGN.md §12.32): the palette <c>settings.palette</c> names
/// for the side <c>settings.theme</c> picks - <c>system</c> follows the Windows app mode - with its
/// own accent, or the one <c>settings.accent</c> asks for (the Windows accent in the variant that
/// reads on the palette, or a <c>#RRGGBB</c>). The colours go under any skin through
/// <see cref="SkinLoader.SetBase"/>, so a skin still wins and a change repaints live. High contrast
/// uses Windows' own chrome colours independently of the terminal scheme.
/// </summary>
internal static class ThemeManager
{
    /// <summary>Every palette: the built-ins and the user's <c>palettes\</c>; reloaded when that folder changes.</summary>
    public static PaletteCatalog Catalog { get; private set; } = PaletteCatalog.LoadDefaults();

    /// <summary>The palette on screen, its accent included.</summary>
    public static PaletteDefinition Palette { get; private set; } = PaletteCatalog.LoadDefaults().Resolve(null, light: false, out _);

    /// <summary>Why the palette on screen is not the one asked for, when it is not; else null.</summary>
    public static string? Problem { get; private set; }

    /// <summary>Last applied theme name (<c>dark</c>/<c>light</c>, the palette's kind) and the accent in use, for traces and the self-test.</summary>
    public static (string Theme, Color Accent, string AccentSource) Current { get; private set; } = ("dark", Color.FromRgb(0x4C, 0x8D, 0xFF), "palette");

    public static void LoadCatalog(Core.Plugins.PluginSet? plugins = null) => Catalog = PaletteCatalog.Load(AppPaths.PalettesDir, plugins ?? Core.Plugins.PluginSet.Empty);

    /// <summary>
    /// Applies the colours the settings and Windows call for, or <paramref name="previewPalette"/>
    /// in place of the configured one (the picker's live preview; nothing is written). Returns a
    /// one-line description for the trace.
    /// </summary>
    public static string Apply(AppSettings settings, string? previewPalette = null)
    {
        var light = settings.Theme?.ToLowerInvariant() switch
        {
            "light" => true,
            "dark" => false,
            _ => SystemTheme.AppsUseLightTheme(),
        };

        var palette = Catalog.Resolve(previewPalette ?? settings.PaletteChoice.For(light), light, out var problem);
        Problem = problem;

        var accentSource = "palette";
        var wanted = settings.Accent?.Trim() ?? "palette";
        PaletteColor? accent = null;
        if (wanted.StartsWith('#'))
        {
            if (wanted.Length == 7 && PaletteColor.TryParse(wanted, out var given))
            {
                accent = given;
                accentSource = wanted;
            }
            else
            {
                accentSource = $"palette ('{wanted}' is not a #RRGGBB colour)";
            }
        }
        else if (wanted.Equals("system", StringComparison.OrdinalIgnoreCase))
        {
            if (SystemTheme.Accent(onLight: palette.IsLight) is { } system)
            {
                accent = PaletteColor.Rgb(system.R, system.G, system.B);
                accentSource = "system";
            }
            else
            {
                accentSource = "palette (no system accent readable)";
            }
        }

        if (accent is { } a)
        {
            palette = Catalog.WithAccent(palette, a);
        }

        var colors = palette.ThemeColors().ToDictionary(c => c.Key, c => Color.FromArgb(c.Value.A, c.Value.R, c.Value.G, c.Value.B), StringComparer.Ordinal);
        if (SystemTheme.HighContrast) ApplySystemContrast(colors, SystemColors.WindowColor, SystemColors.WindowTextColor,
            SystemColors.HighlightColor, SystemColors.HighlightTextColor);
        var themeName = palette.IsLight ? "light" : "dark";
        SkinLoader.SetBase(themeName, colors);
        Palette = palette;

        var inUse = palette["Accent.Base"];
        Current = (themeName, Color.FromRgb(inUse.R, inUse.G, inUse.B), accentSource);
        return $"palette {palette.Id}{(previewPalette is null ? string.Empty : " (preview)")} - {themeName}; theme setting '{settings.Theme}'"
            + $"{(settings.Theme?.Equals("system", StringComparison.OrdinalIgnoreCase) == true ? $", Windows apps {(SystemTheme.AppsUseLightTheme() ? "light" : "dark")}" : string.Empty)}"
            + $"; accent {inUse} from {accentSource}{(SystemTheme.HighContrast ? "; high contrast on" : string.Empty)}{(problem is null ? string.Empty : $"; {problem}")}";
    }

    // Preserve the system colour pairs. Rows keep the window/text pair, with a
    // separate selection mark; a filled primary button uses the highlight pair.
    internal static void ApplySystemContrast(Dictionary<string, Color> colors, Color background, Color foreground, Color highlight, Color onHighlight)
    {
        foreach (var key in colors.Keys.ToArray())
        {
            colors[key] = key switch
            {
                "Accent.Base" or "Accent.Muted" or "Danger.Base" => highlight,
                "Accent.OnAccent" => onHighlight,
                "Surface.Border" or "Keycap.Border" or "Segment.Border" => foreground,
                "Keycap.Background" or "Segment.Background" or "Segment.Selected" or "Attention.Text" => background,
                _ when key.StartsWith("Surface.", StringComparison.Ordinal) => background,
                _ => foreground,
            };
        }
    }
}
