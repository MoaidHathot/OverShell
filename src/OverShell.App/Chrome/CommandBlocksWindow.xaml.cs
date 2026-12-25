using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Tabs;

namespace OverShell.App.Chrome;

internal partial class CommandBlocksWindow : Window
{
    private readonly CommandJournal _journal;
    private readonly string _source;
    internal CommandBlock? AskAbout { get; private set; }
    internal CommandBlocksWindow(Window owner, CommandJournal journal, string source, bool all)
    {
        InitializeComponent();
        _journal = journal;
        _source = source;
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        AllTabs.IsChecked = all;
        Loaded += (_, _) => { Refresh(); Query.Focus(); };
    }

    private void Fit(object sender, SizeChangedEventArgs args)
    {
        if (Rows == null) return;
        var narrow = ActualWidth < 680;
        ListWidth.Width = narrow ? new(0) : new(.85, GridUnitType.Star);
        ListHeight.Height = narrow ? new(.8, GridUnitType.Star) : new(0);
        Grid.SetColumn(Rows, narrow ? 1 : 0);
        Grid.SetRow(Rows, narrow ? 0 : 1);
        Rows.Margin = narrow ? new(0, 0, 0, 8) : new(0, 0, 12, 0);
    }

    private void Changed(object sender, RoutedEventArgs e) => Refresh();
    internal void Refresh()
    {
        if (!IsLoaded) return;
        var before = Rows.SelectedItem as CommandBlock;
        var filter = Query.Text.Trim();
        bool Has(string text) => text.Contains(filter, StringComparison.OrdinalIgnoreCase);
        var results = _journal.Items.Where(b => (AllTabs.IsChecked == true || b.TabId == _source) &&
            (Failures.IsChecked != true || b.Failed) && (Long.IsChecked != true || b.Duration.TotalSeconds >= 5) &&
            (filter.Length == 0 || Has(b.Command) || Has(b.Label) || Has(b.Directory) || Has(b.Status) || Has($"exit {b.ExitCode}") || Has(b.Output))).ToArray();
        Rows.ItemsSource = results;
        var any = results.Length != 0;
        Rows.Visibility = Panel.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        Rows.SelectedItem = before != null && results.Contains(before) ? before : results.FirstOrDefault();
        if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
        ShowResult();
        Status.Text = $"{results.Length} of {_journal.Count}  ·  In memory  ·  ↑ ↓  Browse    Enter  Select output    Esc  Close";
    }

    private void Selected(object sender, SelectionChangedEventArgs e) => ShowResult();
    private void ShowResult()
    {
        var item = Rows.SelectedItem as CommandBlock;
        Ask.IsEnabled = item?.Failed == true;
        CopyCommand.IsEnabled = item != null;
        CopyOutput.IsEnabled = !string.IsNullOrEmpty(item?.Output);
        Details.Text = item == null ? "" : $"{item.Status}  ·  {item.Elapsed}  ·  {item.Time}{(item.Clipped ? "  ·  Output trimmed" : "")}";
        Folder.ToolTip = Folder.Text = item?.Directory ?? "";
        Command.Text = item?.Command ?? "";
        Output.Text = item == null ? "" : item.Output.Length == 0 ? "No output" : item.Output;
        Output.ScrollToHome();
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Query.Focus(); Query.SelectAll(); }
        else if (e.Key == Key.Return && (Query.IsKeyboardFocused || Rows.IsKeyboardFocusWithin)) Output.Focus();
        else if (Query.IsKeyboardFocused && e.Key is Key.Up or Key.Down && Rows.Items.Count > 0)
        {
            Rows.SelectedIndex = Math.Clamp(Rows.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Rows.Items.Count - 1);
            Rows.ScrollIntoView(Rows.SelectedItem);
        }
        else return;
        e.Handled = true;
    }

    private void AskClick(object sender, RoutedEventArgs args)
    {
        if (Rows.SelectedItem is not CommandBlock { Failed: true } item) return;
        AskAbout = item;
        Close();
    }
    private void ClearClick(object sender, RoutedEventArgs args) { _journal.Clear(); Refresh(); }
    private async void CopyClick(object sender, RoutedEventArgs args)
    {
        if (Rows.SelectedItem is not CommandBlock block) return;
        var text = sender == CopyCommand ? block.Command : block.Output;
        if (text.Length == 0) return;
        try
        {
            await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(text); return true; });
            Status.Text = sender == CopyCommand ? "Command copied" : "Retained output copied";
        }
        catch (System.Runtime.InteropServices.ExternalException) { Status.Text = "Clipboard busy. Try again."; }
    }
}
