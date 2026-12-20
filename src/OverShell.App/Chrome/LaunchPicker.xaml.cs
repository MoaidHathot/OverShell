using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.App.Hosting;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

public partial class LaunchPicker : Window
{
    private sealed record Choice(string Title, string Detail, string[] Args);
    private readonly List<Choice> _choices = [];
    private readonly CancellationTokenSource _stop = new();
    internal string[]? Selection { get; private set; }

    internal LaunchPicker(InstanceSettings settings)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Closed += (_, _) => _stop.Cancel();
        Loaded += async (_, _) =>
        {
            Search.Focus();
            OpenButton.IsEnabled = false;
            try
            {
                var entries = await MainWindow.InventoryAsync(null, settings.AllPools, _stop.Token);
                if (_stop.IsCancellationRequested) return;
                foreach (var host in entries)
                foreach (var instance in host.Instances)
                {
                    var badge = settings.Badge(host.Pool, instance.Name);
                    var prefix = host.Pool is null ? Array.Empty<string>() : ["--host", host.Pool];
                    var action = instance.UiPid.HasValue ? "Switch" : "Reconnect";
                    var count = instance.Tabs.Count;
                    var choice = new Choice(badge.Title(instance.Name), $"{action} · {host.Pool ?? "default"} · {count} terminal{(count == 1 ? "" : "s")}",
                        [.. prefix, "--attach", instance.Name, "--expect", instance.Generation]);
                    if (host.Pool is null && instance.Name == InstanceLaunch.Main) _choices.Insert(0, choice);
                    else _choices.Add(choice);
                }
                if (!entries.Any(h => h.Pool is null && h.Instances.Any(i => i.Name == InstanceLaunch.Main)) && !SingleInstance.LegacyRunning)
                    _choices.Insert(0, new("Main", "Open the main workspace", ["--instance", InstanceLaunch.Main]));
                _choices.Add(new("New workspace window", "Start an independent session", ["--new-instance"]));
                Render();
            }
            catch (OperationCanceledException) { }
        };
    }

    private void Render()
    {
        var text = Search.Text.Trim();
        Choices.ItemsSource = _choices.Where(i => i.Title.Contains(text, StringComparison.OrdinalIgnoreCase) || i.Detail.Contains(text, StringComparison.OrdinalIgnoreCase));
        Choices.SelectedIndex = Choices.Items.Count == 0 ? -1 : 0;
        OpenButton.IsEnabled = Choices.SelectedItem is Choice;
    }

    private void Filter(object sender, TextChangedEventArgs e) { if (IsLoaded) Render(); }
    private void Open(object sender, RoutedEventArgs e)
    {
        if (Choices.SelectedItem is not Choice choice) return;
        Selection = choice.Args;
        Close();
    }
    private void PickRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject node && ItemsControl.ContainerFromElement(Choices, node) is ListBoxItem) Open(sender, e);
    }
    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (Search.IsKeyboardFocusWithin && e.Key is Key.Down or Key.Up) WorkspaceLists.Step(Choices, e.Key == Key.Down ? 1 : -1);
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Search.Focus(); Search.SelectAll(); }
        else return;
        e.Handled = true;
    }
}
