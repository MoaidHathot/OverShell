using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Plugins;

namespace OverShell.App.Chrome;

internal partial class PluginManager : Window
{
    private readonly PluginStore _store;
    private readonly CancellationTokenSource _closing = new();
    private bool _busy;
    private InstalledPlugin? Selected => Items.SelectedItem as InstalledPlugin;

    internal PluginManager(Window owner, PluginStore store, PluginSet plugins, string? id, bool install)
    {
        _store = store;
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        SizeChanged += (_, _) => Selection();
        Closing += (_, _) => _closing.Cancel();
        Loaded += (_, _) =>
        {
            Refresh(plugins, id);
            if (install || Items.Items.Count == 0) AddClick(this, new());
            else Items.Focus();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { if (Install.IsVisible && !_busy) AddClick(this, new()); else Close(); }
            else if (e.Key == Key.Enter && (Source.IsKeyboardFocused || Revision.IsKeyboardFocused)) InstallClick(this, new());
            else if (e.Key == Key.Enter && Items.IsKeyboardFocusWithin && Update.IsEnabled) UpdateClick(this, new());
            else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && !Install.IsVisible) AddClick(this, new());
            else return;
            e.Handled = true;
        };
    }

    internal void Refresh(PluginSet plugins, string? id = null)
    {
        id ??= Selected?.Id;
        Items.ItemsSource = plugins.All;
        Items.SelectedItem = plugins.All.FirstOrDefault(p => p.Id == id) ?? plugins.All.FirstOrDefault();
        Summary.Text = $"{plugins.Active.Count()} ready   ·   {plugins.All.Count(p => p.Status == "Needs review")} to review   ·   {plugins.All.Count(p => p.Status == "Disabled")} disabled";
        Empty.Visibility = Items.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Selection();
    }

    private void SelectItem(object sender, SelectionChangedEventArgs e) => Selection();
    private void Selection()
    {
        Actions.Visibility = Selected == null ? Visibility.Collapsed : Visibility.Visible;
        Detail.Visibility = Selected != null && ActualHeight >= 500 && !Install.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        if (Selected is not { } item) return;
        Description.Text = item.Problem ?? item.Package?.Manifest().Description ?? item.Title;
        Contributions.Text = item.Package is not { } package ? item.Spec?.Location ?? "Check the declaration" :
            string.Join("  ·  ", package.Index.Values.SelectMany(i => i.Commands).Select(c => c.Title + (c.Keys != null ? $"  {c.Keys}" : ""))
                .Concat(package.Index.Values.SelectMany(i => i.Events)).Concat(package.Files.Keys.Where(f => f != "plugin.jsonc" && f.EndsWith(".jsonc"))));
        Update.Content = item.Status == "Needs review" ? "Review and install…" : "Update…";
        Toggle.Content = item.Spec?.Enabled == false ? "Enable" : "Disable";
        Toggle.IsEnabled = item.Spec != null;
        ViewCode.IsEnabled = item.Package != null;
        Update.IsEnabled = item.Spec?.Enabled == true;
        Rollback.IsEnabled = Update.IsEnabled && _store.CanRollback(item.Id);
    }

    private void AddClick(object sender, RoutedEventArgs args)
    {
        Install.Visibility = Install.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Add.Content = Install.Visibility == Visibility.Visible ? "Cancel" : "+  Install…";
        Selection();
        if (Install.Visibility == Visibility.Visible) Source.Focus(); else Items.Focus();
    }
    private void InstallClick(object sender, RoutedEventArgs args)
    {
        var source = Source.Text.Trim(); var revision = Revision.Text.Trim();
        if (source.Length == 0) { Source.Focus(); return; }
        Review(() => _store.InstallAsync(source, revision.Length == 0 ? null : revision, _closing.Token));
    }
    private void UpdateClick(object sender, RoutedEventArgs args)
    {
        if (Selected is { } p) Review(() => _store.PrepareAsync(p.Id, p.Status == "Needs review" ? "sync" : "update", _closing.Token));
    }
    private void RollbackClick(object sender, RoutedEventArgs args)
    {
        if (Selected is { } p) Review(() => _store.PrepareAsync(p.Id, "rollback", _closing.Token));
    }
    private void ToggleClick(object sender, RoutedEventArgs args)
    {
        if (Selected is { Spec: { } spec } p) Work(() => { _store.Configure(p.Id, !spec.Enabled); return p.Id; });
    }
    private void EditClick(object sender, RoutedEventArgs args)
    {
        if (Selected is { } p) try { Process.Start(new ProcessStartInfo(_store.Definition(p.Id)) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Message.Text = ex.Message; }
    }
    private void ViewClick(object sender, RoutedEventArgs args)
    {
        if (Selected is { Package: { } package, Spec: { } spec } p)
            new PluginReviewWindow(this, new(p.Id, spec, package, null, null, null), readOnly: true).ShowDialog();
    }
    private void RemoveClick(object sender, RoutedEventArgs args)
    {
        if (Selected is { } p && new SessionPrompt(this, $"Remove {p.Id}?", "Delete this declaration, including your options. The original source folder is kept.",
            _store.Definition(p.Id), "Remove", destructive: true).Ask() == SessionChoice.Proceed)
            Work(() => { _store.Remove(p.Id); return null; });
    }
    private void Review(Func<Task<PluginReview>> fetch) => Work(null, fetch);

    private async void Work(Func<string?>? change, Func<Task<PluginReview>>? fetch = null)
    {
        if (_busy) return;
        _busy = true;
        Add.IsEnabled = Install.IsEnabled = Actions.IsEnabled = false;
        try
        {
            string? id;
            if (fetch == null) id = await Task.Run(change!);
            else
            {
                Message.Text = "Reading package…";
                var review = await Task.Run(fetch, _closing.Token);
                if (_closing.IsCancellationRequested) return;
                if (review.Package.Pin == review.Previous?.Pin) { Message.Text = "Already at this revision."; return; }
                if (new PluginReviewWindow(this, review).ShowDialog() != true) { Message.Text = "Review cancelled."; return; }
                await Task.Run(() => _store.Accept(review));
                id = review.Id;
                if (Install.IsVisible) { Source.Clear(); Revision.Clear(); AddClick(this, new()); }
            }
            Refresh(await Task.Run(_store.Discover), id);
            Message.Text = "Saved · Changes apply to windows using this configuration.";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Message.ToolTip = Message.Text = e.Message; }
        finally { _busy = false; Add.IsEnabled = Install.IsEnabled = Actions.IsEnabled = true; }
    }
}
