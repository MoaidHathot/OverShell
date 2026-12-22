using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.App.Hosting;
using OverShell.Core.Extensibility;
using OverShell.Core.Search;
using OverShell.Core.Shelf;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

public partial class LaunchPicker : Window
{
    internal enum Operation { Connect, Main, New, Named, Manage, MoveTabs, Saved, Resume, Settings, Menu }
    internal sealed record Choice(Operation Action, string Section, string Title, string Detail, string? Hint = null,
        string? Glyph = null, WorkspaceMark? Mark = null, string? Pool = null, DirectoryInstance? Workspace = null, string? Keywords = null,
        SavedWork? Work = null, bool CanEnd = false)
    {
        public string Tooltip => Workspace is null ? Detail : $"{Pool ?? "default"}/{Workspace.Name}\n{Detail}";
        public bool Attached => Workspace?.UiPid is not null;
        public string EndLabel => $"End workspace {Title}";
        public override string ToString() => $"{Title} · {Detail} · {Hint}";
    }

    private readonly List<Choice> _choices = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly InstanceSettings _settings;
    private readonly IInstanceDirectory? _current;
    private readonly WorkspaceKeys? _keys;
    private readonly int _moving;
    private readonly bool _allTabs;
    private bool _managing, _loading, _closing;
    private bool _populated;
    public bool Quick => _current is not null && _moving == 0;
    internal bool ReturnFocus { get; private set; } = true;
    internal string HubCommand { get; private set; } = "instances.dashboard";
    internal Choice? Picked { get; private set; }
    internal string[]? Selection { get; private set; }

    internal LaunchPicker(InstanceSettings settings, IInstanceDirectory? current = null, int moving = 0, bool allTabs = false)
    {
        InitializeComponent();
        _settings = settings;
        _current = current;
        _moving = moving;
        _allTabs = allTabs;
        if (current is null) SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Heading.Text = moving == 0 ? "Switch workspace" : $"Move {moving} live tab{(moving == 1 ? "" : "s")} to…";
            Title = Heading.Text + " — OverShell";
            OpenButton.Content = moving == 0 ? "Choose" : "Move";
        }
        if (Quick)
        {
            if (current is MainWindow main) _keys = new WorkspaceKeys(main, this, LeaderHint);
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ShowInTaskbar = false;
            Width = 426;
            Height = 522;
            Plate.BorderThickness = new Thickness(1);
            Plate.SetResourceReference(Border.BorderBrushProperty, "Surface.Border");
            Plate.SetResourceReference(Border.CornerRadiusProperty, "Radius.Panel");
            Plate.SetResourceReference(Border.BackgroundProperty, "Surface.Raised");
            Frame.Margin = new Thickness(15, 13, 15, 14);
            Heading.SetResourceReference(StyleProperty, "SectionHeading");
            HubButton.Visibility = MenuButton.Visibility = SettingsButton.Visibility = Visibility.Visible;
            Keys.HorizontalAlignment = HorizontalAlignment.Center;
            Keys.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Small");
            Keys.Text = "";
            CancelButton.Visibility = Visibility.Collapsed;
            Choices.Cursor = Cursors.Hand;
            Closing += (_, _) => _closing = true;
            Deactivated += (_, _) =>
            {
                if (_managing || _closing || !IsVisible) return;
                ReturnFocus = false;
                Close();
            };
        }
        Closed += (_, _) => _stop.Cancel();
        Loaded += async (_, _) => { Search.Focus(); await Refresh(); };
    }

    internal void Anchor(Window owner, FrameworkElement button)
    {
        if (!Quick || WindowWorkArea.Read(owner) is not { } monitor) return;
        var point = Window.GetWindow(button) == owner && button.IsVisible
            ? button.PointToScreen(new Point(0, button.ActualHeight + 2))
            : new Point(monitor.Owner.Left + 8 * monitor.Scale, monitor.Owner.Top + 48 * monitor.Scale);
        WindowStartupLocation = WindowStartupLocation.Manual;
        var area = monitor.Flyout(point, Width, Height);
        Left = area.Left;
        Top = area.Top;
        Width = area.Width;
        Height = area.Height;
    }

    private async Task Refresh()
    {
        if (_loading || _stop.IsCancellationRequested) return;
        _loading = true;
        var previous = Choices.SelectedItem as Choice;
        var query = Search.Text;
        OpenButton.IsEnabled = false;
        try
        {
            var entries = _current is null ? await MainWindow.InventoryAsync(null, _settings.AllPools, _stop.Token)
                : await _current.InspectAsync(_moving == 0 && _settings.AllPools, _stop.Token);
            if (_stop.IsCancellationRequested) return;
            _choices.Clear();
            Populate(entries);
            if (_moving == 0)
            {
                try
                {
                    var store = _current is MainWindow main ? main.Shelf : WindowsShelf.Open(_current?.CurrentPool);
                    var index = await store.ReadAsync();
                    if (_stop.IsCancellationRequested) return;
                    var saved = index.Items.Where(i => !i.Archived).OrderByDescending(i => i.Pinned).ThenByDescending(i => i.SavedAt).ToArray();
                    foreach (var item in saved.Take(3))
                        _choices.Add(new(Operation.Resume, "Saved for later", item.Title, $"{item.Tab.Harness ?? item.Tab.ProfileName} · {item.Tab.WorkingDirectory}",
                            "Resume", "\uE8A4", Keywords: $"{item.Note} {string.Join(' ', item.Tags)}", Work: item));
                    _choices.Add(new(Operation.Saved, "Quick actions", "Saved for later…", "Review saved tasks and background terminals", saved.Length.ToString(), "\uE8A4"));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { Summary.Text += $"  Saved work unavailable: {ex.Message}"; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _choices.Clear(); Summary.Text = ex.Message; }
        finally
        {
            _loading = false;
            if (!_stop.IsCancellationRequested) Render(previous, _populated && query == Search.Text);
            _populated = true;
        }
    }

    private void Populate(IReadOnlyList<DirectoryHost> hosts)
    {
        var pool = _current?.CurrentPool;
        var move = _moving > 0;
        var local = hosts.FirstOrDefault(h => h.Pool == pool);
        var canCreate = local?.Health.Retiring != true && (!move || local?.Health.Capabilities?.MoveToNewWindow == true);
        var background = 0;
        foreach (var host in hosts)
        foreach (var instance in host.Instances)
        {
            var here = host.Pool == pool && instance.Name == _current?.CurrentName;
            if (move && (here || host.Pool != pool) || instance.Tabs.Count == 0) continue;
            var badge = _settings.Badge(host.Pool, instance.Name);
            var hidden = instance.UiPid is null;
            if (hidden) background++;
            var section = here ? "This window" : badge.Pinned ? "Pinned" : hidden ? "In the background" : "Open windows";
            var hint = here ? "Current" : hidden ? "Reconnect" : move ? "Move here" : "Switch";
            var waiting = instance.Tabs.Count(t => t.State == "Blocked");
            var errors = instance.Tabs.Count(t => t.State == "Error");
            var working = instance.Tabs.Count(t => t.State == "Working");
            var count = instance.Tabs.Count;
            var detail = string.Join(" · ", new[] { host.Pool, badge.Environment, WorkspaceLists.Count(count, "terminal"),
                waiting > 0 ? $"{waiting} waiting" : null, errors > 0 ? WorkspaceLists.Count(errors, "error") : null, working > 0 ? $"{working} working" : null,
                instance.Temporary ? "Temporary" : instance.Isolated ? "Isolated" : null }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var keywords = instance.Name + " " + string.Join(' ', instance.Tabs.Select(t => $"{t.Label} {t.Alias} {t.Project}"));
            _choices.Add(new(Operation.Connect, section, badge.ListTitle(instance.Name), detail, hint, Mark: WorkspaceMark.For(badge, host.Pool, instance.Name),
                Pool: host.Pool, Workspace: instance, Keywords: keywords, CanEnd: !move && host.Health.Protocol == LiveProtocol.Major));
        }
        var total = _choices.Count;
        var caption = move ? _allTabs ? "Moving all tabs closes the source window." : "Terminals keep running during the move."
            : $"{total} live workspace{(total == 1 ? "" : "s")}  ·  {background} in background";
        if (!canCreate) caption += local?.Health.Retiring == true ? "  This host is retiring."
            : "  This host can move to existing workspaces only. Open a destination window first.";
        Summary.Text = caption;
        if (!move && !hosts.Any(h => h.Pool is null && h.Instances.Any(i => i.Name == InstanceLaunch.Main)) &&
            (pool is null || _settings.AllPools) && !SingleInstance.LegacyRunning)
        {
            var main = _settings.Badge(null, InstanceLaunch.Main);
            _choices.Add(new(Operation.Main, "Open", main.Title(InstanceLaunch.Main), "Open the main workspace", Mark: WorkspaceMark.For(main, null, InstanceLaunch.Main)));
        }
        var actions = move ? "New destination" : "Quick actions";
        if (canCreate)
        {
            _choices.Add(new(Operation.New, actions, "New workspace window", move ? "Only the selected tabs · automatic name" : "Start an independent workspace", "Ctrl+N", "\uE710", Pool: pool));
            if (_current is not null)
                _choices.Add(new(Operation.Named, actions, move ? "New named workspace…" : "Open or create a named workspace…",
                    move ? "Only the selected tabs · choose a new name" : "Enter a name to open, reconnect or create", Glyph: "\uE8AC", Pool: pool));
        }
        if (_current is null || move) return;
        _choices.Add(new(Operation.MoveTabs, actions, "Move tabs…", "Choose live tabs and a destination", Glyph: "\uE8AB"));
        _choices.Add(new(Operation.Manage, actions, "Workspace Hub", "All terminals, saved work, preferences and hosts", Glyph: "\uE80F", Keywords: "manage workspaces"));
    }

    private int Rank(Choice row) => row switch
    {
        { Action: Operation.Main } when _current is null => 0,
        { Pool: null, Workspace.Name: InstanceLaunch.Main } when _current is null => 0,
        { Section: "New destination" } => 1,
        { Section: "Pinned" } => 2,
        { Section: "In the background" } => 3,
        { Section: "Open windows" } => 4,
        { Section: "Saved for later" } => 5,
        { Section: "This window" } => 7,
        _ => 6,
    };

    private void Render(Choice? previous = null, bool preserve = false)
    {
        var text = Search.Text.Trim();
        var rows = _choices.Where(c => !Quick || c.Action != Operation.Manage || text.Length != 0)
            .Select(c => (Entry: c, Score: FuzzyMatcher.Score(text, c.Title, c.Detail, c.Hint, c.Section, c.Keywords)))
            .Where(r => r.Score.HasValue).OrderByDescending(r => r.Score).ThenBy(r => Rank(r.Entry)).Select(r => r.Entry).ToArray();
        WorkspaceLists.Replace(Choices, rows, text.Length == 0 ? nameof(Choice.Section) : null,
            r => preserve && previous is not null && r.Action == previous.Action && r.Pool == previous.Pool &&
                 r.Workspace?.Generation == previous.Workspace?.Generation && r.Work?.Id == previous.Work?.Id, preserve, !preserve);
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdatePrimary();
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePrimary();
    private void UpdatePrimary()
    {
        var item = Choices.SelectedItem as Choice;
        if (Quick) Keys.Text = item?.CanEnd == true ? "Ctrl+Shift+Del  End" : "";
        OpenButton.IsEnabled = item is not null && !_managing && !_loading;
        OpenButton.Content = _moving != 0 ? "Move" : item?.Action switch
        {
            Operation.Connect => item.Hint == "Current" ? "Return" : item.Hint,
            Operation.New => "Create", Operation.Named or Operation.MoveTabs => "Continue", Operation.Resume => "Resume", _ => "Open",
        };
    }

    private void Filter(object sender, TextChangedEventArgs e) { if (IsLoaded && !_loading) Render(); }
    private void MenuClick(object sender, RoutedEventArgs e) => Complete(new(Operation.Menu, "", "", ""));
    private void SettingsClick(object sender, RoutedEventArgs e) => Complete(new(Operation.Settings, "", "", ""));
    private void HubClick(object sender, RoutedEventArgs e) => Complete(new(Operation.Manage, "", "", ""));
    private void Open(object sender, RoutedEventArgs e)
    {
        if (Choices.SelectedItem is Choice choice && !_loading) Complete(choice);
    }
    private void Complete(Choice choice)
    {
        if (_managing || !IsVisible) return;
        Picked = choice;
        string[] prefix = choice.Pool is null ? [] : ["--host", choice.Pool];
        Selection = choice.Action switch
        {
            Operation.Connect => [.. prefix, "--attach", choice.Workspace!.Name, "--expect", choice.Workspace.Generation],
            Operation.Main => ["--instance", InstanceLaunch.Main],
            Operation.New => [.. prefix, "--new-instance"],
            Operation.Saved => ["--saved"],
            Operation.Resume => ["--resume-saved", choice.Work!.Id.ToString("N")],
            _ => null,
        };
        Close();
    }
    private void RowDown(object sender, MouseButtonEventArgs e)
    {
        if (!Quick && e.ClickCount == 2 && !_loading && sender is FrameworkElement { DataContext: Choice row }) Complete(row);
    }
    private void SwitchClick(object sender, RoutedEventArgs e)
    {
        if (Quick && !_loading && sender is Button { DataContext: Choice row }) Complete(row);
    }

    private void EndClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { DataContext: Choice row }) End(row);
    }
    private async void End(Choice row)
    {
        if (_managing || _loading || row is not { CanEnd: true, Workspace: { } instance }) return;
        Choices.SelectedItem = row;
        _managing = true;
        UpdatePrimary();
        try
        {
            var result = await WorkspaceAction.ChangeAsync(this, _current, row.Pool, instance, row.Title, true, _stop.Token);
            if (result is not { } feedback || !IsVisible) return;
            Feedback.Text = feedback.Message;
            Feedback.SetResourceReference(TextBlock.ForegroundProperty, feedback.Warning ? "State.Warning" : "Text.Support");
            Feedback.Visibility = Visibility.Visible;
            await Refresh();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Feedback.Text = ex.Message;
            Feedback.SetResourceReference(TextBlock.ForegroundProperty, "State.Warning");
            Feedback.Visibility = Visibility.Visible;
        }
        finally
        {
            _managing = false;
            if (IsVisible) { UpdatePrimary(); Search.Focus(); }
        }
    }
    private async void HandleKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_keys != null && _keys.Handle(key, Keyboard.Modifiers, out var command))
        {
            e.Handled = true;
            if (_managing || e.IsRepeat || command == null) return;
            if (command == "instance.switch") { Close(); return; }
            HubCommand = command;
            HubClick(sender, e);
            return;
        }
        if (e.Key == Key.F5) { e.Handled = true; if (!_managing) await Refresh(); return; }
        if (Search.IsKeyboardFocusWithin && e.Key is Key.Down or Key.Up) WorkspaceLists.Step(Choices, e.Key == Key.Down ? 1 : -1);
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Search.Focus(); Search.SelectAll(); }
        else if (e.Key == Key.H && Quick && Keyboard.Modifiers == ModifierKeys.Control) HubClick(sender, e);
        else if (e.Key == Key.Delete && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && !e.IsRepeat && Choices.SelectedItem is Choice row) End(row);
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && _choices.FirstOrDefault(c => c.Action == Operation.New) is { } create)
        {
            Search.Clear();
            Choices.SelectedItem = create;
            Open(sender, e);
        }
        else if (e.Key == Key.Return && (Search.IsKeyboardFocusWithin || Choices.IsKeyboardFocusWithin)) Open(sender, e);
        else if (e.Key == Key.Escape) Close();
        else return;
        e.Handled = true;
    }
}
