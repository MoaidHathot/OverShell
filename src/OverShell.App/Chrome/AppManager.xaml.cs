using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Blocks;

namespace OverShell.App.Chrome;

public partial class AppManager : Window
{
    internal sealed record Entry(string Id, string Name, string Symbol, string Host, string Status, string Description, bool Mode,
        string? Shortcut, string? File, bool Provides = false, Dictionary<string, IntentInput>? Fields = null)
    {
        public bool Script => File?.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) == true;
        public string Origin => File == null ? "Bundled app" : File.StartsWith("plugin:") ? File : (System.IO.Path.IsPathFullyQualified(File) ? "Personal" : "Bundled") +
            "  ·  " + System.IO.Path.GetFileName(File);
    }
    private readonly IReadOnlyList<Entry> _entries;
    private readonly Action<string, Entry?> _action;
    internal AppManager(Window owner, IReadOnlyList<Entry> entries, Action<string, Entry?> action)
    {
        _action = action; _entries = entries; Owner = owner;
        InitializeComponent();
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Summary.Text = $"{entries.Count(e => !e.Mode)} apps   ·   {entries.Count(e => e.Mode)} modes   ·   Yours to remix.";
        Loaded += (_, _) => { Refresh(); Search.Focus(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Search.Focus(); Search.SelectAll(); e.Handled = true; }
            if (e.Key is Key.Down or Key.Up && Search.IsKeyboardFocusWithin && Items.Items.Count > 0)
            {
                Items.SelectedIndex = Math.Clamp(Items.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Items.Items.Count - 1);
                Items.ScrollIntoView(Items.SelectedItem); e.Handled = true;
            }
        };
    }
    private void Refresh()
    {
        var words = Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Items.ItemsSource = _entries.Where(e => words.All(w => $"{e.Id} {e.Name} {e.Host} {e.Description} {e.Origin}".Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        Items.SelectedIndex = Items.Items.Count > 0 ? 0 : -1;
        Detail.Visibility = Items.SelectedItem == null ? Visibility.Hidden : Visibility.Visible;
        Empty.Visibility = Items.SelectedItem == null ? Visibility.Visible : Visibility.Collapsed;
        if (Items.SelectedItem != null) Items.ScrollIntoView(Items.SelectedItem);
    }
    private void SearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Refresh(); }
    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Items.SelectedItem is not Entry entry) return;
        Detail.DataContext = entry;
        DetailScroll.ScrollToTop();
        LaunchButton.IsEnabled = entry.Status != "Unavailable";
        LaunchButton.Content = entry.Mode ? "Run" : "Launch";
        DefaultButton.Visibility = entry.Provides ? Visibility.Visible : Visibility.Collapsed;
        PlaceButton.Visibility = ReuseButton.Visibility = entry.Script ? Visibility.Collapsed : Visibility.Visible;
        InputInfo.Visibility = ConfigureButton.Visibility = entry.Fields?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AppActions.Visibility = entry.Mode ? Visibility.Collapsed : Visibility.Visible;
        Hint.Text = entry.Status == "Unavailable" ? "Check the executable or provider with overshell doctor apps." : "Enter to launch  ·  Esc to close";
    }
    private void Run(string action)
    {
        var item = Items.SelectedItem as Entry;
        if (action is not ("add" or "mode") && item == null || action == "launch" && !LaunchButton.IsEnabled) return;
        Close();
        Dispatcher.BeginInvoke(() => _action(action, item));
    }
    private void Add(object sender, RoutedEventArgs e) => Run("add");
    private void AddMode(object sender, RoutedEventArgs e) => Run("mode");
    private void RunWith(object sender, RoutedEventArgs e) => Run("with");
    private void Launch(object sender, RoutedEventArgs e)
    {
        if (sender == Items && e.OriginalSource is DependencyObject hit && ItemsControl.ContainerFromElement(Items, hit) is not ListBoxItem) return;
        Run("launch");
    }
    private void Edit(object sender, RoutedEventArgs e) => Run("edit");
    private void Shortcut(object sender, RoutedEventArgs e) => Run("shortcut");
    private void DefaultProvider(object sender, RoutedEventArgs e) => Run("default");
    private void Placement(object sender, RoutedEventArgs e) => Run("placement");
    private void Reuse(object sender, RoutedEventArgs e) => Run("reuse");
}
