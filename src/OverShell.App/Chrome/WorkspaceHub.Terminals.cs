using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Extensibility;
using OverShell.Core.Search;

namespace OverShell.App.Chrome;

public partial class WorkspaceHub
{
    private readonly record struct HostId(string? Pool, int Pid, DateTimeOffset Started)
    {
        public static HostId From(DirectoryHost h) => new(h.Pool, h.Health.ProcessId, h.Health.Started);
    }

    private sealed record HostRow(HostId Id, string Detail, string Status)
    {
        public string Name => Id.Pool ?? "default";
        public override string ToString() => $"{Name} · {Status} · {Detail}";
    }

    private TerminalRow[] _visible = [];
    // Remember a missing target through subsequent refreshes. Only an explicit
    // selection or a new search can replace it with a different live address.
    private TerminalAddress? _terminalId;
    private HostId? _hostId;
    private bool _replacing;
    private FleetFilter _filter;
    private FleetGrouping _group = FleetGrouping.State;
    private bool _floating, _showPreview;
    private TerminalRow? Current => Rows.SelectedItem as TerminalRow;
    private ListBox ActiveList => IsHosts ? HostRows : Rows;

    // Resolve via the exact generation. If the original disappears, never
    // substitute a same-named workspace or a neighbouring row for an action.
    private (DirectoryHost Host, DirectoryInstance Workspace)? SelectedSpace()
    {
        if (IsCollection || IsHosts) return null;
        var generation = IsWorkspace ? _location.Generation : Current?.Tab.Address.Generation;
        var pool = IsWorkspace ? _location.Pool : Current?.Tab.Address.Pool;
        if (generation is null) return null;
        var host = _hosts.FirstOrDefault(h => h.Pool == pool);
        return host?.Instances.FirstOrDefault(i => i.Generation == generation) is { } item ? (host, item) : null;
    }

    private void Render(bool preserve, Trail? restore = null)
    {
        if (IsCollection || _navigating || _replacing) return;
        if (!preserve)
        {
            var from = Current?.Tab.Address;
            _terminalId = restore?.Terminal ?? (IsWorkspace && from?.Generation == _location.Generation && from?.Pool == _location.Pool ? from : null);
            _hostId = restore?.Host;
        }
        if (!_ready) return;
        var query = Search.Text.Trim();
        if (IsHosts)
        {
            var hosts = _hosts.Where(h => FuzzyMatcher.Score(query, h.Pool ?? "default", h.Health.Version, h.Health.Executable) is not null)
                .Select(h => new HostRow(HostId.From(h),
                    $"{WorkspaceLists.Count(h.Health.Terminals, "terminal")}  ·  {h.Health.WorkingSetBytes / 1048576d:N1} MiB  ·  {h.Health.Version.Split('+')[0]}",
                    h.Health.Retiring ? "Retiring" : h.Health.Protocol == Hosting.LiveProtocol.Major ? "Online" : "Incompatible")).ToArray();
            if (!preserve || !hosts.SequenceEqual(HostRows.Items.Cast<HostRow>()))
                ReplaceRows(HostRows, hosts, null, h => h.Id == _hostId, _hostId is null, preserve, restore);
            Empty.Text = "No matching hosts. Press F5 to refresh.";
            Empty.Visibility = hosts.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateInspector();
            return;
        }

        var prefs = Main.CurrentSettings.Instances;
        var selected = IsWorkspace ? SelectedSpace() : null;
        IReadOnlyList<DirectoryHost> scope = Section switch
        {
            HubSection.Workspace => selected is { } chosen ? [chosen.Host with { Instances = [chosen.Workspace] }] : [],
            HubSection.Background => _hosts.Select(h => h with { Instances = h.Instances.Where(i => i.UiPid is null).ToArray() }).ToArray(),
            _ => _hosts,
        };
        var group = query.Length == 0 ? _group : FleetGrouping.None;
        var result = FleetListing.Search(scope, query, _directory.CurrentPool, Section == HubSection.Inbox,
            t => prefs.Badge(t.Address.Pool, t.Address.Instance).ListTitle(t.Address.Instance));
        var owners = scope.SelectMany(h => h.Instances.Select(i => (h.Pool, Item: i))).ToDictionary(s => (s.Pool, s.Item.Generation), s => s.Item);
        AllFilter.Content = $"All  {result.Tabs.Count}";
        WaitingFilter.Content = $"Waiting  {result.Waiting}";
        WorkingFilter.Content = $"Working  {result.Working}";
        DoneFilter.Content = $"Done  {result.Done}";
        ErrorFilter.Content = $"Errors  {result.Errors}";
        GroupLabel.Text = query.Length > 0 ? "Best match" : $"Group: {_group}  ▾";
        GroupButton.IsEnabled = query.Length == 0;
        var narrow = Browse.ActualWidth < 630;
        var now = DateTimeOffset.Now;
        var rows = result.Rows(_filter, group).Where(t => SavedFilter.IsChecked != true || t.Address.Pool == _directory.CurrentPool && _saved.Any(s => s.Matches(t))).Select(t =>
        {
            var workspace = owners[(t.Address.Pool, t.Address.Generation)];
            var badge = prefs.Badge(t.Address.Pool, workspace.Name);
            var connection = workspace.UiPid is null ? "Background" : workspace.Temporary ? "Temporary" : badge.Environment?.Trim() is { Length: > 0 } label ? label : $"UI {workspace.Version?.Split('+')[0]}";
            var section = group == FleetGrouping.Workspace ? $"{t.Address.Pool ?? "default"}/{badge.ListTitle(workspace.Name)}" : FleetListing.Section(t, group);
            return new TerminalRow(t, section, badge, connection, WorkspaceLists.Age(t, now), narrow, workspace.UiPid is null)
            {
                Local = workspace.UiPid == Environment.ProcessId ? Main.LocalSurface(t.Address) : null,
                PreviewSettings = Main.CurrentSettings.Dashboard,
            };
        }).ToArray();
        Empty.Text = IsWorkspace && selected is null ? "This workspace is no longer available." : query.Length > 0 ? "No matches. Try a shorter name, alias or project."
            : SavedFilter.IsChecked == true ? "No saved terminals are live here." : _filter != FleetFilter.All ? "No terminals in this state." : Section switch
            {
                HubSection.Background => "Nothing backstage. All windows are accounted for.",
                HubSection.Inbox => "You're caught up. Nothing needs attention.",
                _ => "No live terminals. Press F5 to refresh.",
            };
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!preserve || !_visible.SequenceEqual(rows))
        {
            _visible = rows;
            ReplaceRows(Rows, rows, group == FleetGrouping.None ? null : nameof(TerminalRow.Section),
                r => r.Tab.Address == _terminalId, _terminalId is null || !preserve && restore is null, preserve, restore);
        }
        UpdateInspector();
    }

    private void ReplaceRows<T>(ListBox list, T[] rows, string? group, Func<T, bool> match, bool first, bool preserve, Trail? restore) where T : class
    {
        _replacing = true;
        try { WorkspaceLists.Replace(list, rows, group, match, preserve, first, restore?.Offset); }
        finally { _replacing = false; }
    }

    private void RowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !_navigating && !_replacing) UpdateInspector();
    }
    private void UpdateInspector()
    {
        if (IsCollection || _replacing || _navigating) return;
        var scope = SelectedSpace();
        var selected = Current;
        var host = IsHosts && HostRows.SelectedItem is HostRow hostRow ? _hosts.FirstOrDefault(h => HostId.From(h) == hostRow.Id) : null;
        if (host is not null) _hostId = HostId.From(host);
        if (!IsHosts && selected is not null && scope is not null) _terminalId = selected.Tab.Address;
        var available = IsHosts ? host is not null : selected is not null && scope is not null;
        var details = IsWorkspace && scope is not null || host is not null;
        OpenAction.IsEnabled = FloatAction.IsEnabled = available && (IsHosts || scope?.Host.Health.Protocol == Hosting.LiveProtocol.Major);
        InfoButton.IsEnabled = available || details || !Tiled || _detail;
        DisconnectWorkspace.IsEnabled = EndWorkspace.IsEnabled = EndHidden.IsEnabled = ReconnectWorkspace.IsEnabled = available && scope?.Host.Health.Protocol == Hosting.LiveProtocol.Major;
        EndHidden.Visibility = !IsHosts && available && selected?.Disconnected == true && !Inspector.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        FitActions();
        OpenAction.Content = IsHosts ? "Details" : _floating ? "Float" : selected?.Disconnected == true ? "Reconnect" : "Open";
        FloatAction.Content = _floating ? "Open" : "Float";
        OpenAction.ToolTip = $"{OpenAction.Content} (Enter)";
        FloatAction.ToolTip = $"{FloatAction.Content} (Shift+Enter)";
        if (_showingKeys) ShowKeys();
        NoSelection.Text = IsHosts ? "Select a host to inspect it." : IsWorkspace ? "Workspace unavailable." : "Select a terminal to inspect it.";
        NoSelection.Visibility = available || details ? Visibility.Collapsed : Visibility.Visible;
        TerminalPage.Visibility = available && !details ? Visibility.Visible : Visibility.Collapsed;
        WorkspacePage.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        if (details)
        {
            if (host is not null) Overview.Inspect(host, null, null);
            else if (scope is { } entry) Overview.Inspect(entry.Host, entry.Workspace, selected);
        }
        var local = available && !details ? selected?.Local : null;
        PreviewButton.Visibility = local is not null ? Visibility.Visible : Visibility.Collapsed;
        Preview.Settings = Main.CurrentSettings.Dashboard;
        Preview.Tab = _showPreview && Inspector.IsVisible ? local : null;
        Preview.Visibility = Preview.Tab is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewButton.Content = Preview.Tab is null ? "Preview terminal" : "Hide preview";
        if (!available || details || selected is null || scope is not { } active) return;
        var tab = selected.Tab;
        Activity.Text = tab.Message ?? tab.Project ?? tab.Harness ?? "Shell";
        Details.Text = $"{tab.Directory ?? tab.Project}\n{tab.Harness ?? "Shell"}  ·  PID {tab.ProcessId?.ToString() ?? "—"}\n{selected.Address}  ·  {tab.Address.Id}".Trim();
        var instance = active.Workspace;
        WorkspaceKey.Text = selected.Badge.ListTitle(instance.Name);
        var state = instance.UiPid is null ? "Background" : instance.UiPid == Environment.ProcessId ? "Current" : "Open";
        WorkspaceSummary.Text = $"{active.Host.Pool ?? "default"}  ·  {state}  ·  {WorkspaceLists.Count(instance.Tabs.Count, "terminal")}";
        WorkspaceBar.ToolTip = $"{active.Host.Pool ?? "default"}/{instance.Name}\n{WorkspaceSummary.Text}";
        var jobs = instance.Tabs.Count(t => t.State == "Working");
        var needs = instance.Tabs.Count(t => t.Waiting || t.Attention);
        WorkspaceActivity.Text = (jobs, needs) switch
        {
            (0, 0) => "No pending requests",
            (_, 0) => $"{jobs} working",
            _ => (jobs == 0 ? "" : $"{jobs} working  ·  ") + $"{needs} need{(needs == 1 ? "s" : "")} attention",
        };
        DisconnectWorkspace.Visibility = instance.UiPid.HasValue ? Visibility.Visible : Visibility.Collapsed;
        ReconnectWorkspace.Visibility = instance.UiPid.HasValue ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FitActions()
    {
        var width = Browse.ActualWidth - (EndHidden.Visibility == Visibility.Visible ? 70 : 0);
        GroupIcon.Visibility = width < 392 ? Visibility.Visible : Visibility.Collapsed;
        GroupLabel.Visibility = width < 392 ? Visibility.Collapsed : Visibility.Visible;
        ViewLabel.Visibility = width >= 466 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Choose(bool alternate)
    {
        if (!OpenAction.IsEnabled) return;
        if (IsHosts) { ToggleDetails(true); Overview.Details.Focus(); return; }
        if (Current is not { } row) return;
        Exit(false);
        _directory.Present(row.Tab.Address, alternate != _floating);
    }
    private void OpenClick(object sender, RoutedEventArgs e) => Choose(false);
    private void FloatClick(object sender, RoutedEventArgs e) => Choose(true);
    private void ReconnectClick(object sender, RoutedEventArgs e) => Choose(_floating);
    private void ManageClick(object sender, RoutedEventArgs e)
    {
        if (SelectedSpace() is not { } entry) return;
        if (IsWorkspace) { ToggleDetails(true); Overview.SelectSection(0, true); }
        else Navigate(new(HubSection.Workspace, entry.Workspace.Generation, entry.Host.Pool));
    }
    private void DisconnectClick(object sender, RoutedEventArgs e) { if (DisconnectWorkspace.IsEnabled && SelectedSpace() is { } s) ChangeWorkspace(s.Host.Pool, s.Workspace, false); }
    private void EndClick(object sender, RoutedEventArgs e) { if (EndWorkspace.IsEnabled && SelectedSpace() is { } s) ChangeWorkspace(s.Host.Pool, s.Workspace, true); }
    private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded && !_navigating) Render(false); }
    private void FilterClick(object sender, RoutedEventArgs e)
    {
        _filter = sender == SavedFilter ? FleetFilter.All : Enum.Parse<FleetFilter>((string)((RadioButton)sender).Tag);
        Render(false);
    }
    private void RowsDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject node && ItemsControl.ContainerFromElement(Rows, node) is ListBoxItem) Choose(false);
    }
    private void HostDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject node && ItemsControl.ContainerFromElement(HostRows, node) is ListBoxItem) ToggleDetails(true);
    }
    private void InfoClick(object sender, RoutedEventArgs e) => ToggleDetails();
    private void FrameClick(object sender, RoutedEventArgs e) => Preview.ToggleFraming();
    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        if (Current?.Local is null || IsHosts || IsWorkspace) return;
        _showPreview = !_showPreview;
        if (_showPreview) ToggleDetails(true);
        UpdateInspector();
    }
    private void ToggleDetails(bool show = false)
    {
        if (!InfoButton.IsEnabled) return;
        var hadFocus = Inspector.IsKeyboardFocusWithin;
        if (Tiled) _detail = show || !_detail;
        else _inspect = show || !_inspect;
        Layout();
        UpdateInspector();
        if (Tiled || hadFocus && !_inspect) FocusPage();
    }
}
