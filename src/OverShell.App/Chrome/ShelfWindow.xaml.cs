using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Settings;
using OverShell.Core.Shelf;

namespace OverShell.App.Chrome;

public partial class ShelfWindow : Window
{
    private sealed record Category(string Section, string Title, string Query, int Count)
    {
        public override string ToString() => $"{Title}, {Count}";
    }

    private readonly MainWindow _main;
    private WorkGroup _group = WorkGroup.Project;
    private WorkRow[] _all = [];
    private WorkRow[] _visible = [];
    private Category[] _categories = [];
    private string _query = "";
    private bool _replacing, _details, _busy;
    private int _refresh;
    private int _preview;
    private string? _text;
    private bool Narrow => ActualWidth < 745;
    private WorkRow[] Chosen => Rows.SelectedItems.Cast<WorkRow>().ToArray();
    internal bool Opened { get; private set; }

    internal ShelfWindow(MainWindow main)
    {
        _main = main;
        InitializeComponent();
        Loaded += (_, _) => { Layout(); Search.Focus(); Refresh(); };
        Closed += (_, _) => _refresh++;
    }

    internal async void Refresh()
    {
        var stamp = ++_refresh;
        try
        {
            var (index, rows) = await _main.SavedRowsAsync();
            if (!IsVisible || stamp != _refresh) return;
            _all = rows;
            var copies = rows.Where(r => !r.Item.Archived).ToArray();
            var background = rows.Count(r => r.Background && r.Running);
            Totals.Text = $"{rows.Length} saved  ·  {rows.Count(r => r.Live is null)} closed  ·  {background} running in background";
            var rail = new List<Category>();
            void Add(string section, string title, string query) => rail.Add(new(section, title, query, ShelfListing.Search(rows, query, DateTimeOffset.Now).Length));
            Add("Library", "All saved", "");
            Add("Library", "Pinned", "status:pinned");
            Add("Library", "Background", "status:background");
            Add("Library", "Resumable", "status:resumable");
            Add("Library", "Needs attention", "status:attention");
            Add("Library", "Archived", "status:archived");
            foreach (var name in copies.SelectMany(r => r.Item.Collections).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
                Add("Collections", name, $"collection:\"{name}\"");
            foreach (var s in index.Searches) Add("Smart collections", s.Name, s.Query);
            Add("Quick filters", "Recent", "status:recent");
            Add("Quick filters", "Forgotten", "status:forgotten");
            _categories = rail.ToArray();
            _replacing = true;
            WorkspaceLists.Replace(Categories, _categories, nameof(Category.Section), c => c.Query == _query, true);
            _replacing = false;
            SelectCategory((Category)Categories.SelectedItem);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (IsVisible && stamp == _refresh) Report(e.Message); }
    }

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_replacing && Categories.SelectedItem is Category c)
        {
            if (Search.Text.Length != 0) Search.Clear();
            SelectCategory(c);
        }
    }

    private void SelectCategory(Category c)
    {
        _query = c.Query;
        RemoveSearch.Visibility = c.Section == "Smart collections" ? Visibility.Visible : Visibility.Collapsed;
        Render();
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Render(); }
    private void Render()
    {
        var query = $"{_query} {Search.Text}".Trim();
        var prior = (Rows.SelectedItem as WorkRow)?.Item.Id;
        _visible = ShelfListing.Search(_all, query, DateTimeOffset.Now, _group);
        GroupButton.Content = $"Group: {_group}  ▾";
        WorkspaceLists.Replace(Rows, _visible, _group == WorkGroup.None ? null : nameof(WorkRow.Section), r => r.Item.Id == prior, false);
        ResumeAll.IsEnabled = _visible.Length > 0;
        Empty.Text = _visible.Length != 0 ? "" : _all.Length == 0 ? "Nothing saved yet.\nRight-click a tab → Save for later…" : "No matches. Try another search or filter.";
        Empty.IsHitTestVisible = false;
        ShowSelected();
    }

    private void RowChanged(object sender, SelectionChangedEventArgs e) => ShowSelected();
    private void ShowSelected()
    {
        var selected = Chosen;
        Count.Text = selected.Length > 1 ? $"{selected.Length} selected" : $"{_visible.Length} result{(_visible.Length == 1 ? "" : "s")}";
        View.IsEnabled = selected.Length > 0;
        Card.Visibility = selected.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _preview++;
        OutputPanel.Visibility = Visibility.Collapsed;
        _text = null;
        if (Rows.SelectedItem is not WorkRow row) return;
        var work = row.Item;
        var many = selected.Length > 1;
        TaskTitle.Text = many ? $"{selected.Length} selected" : work.Title;
        Identity.Text = many ? "Apply actions to the selected tasks" : $"{row.Agent}  ·  {new InstanceBadge().ListTitle(work.Workspace)}  ·  {work.SavedAt.LocalDateTime:g}";
        DirectoryText.Text = many ? string.Join('\n', selected.Select(i => i.Title)) : string.Join("  ·  ", new[] { work.Tab.WorkingDirectory, work.Branch }.Where(s => !string.IsNullOrWhiteSpace(s)));
        Notes.Text = many ? "Edit to append notes or add labels to the selection." : string.IsNullOrWhiteSpace(work.Note) ? "Add a note with F2" : work.Note;
        Recovery.Text = many ? $"{selected.Count(i => i.Running)} running" : $"{row.Activity}  ·  {row.Readiness}";
        Description.Text = many ? "Live terminals are reused." : row.Problem ?? (row.Live is { } live
            ? $"{live.State}  ·  PID {live.ProcessId}  ·  {new InstanceBadge().ListTitle(live.Address.Instance)}"
            : row.Kind == RecoveryKind.Conversation ? $"Exact session  ·  {work.Tab.SessionId}" : "New shell in this folder. Jobs and variables cannot be restored.");
        Membership.Text = many ? "" : string.Join("   ·   ", work.Collections.Concat(work.Tags.Select(t => "#" + t)));
        HandoffPanel.Visibility = !many && work.Handoff is not null ? Visibility.Visible : Visibility.Collapsed;
        Handoff.Text = work.Handoff?.Display() ?? "";
        Pin.Content = selected.All(i => i.Item.Pinned) ? "Unpin" : "Pin";
        Resume.Content = many ? "Resume selected" : row.Background ? "Reconnect" : row.Live is not null ? "Switch" : "Resume";
        if (!many && work.Output is { } output) LoadOutput(output, _preview);
    }

    private async void LoadOutput(WorkOutput output, int stamp)
    {
        try
        {
            var text = await _main.Shelf.TextAsync(output);
            if (stamp != _preview || !IsVisible) return;
            _text = text;
            Excerpt.Text = text.Length <= 600 ? text : "…" + text[^600..];
            Excerpt.ScrollToEnd();
            ReadOutput.Content = $"Read {output.Kind}  ·  {output.Characters:N0} chars{(output.Truncated ? " · trimmed" : "")}";
            OutputPanel.Visibility = Visibility.Visible;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (stamp == _preview) Report($"Saved output unavailable: {e.Message}"); }
    }
    private void OutputClick(object sender, RoutedEventArgs e)
    {
        if (_text is not null && Rows.SelectedItem is WorkRow row) new SavedOutputWindow(this, row.Item, _text).ShowDialog();
    }

    private ContextMenu Popup(Button owner) => new() { PlacementTarget = owner, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, Style = (Style)FindResource("ShellContextMenu") };
    private void Add(ContextMenu menu, string name, Action action)
    {
        var item = new MenuItem { Header = name.Replace("_", "__", StringComparison.Ordinal), Style = (Style)FindResource("ShellMenuItem") };
        item.Click += (_, _) => { menu.IsOpen = false; Dispatcher.BeginInvoke(action); };
        menu.Items.Add(item);
    }
    private void MenuClick(object sender, RoutedEventArgs e)
    {
        var rows = Chosen;
        if (rows.Length == 0) return;
        var menu = Popup(More);
        var work = rows[0].Item;
        Add(menu, "Bring into this workspace…", () => Together(rows, false));
        Add(menu, "Resume in a new workspace…", () => Together(rows, true));
        if (rows.Length == 1) Add(menu, "Copy saved ID", () => Run(async () =>
            await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(work.Id.ToString("N")); return true; })));
        if (rows.Length == 1 && work.Handoff is { } handoff) Add(menu, "Copy agent handoff", () => Run(async () =>
            await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(handoff.Display()); return true; })));
        var live = rows.Where(i => i.Live is not null).ToArray();
        if (live.Length > 0) Add(menu, "Close live terminals…", () =>
        {
            if (new SessionPrompt(this, $"Close {live.Length} live terminal{(live.Length == 1 ? "" : "s")}?",
                "This can interrupt jobs. Saved copies remain at their last save point. OpenCode manages its own service.",
                string.Join('\n', live.Select(r => $"{r.Title} · {r.Live!.State} · PID {r.Live.ProcessId}")), "Close terminals", destructive: true).Ask() == SessionChoice.Proceed)
                Run(() => _main.StopSavedAsync(live));
        });
        if (rows.Length == 1 && work.Tab.WorkingDirectory is not null)
            Add(menu, "Open folder in a fresh shell", () => Run(() => { _main.OpenSavedFolder(work); Opened = true; Close(); return Task.CompletedTask; }));
        var archive = !rows.All(i => i.Item.Archived);
        Add(menu, archive ? "Mark complete and archive" : "Restore from archive", () => Change(rows.Select(r => r.Item with { Archived = archive }).ToArray()));
        if (rows.Length == 1) Add(menu, "Remove from saved…", () =>
        {
            if (new SessionPrompt(this, "Remove saved work?", "Removes the saved note and output. Live terminals and agent conversations are unaffected.",
                work.Title, "Remove", destructive: true).Ask() == SessionChoice.Proceed) Run(() => _main.Shelf.RemoveAsync(work));
        });
        menu.IsOpen = true;
    }
    private void GroupClick(object sender, RoutedEventArgs e)
    {
        var menu = Popup(GroupButton);
        foreach (var group in Enum.GetValues<WorkGroup>()) Add(menu, group.ToString(), () => { _group = group; Render(); });
        menu.IsOpen = true;
    }
    private void FilterClick(object sender, RoutedEventArgs e)
    {
        var menu = Popup(Filters);
        foreach (var category in _categories) Add(menu, $"{category.Title}  ·  {category.Count}", () => Categories.SelectedItem = category);
        menu.IsOpen = true;
    }

    private void EditClick(object sender, RoutedEventArgs e)
    {
        var rows = Chosen;
        if (rows.Length == 0) return;
        var dialog = new SaveWorkWindow(this, rows.Select(r => r.Item).ToArray(), rows.Length == 1 ? rows[0].Detail : "Add labels and notes to the selection",
            rows.Count(r => r.Kind == RecoveryKind.Conversation), null);
        dialog.ShowDialog();
        if (dialog.Result is { } items) Change(items);
    }

    private void Change(SavedWork[] items) => Run(() => _main.Shelf.SaveAsync(items));
    private void PinClick(object sender, RoutedEventArgs e)
    {
        var rows = Chosen;
        var pin = !rows.All(t => t.Item.Pinned);
        if (rows.Length > 0) Change(rows.Select(t => t.Item with { Pinned = pin }).ToArray());
    }

    private void SaveQuery(object sender, RoutedEventArgs e)
    {
        var query = $"{_query} {Search.Text}".Trim();
        if (query.Length == 0) { Report("Enter a search or choose a filter first"); Search.Focus(); return; }
        PaletteWindow.Prompt(this, $"Name this smart collection · {query}", "", name =>
        {
            if (!string.IsNullOrWhiteSpace(name)) Run(() => _main.Shelf.SetSearchAsync(name.Trim(), query));
        });
    }
    private void DeleteQuery(object sender, RoutedEventArgs e)
    {
        if (Categories.SelectedItem is not Category { Section: "Smart collections" } category) return;
        _query = "";
        Run(() => _main.Shelf.SetSearchAsync(category.Title, null));
    }

    private void OpenSelected(object sender, RoutedEventArgs e) => Open(Chosen);
    private void Together(WorkRow[] rows, bool separate)
    {
        if (new SessionPrompt(this, separate ? "Resume in a new workspace?" : "Resume here?",
            "Open fresh shells for closed tasks and move any live tabs. Empty source windows will close.",
            string.Join('\n', rows.Select(i => $"{i.Title} · {i.Status}")), "Continue").Ask() != SessionChoice.Proceed) return;
        Run(async () => { await _main.ResumeTogetherAsync(rows, separate); Opened = true; Close(); });
    }
    private void OpenAll(object sender, RoutedEventArgs e) => Open(_visible);
    private void Open(WorkRow[] rows)
    {
        if (rows.Length == 0 || _busy) return;
        if (rows.Length > 1 && new SessionPrompt(this, $"Resume {rows.Length} tasks?", "Live terminals will be reused. Closed tasks may launch shells and agents.",
            string.Join('\n', rows.Select(i => $"{i.Title} · {i.Status}")), "Resume").Ask() != SessionChoice.Proceed) return;
        Run(async () =>
        {
            foreach (var row in rows) await _main.ResumeWorkAsync(row.Item);
            Opened = true;
            Close();
        });
    }
    private void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject node && ItemsControl.ContainerFromElement(Rows, node) is ListBoxItem) Open(Chosen);
    }

    private void Report(string text) => Feedback.Text = text;
    private async void Run(Func<Task> action)
    {
        if (_busy || !IsVisible) return;
        _busy = true;
        try { await action(); if (IsVisible) { Report("Saved"); Refresh(); } }
        catch (Exception e) when (e is not OutOfMemoryException) { Report(e.Message); Refresh(); }
        finally { _busy = false; }
    }

    private void GoBack(object sender, RoutedEventArgs e) { _details = false; Layout(); Search.Focus(); }
    private void ViewClick(object sender, RoutedEventArgs e) { if (Chosen.Length != 0) { _details = true; Layout(); Resume.Focus(); } }
    private void Resized(object sender, SizeChangedEventArgs e) { if (IsLoaded) Layout(); }
    private void RefreshClick(object sender, RoutedEventArgs e) => Refresh();
    private void Layout()
    {
        var rail = ActualWidth >= 936;
        if (!Narrow) _details = false;
        RailWidth.Width = new GridLength(rail ? 192 : 0);
        Rail.Visibility = rail ? Visibility.Visible : Visibility.Collapsed;
        Filters.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
        ResultsWidth.Width = new GridLength(_details ? 0 : 1, GridUnitType.Star);
        DetailsWidth.Width = new GridLength(Narrow && !_details ? 0 : 1.03, GridUnitType.Star);
        Inspector.Visibility = Narrow && !_details ? Visibility.Collapsed : Visibility.Visible;
        Inspector.Margin = new Thickness(Narrow ? 0 : 14, 0, 0, 0);
        Results.Visibility = Tools.Visibility = _details ? Visibility.Collapsed : Visibility.Visible;
        View.Visibility = Narrow ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = _details ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var browsing = Rows.IsKeyboardFocusWithin || Search.IsKeyboardFocusWithin;
        if (e.Key == Key.Escape) { if (_details) GoBack(this, e); else Close(); }
        else if (e.Key == Key.F && ctrl) { GoBack(this, e); Search.SelectAll(); }
        else if (e.Key == Key.G && ctrl && !_details) GroupClick(this, e);
        else if (e.Key == Key.D && ctrl) PinClick(this, e);
        else if (e.Key == Key.S && ctrl) SaveQuery(this, e);
        else if (e.Key == Key.F2) EditClick(this, e);
        else if (e.Key == Key.F5) Refresh();
        else if (e.Key == Key.Space && Rows.IsKeyboardFocusWithin) { if (_text is not null) OutputClick(this, e); else ViewClick(this, e); }
        else if (e.Key == Key.Enter && browsing) { if (ctrl) Open(_visible); else Open(Chosen); }
        else if (e.Key is Key.Down or Key.Up && Search.IsKeyboardFocusWithin) WorkspaceLists.Step(Rows, e.Key == Key.Down ? 1 : -1);
        else return;
        e.Handled = true;
    }
}
