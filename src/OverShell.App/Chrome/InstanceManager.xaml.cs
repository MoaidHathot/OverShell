using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Search;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

public partial class InstanceManager : Window
{
    private sealed record Entry(DirectoryHost Host, DirectoryInstance Instance, InstanceBadge Badge)
    {
        public string Key => $"{Host.Pool ?? "default"}/{Instance.Name}";
        public string Title => Badge.ListTitle(Instance.Name);
        public string Connection => Instance.UiPid == Environment.ProcessId ? "Current" : Instance.UiPid.HasValue ? "Connected" : "Background";
        public int Rank => Badge.Pinned ? 0 : Instance.Temporary ? 3 : Instance.UiPid.HasValue ? 1 : 2;
        public string Section => Rank switch { 0 => "Pinned", 1 => "Connected", 2 => "In the background", _ => "Temporary" };
        public string Subtitle => $"{Connection} · {(WorkspaceIdentity.Generated(Instance.Name) || Instance.Name == "main" ? Host.Pool ?? "default" : Key)}";
        public WorkspaceMark Mark => WorkspaceMark.For(Badge, Host.Pool, Instance.Name);
        public override string ToString() => $"{Title}, {Subtitle}";
    }

    private readonly MainWindow _main;
    private readonly IInstanceDirectory _directory;
    private readonly CancellationTokenSource _closed = new();
    private readonly SemaphoreSlim _writes = new(1, 1);
    private Entry[] _entries = [];
    private bool _busy, _narrow, _details;
    private string? _preferred;
    private string? _requestedGeneration;
    private Entry? Current => Items.SelectedItem as Entry;
    internal bool ReturnFocus { get; private set; } = true;

    internal void SelectWorkspace(string generation)
    {
        _requestedGeneration = generation;
        Search.Clear();
        if (IsLoaded) _ = Refresh();
    }

    internal InstanceManager(MainWindow main, IInstanceDirectory? directory = null)
    {
        _main = main;
        _directory = directory ?? main;
        InitializeComponent();
        AddSwatches();
        SizeChanged += (_, _) => Fit();
        Loaded += async (_, _) => { Fit(); Search.Focus(); await Refresh(); };
        Closed += (_, _) => _closed.Cancel();
    }

    private void Fit()
    {
        _narrow = ActualWidth < 754;
        var single = _narrow && _details && Current is not null;
        SidebarWidth.Width = !_narrow ? new GridLength(246) : single ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumnSpan(Sidebar, _narrow && !single ? 2 : 1);
        Sidebar.Visibility = single ? Visibility.Collapsed : Visibility.Visible;
        DetailsScroll.Visibility = !_narrow || single ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
        Browse.Visibility = _narrow && !single ? Visibility.Visible : Visibility.Collapsed;
        Keys.Text = single ? "Esc  Back" : _narrow ? "Enter  Details    Esc  Close" : "Ctrl+F  Find     Ctrl+1–4  Section     F5  Refresh     Esc  Close";
        Panel.Margin = new Thickness(_narrow ? 4 : 22, 4, 4, 4);
    }

    private async Task Refresh()
    {
        if (_busy || _closed.IsCancellationRequested) return;
        _busy = true;
        try
        {
            var hosts = await _directory.InspectAsync(true, _closed.Token);
            if (_closed.IsCancellationRequested) return;
            var prefs = _main.CurrentSettings.Instances;
            _preferred = prefs.DefaultInstance;
            _entries = hosts.SelectMany(h => h.Instances.Select(i => new Entry(h, i, prefs.Badge(h.Pool, i.Name)))).ToArray();
            Filter(true);
            Status.Text = $"{hosts.Count} host{(hosts.Count == 1 ? "" : "s")} · {_entries.Length} workspace{(_entries.Length == 1 ? "" : "s")}";
            if (_requestedGeneration is { } requested)
            {
                _requestedGeneration = null;
                var target = _entries.FirstOrDefault(r => r.Instance.Generation == requested);
                Items.SelectedItem = target;
                if (target is null)
                {
                    Panel.Visibility = Visibility.Collapsed;
                    _details = false;
                    Status.Text = "That workspace is no longer available. Select another workspace.";
                }
                else
                {
                    _details = true;
                    Items.ScrollIntoView(target);
                    OverviewTab.IsChecked = true;
                }
                Fit();
                if (_narrow && target is not null) ConnectButton.Focus();
            }
        }
        catch (OperationCanceledException) { }
        finally { _busy = false; }
    }

    private void Filter(bool preserve)
    {
        var id = Current?.Instance.Generation;
        var query = Search.Text.Trim();
        var rows = _entries.Select(r => (Row: r, Score: FuzzyMatcher.Score(query, r.Title, r.Key, r.Badge.Environment, r.Connection)))
            .Where(r => r.Score.HasValue).OrderBy(r => r.Row.Rank).ThenByDescending(r => r.Score).ThenBy(r => r.Row.Key).Select(r => r.Row).ToArray();
        WorkspaceLists.Replace(Items, rows, nameof(Entry.Section), r => preserve && r.Instance.Generation == id, preserve);
        Browse.IsEnabled = rows.Length > 0;
        Panel.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = query.Length > 0 ? "No matching workspace" : "No active hosts. Press F5 to retry.";
        if (rows.Length == 0) _details = false;
        Fit();
    }

    private void Selected(object sender, SelectionChangedEventArgs args)
    {
        if (Current is not { } row) return;
        Panel.Visibility = Visibility.Visible;
        var instance = row.Instance;
        var host = row.Host.Health;
        var tabs = instance.Tabs;
        var compatible = host.Protocol == Hosting.LiveProtocol.Major;
        Heading.Text = row.Title;
        Heading.ToolTip = row.Title;
        Address.Text = string.Join("  ·  ", new[] { row.Key, row.Badge.Environment, instance.Temporary ? "Temporary" : instance.Isolated ? "Isolated" : "Shared" }.Where(s => !string.IsNullOrWhiteSpace(s)));
        Address.ToolTip = Address.Text;
        ActiveMark.Content = row.Mark;
        Connection.Text = row.Connection;
        Connection.SetResourceReference(TextBlock.ForegroundProperty, instance.UiPid.HasValue ? "State.Success" : "State.Warning");
        var agents = tabs.Count(t => t.Harness is not null);
        var attention = tabs.Count(t => t.Waiting || t.Attention);
        TerminalCount.Text = tabs.Count.ToString();
        AgentCount.Text = agents.ToString();
        AttentionCount.Text = attention.ToString();
        AttentionCount.SetResourceReference(TextBlock.ForegroundProperty, attention > 0 ? "State.Warning" : "Text.Primary");
        UiSummary.Text = instance.UiPid is { } pid ? $"UI {instance.Version?.Split('+')[0]}   ·   PID {pid}" : "No UI attached. Reconnect to the live terminals.";
        HostSummary.Text = $"{host.Version.Split('+')[0]}   ·   up {WorkspaceLists.Elapsed(DateTimeOffset.Now - host.Started)}   ·   {(compatible ? host.Retiring ? "Retiring" : "Compatible" : "Incompatible")}";
        Memory.Text = $"{host.WorkingSetBytes / 1048576d:N1} MiB resident   ·   {host.Terminals} terminal{(host.Terminals == 1 ? "" : "s")}   ·   {host.Windows} window{(host.Windows == 1 ? "" : "s")}";
        TraySummary.Text = host.TrayStatus switch
        {
            "registered" => "Windows tray: on · right-click the icon for workspace actions",
            "disabled" => "Windows tray: off · use Setting: Session host tray icon to enable it",
            "unavailable" => "Windows tray: not registered · waiting for Explorer",
            "private" => "Windows tray: suppressed on the test desktop",
            _ => "Windows tray: status not reported by this host",
        };
        HistoryBar.Visibility = host.HistoryLimitBytes is > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryBar.Value = host.HistoryLimitBytes is > 0 ? Math.Min(1d, (double)host.JournalBytes / host.HistoryLimitBytes.Value) : 0;
        History.Text = $"History   {host.JournalBytes / 1048576d:N1} MiB" + (host.HistoryLimitBytes is > 0 ? $" of {host.HistoryLimitBytes / 1048576d:N1} MiB" : "") + $"    ·    {host.DiskBytes / 1048576d:N1} MiB on disk";
        Checkpoint.Text = host.CheckpointError is null ? "" : $"Checkpoint error: {host.CheckpointError}";
        Checkpoint.Visibility = host.CheckpointError is null ? Visibility.Collapsed : Visibility.Visible;
        Details.Text = $"Host {host.Version}\nPID {host.ProcessId} · protocol {host.Protocol} · queued {host.PendingBytes:N0} B\n{host.Executable}\n" +
            (instance.UiPid.HasValue ? $"UI {instance.Version} · PID {instance.UiPid}\n{instance.Executable}" : "No UI attached") + $"\n{Hosting.UiUpdates.Capabilities(host)}";
        ConnectButton.Content = instance.UiPid == Environment.ProcessId ? "Return to window" : instance.UiPid.HasValue ? "Switch to window" : "Reconnect";
        ConnectButton.IsEnabled = compatible && tabs.Count > 0;
        DisconnectButton.IsEnabled = compatible && instance.UiPid.HasValue;
        UpgradeButton.IsEnabled = compatible && instance.UiPid.HasValue;
        RollbackButton.IsEnabled = compatible && instance.UiPid.HasValue && instance.PreviousExecutable is not null;
        EndButton.IsEnabled = Retirement.IsEnabled = compatible;
        Retirement.Content = host.Retiring ? "Cancel retirement" : "Retire host when idle";
        NameInput.Text = instance.Name;
        NameInput.IsEnabled = RenameButton.IsEnabled = compatible && !instance.Temporary && instance.Name != "main";
        DefaultButton.IsEnabled = !instance.Temporary && !_main.IsolatedSettings;
        DefaultButton.Content = IsDefault(row) ? "Clear default" : "Make default";
        PreferenceScope.Text = _main.IsolatedSettings ? "Saved to this isolated configuration. Set the launch default from a shared window." : "These preferences apply to windows sharing this configuration.";
        Pinned.IsChecked = row.Badge.Pinned;
        DisplayInput.Tag = instance.Name;
        DisplayInput.Text = row.Badge.DisplayName ?? "";
        ScopeInput.Text = row.Badge.Environment ?? "";
        IconInput.Text = row.Badge.Icon ?? "";
        ColorInput.Text = row.Badge.Color ?? "";
        Preview();
        Terminals.ItemsSource = tabs.Select(t => new TerminalRow(t, "", row.Badge, row.Connection, WorkspaceLists.Age(t, DateTimeOffset.Now), false, instance.UiPid is null)).ToArray();
        if (tabs.Count > 0) Terminals.SelectedIndex = 0;
        DetailsScroll.ScrollToTop();
    }

    private bool IsDefault(Entry row) => string.Equals(_preferred, row.Key, StringComparison.OrdinalIgnoreCase) ||
        row.Host.Pool is null && string.Equals(_preferred, row.Instance.Name, StringComparison.OrdinalIgnoreCase);

    private void Section_Changed(object sender, RoutedEventArgs e)
    {
        if (AdvancedSection is null) return;
        OverviewSection.Visibility = sender == OverviewTab ? Visibility.Visible : Visibility.Collapsed;
        TerminalSection.Visibility = sender == TerminalTab ? Visibility.Visible : Visibility.Collapsed;
        AppearanceSection.Visibility = sender == AppearanceTab ? Visibility.Visible : Visibility.Collapsed;
        AdvancedSection.Visibility = sender == AdvancedTab ? Visibility.Visible : Visibility.Collapsed;
        DetailsScroll.ScrollToTop();
    }

    private void AddSwatches()
    {
        for (var i = -1; i < Core.Appearance.PaletteRoles.TabAccentCount; i++)
        {
            var sample = new Border { CornerRadius = new CornerRadius(8), Width = 16, Height = 16 };
            sample.SetResourceReference(Border.BackgroundProperty, i < 0 ? "Accent.Base" : Core.Appearance.PaletteRoles.TabAccentKey(i));
            var name = i < 0 ? "Automatic workspace color" : $"Palette color {i + 1}";
            var auto = i < 0;
            var button = new Button { Content = auto ? "Auto" : sample, ToolTip = name, Padding = new Thickness(6), Margin = new Thickness(0, 0, 6, 8) };
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                if (auto) ColorInput.Clear();
                else if (sample.Background is SolidColorBrush { Color: var c }) ColorInput.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            };
            Swatches.Children.Add(button);
        }
    }

    private InstanceBadge EditedBadge() => new(Pinned.IsChecked == true, IconInput.Text.Trim(), ColorInput.Text.Trim())
        { DisplayName = DisplayInput.Text.Trim(), Environment = ScopeInput.Text.Trim() };

    private void Preview_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) Preview(); }
    private void Preview()
    {
        if (Current is not { } row) return;
        var edit = EditedBadge();
        PreviewMark.Content = WorkspaceMark.For(edit, row.Host.Pool, row.Instance.Name);
        PreviewName.Text = edit.Title(row.Instance.Name) + (edit.Environment == "" ? "" : $"   ·   {edit.Environment}");
    }

    private async Task Change(Entry row, InstanceOperation operation, string? name = null)
    {
        try
        {
            var request = operation is InstanceOperation.Terminate or InstanceOperation.Disconnect
                ? InstanceRequest.ForWorkspace(row.Host.Pool, row.Instance, operation)
                : new InstanceRequest(row.Host.Pool, row.Instance.Generation, operation, name);
            var error = await _directory.ManageAsync(request, _closed.Token);
            await Refresh();
            Status.Text = error ?? $"{row.Key}: {operation} requested";
        }
        catch (OperationCanceledException) { }
    }

    private async Task Preference(Entry row, InstanceBadge? badge)
    {
        await _writes.WaitAsync();
        try
        {
            Status.Text = "Saving…";
            var preferred = IsDefault(row) ? null : row.Key;
            var error = badge is null
                ? await SettingsFiles.SetAsync(["instances", "defaultInstance"], Jsonc.Serialize(preferred), "OverShell")
                : await SettingsFiles.SetProfileAppearanceAsync(row.Key, badge);
            if (!IsVisible) return;
            if (error is not null) { Status.Text = error; return; }
            if (badge is null)
            {
                _preferred = preferred;
                if (Current is { } current) DefaultButton.Content = IsDefault(current) ? "Clear default" : "Make default";
            }
            else
            {
                _entries = _entries.Select(r => r.Key == row.Key ? r with { Badge = badge } : r).ToArray();
                Filter(true);
            }
            Status.Text = $"Saved preferences for {row.Key}";
        }
        finally { _writes.Release(); }
    }

    private async void SaveBadge(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row) return;
        var badge = EditedBadge();
        if (badge.Color is { Length: > 0 } color && (color.Length != 7 || !Core.Appearance.PaletteColor.TryParse(color, out _)))
        {
            Status.Text = "Use a hex color, for example #76B5FA";
            ColorInput.Focus();
            return;
        }
        await Preference(row, badge);
    }
    private async void SetDefault(object sender, RoutedEventArgs e) { if (Current is { } row) await Preference(row, null); }
    private async void Rename(object sender, RoutedEventArgs e) { if (Current is { } row) await Change(row, InstanceOperation.Rename, NameInput.Text.Trim()); }
    private async void Disconnect(object sender, RoutedEventArgs e) { if (Current is { } row) await Change(row, InstanceOperation.Disconnect); }
    private async void Retire(object sender, RoutedEventArgs e)
    {
        if (Current is { } row) await Change(row, row.Host.Health.Retiring ? InstanceOperation.CancelRetirement : InstanceOperation.Retire);
    }

    private async void Terminate(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row) return;
        var choice = SessionPrompt.ConfirmEnd(this, row.Host.Pool, row.Instance);
        if (choice != SessionChoice.Cancel) await Change(row, choice == SessionChoice.Proceed ? InstanceOperation.Terminate : InstanceOperation.Disconnect);
    }

    private void Upgrade(object sender, RoutedEventArgs e)
    {
        if (Current is { } row && _main.ConfirmUpgrade(this, row.Host, [row.Instance], App.DisplayVersion))
        {
            ReturnFocus = false;
            Close();
            _main.ConnectTo(row.Host, row.Instance, true);
        }
    }
    private void Rollback(object sender, RoutedEventArgs e)
    {
        if (Current is { Instance.PreviousExecutable: { } path } row &&
            new SessionPrompt(this, $"Roll back {row.Title}?", "Reconnect the running terminals to the previous UI.", path, "Roll back UI").Ask() == SessionChoice.Proceed)
            _main.ReplaceUI(row.Host, row.Instance, true);
    }
    private void Versions(object sender, RoutedEventArgs e) { ReturnFocus = false; Close(); _main.CheckUpdates(); }
    private void Connect(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row || !ConnectButton.IsEnabled) return;
        ReturnFocus = row.Instance.UiPid == Environment.ProcessId;
        Close();
        if (!ReturnFocus) _main.ConnectTo(row.Host, row.Instance, false);
    }
    private void Present(bool floating)
    {
        if (Terminals.SelectedItem is not TerminalRow row) return;
        ReturnFocus = false;
        Close();
        _directory.Present(row.Tab.Address, floating);
    }
    private void Terminal_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Terminals, d) is ListBoxItem) Present(false);
    }
    private void Instance_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Items, d) is ListBoxItem) Browse_Click(this, e);
    }
    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) return;
        if (!_narrow) { Connect(sender, e); return; }
        _details = true;
        Fit();
        ConnectButton.Focus();
    }
    private void Back_Click(object sender, RoutedEventArgs e) { _details = false; Fit(); Search.Focus(); Search.SelectAll(); }
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) Filter(false); }
    private async void RefreshClick(object sender, RoutedEventArgs e) => await Refresh();
    private void KeyPressed(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when _narrow && _details: Back_Click(this, e); break;
            case Key.Escape: Close(); break;
            case Key.F5: RefreshClick(this, e); break;
            case Key.F when Keyboard.Modifiers == ModifierKeys.Control: Back_Click(this, e); break;
            case >= Key.D1 and <= Key.D4 when Keyboard.Modifiers == ModifierKeys.Control && Current is not null:
                _details = true;
                Fit();
                var tabs = new[] { OverviewTab, TerminalTab, AppearanceTab, AdvancedTab };
                var tab = tabs[e.Key - Key.D1];
                tab.IsChecked = true;
                tab.Focus();
                break;
            case Key.Return when Terminals.IsKeyboardFocusWithin: Present(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); break;
            case Key.Return when Search.IsKeyboardFocusWithin || Items.IsKeyboardFocusWithin: Browse_Click(this, e); break;
            case Key.Up or Key.Down when Search.IsKeyboardFocusWithin: WorkspaceLists.Step(Items, e.Key == Key.Down ? 1 : -1); break;
            case Key.Return when NameInput.IsKeyboardFocusWithin && RenameButton.IsEnabled: Rename(sender, e); break;
            case Key.S when Keyboard.Modifiers == ModifierKeys.Control && AppearanceSection.IsVisible: SaveBadge(this, e); break;
            default: return;
        }
        e.Handled = true;
    }
}
