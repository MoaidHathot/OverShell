using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Search;
using OverShell.Core.Tabs;

namespace OverShell.App.Chrome;

/// <summary>Selection is a snapshot of live IDs. Filtering and cursor movement
/// never change it. The controller rechecks the whole selection before moving.</summary>
public partial class MoveTabsWindow : Window
{
    private sealed class Row(TerminalTab tab, string hint, bool marked) : INotifyPropertyChanged
    {
        public string Id { get; } = tab.Id;
        public string Hint { get; } = hint;
        public string Title { get; } = tab.DisplayLabel;
        public string Detail { get; } = string.Join("  ·  ", new[] { tab.Group, tab.Profile.Name, tab.WorkingDirectory ?? tab.Project }.Where(s => !string.IsNullOrWhiteSpace(s)));
        public string State { get; } = tab.IsAgent ? tab.StateText : tab.Detached ? "Tear-off" : tab.Floating ? "Floating" : "";
        public string Keywords { get; } = $"{tab.Alias} {tab.Project} {tab.Label}";
        public string Tooltip => $"{Title}\n{Detail}\n{Id}";
        public bool Marked
        {
            get => marked;
            set { marked = value; PropertyChanged?.Invoke(this, new(nameof(Marked))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public override string ToString() => $"{Hint} · {Title} · {(Marked ? "selected" : "not selected")}";
    }

    private readonly Row[] _tabs;
    private Row[] _visible = [];
    internal string[]? Selection { get; private set; }

    internal MoveTabsWindow(string source, TerminalTab[] tabs, string? active, bool saving = false)
    {
        InitializeComponent();
        SourceTitle.Text = $"From {source}  ·  Select the terminals to move together";
        if (saving)
        {
            Heading.Text = "Save tabs for later";
            SourceTitle.Text = $"From {source}  ·  Select the terminals to save together";
            Title = Heading.Text + " — OverShell";
            Next.Content = "Continue →";
            System.Windows.Automation.AutomationProperties.SetName(Rows, "Tabs to save");
        }
        var hints = TabHints.Assign(tabs.Select(t => t.Id).ToArray());
        _tabs = tabs.Select((t, i) => new Row(t, hints[i].Text, t.Id == active)).ToArray();
        Loaded += (_, _) => { Render(active); FocusRow(); };
    }

    private void Filter(object sender, TextChangedEventArgs e) { if (IsLoaded) Render((Rows.SelectedItem as Row)?.Id); }
    private void Render(string? current)
    {
        var query = Search.Text.Trim();
        _visible = _tabs.Where(t => FuzzyMatcher.Score(query, t.Title, t.Detail, t.Keywords, t.State) is not null).ToArray();
        WorkspaceLists.Replace(Rows, _visible, null, t => t.Id == current, false);
        UpdateCount();
    }

    private void UpdateCount()
    {
        var count = _tabs.Count(t => t.Marked);
        Count.Text = $"{count} of {_tabs.Length} selected";
        Next.IsEnabled = count != 0;
        Empty.Visibility = _visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectShown.IsEnabled = _visible.Length != 0;
        var clear = _visible.Length != 0 && _visible.All(t => t.Marked);
        SelectShown.Content = _visible.Length == _tabs.Length ? clear ? "Clear all" : "Select all" : clear ? "Clear shown" : "Select shown";
    }

    private void FocusRow()
    {
        if (Rows.SelectedItem is not Row current) return;
        Rows.ScrollIntoView(current);
        Rows.UpdateLayout();
        if (Rows.ItemContainerGenerator.ContainerFromItem(current) is ListBoxItem item) item.Focus();
    }

    private void PickRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject node || ItemsControl.ContainerFromElement(Rows, node) is not ListBoxItem { Content: Row row }) return;
        e.Handled = true;
        Rows.SelectedItem = row;
        FocusRow();
        row.Marked = !row.Marked;
        UpdateCount();
    }

    private void ToggleShown(object sender, RoutedEventArgs e)
    {
        var mark = !_visible.All(t => t.Marked);
        foreach (var tab in _visible) tab.Marked = mark;
        UpdateCount();
    }

    private void Continue(object sender, RoutedEventArgs e)
    {
        if (!Next.IsEnabled) return;
        Selection = _tabs.Where(t => t.Marked).Select(t => t.Id).ToArray();
        Close();
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Search.Focus(); Search.SelectAll(); }
        else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control && Rows.IsKeyboardFocusWithin) ToggleShown(sender, e);
        else if (e.Key == Key.Space && Rows.IsKeyboardFocusWithin && Rows.SelectedItem is Row row)
        {
            if (!e.IsRepeat) { row.Marked = !row.Marked; UpdateCount(); }
        }
        else if (e.Key is Key.Down or Key.Up && Search.IsKeyboardFocusWithin) FocusRow();
        else if (e.Key == Key.Return && (Rows.IsKeyboardFocusWithin || Search.IsKeyboardFocusWithin)) Continue(sender, e);
        else if (e.Key == Key.Escape) Close();
        else return;
        e.Handled = true;
    }
}
