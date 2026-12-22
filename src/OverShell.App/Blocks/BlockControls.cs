using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace OverShell.App.Blocks;

internal static class BlockControls
{
    internal static TextBlock Text(string text, double size = 13, string brush = "Text.Primary")
    {
        var label = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        label.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Ui");
        return label;
    }

    internal static Button Icon(string glyph, string label, Action click, double size = 28)
    {
        var button = new Button { Content = glyph, ToolTip = label, Width = size, Height = size, Cursor = System.Windows.Input.Cursors.Hand };
        AutomationProperties.SetName(button, label);
        button.SetResourceReference(FrameworkElement.StyleProperty, "ChromeIconButton");
        button.Click += (_, _) => click();
        return button;
    }

    internal static Button Button(string text, Action click, bool accent = false)
    {
        var button = new Button { Content = text, Focusable = true, MinHeight = 28, Padding = new Thickness(10, 4, 10, 4) };
        button.SetResourceReference(FrameworkElement.StyleProperty, accent ? "Block.Primary" : "Block.Button");
        button.Click += (_, _) => click();
        return button;
    }

    internal static TextBox Input(string value = "")
    {
        var field = new TextBox { Text = value };
        field.SetResourceReference(FrameworkElement.StyleProperty, "Block.Input");
        return field;
    }

    internal static T Surface<T>(T panel, string brush = "Surface.Base") where T : Panel
    {
        panel.SetResourceReference(Panel.BackgroundProperty, brush);
        return panel;
    }

    internal static Style ListItemStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        border.SetValue(Border.PaddingProperty, new Thickness(9, 6, 9, 6));
        border.SetValue(Border.MarginProperty, new Thickness(6, 1, 6, 1));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border }));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        foreach (var (property, key) in new[] { (UIElement.IsMouseOverProperty, "Surface.Hover"), (ListBoxItem.IsSelectedProperty, "Surface.Pressed") })
        {
            var trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(key)));
            style.Triggers.Add(trigger);
        }
        return style;
    }

    internal static void Dock(DockPanel panel, UIElement item, Dock edge)
    {
        DockPanel.SetDock(item, edge);
        panel.Children.Add(item);
    }
}
