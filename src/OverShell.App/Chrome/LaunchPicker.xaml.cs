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
    internal enum Operation { Connect, Main, New, Named, Manage, MoveTabs, Saved, Resume }
    internal sealed record Choice(Operation Action, string Section, string Title, string Detail, string? Hint = null,
        string? Glyph = null, WorkspaceMark? Mark = null, string? Pool = null, DirectoryInstance? Workspace = null, string? Keywords = null,
        SavedWork? Work = null)
    {
        public string Tooltip => Workspace is null ? Detail : $"{Pool ?? "default"}/{Workspace.Name}\n{Detail}";
        public override string ToString() => $"{Title} · {Detail} · {Hint}";
    }

    private readonly List<Choice> _choices = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly InstanceSettings _settings;
    private readonly IInstanceDirectory? _current;
    private readonly int _moving;
    private readonly bool _allTabs;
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
        Closed += (_, _) => _stop.Cancel();
        Loaded += async (_, _) =>
        {
            Search.Focus();
            OpenButton.IsEnabled = false;
            try
            {
                var entries = current is null ? await MainWindow.InventoryAsync(null, settings.AllPools, _stop.Token)
                    : await current.InspectAsync(moving == 0 && settings.AllPools, _stop.Token);
                if (_stop.IsCancellationRequested) return;
                Populate(entries);
                if (moving == 0)
                {
                    try
                    {
                        var store = current is MainWindow main ? main.Shelf : WindowsShelf.Open(current?.CurrentPool);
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
                Render();
            }
            catch (OperationCanceledException) { }
        };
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
            var waiting = instance.Tabs.Count(t => t.Waiting);
            var working = instance.Tabs.Count(t => t.State == "Working");
            var count = instance.Tabs.Count;
            var detail = string.Join("  ·  ", new[] { host.Pool ?? "default", badge.Environment, instance.Temporary ? "Temporary" : instance.Isolated ? "Isolated" : null,
                $"{count} terminal{(count == 1 ? "" : "s")}", waiting > 0 ? $"{waiting} waiting" : null, working > 0 ? $"{working} working" : null }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var keywords = instance.Name + " " + string.Join(' ', instance.Tabs.Select(t => $"{t.Label} {t.Alias} {t.Project}"));
            _choices.Add(new(Operation.Connect, section, badge.ListTitle(instance.Name), detail, hint, Mark: WorkspaceMark.For(badge, host.Pool, instance.Name),
                Pool: host.Pool, Workspace: instance, Keywords: keywords));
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
        _choices.Add(new(Operation.Manage, actions, "Manage workspaces…", "Appearance, preferred workspace and host health", Glyph: "\uE713"));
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

    private void Render()
    {
        var text = Search.Text.Trim();
        var rows = _choices.Select(c => (Entry: c, Score: FuzzyMatcher.Score(text, c.Title, c.Detail, c.Hint, c.Section, c.Keywords)))
            .Where(r => r.Score.HasValue).OrderByDescending(r => r.Score).ThenBy(r => Rank(r.Entry)).Select(r => r.Entry).ToArray();
        WorkspaceLists.Replace(Choices, rows, text.Length == 0 ? nameof(Choice.Section) : null, _ => false, false);
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        OpenButton.IsEnabled = Choices.SelectedItem is Choice;
    }

    private void Filter(object sender, TextChangedEventArgs e) { if (IsLoaded) Render(); }
    private void Open(object sender, RoutedEventArgs e)
    {
        if (Choices.SelectedItem is not Choice choice) return;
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
    private void PickRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject node && ItemsControl.ContainerFromElement(Choices, node) is ListBoxItem) Open(sender, e);
    }
    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (Search.IsKeyboardFocusWithin && e.Key is Key.Down or Key.Up) WorkspaceLists.Step(Choices, e.Key == Key.Down ? 1 : -1);
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Search.Focus(); Search.SelectAll(); }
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
