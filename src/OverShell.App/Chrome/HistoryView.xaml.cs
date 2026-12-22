using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.Core.Settings;
using static OverShell.App.Chrome.WorkspaceLists;

namespace OverShell.App.Chrome;

/// <summary>Selection is a basket, separate from the highlighted preview.
/// Neither scrolling nor narrowing a search changes the items the user marked.</summary>
public partial class HistoryView : UserControl
{
    private readonly WorkspaceHub _hub;
    private MainWindow Main => _hub.Main;
    private readonly CancellationTokenSource _stop = new();
    private IReadOnlyList<HistoryEntry> _disk = [];
    private HistoryRow[] _entries = [], _visible = [];
    private string? _workspace;
    private int _revision;
    private bool _ready, _replacing, _busy, _details;
    private bool Narrow => ActualWidth < 745;
    private HistoryRow? Current => Rows.SelectedItem as HistoryRow;
    internal bool ShowingDetails => Narrow && _details;
    internal bool Ready => _ready;

    internal HistoryView(WorkspaceHub hub)
    {
        _hub = hub;
        InitializeComponent();
        Main.HistoryChanged += LocalChanged;
        _hub.Closed += (_, _) => { Main.HistoryChanged -= LocalChanged; _stop.Cancel(); };
        SizeChanged += (_, _) => Layout();
    }

    internal void Open(bool focus)
    {
        _details = false;
        Layout();
        // The page is lazy. On first navigation its ContentPresenter does not
        // have a focusable child until WPF's first measure pass.
        if (focus) Dispatcher.InvokeAsync(() =>
        {
            if (_hub.IsActive && IsVisible && !_stop.IsCancellationRequested) FocusSearch();
        }, DispatcherPriority.Loaded);
        Refresh();
    }

    internal void FocusSearch()
    {
        _details = false;
        Layout();
        Search.Focus();
        Search.SelectAll();
    }

    internal async void Refresh()
    {
        var revision = ++_revision;
        try
        {
            var disk = await Main.ReadHistoryAsync(_stop.Token);
            if (_stop.IsCancellationRequested || revision != _revision) return;
            _disk = disk;
            _ready = true;
            Rebuild();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (_stop.IsCancellationRequested || revision != _revision) return;
            _ready = true;
            Rebuild();
            Report($"Could not read earlier sessions · {error.Message}");
        }
    }

    private void LocalChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (IsVisible && !_stop.IsCancellationRequested && !_busy) Rebuild();
    }, DispatcherPriority.Background);

    private void Rebuild()
    {
        var marks = _entries.Where(r => r.Marked).ToLookup(r => r.Key);
        _entries = Main.LocalClosures().Concat(_disk).OrderByDescending(e => e.When)
            .Select(entry => new HistoryRow(Main, entry)).ToArray();
        foreach (var row in _entries)
            if (marks[row.Key].FirstOrDefault() is { } old && old.Entry.Tabs.Count == row.Entry.Tabs.Count) row.CopyMarks(old);
        if (_workspace != null && !_entries.Any(r => r.Entry.Workspace == _workspace)) _workspace = null;
        _hub.ShowHistorySummary($"{_entries.Count(r => r.Entry.Archive == null)} closed  ·  {Count(_entries.Count(r => r.Entry.Kind == HistoryKind.Window), "window")}  ·  {Count(_entries.Count(r => r.Entry.Kind == HistoryKind.Autosave), "autosave")}");
        Filter(preserve: true);
    }

    private void Filter(bool preserve = false)
    {
        var key = Current?.Key;
        var words = Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _visible = _entries.Where(r => (_workspace == null || _workspace == r.Entry.Workspace) &&
            (All.IsChecked == true || Closed.IsChecked == true && r.Entry.Archive == null || Windows.IsChecked == true && r.Entry.Kind == HistoryKind.Window ||
                Autosaves.IsChecked == true && r.Entry.Kind == HistoryKind.Autosave) && words.All(w => r.SearchText.Contains(w, StringComparison.OrdinalIgnoreCase))).ToArray();
        _replacing = true;
        try { Replace(Rows, _visible, nameof(HistoryRow.Day), r => r.Key == key, preserve); }
        finally { _replacing = false; }
        var filtered = _entries.Length > 0;
        Empty.Visibility = _visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = !_ready ? "Reading history…" : filtered ? "No matches" : "Nothing closed yet";
        EmptyDetail.Text = !_ready ? "" : filtered ? "Try a different project, workspace or time." :
            "Close a tab to see it here. You can also return to a window or choose from its autosaves.";
        Reset.Visibility = filtered ? Visibility.Visible : Visibility.Collapsed;
        if (Current == null) _details = false;
        Layout();
        Preview();
    }

    private void QueryChanged(object sender, TextChangedEventArgs e) { if (_ready) Filter(); }
    private void KindClick(object sender, RoutedEventArgs e) => Filter();
    private void ScopeClick(object sender, RoutedEventArgs e)
    {
        var menu = WorkspaceMenus.MenuFor(Scope);
        void Add(string? name, string label) => WorkspaceMenus.Add(menu, label, () => { _workspace = name; Filter(); }, _workspace == name ? "✓" : null);
        Add(null, "All workspaces");
        foreach (var name in _entries.Select(r => r.Entry.Workspace).Distinct().OrderBy(n => n != Main.HistoryWorkspace).ThenBy(n => n))
            Add(name, Main.HistoryWorkspaceName(name) + (name == Main.HistoryWorkspace ? "  ·  Current" : ""));
        menu.IsOpen = true;
    }
    private void ResetClick(object sender, RoutedEventArgs e)
    {
        _workspace = null;
        All.IsChecked = true;
        Search.Clear();
        Filter();
        FocusSearch();
    }

    private void Layout()
    {
        if (!Narrow) _details = false;
        var hasCard = Current != null;
        Tools.Visibility = Results.Visibility = ShowingDetails ? Visibility.Collapsed : Visibility.Visible;
        Card.Visibility = hasCard && (!Narrow || _details) ? Visibility.Visible : Visibility.Collapsed;
        ListWidth.Width = new(ShowingDetails ? 0 : 1, GridUnitType.Star);
        CardWidth.Width = new(Card.Visibility == Visibility.Visible ? 0.88 : 0, GridUnitType.Star);
        Card.Margin = new Thickness(Narrow ? 0 : 14, 0, 0, 0);
        Inspect.Visibility = Narrow && hasCard ? Visibility.Visible : Visibility.Collapsed;
        Inspect.Content = ShowingDetails ? "Back" : "Details";
        Scope.Visibility = Main.PrivateHistory || _workspace == null && !_entries.Any(r => !r.Entry.Local) ? Visibility.Collapsed : Visibility.Visible;
        Scope.MaxWidth = ActualWidth < 510 ? 106 : 160;
        Scope.Content = (_workspace == null ? ActualWidth < 510 ? "Scope" : "All workspaces" : Main.HistoryWorkspaceName(_workspace)) + "  ▾";
        Scope.ToolTip = _workspace == null ? "Filter by source workspace" : $"Showing {_workspace}";
        Search.Tag = Narrow ? "Search history" : "Search tabs, projects, folders or workspaces";
        Skip.Content = ActualWidth < 485 ? "Skip open" : "Skip open tabs";
        _hub.UpdateBack();
        Buttons();
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_replacing) Preview();
    }

    private void Preview()
    {
        if (Current is { } row)
        {
            var entry = row.Entry;
            var tab = entry.Archive == null ? entry.Tabs.FirstOrDefault() : null;
            Details.ScrollToTop();
            Kind.Text = row.Type.ToUpperInvariant();
            Title.Text = row.Title;
            Stamp.Text = entry.When == DateTimeOffset.MinValue ? "Earlier" : entry.When.ToLocalTime().ToString("dddd, d MMM yyyy  ·  HH:mm");
            Origin.Text = $"{row.Workspace}  ·  {(entry.Local ? "Current workspace" : "Earlier workspace")}";
            Origin.Visibility = entry.Archive == null ? Visibility.Visible : Visibility.Collapsed;
            Note.Text = tab != null ? HistoryRow.Join(tab.ProfileName, tab.Harness, tab.Group == null ? null : "Group: " + tab.Group,
                    tab.SessionTitle == row.Title ? null : tab.SessionTitle) :
                entry.Kind == HistoryKind.App ? Main.HistoryAppName(entry.App) : "";
            Note.Visibility = !string.IsNullOrEmpty(Note.Text) ? Visibility.Visible : Visibility.Collapsed;
            Folder.Text = tab?.WorkingDirectory ?? entry.Directory ?? "";
            Location.Visibility = Folder.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Contents.Visibility = entry.Archive == null ? Visibility.Collapsed : Visibility.Visible;
            ContentsTitle.Text = entry.Tabs.Count == 0 ? "APPS" : "CHOOSE INDIVIDUAL TABS";
            Tabs.ItemsSource = row.Tabs;
            Apps.Text = entry.Archive == null || entry.ContentCount == 0 ? "" : "Full snapshot includes: " + string.Join(", ", entry.Archive.Blocks!.Blocks
                .Where(b => b is { Host: not "terminal", Controlled: false }).Select(b => b.Title ?? b.App));
            Apps.Visibility = Apps.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Explanation.Text = !row.Available ? "This app is no longer installed or cannot be restored." : entry.Kind switch
            {
                HistoryKind.App => "Recreate this panel near its previous position. Page state and form entries are not replayed.",
                HistoryKind.Tab when tab != null && Main.IsOpenNow(tab) => "Already open here. Turn off Skip open tabs to start a separate copy.",
                HistoryKind.Tab when tab != null => Main.HistoryResume(tab) switch
                {
                    "Resume latest" => "Your agent will try its most recent conversation. The original ID was not recorded.",
                    "Resume agent" => "Starts a new process and asks the agent to resume the saved conversation.",
                    "Profile unavailable" => "No launchable profile is available.",
                    _ => "Starts a fresh process in the saved directory when it is available."
                },
                _ => "Check individual tabs to open them separately."
            };
        }
        Buttons();
    }

    private HistoryRow[] Targets()
    {
        var marked = _entries.Where(r => r.Marked).ToArray();
        return marked.Length > 0 ? marked : Current is { Available: true } current ? [current] : [];
    }

    private HistoryBatch Plan(HistoryRow[] targets) => Main.PlanHistory(targets.Select(r => r.Choice), Skip.IsChecked == true);

    private void Buttons()
    {
        var targets = Targets();
        var plan = Plan(targets);
        var marked = targets.Length > 0 && targets[0].Marked;
        var hidden = marked ? targets.Count(r => !_visible.Contains(r)) : 0;
        Clear.Visibility = marked ? Visibility.Visible : Visibility.Collapsed;
        var windows = !Main.PrivateHistory && targets.Length is > 0 and <= 8 && Current != null && targets.Contains(Current) &&
            targets.All(r => r.Entry.Archive != null && r.Choice.Indices == null);
        PopOut.Visibility = windows ? Visibility.Visible : Visibility.Collapsed;
        PopOut.Content = targets.Length > 1 ? $"Reopen as {targets.Length} separate windows" : "Reopen as a new window";
        Reopen.Content = plan.Count > 1 ? $"Reopen {plan.Count}" : "Reopen";
        Reopen.IsEnabled = !_busy && plan.Count is > 0 and <= 128 && Main.HostConnected;
        Reopen.ToolTip = $"Open here · {Count(plan.TabCount, "terminal")} and {Count(plan.ContentCount, "app")} (Enter)";
        PopOut.IsEnabled = !_busy;
        var count = !marked ? Count(_visible.Length, "result") :
            $"{Count(plan.Count, plan.ContentCount == 0 ? "tab" : "item")} selected";
        var extra = hidden > 0 ? $"{Count(hidden, "entry", "entries")} hidden by filters" :
            marked && targets.Length > 1 ? $"from {targets.Length} entries" : null;
        var state = plan.Count > 128 ? "Select up to 128 items" : plan.AlreadyOpen > 0 ? $"{plan.AlreadyOpen} already open" :
            plan.Duplicates > 0 ? $"{plan.Duplicates} repeated" : null;
        var hint = _visible.Length == 0 ? null : ShowingDetails ? "Esc  Back" : marked ? "Esc  Clear" : Narrow ? "Ctrl+I  Details" : "Ctrl+Space  Select    Enter  Reopen";
        Report(HistoryRow.Join(count, extra, state, hint));
    }

    private void Report(string message) { Status.Text = message; Status.ToolTip = message; }
    private void MarkClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: HistoryRow row }) return;
        Rows.SelectedItem = row;
        row.Mark(!row.Marked);
        Buttons();
    }
    private void TabClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: HistoryTab tab } || Current == null) return;
        Current.Toggle(tab);
        Buttons();
    }
    private void ClearClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in _entries.Where(r => r.Marked)) row.Mark(false);
        Buttons();
    }
    private void SkipClick(object sender, RoutedEventArgs e) => Buttons();
    private void InspectClick(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        if (Narrow) { _details = !_details; Layout(); }
        if (Narrow && !_details) Rows.Focus();
        else Dispatcher.InvokeAsync(() =>
        {
            if (!Card.IsVisible) return;
            if (!Tabs.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)) && !Reopen.Focus()) Inspect.Focus();
        }, DispatcherPriority.Loaded);
    }

    internal bool Back()
    {
        if (ShowingDetails) { _details = false; Layout(); Rows.Focus(); return true; }
        if (!_entries.Any(r => r.Marked)) return false;
        ClearClick(this, new RoutedEventArgs());
        return true;
    }

    private async void PopOutClick(object sender, RoutedEventArgs e)
    {
        if (_busy || PopOut.Visibility != Visibility.Visible) return;
        var targets = Targets();
        _busy = true;
        IsEnabled = false;
        Buttons();
        try
        {
            foreach (var row in targets)
            {
                if (_stop.IsCancellationRequested) return;
                Report($"Opening {row.Title}…");
                await Main.OpenHistoryWindowAsync(row.Entry);
                // A retry after a later failure must not launch the successful
                // windows twice. Only unmark a row once its UI is ready.
                row.Mark(false);
            }
            if (!_stop.IsCancellationRequested) _hub.Exit(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { IsEnabled = true; _busy = false; Buttons(); Report(ex.Message); }
    }

    private void ReopenClick(object sender, RoutedEventArgs e)
    {
        if (_busy || !Reopen.IsEnabled) return;
        var plan = Plan(Targets());
        if (plan.Count is 0 or > 128) { Buttons(); return; }
        _busy = true;
        _hub.Exit(false);
        WindowChromeInterop.ActivateLocal(Main);
        Main.RestoreHistory(plan);
        Main.RefocusOwner(Main);
    }

    private void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject node || ItemsControl.ContainerFromElement(Rows, node) is not ListBoxItem ||
            _entries.Any(r => r.Marked)) return;
        for (var parent = node as System.Windows.Media.Visual; parent != null && parent is not ListBoxItem;
             parent = System.Windows.Media.VisualTreeHelper.GetParent(parent) as System.Windows.Media.Visual)
            if (parent is CheckBox) return;
        if (Current?.Entry.Archive != null) InspectClick(this, e);
        else ReopenClick(this, e);
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var browse = Rows.IsKeyboardFocusWithin || Search.IsKeyboardFocusWithin;
        if (ctrl && e.Key == Key.I) InspectClick(this, e);
        else if (e.Key == Key.Enter && (browse || Tabs.IsKeyboardFocusWithin)) ReopenClick(this, e);
        else if (e.Key == Key.Space && (ctrl && Search.IsKeyboardFocusWithin || Rows.IsKeyboardFocusWithin) && Current is { Available: true } row)
        {
            row.Mark(!row.Marked);
            Buttons();
        }
        else if (e.Key == Key.A && ctrl && Rows.IsKeyboardFocusWithin)
        {
            foreach (var visible in _visible.Where(r => r.Available)) visible.Mark(true);
            Buttons();
        }
        else if (e.Key is Key.Up or Key.Down && browse || e.Key is Key.J or Key.K && Keyboard.Modifiers == ModifierKeys.None && Rows.IsKeyboardFocusWithin && Main.CurrentSettings.Keys.VimNavigation)
        {
            Step(Rows, e.Key is Key.Up or Key.K ? -1 : 1);
            if (Rows.IsKeyboardFocusWithin && Rows.ItemContainerGenerator.ContainerFromItem(Current) is ListBoxItem item) item.Focus();
        }
        else return;
        e.Handled = true;
    }
}

internal sealed class HistoryTab(string title, string summary, string detail) : INotifyPropertyChanged
{
    public string Title => title;
    public string Summary => summary;
    public string Detail => detail;
    public bool Marked { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Mark(bool value) { Marked = value; PropertyChanged?.Invoke(this, new(nameof(Marked))); }
}

internal sealed class HistoryRow : INotifyPropertyChanged
{
    public HistoryEntry Entry { get; }
    public HistoryTab[] Tabs { get; }
    public string Workspace { get; }
    public string Key => $"{Entry.Workspace}:{Entry.Kind}:{Entry.When.UtcTicks}:{Entry.WindowReference ?? Entry.ContentId ?? Entry.Tabs[0].Id}";
    public string Title { get; }
    public string Summary { get; }
    public string SearchText { get; }
    public string Tooltip => $"{Title} · {Type}\n{Summary}\n{Entry.When.LocalDateTime:g}";
    public string Icon => Entry.Kind switch { HistoryKind.App => "\uE8A7", HistoryKind.Window => "\uE737", HistoryKind.Autosave => "\uE74E", _ => "\uE756" };
    public bool Available { get; }
    public bool Warning => !Available || Entry.Kind == HistoryKind.Window && Entry.Archive?.Interrupted == true;
    public string Type => Entry.Kind switch
    {
        HistoryKind.App => Available ? "Panel" : "Unavailable",
        HistoryKind.Window when Warning => "Interrupted",
        HistoryKind.Window when Entry.Archive?.CloseReason == SessionCloseReason.SessionEnding => "Sign-out",
        HistoryKind.Window => "Window", HistoryKind.Autosave => "Autosave", _ => "Tab"
    };
    public string Badge => !_whole && Marked ? $"{Tabs.Count(t => t.Marked)} picked" : Type;
    public string Time => Entry.When == DateTimeOffset.MinValue ? "" : Entry.When.ToLocalTime().ToString("HH:mm");
    public string Day => Entry.When == DateTimeOffset.MinValue ? "Earlier" : (DateTime.Today - Entry.When.LocalDateTime.Date).Days switch
    {
        0 => "Today", 1 => "Yesterday", _ => Entry.When.LocalDateTime.ToString("dddd, d MMM yyyy")
    };
    private bool _whole;
    public bool Marked => _whole || Tabs.Any(t => t.Marked);
    public HistoryChoice Choice => new(Entry, !_whole && Marked ? Enumerable.Range(0, Tabs.Length).Where(i => Tabs[i].Marked).ToHashSet() : null);
    public event PropertyChangedEventHandler? PropertyChanged;

    public static string Join(params string?[] fields) => string.Join("  ·  ", fields.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct());

    internal HistoryRow(MainWindow main, HistoryEntry entry)
    {
        Entry = entry;
        Workspace = main.HistoryWorkspaceName(entry.Workspace);
        Available = entry.Kind != HistoryKind.App || main.CanReopenContent(entry.ContentId);
        Tabs = entry.Tabs.Select(t => new HistoryTab(main.NameOf(t), Join(t.Harness ?? t.ProfileName, t.Project,
            main.IsOpenNow(t) ? "Open now" : main.HistoryResume(t)), Join(t.WorkingDirectory, t.Group, t.SessionTitle))).ToArray();
        var tab = entry.Tabs.FirstOrDefault();
        Title = entry.Kind switch
        {
            HistoryKind.Tab => Tabs[0].Title,
            HistoryKind.App => entry.ContentTitle ?? entry.App ?? "Panel",
            _ => Join(Workspace, entry.Tabs.Count > 0 ? Count(entry.Tabs.Count, "tab") : null, entry.ContentCount > 0 ? Count(entry.ContentCount, "panel") : null)
        };
        Summary = entry.Archive == null ? Join(tab?.Harness ?? tab?.ProfileName ?? main.HistoryAppName(entry.App), tab?.Project ?? tab?.Group, Workspace) :
            string.Join(", ", Tabs.Select(t => t.Title).Concat(entry.Archive.Blocks?.Blocks?.Where(b => b is { Host: not "terminal" }).Select(b => b.Title ?? b.App) ?? []).Take(5));
        SearchText = Join(Title, Summary, Workspace, entry.Workspace, Type, Day, Time, entry.Directory,
            string.Join(' ', entry.Tabs.Select(t => Join(t.Project, t.Label, t.WorkingDirectory, t.SessionTitle, t.TerminalTitle, t.ProfileName, t.Harness, t.Group))));
    }

    public void Mark(bool value)
    {
        _whole = value;
        foreach (var tab in Tabs) tab.Mark(value);
        Notify();
    }
    public void Toggle(HistoryTab tab)
    {
        _whole = false;
        tab.Mark(!tab.Marked);
        Notify();
    }
    public void CopyMarks(HistoryRow old)
    {
        if (!Available) return;
        _whole = old._whole;
        for (var i = 0; i < Tabs.Length; i++) Tabs[i].Mark(old.Tabs[i].Marked);
    }
    private void Notify()
    {
        PropertyChanged?.Invoke(this, new(nameof(Marked)));
        PropertyChanged?.Invoke(this, new(nameof(Badge)));
    }
}
