using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using OverShell.Core.Shelf;
using static OverShell.App.Chrome.WorkspaceLists;

namespace OverShell.App.Chrome;

internal enum HubSection { All, Inbox, Background, Saved, Workspace, Hosts, History }

/// <summary>One owner and one live inventory. Navigation changes the scope
/// of the view, never the input owner of a terminal.</summary>
public partial class WorkspaceHub : Window
{
    private readonly record struct Location(HubSection Section, string? Generation = null, string? Pool = null);
    private sealed record Link(Location Route, string Section, string Title, string? Glyph, string Count, string? Subtitle = null,
        string? Key = null, InstanceBadge? Badge = null, string? Pool = null, string? Name = null, bool Attention = false)
    {
        public WorkspaceMark? Mark => Badge is null ? null : WorkspaceMark.For(Badge, Pool, Name!);
        public string Tooltip => Count.Length == 0 ? Title : Key is null ? $"{Title}  ·  {Count}" : $"{Title}  ·  {Count} tab{(Count == "1" ? "" : "s")}\n{Key}  ·  {Subtitle}";
        public override string ToString() => $"{Title} {Subtitle} · {Count}";
    }

    private sealed record Trail(Location Route, string Query, FleetFilter Filter, bool SavedOnly, FleetGrouping Group,
        TerminalAddress? Terminal, HostId? Host, double Offset, bool Inspector, int Section, bool Floating, bool Detail);

    private readonly IInstanceDirectory _directory;
    private readonly WorkspaceKeys _keys;
    private readonly CancellationTokenSource _stop = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly List<Trail> _trail = [];
    private IReadOnlyList<DirectoryHost> _hosts = [];
    private Link[] _links = [];
    private Location _location;
    private bool _ready, _loading, _refreshAgain, _navigating, _managing, _detail, _inspect = true;
    private Diagnostics.InteractionProbe.Scope _opening;
    private int? _savedCount;
    private string? _savedSummary;
    private int _shelfRevision;
    private SavedWork[] _saved = [];
    private string _summary = "Reading session hosts…", _compactSummary = "Connecting…";
    private bool _showingKeys;
    private bool Tiled => ActualWidth < 860;
    private bool IsSaved => _location.Section == HubSection.Saved;
    private bool IsHistory => _location.Section == HubSection.History;
    private bool IsCollection => IsSaved || IsHistory;
    private string? _historySummary;
    private bool IsHosts => _location.Section == HubSection.Hosts;
    private bool IsWorkspace => _location.Section == HubSection.Workspace;
    private bool ShowRail => ActualWidth >= 640;
    internal HubSection Section => _location.Section;
    internal MainWindow Main { get; }
    internal bool ReturnFocus { get; private set; } = true;
    internal SavedWorkView Library => (SavedWorkView)(SavedPage.Content ??= new SavedWorkView(this));
    internal HistoryView History => (HistoryView)(HistoryPage.Content ??= new HistoryView(this));
    internal void ShowHistorySummary(string summary) { _historySummary = summary; BuildNavigation(); }
    internal WorkspaceInspector Overview => (WorkspaceInspector)(WorkspacePage.Content ??= new WorkspaceInspector(this));

    internal WorkspaceHub(MainWindow main, IInstanceDirectory? directory = null)
    {
        Main = main;
        _directory = directory ?? main;
        InitializeComponent();
        _keys = new WorkspaceKeys(main, this, LeaderHint);
        void KeyHints()
        {
            var prefix = Main.CurrentSettings.Keys.AltFree ? "Ctrl+Shift" : "Alt";
            Filters.ToolTip = $"{prefix}+1–5 filter · {prefix}+6 background · {prefix}+7 saved";
            SavedFilter.ToolTip = $"Live terminals with a saved entry ({prefix}+7)";
            if (SavedPage.Content is SavedWorkView library) library.RefreshKeyHints();
        }
        KeyHints();
        main.Shell.Keys.MapChanged += KeyHints;
        Closed += (_, _) => main.Shell.Keys.MapChanged -= KeyHints;
        AppVersion.Text = $"OverShell  {App.DisplayVersion}";
        Logo.Loaded += (_, _) => AppIcon.Apply(Logo, 20);
        DpiChanged += (_, _) => AppIcon.Apply(Logo, 20);
        SizeChanged += (_, _) => { if (IsLoaded) { Layout(); UpdateInspector(); } };
        Browse.SizeChanged += (_, e) =>
        {
            FitActions();
            if (IsLoaded && (e.PreviousSize.Width < 630) != (e.NewSize.Width < 630)) Render(true);
        };
        _timer.Tick += (_, _) => Refresh();
        Closed += (_, _) => { _timer.Stop(); _stop.Cancel(); Preview.Tab = null; _opening.Dispose(); };
    }

    internal void Open(HubSection section, string? generation = null, string? query = null, bool floating = false, Diagnostics.InteractionProbe.Scope? timing = null)
    {
        var existing = IsVisible;
        _opening.Dispose();
        _opening = timing ?? Main.Timings.Begin(Interaction.GlobalDashboard);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!existing) ChromeRendering.Show(this);
        Activate();
        Navigate(new(section, generation, section == HubSection.Workspace ? _directory.CurrentPool : null), existing, query, floating, refresh: true);
    }

    internal void Exit(bool returnFocus)
    {
        ReturnFocus = returnFocus;
        Close();
    }

    internal void SetSavedCount(int count, string? summary = null)
    {
        _savedCount = count;
        _savedSummary = summary;
        BuildNavigation();
    }

    internal async void RefreshSaved()
    {
        var revision = ++_shelfRevision;
        if (IsSaved) { Library.Refresh(); return; }
        try
        {
            var index = await Main.Shelf.ReadAsync();
            if (_stop.IsCancellationRequested || revision != _shelfRevision || IsSaved) return;
            _saved = index.Items.Where(i => !i.Archived).ToArray();
            SetSavedCount(_saved.Length);
            if (SavedFilter.IsChecked == true) Render(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (IsVisible) Report($"Saved work unavailable: {ex.Message}", true); }
    }

    internal async void Refresh()
    {
        if (_stop.IsCancellationRequested || _managing || WindowState == WindowState.Minimized) return;
        if (_loading) { _refreshAgain = true; return; }
        _loading = true;
        _timer.Stop();
        try
        {
            var allPools = Main.CurrentSettings.Instances.AllPools || IsHosts;
            var hosts = await _directory.InspectAsync(allPools, _stop.Token);
            if (_stop.IsCancellationRequested || _managing || allPools != (Main.CurrentSettings.Instances.AllPools || IsHosts)) return;
            _hosts = hosts;
            _ready = true;
            BuildNavigation();
            Render(true);
            _opening.Dispose();
            _opening = default;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Report(ex.Message, true); }
        finally
        {
            _loading = false;
            _timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(Main.CurrentSettings.Instances.RefreshMs, 500, 60000));
            if (!_stop.IsCancellationRequested && !_managing)
            {
                if (_refreshAgain) { _refreshAgain = false; _ = Dispatcher.BeginInvoke(Refresh); }
                else _timer.Start();
            }
        }
    }

    private void BuildNavigation()
    {
        var prefs = Main.CurrentSettings.Instances;
        var spaces = _hosts.Where(h => prefs.AllPools || h.Pool == _directory.CurrentPool)
            .SelectMany(h => h.Instances.Select(i => (Host: h, Item: i, Badge: prefs.Badge(h.Pool, i.Name)))).ToArray();
        var count = spaces.Sum(s => s.Item.Tabs.Count);
        var waiting = spaces.Sum(s => s.Item.Tabs.Count(t => t.Waiting || t.Attention));
        var hidden = spaces.Count(s => !s.Item.UiPid.HasValue);
        List<Link> links = [
            new(new(HubSection.All), "OVERVIEW", "All terminals", "\uE756", count.ToString()),
            new(new(HubSection.Inbox), "OVERVIEW", "Inbox", "\uE715", waiting.ToString(), Attention: waiting > 0),
            new(new(HubSection.Background), "OVERVIEW", "Background", "\uE81C", hidden.ToString()),
            new(new(HubSection.Saved), "OVERVIEW", "Saved for later", "\uE8A4", _savedCount?.ToString() ?? "…"),
            new(new(HubSection.History), "OVERVIEW", "History", "\uE823", ""),
        ];
        foreach (var (host, item, badge) in spaces.OrderByDescending(s => s.Badge.Pinned).ThenBy(s => s.Host.Pool).ThenBy(s => s.Item.Name))
        {
            var state = item.UiPid == Environment.ProcessId ? "Current" : item.UiPid.HasValue ? "Open" : "Background";
            var detail = string.Join("  ·  ", new[] { badge.Pinned ? "★" : null, state, item.Temporary ? "TEMP" : badge.Environment ?? host.Pool }.Where(s => !string.IsNullOrWhiteSpace(s)));
            links.Add(new(new(HubSection.Workspace, item.Generation, host.Pool), "WORKSPACES", badge.ListTitle(item.Name), null,
                item.Tabs.Count.ToString(), detail, $"{host.Pool ?? "default"}/{item.Name}", badge, host.Pool, item.Name, item.Tabs.Any(t => t.Waiting)));
        }
        links.Add(new(new(HubSection.Hosts), "SYSTEM", "Hosts", "\uE968", _hosts.Count.ToString()));
        _navigating = true;
        try
        {
            if (!_links.SequenceEqual(links))
            {
                _links = links.ToArray();
                WorkspaceLists.Replace(Navigation, _links, nameof(Link.Section), l => l.Route == _location, true, false);
            }
            else Navigation.SelectedItem = _links.FirstOrDefault(l => l.Route == _location);
        }
        finally { _navigating = false; }
        Heading.Text = _links.FirstOrDefault(l => l.Route == _location)?.Title ?? (_ready ? "Workspace unavailable" : "Workspace");
        var terminals = Count(IsWorkspace ? SelectedSpace()?.Workspace.Tabs.Count ?? 0 : 0, "terminal");
        var workspaces = Count(spaces.Length, "workspace");
        var attention = waiting == 1 ? "1 needs attention" : $"{waiting} need attention";
        (_summary, _compactSummary) = !_ready ? ("Reading session hosts…", "Connecting…") : Section switch
        {
            HubSection.Saved => (_savedSummary ?? "Notes, transcripts and conversations", _savedCount is { } n ? $"{n} saved" : "Your library"),
            HubSection.History => (_historySummary ?? "Recently closed tabs and windows", "Recently closed"),
            HubSection.Hosts => ("Version, memory and session health", "Session health"),
            HubSection.Background => ($"{Count(hidden, "workspace")}  ·  {Count(spaces.Where(s => !s.Item.UiPid.HasValue).Sum(s => s.Item.Tabs.Count), "terminal")} without a window", Count(hidden, "hidden workspace")),
            HubSection.Inbox => ($"{attention}  ·  Oldest requests first", attention),
            HubSection.Workspace when Navigation.SelectedItem is Link current => ($"{current.Subtitle}  ·  {terminals}", terminals),
            HubSection.Workspace => ("This workspace is no longer live.", "No longer live"),
            _ => ($"{workspaces}  ·  {hidden} in background  ·  {Count(_hosts.Count, "host")}", workspaces),
        };
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        Totals.Text = Tiled ? _compactSummary : _summary;
        Totals.ToolTip = _summary;
    }

    private void Navigate(Location destination, bool remember = true, string? query = null, bool floating = false, Trail? restore = null, bool focus = true, bool refresh = false)
    {
        if (remember && _location != destination)
        {
            if (_trail.Count == 24) _trail.RemoveAt(0);
            _trail.Add(new(_location, Search.Text, _filter, SavedFilter.IsChecked == true, _group, _terminalId, _hostId,
                Viewer(ActiveList)?.VerticalOffset ?? 0, _inspect, (WorkspacePage.Content as WorkspaceInspector)?.Section ?? 0, _floating, _detail));
        }
        var old = _location;
        _location = destination;
        var switchPools = old.Section != destination.Section && !Main.CurrentSettings.Instances.AllPools && (old.Section == HubSection.Hosts || IsHosts);
        if (switchPools && !IsHosts) _hosts = _hosts.Where(h => h.Pool == _directory.CurrentPool).ToArray();
        _navigating = true;
        _detail = restore?.Detail ?? (IsWorkspace && Tiled);
        _inspect = restore?.Inspector ?? true;
        _floating = restore?.Floating ?? floating;
        _filter = restore?.Filter ?? FleetFilter.All;
        _group = restore?.Group ?? (Section == HubSection.Background ? FleetGrouping.Workspace : FleetGrouping.State);
        _showPreview = false;
        Preview.Tab = null;
        Preview.Visibility = Visibility.Collapsed;
        Search.Text = restore?.Query ?? (IsCollection ? null : query) ?? "";
        Search.Tag = IsHosts ? "Find a host, version or executable" : "Find a terminal, project, alias or workspace:hint";
        (restore?.SavedOnly == true ? SavedFilter : (RadioButton)Filters.Children[(int)_filter]).IsChecked = true;
        SavedPage.Visibility = IsSaved ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = IsHistory ? Visibility.Visible : Visibility.Collapsed;
        LivePage.Visibility = IsCollection ? Visibility.Collapsed : Visibility.Visible;
        HostRows.Visibility = IsHosts ? Visibility.Visible : Visibility.Collapsed;
        Rows.Visibility = Filters.Visibility = GroupButton.Visibility = ViewButton.Visibility = FloatAction.Visibility = IsHosts ? Visibility.Collapsed : Visibility.Visible;
        Feedback.Visibility = IsCollection ? Visibility.Collapsed : Visibility.Visible;
        _navigating = false;
        BuildNavigation();
        Layout();
        if (Navigation.SelectedItem is { } link && ShowRail) Navigation.ScrollIntoView(link);
        if (IsHistory)
        {
            History.Open(focus);
            if (refresh) RefreshSaved();
        }
        else if (IsSaved)
        {
            ++_shelfRevision;
            Library.OpenLibrary(query, focus);
        }
        else
        {
            ShowKeys();
            Render(false, restore);
            if (IsWorkspace) Overview.SelectSection(restore?.Section ?? 0);
            if (focus) FocusPage();
            if (refresh || old.Section == HubSection.Saved) RefreshSaved();
        }
        if (refresh || switchPools) Refresh();
    }

    private void FocusPage()
    {
        if (IsSaved) { Library.FocusSearch(); return; }
        if (IsHistory) { History.FocusSearch(); return; }
        if (!_detail) { Search.Focus(); Search.SelectAll(); return; }
        var target = IsWorkspace ? (Control)Overview.ConnectButton : IsHosts ? Overview.Details : ManageWorkspace;
        if (target.Focus()) return;
        Back.Focus();
        // Newly inserted inspectors may still be waiting for a layout pass.
        Dispatcher.InvokeAsync(() =>
        {
            if (IsActive && _detail && Back.IsKeyboardFocused && target.IsVisible) target.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void NavigateSelection(object sender, SelectionChangedEventArgs e)
    {
        if (!_navigating && Navigation.SelectedItem is Link link && link.Route != _location)
            Navigate(link.Route, focus: Mouse.LeftButton == MouseButtonState.Pressed);
    }

    private void BackClick(object sender, RoutedEventArgs e) => GoBack();
    internal void UpdateBack()
    {
        var visible = _detail || _trail.Count > 0 || IsSaved && SavedPage.Content is SavedWorkView { ShowingDetails: true } ||
            IsHistory && HistoryPage.Content is HistoryView { ShowingDetails: true };
        Back.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Heading.SetResourceReference(StyleProperty, ActualWidth < 475 && visible ? "SectionHeading" : "WindowHeading");
    }

    private void GoBack()
    {
        if (IsSaved && Library.BackToList()) return;
        if (IsHistory && History.Back()) return;
        if (_detail) { ToggleDetails(); return; }
        if (_trail.Count == 0) { Close(); return; }
        var previous = _trail[^1];
        _trail.RemoveAt(_trail.Count - 1);
        Navigate(previous.Route, false, restore: previous);
    }

    private void Layout()
    {
        if (!Tiled) _detail = false;
        var slim = ActualWidth < 1050;
        RailWidth.Width = new(!ShowRail ? 0 : slim ? 68 : 220);
        Navigation.Tag = slim ? "Icons" : "Full";
        Rail.Padding = slim ? new Thickness(7, 20, 7, 14) : new Thickness(12, 20, 12, 14);
        Brand.HorizontalAlignment = slim ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        Brand.Margin = new Thickness(slim ? 0 : 11, 0, 0, 12);
        BrandTitle.Visibility = AppVersion.Visibility = slim ? Visibility.Collapsed : Visibility.Visible;
        Rail.Visibility = ShowRail ? Visibility.Visible : Visibility.Collapsed;
        NavigateButton.Visibility = ShowRail ? Visibility.Collapsed : Visibility.Visible;
        UpdateBack();
        NewLabel.Visibility = ActualWidth - RailWidth.Width.Value >= 620 ? Visibility.Visible : Visibility.Collapsed;
        Create.IsEnabled = Main.Commands.Find("instance.window")?.IsEnabled == true;
        var show = Tiled ? _detail : _inspect;
        ListWidth.Width = new(_detail ? 0 : 1, GridUnitType.Star);
        Browse.Visibility = _detail ? Visibility.Collapsed : Visibility.Visible;
        InspectorWidth.Width = _detail ? new(1, GridUnitType.Star) : new(show ? Math.Clamp(ActualWidth * .34, 350, 408) : 0);
        Inspector.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) _showPreview = false;
        Inspector.Margin = new(_detail ? 2 : 13, 2, 2, 0);
        UpdateSummary();
        if (_showingKeys && !IsCollection) ShowKeys();
    }

    private void ShowKeys()
    {
        var escape = _detail || _trail.Count > 0 ? "Esc  Back" : "Esc  Close";
        Report(Tiled ? $"Ctrl+B  Sections    Ctrl+I  Details    {escape}" : IsHosts
            ? $"Ctrl+F  Search    F5  Refresh    {escape}" : IsWorkspace
            ? $"Ctrl+1–4  Sections     Ctrl+F  Search     Shift+Enter  Float     {escape}"
            : $"Enter  {OpenAction.Content}     Shift+Enter  {FloatAction.Content}     Ctrl+M  Manage     Ctrl+I  Inspector     Ctrl+B  Sections");
        _showingKeys = true;
    }

    internal void Report(string message, bool warning = false)
    {
        _showingKeys = false;
        Feedback.Text = message;
        Feedback.ToolTip = message;
        Feedback.SetResourceReference(TextBlock.ForegroundProperty, warning ? "State.Warning" : "Text.Support");
    }

    internal void ChangeWorkspace(string? pool, DirectoryInstance instance, bool end)
    {
        var title = Main.CurrentSettings.Instances.Badge(pool, instance.Name).ListTitle(instance.Name);
        Manage(() => WorkspaceAction.ChangeAsync(this, _directory, pool, instance, title, end, _stop.Token));
    }
    internal void Change(InstanceRequest request) => Manage(async () =>
    {
        var error = await _directory.ManageAsync(request, _stop.Token);
        return (error ?? "Workspace settings updated", error is not null);
    });

    private async void Manage(Func<Task<(string Message, bool Warning)?>> action)
    {
        if (_managing || !IsVisible) return;
        _managing = true;
        _timer.Stop();
        try
        {
            var result = action();
            if (!result.IsCompleted) LivePage.IsEnabled = false;
            if (await result is { } feedback && IsVisible) Report(feedback.Message, feedback.Warning);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Report(e.Message, true); }
        finally
        {
            _managing = false;
            var pending = !LivePage.IsEnabled;
            LivePage.IsEnabled = true;
            if (IsVisible)
            {
                if (pending && IsActive && !IsCollection && (!IsKeyboardFocusWithin || IsKeyboardFocused))
                {
                    if (_detail) Back.Focus();
                    else Search.Focus();
                }
                Refresh();
            }
        }
    }
}
