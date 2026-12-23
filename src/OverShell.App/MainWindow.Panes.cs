using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.App.Blocks;
using OverShell.App.Chrome;
using OverShell.Core.Blocks;

namespace OverShell.App;

public partial class MainWindow
{
    private bool _renderingBlocks;
    private readonly List<BlockStage> _stages = [];
    private readonly Dictionary<BlockPage, Window> _blockWindows = [];
    private readonly Dictionary<string, Rect> _floatBounds = [];
    private FrameworkElement? _paneView;
    private BlockFloat? _blockFloat;
    private BlockPage? _floatPage;
    private readonly List<BlockPage> _floatOrder = [];
    private readonly List<BlockFloat> _underFloats = [];
    private readonly HashSet<string> _stickyFloats = [];
    private readonly HashSet<string> _rolledFloats = [];
    private double _pinnedFraction = .64;
    private int _paneGeneration;
    private string? _awaitingPaneFocus;
    private bool _headersQueued;
    private void QueueBlockHeaders()
    {
        if (_headersQueued || _closingBlocks) return;
        _headersQueued = true;
        Dispatcher.BeginInvoke(() => { _headersQueued = false; RefreshBlockHeaders(); }, DispatcherPriority.Background);
    }
    private bool ComplexLayout => _paneView is not null || _blockFloat is not null || _blockWindows.Count > 0 ||
        _layout.Pages.Count != Tabs.Count || _blocks.Count != Tabs.Count || _layout.Pages.Any(p => !p.IsTab || p.Root.Stack?.Length != 1);

    private IEnumerable<BlockPage> StripPages() => Core.Tabs.TabPlacement.Display(_layout.Pages.Where(p => p.IsTab), PageGroup);

    private void RefreshBlockHeaders()
    {
        if (_closingBlocks || _buildingBlocks) return;
        if (_batchDepth > 0) { QueueBlockHeaders(); return; }
        RefreshContentCards();
        _liveDirty = true;
        if (!ComplexLayout)
        {
            if (!ReferenceEquals(_tabStrip.Tabs, Tabs)) _tabStrip.Tabs = Tabs;
            return;
        }
        var items = new List<object>();
        foreach (var page in StripPages())
        {
            var blocks = page.Root.Ids().Select(Block).ToArray();
            var first = blocks[0];
            var waiting = _layout.Links.Count(l => page.Root.Contains(l.Value.Source) && Block(l.Key).Unread && l.Value.Parking == CompanionParking.None &&
                l.Value.Session == Block(l.Value.Source).Terminal?.SessionId);
            if (blocks.Length == 1 && first.Terminal is { } tab && waiting == 0 && !(_focusedBlock != first.Id && page == _page))
            {
                items.Add(tab);
                continue;
            }
            var attention = blocks.Count(b => b.Terminal?.NeedsAttention == true);
            var detail = new[] { blocks.Length > 1 ? $"{blocks.Length} blocks" : first.Host,
                attention > 0 ? $"{attention} need you" : waiting > 0 ? $"{waiting} ready" : blocks.Length > 1 ? Block(page.Focused).Title : null };
            items.Add(new BlockHeader(page.Id, PageTitle(page), string.Join(" · ", detail.Where(s => s is not null)),
                blocks.Length == 1 ? first.Glyph : "\uE89F", PageGroup(page), page == _page, attention + waiting > 0,
                () => RunBlock(page.Focused, "focus"), () => RunBlock(page.Focused, "close"), anchor => BlockMenu(page.Focused, anchor)));
        }
        _tabStrip.Tabs = items;
    }

    private void RefreshContentCards()
    {
        Dashboard.ContentCards.Children.Clear();
        if (!DashboardVisible) return;
        foreach (var block in _blocks.Values.Where(b => b.Content is not null))
        {
            var source = _layout.Links.GetValueOrDefault(block.Id)?.Source;
            var card = BlockControls.Button("", () => RunBlock(block.Id, "focus"));
            var body = new StackPanel();
            var title = BlockControls.Text(block.Title, 14);
            title.FontWeight = FontWeights.SemiBold;
            body.Children.Add(title);
            body.Children.Add(BlockControls.Text(source is null ? block.AppId : $"{block.AppId}  ·  {Block(source).Title}", 12, "Text.Secondary"));
            card.Content = body;
            card.Width = 202; card.Height = 62; card.Margin = new Thickness(8);
            card.ToolTip = "Open " + block.Title;
            Dashboard.ContentCards.Children.Add(card);
        }
    }

    private void SelectStripPage(int index, bool relative = false)
    {
        var pages = StripPages().ToList();
        if (pages.Count == 0) return;
        if (relative) index = (pages.IndexOf(_page!) + index + pages.Count) % pages.Count;
        if (index >= 0 && index < pages.Count) ShowBlock(pages[index].Focused, true);
    }

    private void ShowBlock(string id, bool focus)
    {
        var target = Block(id);
        if (focus) TouchBlock(id);
        if (target.Terminal is { Detached: true } secondary) { ActiveTab = secondary; return; }
        if (focus && FloatForOwner(this) is { } floatEntry) ReleaseFloat(floatEntry.Panel.Tab, false);
        var page = _layout.Page(id);
        if (focus && !_buildingBlocks && !_renderingBlocks && _batchDepth == 0 && page == _page && _floatPage is null &&
            !DashboardVisible && _renderedRoot == page.Root && !page.Zoomed && !page.Hidden && target.View.IsVisible && _paneView is not null &&
            Window.GetWindow(target.View) == this && !_forceLayout)
        {
            PaneInput(id, true);
            if (IsActive) target.Focus();
            return;
        }
        var link = _layout.Links.GetValueOrDefault(id);
        if (page.Hidden && page.Placement.Mode == "split" && page.Root.Stack?.Length == 1)
        {
            var anchor = link is { Follow: true } ? link.Source : page.ReturnTo;
            if (_layout.Find(anchor) is { IsTab: true } parent && anchor != null && Block(anchor).Terminal is not ({ Detached: true } or { Floating: true }) &&
                (link?.Session == null || link.Session == Block(link.Source).Terminal?.SessionId))
            {
                var sibling = link is null ? null : _layout.Links.FirstOrDefault(l => l.Value.Source == anchor && l.Value.Session == link.Session && l.Value.Follow && parent.Root.Contains(l.Key)).Key;
                page = _layout.Move(id, page.Placement, sibling ?? anchor, focus, stack: sibling is not null);
            }
            else page.Placement = new();
        }
        if (link is { Parking: not CompanionParking.None }) _layout.Link(id, link with { Parking = CompanionParking.None });
        page.Hidden = false;
        if (focus) { target.Unread = false; page.Focus(id); }
        if (!focus) { RenderBlocks(_focusedBlock, false); return; }
        if (page.Placement.Mode == "floating")
        {
            _rolledFloats.Remove(page.Id);
            _floatOrder.Remove(page);
            _floatOrder.Add(page);
            _floatPage = page;
        }
        else if (page.IsTab)
        {
            foreach (var floatPage in _floatOrder.Where(p => p.Placement.Mode == "floating"))
            {
                if (_stickyFloats.Contains(floatPage.Id)) _rolledFloats.Add(floatPage.Id);
                else floatPage.Hidden = true;
                if (_pickRequests.TryGetValue(floatPage.Focused, out var request)) request.Cancel();
            }
            _floatPage = null;
        }
        if (page.IsTab) _page = page;
        if (DashboardVisible && IsLoaded) ShowViewById("terminal");
        RenderBlocks(id);
    }

    private FrameworkElement Stage(BlockPage page)
    {
        var stage = new BlockStage(page, Block, RunBlock, BlockMenu, PaneInput, id => _layout.Links.GetValueOrDefault(id) is { } link && _tabsById.ContainsKey(link.Source),
            WireDocking, () => TrackLayout(_layout.Capture(CurrentBlock)), _apps.Settings);
        _stages.Add(stage);
        return stage.Build();
    }

    private void ReleaseStages()
    {
        if (_dragHeader != null) CancelDock();
        foreach (var lower in _underFloats)
        {
            if (lower.Tag is string id && lower.Bounds.Width > 0) _floatBounds[id] = lower.Bounds;
            lower.Dispose();
            TerminalHost.Children.Remove(lower);
        }
        _underFloats.Clear();
        if (_blockFloat is not null)
        {
            if (_blockFloat.Tag is string key && _layout.Pages.Any(p => p.Id == key) && _blockFloat.Bounds.Width > 0) _floatBounds[key] = _blockFloat.Bounds;
            _blockFloat.Dispose();
            TerminalHost.Children.Remove(_blockFloat);
            _blockFloat = null;
        }
        foreach (var block in _blocks.Values)
        {
            var terminal = block.Terminal;
            if (terminal is { Floating: true } or { Detached: true }) continue;
            if (terminal is not null) { terminal.ShowInPane(false); terminal.SuppressPaneFocus = false; }
            if (block.View.Parent is not Panel panel || ReferenceEquals(panel, TerminalHost)) continue;
            panel.Children.Remove(block.View);
            if (terminal is not null) TerminalHost.Children.Add(block.View);
        }
        if (_paneView is not null) TerminalHost.Children.Remove(_paneView);
        _paneView = null;
        _stages.Clear();
        foreach (var (p, w) in _blockWindows.ToArray())
        {
            w.Content = null;
            if (p.Placement.Mode == "detached" && !p.Hidden && _layout.Pages.Contains(p)) continue;
            _blockWindows.Remove(p);
            w.Close();
        }
    }

    private PaneTree? _renderedRoot;
    private bool _forceLayout;
    private void RenderBlocks(string? desired, bool focus = true)
    {
        if (_batchDepth > 0) { _batchRender = true; if (focus) _batchFocus = desired; return; }
        if (_closingBlocks || _renderingBlocks || _buildingBlocks) return;
        if (_blocks.Count == 0) { Close(); return; }
        _renderingBlocks = true;
        var generation = ++_paneGeneration;
        try
        {
            // A promotion, split, or geometry replay can reorder pages without
            // going through a strip move. Keep native order aligned on reflow.
            SyncTerminalOrder();
            var previous = Keyboard.FocusedElement;
            ReleaseStages();
            _floatOrder.RemoveAll(p => p.Hidden || !_layout.Pages.Contains(p) || p.Placement.Mode != "floating");
            foreach (var floating in _layout.Pages.Where(p => !p.Hidden && p.Placement.Mode == "floating" && !_floatOrder.Contains(p))) _floatOrder.Add(floating);
            _floatPage = _floatOrder.LastOrDefault(p => !_rolledFloats.Contains(p.Id));
            var activePages = _layout.Pages.Select(p => p.Id).ToHashSet();
            foreach (var key in _floatBounds.Keys.Where(k => !activePages.Contains(k)).ToArray()) _floatBounds.Remove(key);
            _stickyFloats.IntersectWith(activePages);
            _rolledFloats.IntersectWith(activePages);
            if (_page is null || !_page.IsTab || !_layout.Pages.Contains(_page))
            {
                _page = _layout.Find(desired) is { IsTab: true } candidate ? candidate : StripPages().FirstOrDefault(p => Block(p.Focused).Terminal?.Detached != true);
                if (_page is null)
                {
                    _page = _layout.Pages.FirstOrDefault(p => !p.Hidden && !Block(p.Focused).Picker) ?? _layout.Pages.First();
                    if (Block(_page.Focused).Terminal is { Detached: true } detached) Attach(detached);
                    _page.Hidden = _page.Pinned = false;
                    _page.Placement = new();
                    _floatOrder.Remove(_page);
                    _floatPage = _floatOrder.LastOrDefault(p => !_rolledFloats.Contains(p.Id));
                }
            }
            var pinned = _layout.Pages.FirstOrDefault(p => p.Pinned && !p.Hidden);
            var requested = _layout.Find(desired);
            var selected = requested is { Hidden: false, Placement.Mode: "detached" } ? requested :
                _floatPage ?? (requested is { Hidden: false, Pinned: true } ? requested : _page);
            if (desired is not null && selected.Root.Visible().Contains(desired) && !selected.Zoomed) selected.Focus(desired);
            _focusedBlock = selected.Focused;
            var block = Block(_focusedBlock);
            if (focus) TouchBlock(block.Id);
            if (block.Content is not null) TxtGrid.Text = block.Title;
            _renderedRoot = _page.Root;
            _forceLayout = false;
            _awaitingPaneFocus = focus ? block.Id : null;
            if (focus) block.Unread = false;
            var main = Block(_page.Focused);
            foreach (var tab in Tabs) tab.SuppressPaneFocus = tab.Id != _focusedBlock || !focus;
            var active = _floatPage is not null || selected.Placement.Mode == "detached" ? main.Terminal : block.Terminal;
            if (!ReferenceEquals(ActiveTab, active)) ActiveTab = active;
            if (main.Terminal is null) Title = $"{main.Title} — OverShell";
            var simple = _page.Root.Stack?.Length == 1 && main.Terminal is not null && pinned is null;
            if (!simple || _floatPage is not null)
            {
                _paneView = Stage(_page);
                if (pinned is not null) _paneView = BlockStage.Split(_paneView, Stage(pinned), false, _pinnedFraction, value => _pinnedFraction = value);
                if (_floatPage is { } inset)
                {
                    // Moving the background offscreen also clears windowed WebView2 airspace.
                    var parking = new Canvas();
                    _paneView.SetBinding(WidthProperty, new System.Windows.Data.Binding(nameof(ActualWidth)) { Source = TerminalHost });
                    _paneView.SetBinding(HeightProperty, new System.Windows.Data.Binding(nameof(ActualHeight)) { Source = TerminalHost });
                    Canvas.SetLeft(_paneView, 65000);
                    parking.Children.Add(_paneView);
                    _paneView = parking;
                    // Lower native surfaces cannot overlap the current HWND. Keep the real blocks
                    // alive, with a clickable representation underneath; activation swaps their z-order.
                    var expanded = _floatOrder.Where(p => !_rolledFloats.Contains(p.Id)).ToArray();
                    for (var i = 0; i < expanded.Length; i++)
                    {
                        var floating = expanded[i];
                        var top = floating == inset;
                        var leaf = Block(floating.Focused);
                        FrameworkElement face = top ? Stage(floating) : FloatPreview(leaf);
                        var bounds = _floatBounds.GetValueOrDefault(floating.Id);
                        if (bounds.Width <= 0 && expanded.Length > 1)
                        {
                            var width = TerminalHost.ActualWidth * Placement.Fraction(floating.Placement.Width);
                            var height = TerminalHost.ActualHeight * Placement.Fraction(floating.Placement.Height);
                            bounds = new Rect(22 + i % 6 * 34, 20 + i % 6 * 38, Math.Max(250, width), Math.Max(150, height));
                        }
                        var frame = new BlockFloat(this, face, simple && expanded.Length == 1 ? main.Terminal : null,
                            floating.Placement, bounds, () => HideBlock(Block(inset.Focused), whole: true), i == 0,
                            _apps.Settings.FloatDim) { Tag = floating.Id };
                        if (top) _blockFloat = frame;
                        else _underFloats.Add(frame);
                        TerminalHost.Children.Add(frame);
                    }
                }
                TerminalHost.Children.Add(_paneView);
            }
            RefreshFloatTray();
            NoteTabFocus(_focusedBlock);
            foreach (var p in _layout.Pages.Where(p => !p.Hidden && p.Placement.Mode == "detached"))
            {
                if (!_blockWindows.TryGetValue(p, out var w))
                {
                    w = new Window { Owner = this, Width = 890, Height = 650, MinWidth = 315, MinHeight = 175, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                        ShowActivated = focus && selected == p, Title = $"{Block(p.Focused).Title} — OverShell" };
                    w.SetResourceReference(BackgroundProperty, "Surface.Base");
                    w.SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(w);
                    _blockWindows.Add(p, w);
                    _shortcuts.AddWindow(w);
                    w.Activated += (_, _) => PaneInput(p.Focused);
                    w.Closing += (_, e) =>
                    {
                        if (_closingBlocks || !_blockWindows.ContainsKey(p)) return;
                        e.Cancel = true;
                        p.Placement = new();
                        Dispatcher.BeginInvoke(() => { if (_blocks.ContainsKey(p.Focused)) ShowBlock(p.Focused, true); });
                    };
                }
                w.Title = $"{Block(p.Focused).Title} — OverShell";
                w.Content = Stage(p);
                if (!w.IsVisible) w.Show();
            }
            foreach (var stage in _stages) stage.Highlight(_focusedBlock);
            if (BlockEventRaised is not null) QueueBlockEvent(block.Id, "layout.changed", new());
            RefreshBlockHeaders();
            UpdateViewed();
            if (focus && selected.Placement.Mode == "detached") WindowChromeInterop.ActivateLocal(_blockWindows[selected]);
            else if (focus && _blockWindows.Values.Any(w => w.IsActive)) WindowChromeInterop.ActivateLocal(this);
            if (!focus && previous is System.Windows.Controls.Primitives.TextBoxBase { IsVisible: true } text) text.Focus();
            else if (focus || block.Terminal is not null) CompletePaneFocus(block, generation);
        }
        finally { _renderingBlocks = false; }
    }

    // The old native child retains GetFocus() until a new terminal presents its first
    // frame. Sampling that HWND during reparenting must not cancel the requested handoff.
    private void CompletePaneFocus(LiveBlock block, int generation)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (generation != _paneGeneration || _closingBlocks || _focusedBlock != block.Id) return;
            if (!block.View.IsVisible && block.Terminal is not null && !DashboardVisible) return;
            _awaitingPaneFocus = null;
            if (!block.View.IsVisible || Window.GetWindow(block.View)?.IsActive != true ||
                Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase { IsVisible: true }) return;
            block.Focus();
        }, DispatcherPriority.Input);
    }

    private void PaneInput(string id, bool explicitInput = false)
    {
        if (explicitInput) _awaitingPaneFocus = null;
        if (_awaitingPaneFocus is not null && _awaitingPaneFocus != id) return;
        if (_renderingBlocks || _buildingBlocks || _closingBlocks || _focusedBlock == id || !_blocks.TryGetValue(id, out var block) ||
            !block.View.IsVisible || _layout.Find(id) is not { } page || _floatPage is not null && _floatPage != page && page.Placement.Mode != "detached") return;
        _focusedBlock = id;
        NoteTabFocus(id);
        TouchBlock(id);
        page.Focus(id);
        block.Unread = false;
        if (block.Content is not null) TxtGrid.Text = block.Title;
        if ((page.IsTab || page.Pinned) && !ReferenceEquals(ActiveTab, block.Terminal))
        {
            _renderingBlocks = true;
            try
            {
                foreach (var terminal in Tabs) terminal.SuppressPaneFocus = terminal != block.Terminal;
                ActiveTab = block.Terminal;
            }
            finally { _renderingBlocks = false; }
        }
        foreach (var stage in _stages) stage.Highlight(id);
        if (BlockEventRaised is not null) QueueBlockEvent(id, "focused", new());
        RefreshBlockHeaders();
        UpdateViewed();
    }

    private void TrackPaneFocus()
    {
        if (_stages.Count == 0 || _renderingBlocks || _closingBlocks || _awaitingPaneFocus is not null) return;
        var hwnd = ShortcutRouter.FocusedWindow();
        if (hwnd != 0 && Tabs.FirstOrDefault(t => t.InPane && t.TerminalHwnd == hwnd) is { } tab) PaneInput(tab.Id);
    }

    private void DisposeBlocks()
    {
        _closingBlocks = true;
        _blockFloat?.Dispose();
        foreach (var lower in _underFloats) lower.Dispose();
        foreach (var block in _blocks.Values)
        {
            block.Content?.Dispose();
        }
    }

    private void RefreshFloatTray()
    {
        FloatTray.Children.Clear();
        FloatTray.Visibility = Visibility.Collapsed;
        if (_floatOrder.Count < 2 && !_floatOrder.Any(f => _rolledFloats.Contains(f.Id))) return;
        foreach (var page in _floatOrder)
        {
            var leaf = Block(page.Focused);
            var title = BlockControls.Text(leaf.Title, 12, _floatPage == page ? "Accent.Base" : "Text.Primary");
            title.MaxWidth = 156;
            var show = BlockControls.Button("", () => RunBlock(leaf.Id, "focus"));
            show.Content = title;
            show.Margin = new(4, 2, 0, 2);
            show.SetResourceReference(BackgroundProperty, _floatPage == page ? "Surface.Pressed" : "Surface.Raised");
            show.ToolTip = "Bring forward · " + leaf.Title;
            FloatTray.Children.Add(show);
            FloatTray.Children.Add(BlockControls.Icon("\uE8BB", "Hide " + leaf.Title, () => HideBlock(leaf, whole: true), 23));
        }
        if (FloatTray.Children.Count > 0) FloatTray.Visibility = Visibility.Visible;
    }

    private FrameworkElement FloatPreview(LiveBlock block)
    {
        var surface = BlockControls.Surface(new DockPanel(), "Surface.Raised");
        var bar = BlockControls.Surface(new DockPanel { Height = 35 }, "Surface.Chrome");
        BlockControls.Dock(bar, BlockControls.Icon("\uE8BB", "Hide panel", () => HideBlock(block, true)), Dock.Right);
        var title = BlockControls.Text(block.Title, 13);
        title.Margin = new(12, 0, 5, 0);
        bar.Children.Add(title);
        BlockControls.Dock(surface, bar, Dock.Top);
        if (block.Terminal?.Surface.CapturePreview() is { } frame)
        {
            var image = PreviewDrawing.Build(frame, block.Terminal.Profile.FontFace ?? "Consolas", (block.Terminal.FontSize ?? 12) * 96 / 72, default);
            surface.Children.Add(new Image { Source = image, Stretch = System.Windows.Media.Stretch.Uniform });
        }
        else surface.Children.Add(new TextBlock { Text = "Bring forward  ·  " + block.Title, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("Text.Secondary") });
        surface.MouseLeftButtonUp += (_, _) => RunBlock(block.Id, "focus");
        return surface;
    }
}
