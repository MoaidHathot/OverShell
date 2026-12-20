using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.Core.Extensibility;

namespace OverShell.App.Chrome;

public partial class FleetWindow : Window
{
    private readonly MainWindow _main;
    private readonly IInstanceDirectory _directory;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly CancellationTokenSource _stop = new();
    private IReadOnlyList<DirectoryHost> _hosts = [];
    private TerminalRow[] _visible = [];
    private FleetFilter _filter;
    private FleetGrouping _group = FleetGrouping.State;
    private bool _narrow, _ready;
    internal bool ReturnFocus { get; private set; } = true;
    private bool _inbox, _floating, _loading;
    private Diagnostics.InteractionProbe.Scope _opening;

    internal FleetWindow(MainWindow main, IInstanceDirectory? directory = null)
    {
        _main = main;
        _directory = directory ?? main;
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            Instructions.Visibility = ActualWidth >= 710 ? Visibility.Visible : Visibility.Collapsed;
            if (_narrow == (ActualWidth < 660)) return;
            _narrow = ActualWidth < 660;
            RenderRows(true);
        };
        _timer.Tick += (_, _) => Refresh();
        Closed += (_, _) => { _timer.Stop(); _stop.Cancel(); };
    }

    internal void Open(bool inbox, bool floating = false, Diagnostics.InteractionProbe.Scope? timing = null)
    {
        _opening = timing ?? _main.Timings.Begin(Interaction.GlobalDashboard);
        _inbox = inbox;
        _floating = floating;
        DashboardChoice.IsChecked = !inbox;
        InboxChoice.IsChecked = inbox;
        _filter = FleetFilter.All;
        AllFilter.IsChecked = true;
        Heading.Text = inbox ? "Inbox" : "All terminals";
        EnterHint.Text = floating ? "Float" : "Open";
        FloatHint.Visibility = floating ? Visibility.Collapsed : Visibility.Visible;
        OpenAction.Style = (Style)FindResource(floating ? "DialogButton" : "DialogPrimary");
        FloatAction.Style = (Style)FindResource(floating ? "DialogPrimary" : "DialogButton");
        OpenAction.ToolTip = floating ? "Open in regular view" : "Open selected terminal (Enter)";
        if (!IsVisible) ChromeRendering.Show(this);
        Activate();
        Search.Focus();
        RenderRows(false);
        Refresh();
    }

    private async void Refresh()
    {
        if (_loading || WindowState == WindowState.Minimized || _stop.IsCancellationRequested) return;
        _loading = true;
        _timer.Stop();
        try
        {
            _hosts = await _directory.InspectAsync(_main.CurrentSettings.Instances.AllPools, _stop.Token);
            if (!_stop.IsCancellationRequested)
            {
                _ready = true;
                RenderRows(true);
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

    private void RenderRows(bool preserve)
    {
        var query = Search.Text.Trim();
        var group = query.Length == 0 ? _group : FleetGrouping.None;
        var result = FleetListing.Search(_hosts, query, _directory.CurrentPool, _inbox);
        var owners = _hosts.SelectMany(h => h.Instances).ToDictionary(i => i.Generation);
        Totals.Text = !_ready ? "Reading session hosts…" : $"{owners.Count} workspace{(owners.Count == 1 ? "" : "s")}   ·   {_hosts.Count} host{(_hosts.Count == 1 ? "" : "s")}";
        AllFilter.Content = $"All  {result.Tabs.Count}";
        WaitingFilter.Content = $"Waiting  {result.Waiting}";
        WorkingFilter.Content = $"Working  {result.Working}";
        DoneFilter.Content = $"Done  {result.Done}";
        ErrorFilter.Content = $"Errors  {result.Errors}";
        GroupButton.Content = query.Length > 0 ? "Best match" : $"Group: {_group}  ▾";
        GroupButton.IsEnabled = query.Length == 0;
        var now = DateTimeOffset.Now;
        var rows = result.Rows(_filter, group).Select(t =>
        {
            var instance = owners[t.Address.Generation];
            var badge = _main.CurrentSettings.Instances.Badge(t.Address.Pool, instance.Name);
            var connection = instance.UiPid is null ? "Disconnected" : instance.Temporary ? "Temporary" : badge.Environment?.Trim() is { Length: > 0 } label ? label : $"UI {instance.Version?.Split('+')[0]}";
            return new TerminalRow(t, FleetListing.Section(t, group), badge, connection, WorkspaceLists.Age(t, now), _narrow, instance.UiPid is null);
        }).ToArray();
        Empty.Text = !_ready ? "Connecting…" : owners.Count == 0 ? "No live workspaces found. Press F5 to refresh." :
            query.Length > 0 ? "No matches. Try a shorter name, alias or project." : _filter != FleetFilter.All ? "No terminals in this state." :
            _inbox ? "You're caught up. Nothing needs attention." : "No terminals open.";
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!_visible.SequenceEqual(rows))
        {
            var identity = (Rows.SelectedItem as TerminalRow)?.Tab.Address;
            _visible = rows;
            WorkspaceLists.Replace(Rows, rows, group == FleetGrouping.None ? null : nameof(TerminalRow.Section),
                r => preserve && r.Tab.Address == identity, preserve, !preserve || identity is null);
        }
        UpdateActions();
    }

    private void Row_Selected(object sender, SelectionChangedEventArgs e) => UpdateActions();

    private void UpdateActions()
    {
        var selected = Rows.SelectedItem as TerminalRow;
        OpenAction.IsEnabled = FloatAction.IsEnabled = InfoButton.IsEnabled = selected is not null;
        OpenAction.Content = selected?.Disconnected == true ? "Reconnect" : "Open";
        if (_visible.Length == 0) DetailsPanel.Visibility = Visibility.Collapsed;
    }

    private void Choose(bool floating)
    {
        if (Rows.SelectedItem is not TerminalRow selected) return;
        ReturnFocus = false;
        Close();
        _directory.Present(selected.Tab.Address, floating);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Alt && e.SystemKey is >= Key.D1 and <= Key.D5)
        {
            var option = (RadioButton)Filters.Children[e.SystemKey - Key.D1];
            option.IsChecked = true;
            Filter_Click(option, e);
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.F5: Refresh(); break;
            case Key.F when modifiers == ModifierKeys.Control: Search.Focus(); Search.SelectAll(); break;
            case Key.I when modifiers == ModifierKeys.Control && InfoButton.IsEnabled: Info_Click(this, e); break;
            case Key.G when modifiers == ModifierKeys.Control && GroupButton.IsEnabled: Group_Click(this, e); break;
            case Key.Return when Search.IsKeyboardFocusWithin || Rows.IsKeyboardFocusWithin: Choose(_floating || modifiers.HasFlag(ModifierKeys.Shift)); break;
            case Key.Up or Key.Down when Search.IsKeyboardFocusWithin: WorkspaceLists.Step(Rows, e.Key == Key.Down ? 1 : -1); break;
            default: return;
        }
        e.Handled = true;
    }
    private void Dashboard_Click(object sender, RoutedEventArgs e) => Open(false);
    private void Inbox_Click(object sender, RoutedEventArgs e) => Open(true);
    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        _filter = Enum.Parse<FleetFilter>((string)((RadioButton)sender).Tag);
        RenderRows(false);
    }
    private void Group_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = GroupButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top, Style = (Style)FindResource("ShellContextMenu") };
        foreach (var option in Enum.GetValues<FleetGrouping>())
        {
            var item = new MenuItem { Header = option.ToString(), InputGestureText = option == _group ? "✓" : "", Style = (Style)FindResource("ShellMenuItem") };
            item.Click += (_, _) => { _group = option; RenderRows(true); };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
    private void Info_Click(object sender, RoutedEventArgs e) => DetailsPanel.Visibility = DetailsPanel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();
    private void Open_Click(object sender, RoutedEventArgs e) => Choose(false);
    private void Float_Click(object sender, RoutedEventArgs e) => Choose(true);
    private void Rows_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Rows, source) is ListBoxItem) Choose(_floating);
    }
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) RenderRows(false); }
}
