using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>Workspace and host detail in the Hub. Inventory refreshes update
/// live counters but never replace drafts while an address or badge is edited.</summary>
public partial class WorkspaceInspector : UserControl
{
    private readonly WorkspaceHub _hub;
    private MainWindow Main => _hub.Main;
    private DirectoryHost? _host;
    private DirectoryInstance? _workspace;
    private InstanceBadge? _badge;
    private InstanceBadge? _unedited;
    private bool _writing;
    internal int Section => TerminalTab.IsChecked == true ? 1 : AppearanceTab.IsChecked == true ? 2 : AdvancedTab.IsChecked == true ? 3 : 0;

    internal WorkspaceInspector(WorkspaceHub hub)
    {
        _hub = hub;
        InitializeComponent();
        AddSwatches();
    }

    internal void Inspect(DirectoryHost host, DirectoryInstance? workspace, TerminalRow? terminal)
    {
        var health = host.Health;
        var changed = workspace?.Generation != _workspace?.Generation || _host?.Pool != host.Pool || _host?.Health.ProcessId != health.ProcessId;
        var hostOnly = workspace is null;
        var compatible = health.Protocol == Hosting.LiveProtocol.Major;
        _host = host;
        _workspace = workspace;
        var pool = host.Pool ?? "default";
        if (changed) { OverviewTab.IsChecked = true; DetailsScroll.ScrollToTop(); }
        WorkspaceActions.Visibility = ActiveMark.Visibility = hostOnly ? Visibility.Collapsed : Visibility.Visible;
        UpdateActions.Visibility = WorkspaceActions.Visibility;
        Technical.Visibility = hostOnly || AdvancedTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        var tabs = workspace?.Tabs ?? host.Instances.SelectMany(i => i.Tabs).ToArray();
        TerminalCount.Text = tabs.Count.ToString();
        SecondLabel.Text = hostOnly ? "Windows" : "Agents";
        AgentCount.Text = (hostOnly ? health.Windows : tabs.Count(t => t.Harness is not null)).ToString();
        var attention = tabs.Count(t => t.Waiting || t.Attention);
        AttentionCount.Text = attention.ToString();
        AttentionCount.SetResourceReference(TextBlock.ForegroundProperty, attention > 0 ? "State.Warning" : "Text.Primary");
        HostSummary.Text = $"{health.Version.Split('+')[0]}  ·  up {WorkspaceLists.Elapsed(DateTimeOffset.Now - health.Started)}  ·  {(compatible ? health.Retiring ? "Retiring" : "Compatible" : "Incompatible")}";
        Memory.Text = $"{health.WorkingSetBytes / 1048576d:N1} MiB resident  ·  {WorkspaceLists.Count(health.Terminals, "terminal")}  ·  {WorkspaceLists.Count(health.Windows, "window")}";
        TraySummary.Text = health.TrayStatus switch
        {
            "registered" => "Tray icon on · right-click for workspace actions",
            "disabled" => "Tray icon off · change Session host tray icon in Settings",
            "unavailable" => "Waiting for Explorer to register the tray icon",
            "private" => "Tray icon suppressed on the test desktop",
            _ => "Tray status unavailable",
        };
        HistoryBar.Visibility = health.HistoryLimitBytes is > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryBar.Value = health.HistoryLimitBytes is > 0 ? Math.Min(1d, (double)health.JournalBytes / health.HistoryLimitBytes.Value) : 0;
        History.Text = $"History  {health.JournalBytes / 1048576d:N1} MiB" + (health.HistoryLimitBytes is > 0 ? $" of {health.HistoryLimitBytes / 1048576d:N1} MiB" : "") + $"  ·  {health.DiskBytes / 1048576d:N1} MiB on disk";
        Checkpoint.Text = health.CheckpointError is null ? "" : $"Checkpoint error: {health.CheckpointError}";
        Checkpoint.Visibility = health.CheckpointError is null ? Visibility.Collapsed : Visibility.Visible;
        Retirement.Content = health.Retiring ? "Cancel retirement" : "Retire host when idle";
        Retirement.IsEnabled = compatible && host.Instances.Count > 0;
        Details.Text = $"Host {health.Version}\nPID {health.ProcessId} · protocol {health.Protocol} · queued {health.PendingBytes:N0} B\n{health.Executable}\n" +
            (workspace?.UiPid is not null ? $"UI {workspace.Version} · PID {workspace.UiPid}\n{workspace.Executable}\n" : "") + Hosting.UiUpdates.Capabilities(health);

        if (workspace is null)
        {
            Heading.Text = pool;
            Heading.ToolTip = pool;
            Connection.Text = health.Retiring ? "Retiring" : "Session host";
            Connection.SetResourceReference(TextBlock.ForegroundProperty, health.Retiring ? "State.Warning" : "Text.Support");
            Address.Text = $"Process {health.ProcessId}  ·  Protocol {health.Protocol}";
            Address.ToolTip = Address.Text;
            UiSummary.Text = "Workspaces   /   " + string.Join(", ", host.Instances.Select(i => Main.CurrentSettings.Instances.Badge(host.Pool, i.Name).ListTitle(i.Name)));
            return;
        }

        var prefs = Main.CurrentSettings.Instances;
        var badge = prefs.Badge(host.Pool, workspace.Name);
        var key = $"{pool}/{workspace.Name}";
        var attached = workspace.UiPid.HasValue;
        var here = workspace.UiPid == Environment.ProcessId;
        Heading.Text = badge.ListTitle(workspace.Name);
        Heading.ToolTip = Heading.Text;
        Address.Text = string.Join("  ·  ", new[] { WorkspaceIdentity.Generated(workspace.Name) ? pool : key, badge.Environment,
            workspace.Parked ? "Parked" : workspace.Temporary ? "Temporary" : workspace.Isolated ? "Isolated" : "Shared" }.Where(s => !string.IsNullOrWhiteSpace(s)));
        Address.ToolTip = key;
        ActiveMark.Content = WorkspaceMark.For(badge, host.Pool, workspace.Name);
        Connection.Text = here ? "Current" : attached ? "Open" : "Background";
        Connection.SetResourceReference(TextBlock.ForegroundProperty, attached ? "State.Success" : "State.Warning");
        UiSummary.Text = attached ? $"UI {workspace.Version?.Split('+')[0]}  ·  PID {workspace.UiPid}" : "No window attached. Reconnect to pick up where you left off.";
        ConnectButton.Content = here ? "Return" : attached ? "Switch" : "Reconnect";
        ConnectButton.IsEnabled = compatible && tabs.Count > 0;
        DisconnectButton.IsEnabled = UpgradeButton.IsEnabled = compatible && attached;
        DisconnectButton.Visibility = UpgradeButton.Visibility = attached ? Visibility.Visible : Visibility.Collapsed;
        RollbackButton.Visibility = attached && workspace.PreviousExecutable is not null ? Visibility.Visible : Visibility.Collapsed;
        RollbackButton.IsEnabled = compatible;
        EndButton.IsEnabled = compatible;
        NameInput.IsEnabled = RenameButton.IsEnabled = compatible && !workspace.Temporary && !workspace.Parked && workspace.Name != "main";
        DefaultButton.IsEnabled = !workspace.Temporary && !workspace.Parked && !Main.IsolatedSettings;
        DefaultButton.Content = Preferred(prefs.DefaultInstance, host.Pool, workspace.Name) ? "Clear default" : "Make default";
        PreferenceScope.Text = Main.IsolatedSettings ? "Saved to this isolated configuration. Set the launch default from a shared window." : "Applies to windows sharing this configuration.";
        TerminalDetails.Text = terminal?.Summary ?? "Select a terminal to inspect its details.";
        if (changed || NameInput.Tag as string != workspace.Name)
        {
            NameInput.Tag = workspace.Name;
            NameInput.Text = workspace.Name;
        }
        // A settings reload (even just an onWindowClose change) can arrive in
        // the middle of an edit. Never move the caret or discard a live draft.
        if (!changed && (_badge == badge || EditedBadge() != _unedited)) return;
        _badge = badge;
        Pinned.IsChecked = badge.Pinned;
        DisplayInput.Tag = new InstanceBadge().ListTitle(workspace.Name);
        DisplayInput.Text = badge.DisplayName ?? "";
        ScopeInput.Text = badge.Environment ?? "";
        IconInput.Text = badge.Icon ?? "";
        ColorInput.Text = badge.Color ?? "";
        _unedited = EditedBadge();
        Preview();
    }

    private static bool Preferred(string? preferred, string? pool, string name) =>
        string.Equals(preferred, $"{pool ?? "default"}/{name}", StringComparison.OrdinalIgnoreCase) ||
        pool is null && string.Equals(preferred, name, StringComparison.OrdinalIgnoreCase);

    internal void SelectSection(int section, bool focus = false)
    {
        var tab = new[] { OverviewTab, TerminalTab, AppearanceTab, AdvancedTab }[section];
        tab.IsChecked = true;
        if (focus) tab.Focus();
    }
    private void SectionChanged(object sender, RoutedEventArgs e)
    {
        if (Technical is null) return;
        OverviewSection.Visibility = sender == OverviewTab ? Visibility.Visible : Visibility.Collapsed;
        TerminalSection.Visibility = sender == TerminalTab ? Visibility.Visible : Visibility.Collapsed;
        AppearanceSection.Visibility = sender == AppearanceTab ? Visibility.Visible : Visibility.Collapsed;
        Technical.Visibility = AdvancedSection.Visibility = sender == AdvancedTab ? Visibility.Visible : Visibility.Collapsed;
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
    private void PreviewChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Preview(); }
    private void Preview()
    {
        if (_workspace is not { } item) return;
        var edit = EditedBadge();
        PreviewMark.Content = WorkspaceMark.For(edit, _host?.Pool, item.Name);
        PreviewName.Text = edit.Title(item.Name) + (edit.Environment == "" ? "" : $"   ·   {edit.Environment}");
    }

    private async void SaveBadge(object sender, RoutedEventArgs e) => await Preference(EditedBadge());
    private async void SetDefault(object sender, RoutedEventArgs e) => await Preference(null);
    private async Task Preference(InstanceBadge? badge)
    {
        if (_writing || _workspace is not { } item || _host is not { } host) return;
        if (badge?.Color is { Length: > 0 } color && (color.Length != 7 || !Core.Appearance.PaletteColor.TryParse(color, out _)))
        {
            _hub.Report("Use a hex color, for example #76B5FA", true);
            ColorInput.Focus();
            return;
        }
        var key = $"{host.Pool ?? "default"}/{item.Name}";
        _writing = true;
        try
        {
            var value = Preferred(Main.CurrentSettings.Instances.DefaultInstance, host.Pool, item.Name) ? null : key;
            var error = badge is null ? await SettingsFiles.SetAsync(["instances", "defaultInstance"], Jsonc.Serialize(value), "OverShell")
                : await SettingsFiles.SetProfileAppearanceAsync(key, badge);
            if (!_hub.IsVisible) return;
            if (error is not null) { _hub.Report(error, true); return; }
            if (badge is not null && _workspace?.Generation == item.Generation) _unedited = badge;
            Main.ReloadConfiguration(false, settings: true);
            _hub.Report($"Preferences saved  ·  {key}");
            _hub.Refresh();
        }
        finally { _writing = false; }
    }

    private void Rename(object sender, RoutedEventArgs e)
    {
        if (RenameButton.IsEnabled && _workspace is { } item) _hub.Change(new(_host?.Pool, item.Generation, InstanceOperation.Rename, NameInput.Text.Trim()));
    }
    private void Retire(object sender, RoutedEventArgs e)
    {
        if (_host is not { } host || (_workspace ?? host.Instances.FirstOrDefault()) is not { } item) return;
        _hub.Change(new(host.Pool, item.Generation, host.Health.Retiring ? InstanceOperation.CancelRetirement : InstanceOperation.Retire));
    }
    private void Disconnect(object sender, RoutedEventArgs e) { if (_workspace is { } item) _hub.ChangeWorkspace(_host?.Pool, item, false); }
    private void Terminate(object sender, RoutedEventArgs e) { if (_workspace is { } item) _hub.ChangeWorkspace(_host?.Pool, item, true); }
    private void Upgrade(object sender, RoutedEventArgs e)
    {
        if (_host is { } host && _workspace is { } item && Main.ConfirmUpgrade(_hub, host, [item], App.DisplayVersion))
        {
            _hub.Exit(false);
            Main.ConnectTo(host, item, true);
        }
    }
    private void Rollback(object sender, RoutedEventArgs e)
    {
        if (_host is { } host && _workspace is { PreviousExecutable: { } path } item &&
            new SessionPrompt(_hub, $"Roll back {Heading.Text}?", "Keep the live terminals and use the previous UI.", path, "Roll back UI").Ask() == SessionChoice.Proceed)
            Main.ReplaceUI(host, item, true);
    }
    private void Versions(object sender, RoutedEventArgs e) { _hub.Exit(false); Main.CheckUpdates(); }
    private void Connect(object sender, RoutedEventArgs e)
    {
        if (_host is not { } host || _workspace is not { } item || !ConnectButton.IsEnabled) return;
        var here = item.UiPid == Environment.ProcessId;
        _hub.Exit(here);
        if (!here) Main.ConnectTo(host, item, false);
    }
    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !NameInput.IsKeyboardFocusWithin) return;
        e.Handled = true;
        Rename(sender, e);
    }
}
