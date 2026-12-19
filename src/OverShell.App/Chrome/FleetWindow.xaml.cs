using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.Core.Extensibility;

namespace OverShell.App.Chrome;

internal sealed record FleetRow(string Address, string Title, string Detail, string State, DirectoryTab Tab);

public partial class FleetWindow : Window
{
    private readonly MainWindow _main;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly CancellationTokenSource _stop = new();
    private IReadOnlyList<DirectoryHost> _hosts = [];
    private bool _inbox, _floating, _loading;
    private Diagnostics.InteractionProbe.Scope _opening;

    internal FleetWindow(MainWindow main)
    {
        _main = main;
        InitializeComponent();
        _timer.Tick += (_, _) => Refresh();
        Closed += (_, _) => { _timer.Stop(); _stop.Cancel(); };
    }

    internal void Open(bool inbox, bool floating = false, Diagnostics.InteractionProbe.Scope? timing = null)
    {
        _opening = timing ?? _main.Timings.Begin(Interaction.GlobalDashboard);
        _inbox = inbox;
        _floating = floating;
        Heading.Text = inbox ? "Global inbox" : "All terminals";
        Instructions.Text = (floating ? "Enter: float" : "Enter: open") + "   ·   Shift+Enter: float   ·   Esc: close";
        if (!IsVisible) ChromeRendering.Show(this);
        Activate();
        Search.Focus();
        RenderRows();
        Refresh();
    }

    private async void Refresh()
    {
        if (_loading || WindowState == WindowState.Minimized || _stop.IsCancellationRequested) return;
        _loading = true;
        _timer.Stop();
        try
        {
            _hosts = await _main.InspectAsync(_main.CurrentSettings.Instances.AllPools, _stop.Token);
            if (!_stop.IsCancellationRequested)
            {
                RenderRows();
                _opening.Dispose();
                _opening = default;
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _loading = false;
            _timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_main.CurrentSettings.Instances.RefreshMs, 500, 60000));
            if (!_stop.IsCancellationRequested) _timer.Start();
        }
    }

    private void RenderRows()
    {
        var all = _hosts.Tabs().ToList();
        Totals.Text = $"{_hosts.Count} hosts   ·   {_hosts.Sum(h => h.Instances.Count)} instances   ·   {all.Count} terminals   ·   {all.Count(t => t.State == "Working")} working   ·   {all.Count(t => t.Waiting)} waiting";
        var states = _hosts.SelectMany(h => h.Instances).ToDictionary(i => i.Generation);
        var query = Search.Text.Trim();
        var tabs = _inbox ? all.Inbox() : all.AsEnumerable();
        var rows = tabs.Select(t => (Tab: t, Score: t.Score(query))).Where(x => x.Score.HasValue).OrderByDescending(x => x.Score)
            .Select(x =>
            {
                var t = x.Tab;
                var i = states[t.Address.Generation];
                var pool = t.Address.Pool is null ? "" : t.Address.Pool + "/";
                var suffix = i.UiPid is null ? "disconnected" : "UI " + i.Version?.Split('+')[0];
                var age = t.Waiting && t.WaitingSince is { } since ? $" · {Math.Max(0, (int)(DateTimeOffset.Now - since).TotalMinutes)}m" : "";
                return new FleetRow($"{pool}{i.Name}:{t.Hint}", t.Label, $"{suffix} · {t.Harness ?? "Shell"} · {t.Message ?? t.Directory}", t.State + age, t);
            }).ToArray();
        Empty.Text = _inbox && query.Length == 0 ? "Nothing waiting" : "No matching terminals";
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Rows.ItemsSource is FleetRow[] previous && rows.SequenceEqual(previous)) return;
        var identity = (Rows.SelectedItem as FleetRow)?.Tab.Address;
        Rows.ItemsSource = rows;
        Rows.SelectedItem = rows.FirstOrDefault(r => r.Tab.Address == identity) ?? rows.FirstOrDefault();
    }

    private void Choose(bool floating)
    {
        if (Rows.SelectedItem is not FleetRow selected) return;
        Close();
        _main.Present(selected.Tab.Address, floating);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Return: Choose(_floating || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); break;
            case Key.Up or Key.Down when Rows.Items.Count > 0:
                Rows.SelectedIndex = Math.Clamp(Rows.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Rows.Items.Count - 1);
                Rows.ScrollIntoView(Rows.SelectedItem);
                break;
            default: return;
        }
        e.Handled = true;
    }
    private void Dashboard_Click(object sender, RoutedEventArgs e) => Open(false);
    private void Inbox_Click(object sender, RoutedEventArgs e) => Open(true);
    private void Open_Click(object sender, RoutedEventArgs e) => Choose(false);
    private void Float_Click(object sender, RoutedEventArgs e) => Choose(true);
    private void Rows_DoubleClick(object sender, MouseButtonEventArgs e) => Choose(_floating);
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) RenderRows(); }
}
