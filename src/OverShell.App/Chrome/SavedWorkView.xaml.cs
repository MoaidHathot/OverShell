using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Settings;
using OverShell.Core.Shelf;

namespace OverShell.App.Chrome;

public partial class SavedWorkView : UserControl
{
    private sealed record Category(string Section, string Title, string Query, int Count)
    {
        public override string ToString() => $"{Title}, {Count}";
    }

    private readonly WorkspaceHub _hub;
    private MainWindow Main => _hub.Main;
    private WorkGroup _group = WorkGroup.Project;
    private WorkRow[] _all = [];
    private WorkRow[] _visible = [];
    private Category[] _categories = [];
    private string _query = "";
    private Category? _category;
    private bool _details, _busy, _replacing, _focusOnLoad;
    private int _refresh;
    private int _preview;
    private WorkOutput? _output;
    private string? _text;
    private bool Narrow => ActualWidth < 745;
    private WorkRow[] Chosen => Rows.SelectedItems.Cast<WorkRow>().ToArray();
    internal SavedWorkView(WorkspaceHub hub)
    {
        _hub = hub;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!IsVisible) return;
            Layout();
            if (_focusOnLoad && _hub.IsActive && !IsKeyboardFocusWithin) FocusSearch();
            Refresh();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) return;
            ++_refresh;
            ClearOutput();
        };
    }

    internal void OpenLibrary(string? query, bool focus)
    {
        if (query is not null) { _category = null; _query = ""; Search.Text = query; }
        _details = false;
        // The first visit inserts a lazy child into the Hub's content presenter.
        // It cannot take keyboard focus until it belongs to the visual tree.
        _focusOnLoad = focus;
        if (!IsLoaded) return;
        Layout();
        if (focus) FocusSearch();
        Refresh();
    }

    internal void FocusSearch()
    {
        _details = false;
        Layout();
        Search.Focus();
        Search.SelectAll();
    }

    internal async void Refresh()
    {
        var stamp = ++_refresh;
        try
        {
            var (index, rows) = await Main.SavedRowsAsync();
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
            _hub.SetSavedCount(copies.Length);
            SelectCategory(_categories.FirstOrDefault(c => c.Section == _category?.Section && c.Title == _category.Title) ?? _categories[0], preserve: true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (IsVisible && stamp == _refresh) Report(e.Message); }
    }

    private void SelectCategory(Category c, bool preserve = false)
    {
        _category = c;
        _query = c.Query;
        Filters.Content = c.Title + "  ▾";
        Filters.ToolTip = $"{c.Title} · Library filters and collections (Alt+C)";
        Render(preserve);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Render(); }
    private void Render(bool preserve = false)
    {
        var query = $"{_query} {Search.Text}".Trim();
        var prior = Chosen.Select(r => r.Item.Id).ToHashSet();
        _visible = ShelfListing.Search(_all, query, DateTimeOffset.Now, _group);
        GroupButton.Content = $"Group: {_group}  ▾";
        _replacing = true;
        try
        {
            WorkspaceLists.Replace(Rows, _visible, _group == WorkGroup.None ? null : nameof(WorkRow.Section),
                r => prior.Contains(r.Item.Id), preserve, !preserve || prior.Count == 0);
            if (preserve && prior.Count > 1)
                foreach (var row in _visible.Where(r => prior.Contains(r.Item.Id) && !ReferenceEquals(Rows.SelectedItem, r)))
                    Rows.SelectedItems.Add(row);
        }
        finally { _replacing = false; }
        ResumeAll.IsEnabled = _visible.Length > 0;
        Empty.Text = _visible.Length != 0 ? "" : _all.Length == 0 ? "Nothing saved yet.\nRight-click a tab → Save for later…" : "No matches. Try another search or filter.";
        Empty.IsHitTestVisible = false;
        ShowSelected();
    }

    private void RowChanged(object sender, SelectionChangedEventArgs e) { if (!_replacing) ShowSelected(); }
    private void ClearOutput()
    {
        _preview++;
        _output = null;
        OutputPanel.Visibility = Visibility.Collapsed;
        _text = null;
        Excerpt.Clear();
    }

    private void ShowSelected()
    {
        var selected = Chosen;
        Count.Text = selected.Length > 1 ? $"{selected.Length} selected" : $"{_visible.Length} result{(_visible.Length == 1 ? "" : "s")}";
        View.IsEnabled = selected.Length > 0;
        Card.Visibility = selected.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (Rows.SelectedItem is not WorkRow row)
        {
            ClearOutput();
            if (_details) { _details = false; Layout(); }
            return;
        }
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
        // Rebuilding the live status for an unchanged selection must not tear
        // down the Read button between mouse-down and click. A new capture has
        // a new key, even when it's for the same task.
        var output = many ? null : work.Output;
        if (_output == output) return;
        ClearOutput();
        _output = output;
        if (output is not null) LoadOutput(output, _preview);
    }

    private async void LoadOutput(WorkOutput output, int stamp)
    {
        try
        {
            var text = await Main.Shelf.TextAsync(output);
            if (stamp != _preview || !IsVisible) return;
            _text = text;
            Excerpt.Text = text.Length <= 600 ? text : "…" + text[^600..];
            Excerpt.ScrollToEnd();
            ReadOutput.Content = $"Read {output.Kind}  ·  {output.Characters:N0} chars{(output.Truncated ? " · trimmed" : "")}";
            OutputPanel.Visibility = Visibility.Visible;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (stamp == _preview) { _output = null; Report($"Saved output unavailable: {e.Message}"); }
        }
    }
    private void OutputClick(object sender, RoutedEventArgs e)
    {
        if (_text is not null && Rows.SelectedItem is WorkRow row && row.Item.Output == _output) new SavedOutputWindow(_hub, row.Item, _text).ShowDialog();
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
            if (new SessionPrompt(_hub, $"Close {live.Length} live terminal{(live.Length == 1 ? "" : "s")}?",
                "This can interrupt jobs. Saved copies remain at their last save point. OpenCode manages its own service.",
                string.Join('\n', live.Select(r => $"{r.Title} · {r.Live!.State} · PID {r.Live.ProcessId}")), "Close terminals", destructive: true).Ask() == SessionChoice.Proceed)
                Run(() => Main.StopSavedAsync(live));
        });
        if (rows.Length == 1 && work.Tab.WorkingDirectory is not null)
            Add(menu, "Open folder in a fresh shell", () => Run(() => { Main.OpenSavedFolder(work); _hub.Exit(false); return Task.CompletedTask; }));
        var archive = !rows.All(i => i.Item.Archived);
        Add(menu, archive ? "Mark complete and archive" : "Restore from archive", () => Change(rows.Select(r => r.Item with { Archived = archive }).ToArray()));
        if (rows.Length == 1) Add(menu, "Remove from saved…", () =>
        {
            if (new SessionPrompt(_hub, "Remove saved work?", "Removes the saved note and output. Live terminals and agent conversations are unaffected.",
                work.Title, "Remove", destructive: true).Ask() == SessionChoice.Proceed) Run(() => Main.Shelf.RemoveAsync(work));
        });
        menu.IsOpen = true;
    }
    private void GroupClick(object sender, RoutedEventArgs e)
    {
        var menu = Popup(GroupButton);
        foreach (var group in Enum.GetValues<WorkGroup>()) Add(menu, group.ToString(), () => { _group = group; Render(true); });
        menu.IsOpen = true;
    }
    private void FilterClick(object sender, RoutedEventArgs e)
    {
        var menu = Popup(Filters);
        foreach (var group in _categories.GroupBy(c => c.Section))
        {
            menu.Items.Add(new MenuItem { Header = group.Key, Style = (Style)FindResource("ShellMenuItem"), IsEnabled = false });
            foreach (var category in group) Add(menu, $"{category.Title}  ·  {category.Count}", () => { Search.Clear(); SelectCategory(category); });
        }
        if (_category is { Section: "Smart collections" } current)
            Add(menu, $"Remove collection: {current.Title}", () => { _category = null; Run(() => Main.Shelf.SetSearchAsync(current.Title, null)); });
        menu.IsOpen = true;
    }

    private void EditClick(object sender, RoutedEventArgs e)
    {
        var rows = Chosen;
        if (rows.Length == 0) return;
        var dialog = new SaveWorkWindow(_hub, rows.Select(r => r.Item).ToArray(), rows.Length == 1 ? rows[0].Detail : "Add labels and notes to the selection",
            rows.Count(r => r.Kind == RecoveryKind.Conversation), null);
        dialog.ShowDialog();
        if (dialog.Result is { } items) Change(items);
    }

    private void Change(SavedWork[] items) => Run(() => Main.Shelf.SaveAsync(items));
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
        PaletteWindow.Prompt(_hub, $"Name this smart collection · {query}", "", name =>
        {
            if (!string.IsNullOrWhiteSpace(name)) Run(() => Main.Shelf.SetSearchAsync(name.Trim(), query));
        });
    }

    private void OpenSelected(object sender, RoutedEventArgs e) => Open(Chosen);
    private void Together(WorkRow[] rows, bool separate)
    {
        if (new SessionPrompt(_hub, separate ? "Resume in a new workspace?" : "Resume here?",
            "Open fresh shells for closed tasks and move any live tabs. Empty source windows will close.",
            string.Join('\n', rows.Select(i => $"{i.Title} · {i.Status}")), "Continue").Ask() != SessionChoice.Proceed) return;
        Run(async () => { await Main.ResumeTogetherAsync(rows, separate); _hub.Exit(false); });
    }
    private void OpenAll(object sender, RoutedEventArgs e) => Open(_visible);
    private void Open(WorkRow[] rows)
    {
        if (rows.Length == 0 || _busy) return;
        if (rows.Length > 1 && new SessionPrompt(_hub, $"Resume {rows.Length} tasks?", "Live terminals will be reused. Closed tasks may launch shells and agents.",
            string.Join('\n', rows.Select(i => $"{i.Title} · {i.Status}")), "Resume").Ask() != SessionChoice.Proceed) return;
        Run(async () =>
        {
            foreach (var row in rows) await Main.ResumeWorkAsync(row.Item);
            _hub.Exit(false);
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
    private void Layout()
    {
        if (!Narrow) _details = false;
        ResultsWidth.Width = new GridLength(_details ? 0 : 1, GridUnitType.Star);
        DetailsWidth.Width = new GridLength(Narrow && !_details ? 0 : 1.03, GridUnitType.Star);
        Inspector.Visibility = Narrow && !_details ? Visibility.Collapsed : Visibility.Visible;
        Inspector.Margin = new Thickness(Narrow ? 0 : 14, 0, 0, 0);
        Results.Visibility = Tools.Visibility = _details ? Visibility.Collapsed : Visibility.Visible;
        View.Visibility = Narrow ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = _details ? Visibility.Visible : Visibility.Collapsed;
    }

    internal bool BackToList()
    {
        if (!_details) return false;
        GoBack(this, new RoutedEventArgs());
        return true;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var browsing = Rows.IsKeyboardFocusWithin || Search.IsKeyboardFocusWithin;
        if (e.Key == Key.System && e.SystemKey == Key.C && Keyboard.Modifiers == ModifierKeys.Alt) FilterClick(this, e);
        else if (e.Key == Key.G && ctrl && !_details) GroupClick(this, e);
        else if (e.Key == Key.D && ctrl) PinClick(this, e);
        else if (e.Key == Key.S && ctrl) SaveQuery(this, e);
        else if (e.Key == Key.F2) EditClick(this, e);
        else if (e.Key == Key.Space && Rows.IsKeyboardFocusWithin) { if (_text is not null) OutputClick(this, e); else ViewClick(this, e); }
        else if (e.Key == Key.Enter && browsing) { if (ctrl) Open(_visible); else Open(Chosen); }
        else if (e.Key is Key.Down or Key.Up && Search.IsKeyboardFocusWithin) WorkspaceLists.Step(Rows, e.Key == Key.Down ? 1 : -1);
        else return;
        e.Handled = true;
    }
}
