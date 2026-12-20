using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using OverShell.Core.Appearance;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>Same mark in the caption, instance list, preview and global dashboard.</summary>
internal sealed record WorkspaceMark(string Glyph, Brush Fill)
{
    public static WorkspaceMark For(InstanceBadge badge, string? pool, string name)
    {
        var glyph = badge.Mark(name);
        if (SystemTheme.HighContrast) return new(glyph, SystemColors.HighlightBrush);
        if (badge.Color is { Length: 7 } hex && PaletteColor.TryParse(hex, out var color))
        {
            var fill = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            fill.Freeze();
            return new(glyph, fill);
        }

        return new(glyph, pool is null && name == "main" ? (Brush)Application.Current.FindResource("Accent.Base")
            : TabAccent.For($"{pool ?? "default"}/{name}"));
    }
}

/// <summary>Follow the live colour property, including changes to an already displayed palette swatch.</summary>
public sealed class WorkspaceInk : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        if (value is not Color c) return DependencyProperty.UnsetValue;
        if (SystemTheme.HighContrast && c == SystemColors.HighlightColor) return SystemColors.HighlightTextBrush;
        return PaletteColor.Contrast(PaletteColor.Black, PaletteColor.Rgb(c.R, c.G, c.B)) >= 4.5 ? Brushes.Black : Brushes.White;
    }

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
}
