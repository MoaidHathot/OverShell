using System.Globalization;
using System.Windows.Data;

namespace OverShell.App.Chrome;

/// <summary>True when the bound value is not null; lets a trigger show a control only when a nullable has a value.</summary>
public sealed class IsNotNullConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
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
