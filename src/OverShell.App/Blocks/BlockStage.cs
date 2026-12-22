using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.Core.Blocks;
using OverShell.Core.Tabs;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

/// <summary>Each native renderer gets a disjoint rectangle. Dividers and headers never overlap its HWND.</summary>
internal sealed class BlockStage(BlockPage page, Func<string, LiveBlock> get, Action<string, string> run,
    Action<string, FrameworkElement> menu, Action<string, bool> input, Func<string, bool> companion,
    Action<string, FrameworkElement> dock, Action checkpoint, BlockSettings settings)
{
    private readonly Dictionary<string, Border> _focusMarks = [];
    private readonly Dictionary<string, TextBlock> _hints = [];

    internal void Hints(IReadOnlyList<TabHint> hints)
    {
        foreach (var (id, hint) in _hints)
        {
            hint.Text = hints.FirstOrDefault(h => h.TabId == id)?.Text;
            hint.Visibility = string.IsNullOrEmpty(hint.Text) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    internal FrameworkElement Build() => BuildNode(page.Zoomed ? PaneTree.Leaf(page.Focused) : page.Root);

    internal void Highlight(string? focused)
    {
        foreach (var (id, mark) in _focusMarks) mark.Visibility = id == focused ? Visibility.Visible : Visibility.Hidden;
    }

    internal static Grid Split(FrameworkElement a, FrameworkElement b, bool rows, double fraction, Action<double> resized)
    {
        const double hitSize = 7;
        var grid = new Grid { UseLayoutRounding = true, SnapsToDevicePixels = true };
        var splitter = new GridSplitter
        {
            ResizeDirection = rows ? GridResizeDirection.Rows : GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch, Cursor = rows ? Cursors.SizeNS : Cursors.SizeWE,
            ToolTip = "Drag to resize · Double-click to balance"
        };
        splitter.SetResourceReference(FrameworkElement.StyleProperty, "Block.Divider");
        var first = new GridLength(fraction, GridUnitType.Star);
        var second = new GridLength(1 - fraction, GridUnitType.Star);
        if (rows)
        {
            grid.RowDefinitions.Add(new() { Height = first });
            grid.RowDefinitions.Add(new() { Height = new(hitSize) });
            grid.RowDefinitions.Add(new() { Height = second });
            Grid.SetRow(splitter, 1); Grid.SetRow(b, 2);
        }
        else
        {
            grid.ColumnDefinitions.Add(new() { Width = first });
            grid.ColumnDefinitions.Add(new() { Width = new(hitSize) });
            grid.ColumnDefinitions.Add(new() { Width = second });
            Grid.SetColumn(splitter, 1); Grid.SetColumn(b, 2);
        }
        grid.SizeChanged += (_, _) =>
        {
            if (rows) grid.RowDefinitions[0].MinHeight = grid.RowDefinitions[2].MinHeight = Math.Clamp((grid.ActualHeight - hitSize) / 3, 0, 95);
            else grid.ColumnDefinitions[0].MinWidth = grid.ColumnDefinitions[2].MinWidth = Math.Clamp((grid.ActualWidth - hitSize) / 3, 0, 155);
        };
        // Use the two measured panes: the gutter rounds to a whole pixel at fractional DPI.
        splitter.DragCompleted += (_, _) =>
        {
            var before = rows ? a.ActualHeight : a.ActualWidth;
            var after = rows ? b.ActualHeight : b.ActualWidth;
            if (before + after > 0) resized(before / (before + after));
        };
        splitter.MouseDoubleClick += (_, _) =>
        {
            if (rows) grid.RowDefinitions[0].Height = grid.RowDefinitions[2].Height = new(1, GridUnitType.Star);
            else grid.ColumnDefinitions[0].Width = grid.ColumnDefinitions[2].Width = new(1, GridUnitType.Star);
            resized(.5);
        };
        grid.Children.Add(a); grid.Children.Add(splitter); grid.Children.Add(b);
        return grid;
    }

    private FrameworkElement BuildNode(PaneTree node)
    {
        if (node.Stack is null)
        {
            var left = node.First!.Ids().First();
            var right = node.Second!.Ids().First();
            return Split(BuildNode(node.First), BuildNode(node.Second), node.Rows, node.Ratio, value =>
            {
                checkpoint();
                page.ResizePair(left, right, value);
            });
        }
        var block = get(node.Selected!);
        var root = new DockPanel { ClipToBounds = true };
        var host = new Grid();
        var bar = Surface(new DockPanel { Height = settings.CompactHeaders ? 30 : 35, LastChildFill = true, ClipToBounds = true }, "Surface.Chrome");
        var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
        line.SetResourceReference(Border.BorderBrushProperty, "Surface.Border");
        dock(block.Id, bar);
        var hint = Text("", 13, "Accent.Base");
        hint.Visibility = Visibility.Collapsed;
        hint.Margin = new(10, 0, 3, 0);
        hint.FontWeight = FontWeights.Bold;
        _hints[block.Id] = hint;
        Dock(bar, hint, System.Windows.Controls.Dock.Left);
        var mark = new Border { Width = 32, Height = 2, CornerRadius = new(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        mark.SetResourceReference(Border.BackgroundProperty, "Accent.Base");
        if (block.Plan?.App.Accent is { Length: 7 } color && color.StartsWith('#') && color[1..].All(Uri.IsHexDigit))
            mark.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        _focusMarks[block.Id] = mark;
        var header = new Grid { Children = { line } };
        Dock(root, header, System.Windows.Controls.Dock.Top);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(1, 0, 4, 0) };
        void Action(string glyph, string label, string name) => actions.Children.Add(Icon(glyph, label, () => run(block.Id, name), 25));
        if (companion(block.Id)) Action("\uE90A", "Send feedback to source…", "feedback");
        if (page.Pinned) Action("\uE77A", "Unpin", "unpin");
        else if (page.Root.Stack?.Length != 1) Action(page.Zoomed ? "\uE73F" : "\uE740", page.Zoomed ? "Restore panes" : "Maximize pane", "maximize");
        actions.Children.Add(Icon("\uE712", "Block actions", () => menu(block.Id, actions), 25));
        if (page.Placement.Mode == "floating")
        {
            Action("\uE921", "Roll up", "roll");
            Action("\uE8BB", "Hide and keep running", "hide");
        }
        else Action("\uE8BB", "Close block", "close");
        Dock(bar, actions, System.Windows.Controls.Dock.Right);
        if (settings.AutoHideActions)
        {
            void UpdateActions() => actions.Opacity = bar.IsMouseOver || mark.Visibility == Visibility.Visible || actions.IsKeyboardFocusWithin ? 1 : 0;
            actions.IsKeyboardFocusWithinChanged += (_, _) => UpdateActions();
            bar.MouseEnter += (_, _) => UpdateActions(); bar.MouseLeave += (_, _) => UpdateActions();
            mark.IsVisibleChanged += (_, _) => UpdateActions();
            bar.Loaded += (_, _) => UpdateActions();
        }
        if (node.Stack.Length > 1)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var id in node.Stack)
            {
                var entry = get(id);
                var label = Text((entry.Unread ? "•  " : "") + entry.Title, 12);
                var item = Button("", () => run(id, "focus"));
                dock(id, item);
                item.PreviewMouseDown += (_, e) =>
                {
                    if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; run(id, "close"); }
                    else if (e.ChangedButton == MouseButton.Right) { e.Handled = true; menu(id, item); }
                };
                item.Content = label;
                item.MaxWidth = 175;
                item.Margin = new Thickness(3, 3, 0, 3);
                item.ToolTip = entry.Title;
                item.SetResourceReference(Control.BackgroundProperty, id == block.Id ? "Surface.Pressed" : "Surface.Chrome");
                label.SetResourceReference(TextBlock.ForegroundProperty, id == block.Id ? "Accent.Base" : "Text.Secondary");
                // Keep the focus mark with the selected companion as the strip scrolls.
                if (id == block.Id)
                {
                    stack.Children.Add(new Grid { Children = { item, mark } });
                    item.Loaded += (_, _) => item.BringIntoView();
                }
                else stack.Children.Add(item);
            }
            var scroll = new ScrollViewer { Content = stack, Focusable = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var overflow = Icon("\uE70D", "Show all stacked blocks", () =>
            {
                var list = new ContextMenu { PlacementTarget = bar, Style = (Style)bar.FindResource("ShellContextMenu") };
                foreach (var id in node.Stack)
                {
                    var choice = new MenuItem { Header = get(id).Title, IsChecked = id == block.Id, Style = (Style)bar.FindResource("ShellMenuItem") };
                    choice.Click += (_, _) => run(id, "focus");
                    list.Items.Add(choice);
                }
                list.IsOpen = true;
            }, 23);
            overflow.Visibility = Visibility.Collapsed;
            Dock(bar, overflow, System.Windows.Controls.Dock.Right);
            scroll.ScrollChanged += (_, _) =>
            {
                var room = scroll.ViewportWidth + (overflow.Visibility == Visibility.Visible ? overflow.Width : 0);
                overflow.Visibility = stack.ActualWidth > room + 1 ? Visibility.Visible : Visibility.Collapsed;
            };
            scroll.PreviewMouseWheel += (_, e) => { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta); e.Handled = true; };
            bar.Children.Add(scroll);
        }
        else
        {
            mark.Margin = new(10, 0, 0, 0);
            mark.HorizontalAlignment = HorizontalAlignment.Left;
            header.Children.Add(mark);
            var glyph = Text(block.Glyph, 13, "Accent.Base");
            glyph.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Icons");
            glyph.Margin = new Thickness(12, 0, 8, 0);
            Dock(bar, glyph, System.Windows.Controls.Dock.Left);
            var label = Text(block.Title, 12);
            label.FontWeight = FontWeights.SemiBold;
            label.ToolTip = block.Title;
            if (block.Terminal is { } tab && block.Label is null) label.SetBinding(TextBlock.TextProperty, new Binding(nameof(tab.DisplayLabel)) { Source = tab });
            bar.Children.Add(label);
            bar.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) run(block.Id, "maximize"); };
            bar.MouseLeftButtonUp += (_, e) => { if (!e.Handled) run(block.Id, "focus"); };
        }
        if (block.View.Parent is Panel old) old.Children.Remove(block.View);
        if (block.Terminal is { } terminal)
        {
            if (terminal.Surface.Capabilities.HasFlag(Terminal.SurfaceCapabilities.Transparency))
                host.Children.Add(new Border { BorderThickness = TerminalTab.BodyRing((double)Application.Current.FindResource("Metrics.TerminalScrollBarWidth")),
                    BorderBrush = terminal.Background, Opacity = terminal.Surface.BackgroundOpacity, IsHitTestVisible = false });
            else host.Background = terminal.Background;
            terminal.ShowInPane(true);
        }
        host.Children.Add(block.View);
        root.Children.Add(host);
        host.PreviewMouseDown += (_, _) => input(block.Id, true);
        host.GotKeyboardFocus += (_, _) => input(block.Id, false);
        return root;
    }
}
