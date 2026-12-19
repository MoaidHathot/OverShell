using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

public partial class InstanceManager : Window
{
    private sealed record Entry(DirectoryHost Host, DirectoryInstance Instance, InstanceBadge Badge, Brush Accent)
    {
        public string Key => $"{Host.Pool ?? "default"}/{Instance.Name}";
        public string Title => $"{(Badge.Pinned ? "★ " : "")}{Badge.Icon} {Instance.Name}".Trim();
        public string Subtitle => $"{Host.Pool ?? "default"} · {Instance.Tabs.Count} tabs · {(Instance.UiPid.HasValue ? "attached" : "disconnected")}";
    }

    private readonly MainWindow _main;
    private readonly CancellationTokenSource _closed = new();
    private readonly SemaphoreSlim _writes = new(1, 1);
    private bool _busy;
    private Entry Current => (Entry)Items.SelectedItem;

    internal InstanceManager(MainWindow main)
    {
        _main = main;
        InitializeComponent();
        Loaded += async (_, _) => await Refresh();
        Closed += (_, _) => _closed.Cancel();
    }

    private Brush Accent(string? color) => color is { Length: 7 } && color[0] == '#' && color[1..].All(char.IsAsciiHexDigit)
        ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) : (Brush)FindResource("Accent.Base");

    private async Task Refresh()
    {
        if (_busy || _closed.IsCancellationRequested) return;
        _busy = true;
        try
        {
            var id = (Items.SelectedItem as Entry)?.Instance.Generation;
            var hosts = await _main.InspectAsync(true, _closed.Token);
            var prefs = _main.CurrentSettings.Instances;
            var entries = hosts.SelectMany(h => h.Instances.Select(i =>
            {
                var badge = prefs.Badge(h.Pool, i.Name);
                return new Entry(h, i, badge, Accent(badge.Color));
            })).OrderByDescending(i => i.Badge.Pinned).ThenBy(i => i.Key).ToArray();
            Items.ItemsSource = entries;
            Items.SelectedItem = entries.FirstOrDefault(i => i.Instance.Generation == id) ?? entries.FirstOrDefault();
            Panel.IsEnabled = entries.Length > 0;
            Status.Text = $"{hosts.Count} hosts · {entries.Length} instances · {DateTime.Now:T} · F5 refreshes";
        }
        catch (OperationCanceledException) { }
        finally { _busy = false; }
    }

    private void Selected(object sender, SelectionChangedEventArgs args)
    {
        if (Items.SelectedItem is not Entry row) return;
        var instance = row.Instance;
        var host = row.Host.Health;
        var up = DateTimeOffset.Now - host.Started;
        Heading.Text = row.Key;
        Details.Text = $"Host {host.Version} · PID {host.ProcessId} · protocol {host.Protocol} · {(host.Protocol == Hosting.LiveProtocol.Major ? "compatible" : "incompatible")}\n" +
            $"{host.Executable}\nUp {up.TotalHours:F1} h · {host.Windows} windows · {host.Terminals} terminals\n" +
            $"RAM {host.WorkingSetBytes >> 20} MiB · journal {host.JournalBytes >> 10} KiB · disk {host.DiskBytes >> 10} KiB · queued {host.PendingBytes} B\n" +
            (instance.UiPid.HasValue ? $"UI {instance.Version} · PID {instance.UiPid}\n{instance.Executable}" : "No UI attached") +
            (host.CheckpointError is null ? "" : $"\nCheckpoint error: {host.CheckpointError}");
        NameInput.Text = instance.Name;
        NameInput.IsEnabled = RenameButton.IsEnabled = !instance.Temporary && instance.Name != "main";
        Retirement.Content = host.Retiring ? "Cancel retirement" : "Retire host when idle";
        RollbackButton.IsEnabled = instance.UiPid is not null && instance.PreviousExecutable is not null;
        DefaultButton.IsEnabled = !instance.Temporary;
        DefaultButton.Content = _main.CurrentSettings.Instances.DefaultInstance == row.Key ? "Clear default" : "Make default";
        Pinned.IsChecked = row.Badge.Pinned;
        IconInput.Text = row.Badge.Icon ?? "";
        ColorInput.Text = row.Badge.Color ?? "";
        Terminals.Text = string.Join('\n', instance.Tabs.Select(t => $"{t.Hint,-4} {t.Address.Id} · PID {t.ProcessId} · {t.State} · {t.Label}"));
    }

    private async Task Change(InstanceOperation operation, string? name = null)
    {
        if (Items.SelectedItem is not Entry row) return;
        try
        {
            var error = await _main.ManageAsync(new(row.Host.Pool, row.Instance.Generation, operation, name), _closed.Token);
            await Refresh();
            Status.Text = error ?? $"{row.Key}: {operation} requested";
        }
        catch (OperationCanceledException) { }
    }

    private async void Preference(string[] path, object? value)
    {
        // Keep rapid changes from this window in click order, without blocking input.
        await _writes.WaitAsync();
        try
        {
            Status.Text = "Saving…";
            var error = await SettingsFiles.SetAsync(path, Jsonc.Serialize(value), "OverShell");
            if (IsVisible) Status.Text = error ?? "Saved. Refresh to see the updated list.";
        }
        finally { _writes.Release(); }
    }
    private void SaveBadge(object sender, RoutedEventArgs e)
    {
        var color = ColorInput.Text.Trim();
        if (color != "" && (color.Length != 7 || color[0] != '#' || !color[1..].All(char.IsAsciiHexDigit))) { Status.Text = "Use a hex color, for example #76B5FA"; return; }
        Preference(["instances", "profiles", Current.Key], new InstanceBadge(Pinned.IsChecked == true, IconInput.Text.Trim(), color));
    }
    private void SetDefault(object sender, RoutedEventArgs e) => Preference(["instances", "defaultInstance"], _main.CurrentSettings.Instances.DefaultInstance == Current.Key ? null : Current.Key);
    private async void Rename(object sender, RoutedEventArgs e) => await Change(InstanceOperation.Rename, NameInput.Text.Trim());
    private async void Disconnect(object sender, RoutedEventArgs e) => await Change(InstanceOperation.Disconnect);
    private async void Retire(object sender, RoutedEventArgs e) => await Change(Current.Host.Health.Retiring ? InstanceOperation.CancelRetirement : InstanceOperation.Retire);
    private async void Terminate(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, $"End all {Current.Instance.Tabs.Count} terminals in {Current.Key}?", "Terminate instance", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await Change(InstanceOperation.Terminate);
    }
    private void Upgrade(object sender, RoutedEventArgs e) => _main.ConnectTo(Current.Host, Current.Instance, true);
    private void Rollback(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, $"Switch {Current.Key} to {Current.Instance.PreviousExecutable}?", "Roll back UI", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            _main.ReplaceUI(Current.Host, Current.Instance, true);
    }
    private void Versions(object sender, RoutedEventArgs e) { Close(); _main.CheckUpdates(); }
    private void Connect(object sender, RoutedEventArgs e) => _main.ConnectTo(Current.Host, Current.Instance, false);
    private async void RefreshClick(object sender, RoutedEventArgs e) => await Refresh();
    private async void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        if (e.Key == Key.F5) await Refresh();
    }
}
