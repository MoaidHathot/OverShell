using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Integrations;

namespace OverShell.App.Chrome;

internal partial class ClientActivityWindow : Window
{
    private readonly ClientActivity _activity;
    internal ClientActivityWindow(Window owner, ClientActivity activity)
    {
        _activity = activity;
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Loaded += (_, _) => { Refresh(); Query.Focus(); };
    }

    internal void Refresh()
    {
        if (!IsLoaded) return;
        var selected = Rows.SelectedItem as ClientAction;
        bool Match(string s) => s.Contains(Query.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        var items = _activity.Items.Where(x => Match(x.Heading) || Match(x.Tab) || Match(x.Detail)).ToList();
        Rows.ItemsSource = items;
        Rows.SelectedItem = selected != null && items.Contains(selected) ? selected : items.FirstOrDefault();
        Status.Text = items.Count == 0 ? "No matching actions" : $"{items.Count} of {_activity.Items.Count}  ·  ↑ ↓  Browse    Esc  Close";
    }

    private void Inspect(object sender, SelectionChangedEventArgs e) => Detail.Text = (Rows.SelectedItem as ClientAction)?.Detail ?? "";
    private void Filter(object sender, RoutedEventArgs e) => Refresh();
    private void ClearClick(object sender, RoutedEventArgs e) { _activity.Clear(); Refresh(); }
    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (Query.IsKeyboardFocused && e.Key is Key.Up or Key.Down && Rows.Items.Count != 0)
        {
            Rows.SelectedIndex = Math.Clamp(Rows.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Rows.Items.Count - 1);
            Rows.ScrollIntoView(Rows.SelectedItem);
        }
        else return;
        e.Handled = true;
    }
}
