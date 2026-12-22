using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Shelf;
using static OverShell.App.Chrome.WorkspaceMenus;

namespace OverShell.App.Chrome;

public partial class SavedWorkView : UserControl
{
    private sealed record Category(string Section, string Title, string Query, int Count);

    private readonly WorkspaceHub _hub;
    private MainWindow Main => _hub.Main;
    private string CollectionsKeys => Main.CurrentSettings.Keys.AltFree ? "Ctrl+Shift+F" : "Alt+C";
    private WorkGroup _group = WorkGroup.Project;
    private WorkRow[] _all = [];
    private WorkRow[] _visible = [];
    private Category[] _categories = [];
    private string _query = "";
    private Category? _category;
    private bool _details, _busy, _replacing, _focusOnLoad;
    private bool _showingKeys = true;
    private int _refresh;
    private int _preview;
    private WorkOutput? _output;
    private string? _text;
    private bool Narrow => ActualWidth < 745;
    internal bool ShowingDetails => _details;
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
        _showingKeys = true;
        if (query is not null) { _category = null; _query = ""; Search.Text = query; }
        _details = false;
        // The first visit inserts a lazy child into the Hub's content presenter.
        // It cannot take keyboard focus until it belongs to the visual tree.
        _focusOnLoad = focus;
        if (!IsLoaded) return;
        if (focus) FocusSearch();
        else Layout();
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
            var background = copies.Count(r => r.Background && r.Running);
            var categories = new List<Category>();
            void Add(string section, string title, string query) => categories.Add(new(section, title, query, ShelfListing.Search(rows, query, DateTimeOffset.Now).Length));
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
            _categories = categories.ToArray();
            _hub.SetSavedCount(copies.Length, $"{copies.Length} saved  ·  {copies.Count(r => r.Live is null)} closed  ·  {background} running in background");
            Filters.IsEnabled = true;
            SelectCategory(_categories.FirstOrDefault(c => c.Section == _category?.Section && c.Title == _category.Title) ?? _categories[0], preserve: true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (IsVisible && stamp == _refresh) Report(e.Message); }
    }

    private void SelectCategory(Category c, bool preserve = false)
    {
        _category = c;
        _query = c.Query;
        UpdateFacets();
        Render(preserve);
    }

    private void UpdateFacets()
    {
        var visible = ActualWidth >= 790 ? 6 : ActualWidth >= 590 ? 4 : 2;
        var inBar = false;
        var i = 0;
        foreach (RadioButton facet in Facets.Children)
        {
            facet.Visibility = i++ < visible ? Visibility.Visible : Visibility.Collapsed;
            var category = _categories.FirstOrDefault(c => c.Section == "Library" && c.Query == (string)facet.Tag);
            if (category is null) continue;
            facet.Content = $"{category.Title}  {category.Count}";
            facet.IsChecked = category == _category;
            inBar |= facet.IsChecked == true && facet.Visibility == Visibility.Visible;
        }
        CollectionTitle.Text = _category is not null && !inBar ? _category.Title : Narrow ? "Filters & collections" : "Collections";
        Filters.ToolTip = $"{_category?.Title ?? "All saved"} · Filters and collections ({CollectionsKeys})";
    }

    private void FacetClick(object sender, RoutedEventArgs e)
    {
        if (_categories.FirstOrDefault(c => c.Section == "Library" && c.Query == (string)((RadioButton)sender).Tag) is { } category)
            ChooseCategory(category);
    }

    private void ChooseCategory(Category category)
    {
        _details = false;
        _replacing = true;
        try { Search.Clear(); }
        finally { _replacing = false; }
        SelectCategory(category);
        FocusSearch();
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded && !_replacing) Render(); }
    private void Render(bool preserve = false)
    {
        var query = $"{_query} {Search.Text}".Trim();
        var prior = Chosen.Select(r => r.Item.Id).ToHashSet();
        _visible = ShelfListing.Search(_all, query, DateTimeOffset.Now, _group);
        GroupButton.Content = Narrow ? $"{_group}  ▾" : $"Group: {_group}  ▾";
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
        Empty.Text = _visible.Length != 0 ? "" : _all.Length == 0 ? "Nothing on the shelf yet.\nRight-click a tab → Save for later…" : "No matches. Try another search or filter.";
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
        NoSelection.Visibility = selected.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Rows.SelectedItem is not WorkRow row)
        {
            ClearOutput();
            if (_details) { _details = false; Layout(); }
            return;
        }
        var work = row.Item;
        var many = selected.Length > 1;
        TaskTitle.Text = many ? $"{selected.Length} selected" : work.Title;
        Identity.Text = many ? "Apply actions to the selected tasks" : $"{row.Agent}  ·  {Main.CurrentSettings.Instances.Badge(work.Pool, work.Workspace).ListTitle(work.Workspace)}  ·  {work.SavedAt.LocalDateTime:g}";
        DirectoryText.Text = many ? string.Join('\n', selected.Select(i => i.Title)) : string.Join("  ·  ", new[] { work.Tab.WorkingDirectory, work.Branch }.Where(s => !string.IsNullOrWhiteSpace(s)));
        Notes.Text = many ? "Edit to append notes or add labels to the selection." : string.IsNullOrWhiteSpace(work.Note) ? "Add a note with F2" : work.Note;
        Recovery.Text = many ? $"{selected.Count(i => i.Running)} running" : $"{row.Activity}  ·  {row.Readiness}";
        Description.Text = many ? "Live terminals are reused." : row.Problem ?? (row.Live is { } live
            ? $"{live.State}  ·  PID {live.ProcessId}  ·  {Main.CurrentSettings.Instances.Badge(live.Address.Pool, live.Address.Instance).ListTitle(live.Address.Instance)}"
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

    private void MenuClick(object sender, RoutedEventArgs e)
    {
        var rows = Chosen;
        if (rows.Length == 0) return;
        var menu = MenuFor(More);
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
        var menu = MenuFor(GroupButton);
        foreach (var group in Enum.GetValues<WorkGroup>()) Add(menu, group.ToString(), () => { _group = group; Render(true); }, group == _group ? "✓" : null);
        menu.IsOpen = true;
    }
    private void FilterClick(object sender, RoutedEventArgs e)
    {
        if (!Filters.IsEnabled) return;
        var menu = MenuFor(Filters);
        foreach (var group in _categories.GroupBy(c => c.Section))
        {
            if (menu.Items.Count != 0) Separate(menu);
            Add(menu, group.Key, null);
            foreach (var category in group) Add(menu, category.Title, () => ChooseCategory(category), category.Count.ToString(), glyph: category == _category ? "\uE73E" : "");
        }
        if (_category is { Section: "Smart collections" } current)
        {
            Separate(menu);
            Add(menu, $"Remove collection: {current.Title}", () => { _category = null; Run(() => Main.Shelf.SetSearchAsync(current.Title, null)); }, danger: true);
        }
        MainWindow.OpenButtonMenu(Filters, menu);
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

    private void Report(string text)
    {
        _showingKeys = false;
        Feedback.Text = text;
        Feedback.ToolTip = text;
    }
    private async void Run(Func<Task> action)
    {
        if (_busy || !IsVisible) return;
        _busy = true;
        try { await action(); if (IsVisible) { Report("Saved"); Refresh(); } }
        catch (Exception e) when (e is not OutOfMemoryException) { Report(e.Message); Refresh(); }
        finally { _busy = false; }
    }

    private void ViewClick(object sender, RoutedEventArgs e)
    {
        if (Chosen.Length == 0) return;
        _details = true;
        _showingKeys = true;
        Layout();
        Resume.Focus();
    }
    private void Resized(object sender, SizeChangedEventArgs e) { if (IsLoaded) Layout(); }
    internal void RefreshKeyHints() { if (IsLoaded) Layout(); }
    private void Layout()
    {
        if (!Narrow) _details = false;
        UpdateFacets();
        GroupButton.Content = Narrow ? $"{_group}  ▾" : $"Group: {_group}  ▾";
        Search.Tag = Narrow ? "Task, #tag or @agent" : "Find a task, directory, #tag, @agent or project:name";
        if (_showingKeys) Feedback.Text = _details ? "F2  Edit    Ctrl+D  Pin    Esc  Results" : Narrow
            ? "Enter  Resume    Space  Preview    F2  Edit" : $"Enter  Resume     Space  Preview     F2  Edit     {CollectionsKeys}  Collections     Ctrl+G  Group     Ctrl+S  Save search";
        ResultsWidth.Width = new GridLength(_details ? 0 : 1, GridUnitType.Star);
        DetailsWidth.Width = new GridLength(Narrow && !_details ? 0 : 1.03, GridUnitType.Star);
        Inspector.Visibility = Narrow && !_details ? Visibility.Collapsed : Visibility.Visible;
        Inspector.Margin = new Thickness(Narrow ? 0 : 14, 0, 0, 0);
        Results.Visibility = Tools.Visibility = FilterBar.Visibility = _details ? Visibility.Collapsed : Visibility.Visible;
        View.Visibility = Narrow ? Visibility.Visible : Visibility.Collapsed;
        _hub.UpdateBack();
    }

    internal bool BackToList()
    {
        if (!_details) return false;
        _details = false;
        Layout();
        Search.Focus();
        return true;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var browsing = Rows.IsKeyboardFocusWithin || Search.IsKeyboardFocusWithin;
        var collections = Main.CurrentSettings.Keys.AltFree ? e.Key == Key.F && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)
            : e.Key == Key.System && e.SystemKey == Key.C && Keyboard.Modifiers == ModifierKeys.Alt;
        if (collections && !_details) FilterClick(this, e);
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
