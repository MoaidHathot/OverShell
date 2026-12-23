using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core.Layout;

namespace OverShell.App.Chrome;

/// <summary>
/// The tab list in any of its three shapes (DESIGN.md §12.5): a horizontal strip for the
/// caption bar or the bottom edge, a vertical list for a side panel, a narrow rail of
/// state dots. One instance; the window moves it between hosts when the layout changes
/// and sets <see cref="Mode"/>. Events rather than direct calls so the strip knows
/// nothing about how tabs are opened or closed.
/// <para>
/// Tabs are shown through a live-grouping view over the window's collection: a tab's
/// <see cref="TerminalTab.Group"/> puts it under a header; the window keeps the source
/// order equal to the grouped order so <c>Alt+N</c> means what the eye sees. Dragging a
/// tab past its neighbours reorders live — no ghost, no drop target; the item simply
/// moves when the pointer crosses the next one.
/// </para>
/// </summary>
public partial class TabStrip : UserControl
{
    private const double DragThreshold = 6;

    private TabsStyle _mode = TabsStyle.Strip;
    private ListCollectionView? _view;
    private object? _pressed;
    private Point _pressedAt;
    private bool _dragging;
    private bool _adaptive;
    internal bool AdaptiveDensity
    {
        get => _adaptive;
        set { if (_adaptive != value) { _adaptive = value; UpdateOverflow(); } }
    }

    public static readonly DependencyProperty IsCrowdedProperty =
        DependencyProperty.Register(nameof(IsCrowded), typeof(bool), typeof(TabStrip));
    public bool IsCrowded
    {
        get => (bool)GetValue(IsCrowdedProperty);
        private set => SetValue(IsCrowdedProperty, value);
    }

    /// <summary>
    /// The close button in a tab template. A routed command rather than a Click handler: templates
    /// come from style dictionaries and skins, which cannot carry code-behind.
    /// </summary>
    public static readonly RoutedCommand CloseTabCommand = new(nameof(CloseTabCommand), typeof(TabStrip));

    public static readonly DependencyProperty TabMinWidthProperty =
        DependencyProperty.Register(nameof(TabMinWidth), typeof(double), typeof(TabStrip), new PropertyMetadata(150.0));

    public static readonly DependencyProperty TabMaxWidthProperty =
        DependencyProperty.Register(nameof(TabMaxWidth), typeof(double), typeof(TabStrip), new PropertyMetadata(240.0));

    public static readonly DependencyProperty EdgeFadeBrushProperty =
        DependencyProperty.Register(nameof(EdgeFadeBrush), typeof(Brush), typeof(TabStrip), new PropertyMetadata(Brushes.Transparent));

    /// <summary>True while the strip sits in the caption bar above the terminal: the modern active tab then joins the body below it.</summary>
    public static readonly DependencyProperty IsInCaptionProperty =
        DependencyProperty.Register(nameof(IsInCaption), typeof(bool), typeof(TabStrip), new PropertyMetadata(false));

    public TabStrip()
    {
        InitializeComponent();
        ApplyMode();
        PreviewMouseMove += OnPreviewMouseMove;
        PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
        LostMouseCapture += (_, _) => EndDrag();
        Items.SizeChanged += (_, _) => UpdateOverflow();
        ActionBar.SizeChanged += (_, _) => UpdateOverflow();
        SizeChanged += (_, _) => UpdateOverflow();
        Items.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(Item_MouseLeftButtonDown));
        Items.AddHandler(MouseDownEvent, new MouseButtonEventHandler(Item_MouseDown));
        CommandBindings.Add(new CommandBinding(CloseTabCommand, (_, e) =>
        {
            if (e.Parameter is TerminalTab tab)
            {
                TabCloseRequested?.Invoke(tab);
                e.Handled = true;
            }
            else if (e.Parameter is BlockHeader header) { header.Close(); e.Handled = true; }
        }));
    }

    public bool IsInCaption
    {
        get => (bool)GetValue(IsInCaptionProperty);
        set => SetValue(IsInCaptionProperty, value);
    }

    /// <summary>The style changed (Chrome/StyleManager): take its templates and widths.</summary>
    public void RefreshStyle() => ApplyMode();

    private double Token(string key, double fallback) => TryFindResource(key) is double value ? value : fallback;

    /// <summary>The strip template's lower width bound; the crowded width when the tabs do not fit (§12.14).</summary>
    public double TabMinWidth
    {
        get => (double)GetValue(TabMinWidthProperty);
        private set => SetValue(TabMinWidthProperty, value);
    }

    public double TabMaxWidth
    {
        get => (double)GetValue(TabMaxWidthProperty);
        private set => SetValue(TabMaxWidthProperty, value);
    }

    /// <summary>The brush of the surface the strip sits on - the edge fades reproduce it over half-hidden tabs.</summary>
    public Brush EdgeFadeBrush
    {
        get => (Brush)GetValue(EdgeFadeBrushProperty);
        set => SetValue(EdgeFadeBrushProperty, value);
    }

    /// <summary>True while more tabs exist than the strip can show - diagnostics and the self-test.</summary>
    public bool IsOverflowing => _mode == TabsStyle.Strip && Scroller.ScrollableWidth > 0.5;

    /// <summary>Live grouping preserves old group positions; navigation uses first appearance in source order.</summary>
    internal void SynchronizeOrder(IReadOnlyList<TerminalTab> order)
    {
        if (_view is not null && !_view.OfType<TerminalTab>().SequenceEqual(order)) _view.Refresh();
    }

    /// <summary>The overflow button was clicked: the window offers tab switching and creation actions.</summary>
    public event Action<Button>? OverflowRequested;

    public void SetActionHints(string? newTab, string? profiles)
    {
        BtnNewTab.ToolTip = "New tab" + (newTab is null ? string.Empty : $"  ({newTab})") + "\nRight-click to choose where it opens";
        BtnProfiles.ToolTip = "Open a specific profile" + (profiles is null ? string.Empty : $"  ({profiles})");
    }

    /// <summary>Scrolls the strip so <paramref name="tab"/>'s item is in view (the active tab, after a switch or a new tab).</summary>
    public void EnsureVisible(TerminalTab tab)
    {
        // Containers of grouped items hang off the group's generator; the visual tree finds them wherever they are.
        Dispatcher.BeginInvoke(() =>
        {
            if (FindPresenter(Items, tab) is { } presenter)
            {
                // With the strip's padding either side: what a style draws outside a tab (the modern
                // active tab's corners) is seen too, and the end tabs scroll the strip to its very ends.
                var padding = Items.Padding;
                presenter.BringIntoView(new Rect(-padding.Left, 0, presenter.ActualWidth + padding.Left + padding.Right, presenter.ActualHeight));
            }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The item showing <paramref name="tab"/>, for the window's caption cut; null when it is not laid out.</summary>
    internal FrameworkElement? ContainerOf(TerminalTab tab) => FindPresenter(Items, tab);

    /// <summary>The part of the strip that shows tabs: what scrolls them, and what clips them.</summary>
    internal FrameworkElement Viewport => Scroller;

    private static FrameworkElement? FindPresenter(DependencyObject root, object tab)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ContentPresenter presenter && ReferenceEquals(presenter.DataContext, tab))
            {
                return presenter;
            }

            if (FindPresenter(child, tab) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // ---------------------------------------------------------- overflow

    /// <summary>
    /// Fits the tabs to the room there is: within the style's width band (Tab.MinWidth to
    /// Tab.MaxWidth) while they fit, then every tab the same width down to Tab.CrowdedMinWidth,
    /// then the strip scrolls (wheel, the active tab brought into view, fades at the edges, an
    /// overflow menu). Action buttons are pinned.
    /// </summary>
    private void UpdateOverflow()
    {
        var relaxedMin = Token("Tab.MinWidth", 150);
        var relaxedMax = Token("Tab.MaxWidth", 240);
        var crowdedMin = Token("Tab.CrowdedMinWidth", 104);
        if (_mode != TabsStyle.Strip || _view is null)
        {
            IsCrowded = false;
            Scroller.MaxWidth = double.PositiveInfinity;
            TabMinWidth = relaxedMin;
            TabMaxWidth = relaxedMax;
            SetOverflowChrome(false, false, false);
            return;
        }

        // Size tabs against the whole available strip, not the scroller's current
        // content width: otherwise an auto-sized scroller would keep shrinking its tabs.
        // Its cap reserves the action bar while letting the buttons follow short strips.
        var available = Math.Max(0, ActualWidth - ActionBar.ActualWidth);
        Scroller.MaxWidth = available;
        var count = _view.Count;
        var room = available - GroupHeaderWidth(Items) - 6 - Items.Padding.Left - Items.Padding.Right;
        if (count > 0)
        {
            // Cap long labels even while the minimum fits; otherwise their natural widths
            // can overflow a strip with room to show every tab.
            var each = Math.Clamp(Math.Floor(room / count) - Token("Tab.Spacing", 2), crowdedMin, relaxedMax);
            TabMinWidth = Math.Min(relaxedMin, each);
            TabMaxWidth = each;
            // Hysteresis avoids alternating templates when an overflow action appears.
            IsCrowded = _adaptive && each < (IsCrowded ? relaxedMin : relaxedMin - 8);
        }
        else
        {
            IsCrowded = false;
            TabMinWidth = relaxedMin;
            TabMaxWidth = relaxedMax;
        }

        Dispatcher.BeginInvoke(() =>
        {
            var scrollable = Scroller.ScrollableWidth > 0.5;
            SetOverflowChrome(scrollable, scrollable && Scroller.HorizontalOffset > 0.5, scrollable && Scroller.HorizontalOffset < Scroller.ScrollableWidth - 0.5);
        }, DispatcherPriority.Loaded);
    }

    private static double GroupHeaderWidth(DependencyObject root)
    {
        var width = root is GroupItem group && group.Template?.FindName("Header", group) is FrameworkElement { Visibility: Visibility.Visible } header
            ? header.ActualWidth + header.Margin.Left + header.Margin.Right : 0;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            width += GroupHeaderWidth(VisualTreeHelper.GetChild(root, i));
        return width;
    }

    private void SetOverflowChrome(bool chevron, bool fadeLeft, bool fadeRight)
    {
        BtnOverflow.Visibility = chevron ? Visibility.Visible : Visibility.Collapsed;
        FadeLeft.Visibility = fadeLeft ? Visibility.Visible : Visibility.Collapsed;
        FadeRight.Visibility = fadeRight ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Scroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_mode == TabsStyle.Strip)
        {
            var scrollable = Scroller.ScrollableWidth > 0.5;
            SetOverflowChrome(scrollable, scrollable && Scroller.HorizontalOffset > 0.5, scrollable && Scroller.HorizontalOffset < Scroller.ScrollableWidth - 0.5);
        }
    }

    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateOverflow();

    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_mode != TabsStyle.Strip || Scroller.ScrollableWidth <= 0)
        {
            return;
        }

        // A wheel over a horizontal strip scrolls it sideways; three tabs' worth per notch feels like a list.
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - Math.Sign(e.Delta) * 120);
        e.Handled = true;
    }

    private void Overflow_Click(object sender, RoutedEventArgs e) => OverflowRequested?.Invoke(BtnOverflow);

    public event Action<TerminalTab>? TabSelected;

    public event Action<TerminalTab>? TabCloseRequested;

    /// <summary>Right-click on a tab; the window shows its menu anchored to the element.</summary>
    public event Action<TerminalTab, FrameworkElement>? TabMenuRequested;

    /// <summary>The user dragged a tab onto another position: move it there in the collection.</summary>
    public event Action<TerminalTab, int>? TabMoveRequested;
    internal event Action<string, int>? PageMoveRequested;

    public event Action? NewTabRequested;

    /// <summary>The profiles button was clicked; the window shows its menu anchored to the button.</summary>
    public event Action<Button>? ProfilesRequested;

    public IEnumerable? Tabs
    {
        get => _view?.SourceCollection;
        set
        {
            if (value is null)
            {
                _view = null;
                Items.ItemsSource = null;
                return;
            }

            // Live grouping: a change to a tab's Group property regroups without a Refresh().
            _view = new ListCollectionView((IList)value)
            {
                IsLiveGrouping = true,
            };
            _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TerminalTab.Group)));
            _view.LiveGroupingProperties.Add(nameof(TerminalTab.Group));
            ((INotifyCollectionChanged)_view).CollectionChanged += (_, _) => UpdateOverflow();
            Items.ItemsSource = _view;
            UpdateOverflow();
        }
    }

    public TabsStyle Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
            {
                return;
            }

            _mode = value;
            ApplyMode();
        }
    }

    /// <summary>True while a tab is being dragged — diagnostics.</summary>
    public bool IsDragging => _dragging;

    private void ApplyMode()
    {
        var horizontal = _mode == TabsStyle.Strip;

        // From the style in force, so a style switch or a skin brings its own.
        var template = (DataTemplate)FindResource(_mode switch
        {
            TabsStyle.List => "TabStrip.ListTemplate",
            TabsStyle.Rail => "TabStrip.RailTemplate",
            _ => "TabStrip.StripTemplate",
        });
        Items.ItemTemplateSelector = new StripTemplates(template, (DataTemplate)FindResource("BlockHeader"));

        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, horizontal ? Orientation.Horizontal : Orientation.Vertical);
        Items.ItemsPanel = new ItemsPanelTemplate(panel);

        Items.GroupStyle.Clear();
        Items.GroupStyle.Add((GroupStyle)FindResource(horizontal ? "TabStrip.StripGroupStyle" : "TabStrip.ListGroupStyle"));

        // Room at the strip's ends for what a style draws outside a tab (the modern active tab's
        // corners): the scroller clips to its viewport.
        if (horizontal)
        {
            Items.SetResourceReference(PaddingProperty, "Tab.StripPadding");
        }
        else
        {
            Items.Padding = default;
        }

        Row.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        Grid.SetColumnSpan(Scroller, horizontal ? 1 : 2);
        Grid.SetColumn(ActionBar, horizontal ? 1 : 0);
        Grid.SetRow(ActionBar, horizontal ? 0 : 1);
        Grid.SetColumnSpan(ActionBar, horizontal ? 1 : 2);
        ActionBar.HorizontalAlignment = horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Actions.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        Actions.HorizontalAlignment = horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Actions.Margin = horizontal ? new Thickness(0) : new Thickness(0, 4, 0, 6);

        Scroller.HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        Scroller.VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Scroller.VerticalAlignment = horizontal ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        Scroller.HorizontalAlignment = HorizontalAlignment.Stretch;
        Scroller.Padding = horizontal ? new Thickness(0) : new Thickness(0, 6, 0, 0);
        UpdateOverflow();
    }

    // ------------------------------------------------------------- mouse

    /// <summary>
    /// The tab an event came from and its template's root element - the element a menu anchors
    /// to. Walks up from the original source to the item's container, whatever the template;
    /// null for presses between tabs or on a group header.
    /// </summary>
    internal static (TerminalTab Tab, FrameworkElement Root)? ItemFrom(object? source, DependencyObject stop)
    {
        FrameworkElement? root = null;
        for (var current = source as DependencyObject; current is not null && !ReferenceEquals(current, stop); current = ParentOf(current))
        {
            if (current is ContentPresenter { Content: TerminalTab tab } && root is not null)
            {
                return (tab, root);
            }

            if (current is FrameworkElement element)
            {
                root = element;
            }
        }

        return null;
    }

    // Text runs are content elements, not visuals: the visual tree has no parent for them.
    private static DependencyObject? ParentOf(DependencyObject element) => element switch
    {
        Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(element),
        FrameworkContentElement content => content.Parent,
        _ => null,
    };

    private void Item_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemFrom(e.OriginalSource, Items) is not var (tab, _))
        {
            return;
        }

        TabSelected?.Invoke(tab);

        // A press may become a drag; remember where it started.
        _pressed = tab;
        _pressedAt = e.GetPosition(this);
        _dragging = false;

        // Stop this bubbling to the title bar, which would start a window drag.
        e.Handled = true;
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (!_dragging)
        {
            var delta = position - _pressedAt;
            if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
            {
                return;
            }

            _dragging = true;
            CaptureMouse();
        }

        var target = IndexAt(position);
        if (target is { } index && _view is not null)
        {
            // A split or document header is rebuilt on every focus change.
            // Continue following its live page ID, not the old WPF row.
            if (_pressed is BlockHeader header) PageMoveRequested?.Invoke(header.Id, index);
            else if (_pressed is TerminalTab tab && _view.IndexOf(tab) is var current && current >= 0 && index != current)
                TabMoveRequested?.Invoke(tab, index);
        }
    }

    private void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => EndDrag();

    private void EndDrag()
    {
        _pressed = null;
        if (_dragging)
        {
            _dragging = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
        }
    }

    /// <summary>The view index of the item whose bounds contain the pointer along the strip's axis, or null.</summary>
    internal int? IndexAt(Point position)
    {
        if (_view is null)
        {
            return null;
        }

        var horizontal = _mode == TabsStyle.Strip;
        for (var i = 0; i < _view.Count; i++)
        {
            // Grouped tabs use the group's generator, not the top-level generator
            // (which returns group headers). Hit-test the actual tab presenter.
            if (FindPresenter(Items, _view.GetItemAt(i)) is not { IsVisible: true } container)
            {
                continue;
            }

            var origin = container.TransformToAncestor(this).Transform(new Point(0, 0));
            var start = horizontal ? origin.X : origin.Y;
            var end = start + (horizontal ? container.ActualWidth : container.ActualHeight);
            var p = horizontal ? position.X : position.Y;
            if (p >= start && p < end)
            {
                return i;
            }
        }

        return null;
    }

    private void Item_MouseDown(object sender, MouseButtonEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node is not null && node != Items; node = ParentOf(node))
        {
            if (node is Button) return;
            if (node is not FrameworkElement { DataContext: BlockHeader header } anchor) continue;
            if (e.ChangedButton == MouseButton.Left)
            {
                header.Select();
                _pressed = header;
                _pressedAt = e.GetPosition(this);
                _dragging = false;
            }
            if (e.ChangedButton == MouseButton.Right) header.Menu(anchor);
            if (e.ChangedButton == MouseButton.Middle) header.Close();
            e.Handled = true;
            return;
        }
        if (ItemFrom(e.OriginalSource, Items) is not var (tab, element))
        {
            return;
        }

        switch (e.ChangedButton)
        {
            // Middle-click closes, matching every other tabbed app.
            case MouseButton.Middle:
                TabCloseRequested?.Invoke(tab);
                e.Handled = true;
                break;

            case MouseButton.Right:
                TabMenuRequested?.Invoke(tab, element);
                e.Handled = true;
                break;
        }
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) => NewTabRequested?.Invoke();

    private void Profiles_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
        {
            ProfilesRequested?.Invoke(button);
        }
    }
}
