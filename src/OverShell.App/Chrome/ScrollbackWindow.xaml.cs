using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using OverShell.Core.Search;

namespace OverShell.App.Chrome;

/// <summary>Keyboard copy works on a stable snapshot, even if the original is flooding the screen.</summary>
internal partial class ScrollbackWindow : Window
{
    private readonly Func<bool, CancellationToken, Task<OutputSource[]>> _read;
    private readonly string _heading;
    private CancellationTokenSource? _capture, _filter;
    private OutputSource[] _sources = [];
    private OutputSource? _displayed;
    private bool _visual;
    internal string? Destination { get; private set; }

    public ScrollbackWindow(Window owner, string label, Func<bool, CancellationToken, Task<OutputSource[]>> read,
        bool all, bool regex, string query, bool matchCase, bool copy)
    {
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        _read = read;
        Heading.Text = _heading = copy ? $"Copy · {label}" : "Search scrollback";
        Across.IsChecked = all;
        Pattern.IsChecked = regex;
        MatchCase.IsChecked = matchCase;
        Query.Text = query;
        Loaded += (_, _) => { if (copy) Output.Focus(); else { Query.Focus(); Query.SelectAll(); } Refresh(); };
        Closed += (_, _) => { _capture?.Cancel(); _filter?.Cancel(); };
        Hint();
    }

    private void Hint() => Help.Text = _visual ? "SELECTING    h j k l or arrows to extend    ·    y  Copy    ·    v  Stop selecting" :
        "Ctrl+F  Find    ·    F3  Next    ·    F6  Select text    ·    Shift+arrows or v then h j k l    ·    Esc  Close";

    private void Fit(object? sender = null, SizeChangedEventArgs? e = null)
    {
        if (Results == null) return;
        var show = Results.Items.Count != 0 && (Across.IsChecked == true || Query.Text.Length != 0);
        var narrow = ActualWidth < 690;
        Results.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ResultsWidth.Width = !show || narrow ? new(0) : new(.7, GridUnitType.Star);
        ResultsHeight.Height = !show || !narrow ? new(0) : new(.6, GridUnitType.Star);
        Grid.SetColumn(Results, narrow ? 1 : 0);
        Grid.SetRow(Results, narrow ? 0 : 1);
        Results.Margin = narrow ? new(0, 0, 0, 8) : new(0, 0, 12, 0);
        if (show && Results.SelectedItem != null) Results.ScrollIntoView(Results.SelectedItem);
    }

    private void RefreshClick(object sender, RoutedEventArgs e) => Refresh();

    private async void Refresh()
    {
        _capture?.Cancel();
        _filter?.Cancel();
        Heading.Text = Across.IsChecked == true ? "Search all terminals" : _heading;
        using var operation = _capture = new CancellationTokenSource();
        Status.Text = "Reading scrollback…";
        Results.ItemsSource = null;
        _sources = [];
        Display(null);
        try
        {
            var fresh = await _read(Across.IsChecked == true, operation.Token);
            if (operation.IsCancellationRequested) return;
            _sources = fresh;
            Filter();
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        finally { if (ReferenceEquals(operation, _capture)) _capture = null; }
    }

    private async void Filter(object? sender = null, RoutedEventArgs? e = null)
    {
        if (!IsLoaded) return;
        _filter?.Cancel();
        using var operation = _filter = new CancellationTokenSource();
        var query = Query.Text;
        var regex = Pattern.IsChecked == true;
        var sensitive = MatchCase.IsChecked == true;
        var sources = _sources;
        try
        {
            if (query.Length == 0)
            {
                Results.ItemsSource = sources.Select(s => new OutputHit(s, 0, 0,
                    s.Text[Math.Max(0, s.Text.Length - 100)..].ReplaceLineEndings(" ").Trim())).ToArray();
                Status.Text = sources.Length == 0 ? "Scrollback unavailable" : $"Snapshot  ·  {sources.Length} terminal{(sources.Length == 1 ? "" : "s")}  ·  F5 refreshes";
            }
            else
            {
                await Task.Delay(90, operation.Token);
                var found = await Task.Run(() => OutputSearch.Find(sources, query, sensitive, regex, operation.Token), operation.Token);
                if (operation.IsCancellationRequested) return;
                Results.ItemsSource = found.Hits;
                var count = found.Hits.Length;
                Status.Text = found.Problem ?? (count == 0 ? "No matches" : $"{count}{(found.Limited ? "+" : "")} match{(count == 1 ? "" : "es")}  ·  {sources.Length} terminal{(sources.Length == 1 ? "" : "s")}");
            }
            if (sources.Any(s => s.Clipped)) Status.Text += "  ·  Older output trimmed";
            Results.SelectedIndex = Results.Items.Count == 0 ? -1 : 0;
            if (Results.SelectedIndex < 0) Display(null);
            Fit();
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        finally { if (ReferenceEquals(operation, _filter)) _filter = null; }
    }

    private void ChangeSelection(object sender, SelectionChangedEventArgs e) => Display(Results.SelectedItem as OutputHit);

    private void Display(OutputHit? hit)
    {
        _visual = false;
        Hint();
        Visit.IsEnabled = hit != null;
        if (_displayed != hit?.Source)
        {
            _displayed = hit?.Source;
            Source.Text = _displayed == null ? "" : $"{_displayed.Label}  ·  READ ONLY";
            Output.Text = _displayed?.Text ?? "";
        }
        if (hit is not { Length: > 0 }) { Output.CaretIndex = Output.Text.Length; Output.ScrollToEnd(); return; }
        Output.Select(hit.Index, hit.Length);
        var line = Output.GetLineIndexFromCharacterIndex(hit.Index);
        if (line >= 0) Output.ScrollToLine(Math.Max(0, line - 3));
    }

    private void Step(int delta)
    {
        var count = Results.Items.Count;
        if (count == 0) return;
        Results.SelectedIndex = (Results.SelectedIndex + delta + count) % count;
        Results.ScrollIntoView(Results.SelectedItem);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        if (e.Key == Key.Escape) Close();
        else if (modifiers == ModifierKeys.Control && e.Key == Key.F) { Query.Focus(); Query.SelectAll(); }
        else if (modifiers == ModifierKeys.Control && e.Key == Key.R) { Pattern.IsChecked = !Pattern.IsChecked; Filter(); }
        else if (e.Key == Key.F5) Refresh();
        else if (e.Key == Key.F6) { if (Output.IsKeyboardFocused) Query.Focus(); else Output.Focus(); }
        else if (e.Key == Key.F3 || Query.IsKeyboardFocused && e.Key == Key.Return) Step(shift ? -1 : 1);
        else if (Query.IsKeyboardFocused && e.Key is Key.Up or Key.Down) Step(e.Key == Key.Up ? -1 : 1);
        else if (Results.IsKeyboardFocusWithin && e.Key == Key.Return) VisitClick(this, e);
        else if (Output.IsKeyboardFocused && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            if (e.Key == Key.V) { _visual = !_visual; Hint(); }
            else if (e.Key is Key.Y or Key.Enter) CopyClick(this, e);
            else
            {
                var extend = _visual || shift;
                RoutedUICommand? movement = e.Key switch
                {
                    Key.H or Key.Left => extend ? EditingCommands.SelectLeftByCharacter : EditingCommands.MoveLeftByCharacter,
                    Key.L or Key.Right => extend ? EditingCommands.SelectRightByCharacter : EditingCommands.MoveRightByCharacter,
                    Key.J or Key.Down => extend ? EditingCommands.SelectDownByLine : EditingCommands.MoveDownByLine,
                    Key.K or Key.Up => extend ? EditingCommands.SelectUpByLine : EditingCommands.MoveUpByLine,
                    Key.B => extend ? EditingCommands.SelectLeftByWord : EditingCommands.MoveLeftByWord,
                    Key.W => extend ? EditingCommands.SelectRightByWord : EditingCommands.MoveRightByWord,
                    _ => null
                };
                if (movement == null) return;
                movement.Execute(null, Output);
            }
        }
        else return;
        e.Handled = true;
    }

    private void SelectionChanged(object sender, RoutedEventArgs e) { if (Copy != null) Copy.IsEnabled = Output.SelectionLength != 0; }
    private void VisitClick(object sender, RoutedEventArgs e) { if (_displayed != null) { Destination = _displayed.Id; Close(); } }
    private async void CopyClick(object sender, RoutedEventArgs e)
    {
        var text = Output.SelectedText;
        if (text.Length == 0) return;
        try
        {
            await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(text); return true; });
            Status.Text = $"Copied {text.Length:N0} characters";
        }
        catch (System.Runtime.InteropServices.ExternalException) { Status.Text = "Clipboard busy. Try again."; }
    }
}
