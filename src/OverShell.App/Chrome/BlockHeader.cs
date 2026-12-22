using System.Windows;
using System.Windows.Controls;

namespace OverShell.App.Chrome;

/// <summary>The strip projects many leaves onto one header. The terminal registry is still per process.</summary>
internal sealed record BlockHeader(string Id, string Title, string Detail, string Glyph, string? Group,
    bool Selected, bool Attention, Action Select, Action Close, Action<FrameworkElement> Menu);

internal sealed class StripTemplates(DataTemplate terminal, DataTemplate blocks) : DataTemplateSelector
{
    public override DataTemplate SelectTemplate(object item, DependencyObject container) => item is BlockHeader ? blocks : terminal;
}
