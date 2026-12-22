using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.App.Extensions;
using OverShell.Core.Input;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>Show the actual dispatcher map, not a second list of defaults. The display
/// intentionally never serializes command arguments, which can contain prompts.</summary>
public partial class ShortcutMap : Window
{
    internal sealed record Row(string Title, string Id, string Category, string Origin, string Keys,
        string Detail, bool Workspace, bool Herd, bool Custom, bool UsesAlt, bool Problem, bool Stay)
    {
        public string[] Caps => Keys.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        public string Subtitle => Id + (Stay ? "   ·   Repeat" : "");
        public string AccessibleName => $"{Title}, {Keys}, {Origin}";
        public string SearchText => $"{Title} {Id} {Category} {Origin} {Keys} {Detail} {(Workspace ? "<leader>" : Herd ? "<herd>" : "")}";
    }

    private readonly MainWindow _main;
    private readonly List<Row> _entries = [];
    private bool _queued;

    internal ShortcutMap(MainWindow main, Window owner)
    {
        _main = main;
        Owner = owner;
        InitializeComponent();
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        SizeChanged += (_, _) =>
        {
            Rows.Tag = ActualWidth < 675 ? "compact" : null;
            DockPanel.SetDock(Leaders, ActualWidth < 675 ? Dock.Top : Dock.Right);
        };
        Loaded += (_, _) => { Refresh(); Search.Focus(); };
        main.Shell.Keys.MapChanged += QueueRefresh;
        Closed += (_, _) => main.Shell.Keys.MapChanged -= QueueRefresh;
    }

    private void QueueRefresh()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; if (IsVisible) Refresh(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Refresh()
    {
        var map = _main.Keybindings;
        var profile = map.Profile;
        _entries.Clear();
        AltFree.IsChecked = profile.AltFree;
        Vim.IsChecked = profile.VimNavigation;
        Leader.Content = $"Workspace   {profile.Leader}";
        HerdLeader.Content = $"Herd   {profile.Herd}";

        void Add(KeySequence keys, string id, string source, bool stay, string? problem = null)
        {
            var command = _main.Commands.Find(id);
            if (command == null) problem ??= "No command with this ID is currently registered.";
            var workspace = keys.Length > 1 && keys.First == profile.Leader;
            var herd = keys.Length > 1 && keys.First == profile.Herd;
            var origin = source switch
            {
                "defaults" => "Built-in", "extensions" => "Extension", "runtime" => "Live tab", "keybindings.jsonc" => "Personal",
                "workspace.apps" => "Settings", "workspace.modes" => "Mode", _ => source
            };
            var detail = problem ?? command?.Description ?? command?.Category ?? id;
            if (stay) detail += " · Repeat without the leader. Esc exits.";
            _entries.Add(new(command?.Title ?? id, id, command?.Category ?? "", problem == null ? origin : "Check binding",
                keys.ToString(), detail, workspace, herd, source is "runtime" or "keybindings.jsonc" or "workspace.apps" or "workspace.modes" or "Global tab",
                keys.Chords.Any(k => k.Modifiers.HasFlag(ChordModifiers.Alt)), problem != null, stay));
        }
        foreach (var binding in map.Bindings.Values)
            Add(binding.Keys, binding.Command, binding.Source, binding.Stay, map.Shadowed.GetValueOrDefault(binding.Keys));
        foreach (var item in _main.RuntimeShortcuts.Where(i => i.Global))
            if (KeySequence.TryParse(item.Binding.Keys, out var sequence))
                Add(sequence, item.Binding.Command!, "Global tab", false, _main.RegisteredShortcut(item.Id) ? null : "Windows has not registered this global shortcut.");
        var summon = _main.Extensions.Loaded.OfType<SummonExtension>().FirstOrDefault();
        void Issue(string problem) => _entries.Add(new("Shortcut configuration", problem, "Settings", "Issue", "", problem, false, false, false, false, true, false));
        if (summon != null && KeyChord.TryParse(_main.Shell.ExtensionSettings<SummonExtension.SummonSettings>(summon.Id).Keys, out var hotkey))
            Add(new(hotkey), "window.summon", "Global", false, summon.RegistrationError);
        else if (summon?.RegistrationError is { } error) Issue(error);
        foreach (var problem in map.Problems.Except(map.Shadowed.Values)) Issue(problem);
        var issues = _entries.Count(e => e.Problem);
        Issues.Content = issues > 0 ? $"Issues  {issues}" : "Issues";
        Issues.SetResourceReference(ForegroundProperty, issues > 0 ? "State.Warning" : "Text.Support");
        Alt.Content = $"Uses Alt  {_entries.Count(e => e.UsesAlt)}";
        Filter();
    }

    private void FilterChanged(object sender, RoutedEventArgs e) { if (IsLoaded) Filter(); }

    private void Filter()
    {
        var query = _main.Keybindings.Profile.TryParse(Search.Text, out var keys) && (Search.Text.Contains('+') || Search.Text.StartsWith('<'))
            ? keys.ToString() : Search.Text;
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var previous = Rows.SelectedItem as Row;
        var visible = _entries.Where(e => (All.IsChecked == true || Workspace.IsChecked == true && e.Workspace ||
            Herd.IsChecked == true && e.Herd || Alt.IsChecked == true && e.UsesAlt || Custom.IsChecked == true && e.Custom ||
            Issues.IsChecked == true && e.Problem) && words.All(w => e.SearchText.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(e => e.Id.Equals(query, StringComparison.OrdinalIgnoreCase) || e.Keys.Equals(query, StringComparison.OrdinalIgnoreCase))
            .ThenBy(e => e.Category).ThenBy(e => e.Title).ThenBy(e => e.Keys).ToList();
        Rows.ItemsSource = visible;
        Rows.SelectedItem = visible.FirstOrDefault(r => r.Id == previous?.Id && r.Keys == previous.Keys) ?? visible.FirstOrDefault();
        if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
        Summary.Text = $"{visible.Count} of {_entries.Count}   ·   Press the keycaps in order   ·   Esc to close";
        Empty.Text = Issues.IsChecked == true ? "No matching shortcut issues." : "No shortcuts match. Try a command ID or a key.";
        Empty.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateDetail();
    }

    private void Selected(object sender, SelectionChangedEventArgs e) => UpdateDetail();
    private void UpdateDetail()
    {
        var selected = Rows.SelectedItem as Row;
        Copy.IsEnabled = selected?.Keys.Length > 0;
        Detail.Text = selected?.Detail ?? "Ctrl+F to search  ·  ↑ ↓ to browse";
        Detail.ToolTip = Detail.Text;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Search.Focus(); Search.SelectAll(); }
        else if (e.Key is Key.Down or Key.Up && Search.IsKeyboardFocusWithin && Rows.Items.Count > 0)
        {
            Rows.SelectedIndex = Math.Clamp(Rows.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Rows.Items.Count - 1);
            Rows.ScrollIntoView(Rows.SelectedItem);
        }
        else if (e.Key == Key.Enter && (Rows.IsKeyboardFocusWithin || Search.IsKeyboardFocusWithin)) CopyKeys(this, e);
        else return;
        e.Handled = true;
    }

    private async void CopyKeys(object sender, RoutedEventArgs e)
    {
        if (Rows.SelectedItem is not Row { Keys.Length: > 0 } row) return;
        try
        {
            await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(row.Keys); return true; });
            Detail.Text = $"Copied  ·  {row.Keys}";
        }
        catch (System.Runtime.InteropServices.ExternalException) { Detail.Text = "Clipboard busy. Try copying again."; }
    }

    private void ChangeOption(object sender, RoutedEventArgs e)
    {
        var check = (CheckBox)sender;
        var knob = SettingsCatalog.Find(check == Vim ? "keys.vimNavigation" : "keys.altFree")!;
        if (!_main.ApplySetting(knob, check.IsChecked == true ? "true" : "false"))
        {
            check.IsChecked = check.IsChecked != true;
            Detail.Text = "Could not save the setting. Check settings.jsonc.";
        }
        else Detail.Text = "Saved · updating shortcuts…";
    }

    private void Edit(object sender, RoutedEventArgs e) => _main.Commands.TryExecute("settings.editKeys");
    private void ChangeLeader(object sender, RoutedEventArgs e)
    {
        var command = sender == Leader ? "settings.set.keys.leader" : "settings.set.extensions.herd.mode.leader";
        Close();
        Dispatcher.BeginInvoke(() => _main.Commands.TryExecute(command), System.Windows.Threading.DispatcherPriority.Input);
    }
}
