using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using OverShell.App.Chrome;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;
using OverShell.Core.Settings;

namespace OverShell.App.Extensions;

/// <summary>
/// What Ctrl+Tab does (DESIGN.md §12.16, §12.25). By default (<c>switcherMode: "inOrder"</c>)
/// Ctrl+Tab goes to the tab on the right and Ctrl+Shift+Tab to the one on the left, wrapping
/// at either end, along the order the strip shows - the way the user reads it. The
/// alternative, <c>"mru"</c>, is Windows Terminal's most-recently-used switcher: hold Ctrl,
/// tap Tab through the tabs in the order you last used them, release Ctrl to land - an
/// Alt+Tab for tabs, with an overlay (a non-activating owned window over the terminal) listing
/// the tabs with a faithful preview of the selected terminal; a quick Ctrl+Tab bounces to the previous
/// tab. The MRU commands exist in both modes for the palette and for bindings of your own.
/// </summary>
public sealed class MruSwitcherExtension : IExtension
{
    private IShell _shell = null!;
    private readonly List<ITab> _mru = [];
    private readonly HashSet<ITab> _closing = [];
    private SwitcherOverlay? _overlay;
    private int _selected = -1;
    private bool _open;
    private MruSettings _settings = new();

    public string Id => "tabs.mru";

    public sealed class MruSettings
    {
        /// <summary>
        /// <c>inOrder</c> (default): Ctrl+Tab is the tab to the right, Ctrl+Shift+Tab the one to the left,
        /// wrapping; <c>mru</c>: Ctrl+Tab walks the most recently used tabs with the overlay. Read at start;
        /// the key bindings follow the mode in force then.
        /// </summary>
        public string SwitcherMode { get; init; } = "inOrder";

        public bool Mru => string.Equals(SwitcherMode, "mru", StringComparison.OrdinalIgnoreCase);
    }

    public void Initialize(IShell shell)
    {
        _shell = shell;
        _settings = shell.ExtensionSettings<MruSettings>(Id);
        foreach (var tab in shell.Tabs)
        {
            Touch(tab);
        }

        if (shell.ActiveTab is { } active)
        {
            Touch(active);
        }

        shell.Commands.Register("tab.mruNext", "Switch tab: most recent next", "Tabs", () => Step(1), () => shell.Tabs.Count > 1,
            "Hold Ctrl and tap Tab to walk the tabs you used last; release to land");
        shell.Commands.Register("tab.mruPrevious", "Switch tab: most recent previous", "Tabs", () => Step(-1), () => shell.Tabs.Count > 1);

        // Ctrl+Tab: the tab to the right (and back with Shift) in the default mode - the strip's
        // order, wrapping, the same walk as Ctrl+PgDn/PgUp - or the MRU switcher when asked for.
        shell.Keys.AddDefaults(_settings.Mru
            ?
            [
                new Keybinding("ctrl+tab", "tab.mruNext"),
                new Keybinding("ctrl+shift+tab", "tab.mruPrevious"),
            ]
            :
            [
                new Keybinding("ctrl+tab", "tab.next"),
                new Keybinding("ctrl+shift+tab", "tab.previous"),
            ]);

        shell.TabOpened += Add;
        shell.ActiveTabChanged += tab => { if (tab is not null && !_open) Touch(tab); };
        shell.TabClosed += tab =>
        {
            // Raised while the tab is still in the shell's list (the host closes it afterwards):
            // remembered as gone, so the walk order does not offer a tab that is closing.
            _mru.Remove(tab);
            _closing.Add(tab);
            if (_open)
            {
                Refresh();
            }
        };
        shell.Keys.ControlReleased += Commit;
        shell.Keys.Intercept(() => _open, OnChordWhileOpen);
        shell.SettingsChanged += () =>
        {
            _settings = shell.ExtensionSettings<MruSettings>(Id);
            _overlay?.ApplySettings(shell.Settings.Dashboard);
        };
    }

    /// <summary>Most recent first.</summary>
    internal IReadOnlyList<ITab> Order => Ordered();

    internal bool IsOpen => _open;

    internal int Selected => _selected;

    internal SwitcherOverlay? Overlay => _overlay;

    private void Touch(ITab tab)
    {
        _mru.Remove(tab);
        _mru.Insert(0, tab);
    }

    /// <summary>
    /// A tab that opened without becoming active - a restored session's tabs, a workspace's, one
    /// spawned in the background - is the least recently used one: it goes to the end of the
    /// list, so the switcher offers it after the tabs that were visited. Without this the
    /// switcher only ever knew the tabs it had seen activated, and a tab never visited since the
    /// start was not in the list at all - Ctrl+Tab "skipped" it.
    /// </summary>
    private void Add(ITab tab)
    {
        if (!_mru.Contains(tab))
        {
            _mru.Add(tab);
        }
    }

    /// <summary>
    /// The list the switcher walks: the MRU order over the open tabs, then any open tab the list
    /// does not have (in strip order) - so a tab is reachable even if its opening was missed.
    /// </summary>
    private List<ITab> Ordered()
    {
        var open = _shell.Tabs;
        _closing.RemoveWhere(t => !open.Contains(t));
        var ordered = _mru.Where(t => open.Contains(t) && !_closing.Contains(t)).ToList();
        foreach (var tab in open)
        {
            if (!ordered.Contains(tab) && !_closing.Contains(tab))
            {
                ordered.Add(tab);
            }
        }

        return ordered;
    }

    private void Step(int direction)
    {
        var tabs = Ordered();
        if (tabs.Count < 2)
        {
            return;
        }

        if (!_open)
        {
            _open = true;
            _selected = 0;
        }

        _selected = ((_selected + direction) % tabs.Count + tabs.Count) % tabs.Count;
        Refresh();
    }

    private bool OnChordWhileOpen(KeyChord chord)
    {
        if (chord.Key == "F6")
        {
            _overlay?.ToggleFraming();
            return true;
        }

        if (chord.Key == "Tab" && chord.Modifiers.HasFlag(ChordModifiers.Control))
        {
            Step(chord.Modifiers.HasFlag(ChordModifiers.Shift) ? -1 : 1);
            return true;
        }

        if (chord.Key == "Escape")
        {
            Cancel();
            return true;
        }

        if (chord.Key is "Return" or "Space")
        {
            Commit();
            return true;
        }

        // Any other key lands on the selection and lets the key go on its way.
        Commit();
        return false;
    }

    /// <summary>Ctrl went up (or Enter): the selected tab becomes active.</summary>
    internal void Commit()
    {
        if (!_open)
        {
            return;
        }

        var tabs = Ordered();
        var target = _selected >= 0 && _selected < tabs.Count ? tabs[_selected] : null;
        CloseOverlay();
        if (target is not null)
        {
            Touch(target);
            _shell.Activate(target);
        }
    }

    internal void Cancel() => CloseOverlay();

    private void CloseOverlay()
    {
        _open = false;
        _selected = -1;
        _overlay?.HideOverlay();
    }

    private void Refresh()
    {
        if (_shell.Ui.Host is not Window owner || _shell.Ui.TerminalArea is not FrameworkElement area)
        {
            return;
        }

        if (_overlay is null)
        {
            _overlay = new SwitcherOverlay(owner, area);
            owner.Deactivated += OwnerDeactivated;
        }
        _overlay.ShowTabs(Ordered(), _selected, _shell.Settings.Dashboard);
    }

    private void OwnerDeactivated(object? sender, EventArgs e) => Cancel();

    public void Dispose()
    {
        CloseOverlay();
        if (_overlay?.Owner is { } owner) owner.Deactivated -= OwnerDeactivated;
        _overlay?.Close();
        _overlay = null;
    }

    /// <summary>
    /// The switcher's window: owned, never activated (the terminal keeps the keyboard, which
    /// is what lets Ctrl's release be seen), centred over the terminal area; a list of tabs
    /// with the selected one's full terminal viewport beside it.
    /// </summary>
    public sealed class SwitcherOverlay : Window
    {
        private const int GwlExStyle = -20;
        private const int WsExNoActivate = 0x08000000;
        private const int WsExToolWindow = 0x00000080;

        [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLongW(nint hwnd, int index, int value);

        private readonly FrameworkElement _area;
        private readonly StackPanel _rows;
        private readonly TerminalPreviewControl _preview;
        private readonly ScrollViewer _list;

        public SwitcherOverlay(Window owner, FrameworkElement area)
        {
            Owner = owner;
            _area = area;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            _rows = new StackPanel();
            _list = new ScrollViewer { Content = _rows, Width = 330, MaxHeight = 430, Focusable = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _preview = new TerminalPreviewControl { Width = 540, MinHeight = 270 };
            var previewArea = new DockPanel { Margin = new Thickness(14, 0, 0, 0) };
            var hint = new TextBlock { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            hint.SetResourceReference(StyleProperty, "SupportText");
            hint.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(TerminalPreviewControl.FrameAction)) { Source = _preview, StringFormat = "F6   {0}" });
            DockPanel.SetDock(hint, Dock.Bottom);
            previewArea.Children.Add(hint);
            previewArea.Children.Add(_preview);

            var body = new StackPanel { Orientation = Orientation.Horizontal };
            body.Children.Add(_list);
            body.Children.Add(previewArea);

            var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10), Child = body };
            frame.SetResourceReference(Border.BackgroundProperty, "Surface.Raised");
            frame.SetResourceReference(Border.BorderBrushProperty, "Surface.Border");
            Content = frame;

            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                _ = SetWindowLongW(hwnd, GwlExStyle, GetWindowLongW(hwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow);
            };

            Closed += (_, _) => _preview.Tab = null;
        }

        public IReadOnlyList<string> Labels { get; private set; } = [];

        public int SelectedIndex { get; private set; } = -1;
        internal void ToggleFraming() => _preview.ToggleFraming();

        public void ShowTabs(IReadOnlyList<ITab> tabs, int selected, DashboardSettings settings)
        {
            Labels = tabs.Select(t => t.Label).ToList();
            SelectedIndex = selected;
            _rows.Children.Clear();
            for (var i = 0; i < tabs.Count; i++)
            {
                _rows.Children.Add(Row(tabs[i], i == selected, i));
            }

            ApplySettings(settings);
            _preview.Tab = selected >= 0 && selected < tabs.Count ? tabs[selected] as TerminalTab : null;
            Place();
            if (!IsVisible)
            {
                Show();
                Place();
            }
            if (selected >= 0 && selected < _rows.Children.Count) ((FrameworkElement)_rows.Children[selected]).BringIntoView();
        }

        internal void ApplySettings(DashboardSettings settings) => _preview.Settings = settings;

        public void HideOverlay()
        {
            _preview.Tab = null;
            if (IsVisible)
            {
                Hide();
            }
        }

        private FrameworkElement Row(ITab tab, bool selected, int index)
        {
            var row = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 6, 12, 6), Margin = new Thickness(0, 1, 0, 1) };
            if (selected)
            {
                row.SetResourceReference(Border.BackgroundProperty, "Surface.Selected");
            }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Border.BackgroundProperty, tab.IsAgent ? "State." + tab.State : "Text.Disabled");
            Grid.SetColumn(dot, 0);

            var text = new StackPanel();
            var label = new TextBlock { Text = tab.Label, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
            label.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Ui");
            label.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Body");
            var detail = new TextBlock { Text = tab.IsAgent ? $"{tab.State.ToString().ToLowerInvariant()} \u00B7 {tab.Project}" : tab.Project };
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            detail.SetResourceReference(TextBlock.ForegroundProperty, "Text.Support");
            detail.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Ui");
            detail.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Detail");
            text.Children.Add(label);
            text.Children.Add(detail);
            Grid.SetColumn(text, 1);

            var hint = new TextBlock { Text = index == 0 ? "current" : index == 1 ? "previous" : string.Empty, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Text.Support");
            hint.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Ui");
            hint.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Detail");
            Grid.SetColumn(hint, 2);

            grid.Children.Add(dot);
            grid.Children.Add(text);
            grid.Children.Add(hint);
            row.Child = grid;
            return row;
        }

        private void Place()
        {
            if (!_area.IsLoaded || PresentationSource.FromVisual(_area)?.CompositionTarget is not { } target)
            {
                return;
            }

            var monitor = WindowWorkArea.Read(Owner);
            if (monitor is { } area)
            {
                var available = Math.Max(200, area.Work.Width / area.Scale - 56);
                _list.Width = Math.Min(330, available * 0.39);
                _preview.Width = Math.Min(590, available - _list.Width);
                _list.MaxHeight = Math.Clamp(area.Work.Height / area.Scale - 60, 110, 450);
                _preview.MinHeight = Math.Min(_list.MaxHeight - 26, 300);
            }
            UpdateLayout();
            var centre = _area.PointToScreen(new Point(_area.ActualWidth / 2, _area.ActualHeight / 2));
            var dip = target.TransformFromDevice.Transform(centre);
            var width = ActualWidth > 0 ? ActualWidth : 760;
            var height = ActualHeight > 0 ? ActualHeight : 260;
            Left = dip.X - width / 2;
            Top = dip.Y - height / 2;
            if (monitor is { } screen)
            {
                Left = Math.Clamp(Left, screen.Work.Left / screen.Scale, Math.Max(screen.Work.Left / screen.Scale, screen.Work.Right / screen.Scale - width));
                Top = Math.Clamp(Top, screen.Work.Top / screen.Scale, Math.Max(screen.Work.Top / screen.Scale, screen.Work.Bottom / screen.Scale - height));
            }
        }
    }
}
