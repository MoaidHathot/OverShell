using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using OverShell.Core.Appearance;

namespace OverShell.App.Chrome;

/// <summary>True when the bound value is not null; lets a trigger show a control only when a nullable has a value.</summary>
public sealed class IsNotNullConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A selected horizontal tab takes the terminal's background, which
/// can be dark under a light palette or vice versa. Follow both live colours.</summary>
public sealed class TabInkConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [Color ink, Color chrome, bool active, Color terminal]) return DependencyProperty.UnsetValue;
        var surface = active ? terminal : chrome;
        var readable = new PaletteColor(ink.A, ink.R, ink.G, ink.B).ReadableOn(PaletteColor.Rgb(surface.R, surface.G, surface.B));
        var brush = new SolidColorBrush(Color.FromRgb(readable.R, readable.G, readable.B));
        brush.Freeze();
        return brush;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// A small-caps heading - "DUMPIFY" - for the modern style's group headers: upper case, letters
/// spaced with hair spaces. WPF's TextBlock has no letter spacing, and tracking is what makes
/// upper-case labels this small legible.
/// </summary>
public sealed class TrackedCapsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text ? string.Join('\u200A', text.ToUpper(culture).EnumerateRunes()) : value;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
