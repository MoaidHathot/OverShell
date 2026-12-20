using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace OverShell.App.Chrome;

/// <summary>Use the same keyboard- and scroll-friendly popup for the caption,
/// Hub and library. Long workspace and collection lists can exceed a monitor.</summary>
internal static class WorkspaceMenus
{
    internal static ContextMenu MenuFor(FrameworkElement anchor, bool pointer = false)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = pointer ? PlacementMode.MousePoint : PlacementMode.Bottom,
            Style = (Style)anchor.FindResource("WorkspaceMenu"),
        };
        if (Window.GetWindow(anchor) is { } owner && WindowWorkArea.Read(owner) is { } area)
        {
            menu.MaxHeight = Math.Max(80, area.Work.Height / area.Scale - 40);
            menu.MaxWidth = Math.Min(500, area.Work.Width / area.Scale);
        }
        return menu;
    }

    internal static MenuItem Add(ContextMenu menu, string label, Action? action, string? hint = null, bool danger = false, string? glyph = null)
    {
        var owner = Window.GetWindow(menu.PlacementTarget);
        var item = new MenuItem
        {
            Header = label, Icon = glyph, IsEnabled = action is not null,
            InputGestureText = hint ?? "", Style = (Style)menu.FindResource("WorkspaceMenuItem"),
        };
        if (danger) item.SetResourceReference(Control.ForegroundProperty, "Text.Danger");
        if (action is not null) item.Click += (_, _) =>
        {
            menu.IsOpen = false;
            // Release popup capture first, especially before a modal confirmation.
            menu.Dispatcher.BeginInvoke(() => { if (owner?.IsVisible == true) action(); }, DispatcherPriority.Input);
        };
        menu.Items.Add(item);
        return item;
    }

    internal static void Separate(ContextMenu menu) => menu.Items.Add(new Separator { Style = (Style)menu.FindResource("MenuSeparator") });
}
