using System.Windows;
using System.Windows.Media;
using OverShell.Core.Appearance;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>Same mark in the caption, instance list, preview and global dashboard.</summary>
internal sealed record WorkspaceMark(string Glyph, Brush Fill, Brush Ink)
{
    public static WorkspaceMark For(InstanceBadge badge, string? pool, string name)
    {
        var glyph = badge.Mark(name);
        if (SystemTheme.HighContrast) return new(glyph, SystemColors.HighlightBrush, SystemColors.HighlightTextBrush);
        if (badge.Color is { Length: 7 } hex && PaletteColor.TryParse(hex, out var color))
        {
            var fill = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            fill.Freeze();
            return new(glyph, fill, PaletteColor.Contrast(PaletteColor.Black, color) >= 4.5 ? Brushes.Black : Brushes.White);
        }

        if (pool is null && name == "main")
            return new(glyph, (Brush)Application.Current.FindResource("Accent.Base"), (Brush)Application.Current.FindResource("Accent.OnAccent"));
        var accent = (SolidColorBrush)TabAccent.For($"{pool ?? "default"}/{name}");
        var rgb = accent.Color;
        return new(glyph, accent, PaletteColor.Contrast(PaletteColor.Black, PaletteColor.Rgb(rgb.R, rgb.G, rgb.B)) >= 4.5 ? Brushes.Black : Brushes.White);
    }
}
