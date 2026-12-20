using System.Windows;
using System.Windows.Input;
using OverShell.Core.Shelf;

namespace OverShell.App.Chrome;

public partial class SavedOutputWindow : Window
{
    private readonly string _original;
    internal SavedOutputWindow(Window owner, SavedWork item, string text)
    {
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        TitleText.Text = item.Title;
        var capture = item.Output!;
        Detail.Text = $"Read only  ·  {capture.Kind}  ·  {capture.At.LocalDateTime:g}  ·  {capture.Characters:N0} characters{(capture.Truncated ? "  ·  older output trimmed" : "")}";
        Output.Text = _original = text;
        Loaded += (_, _) => { Output.ScrollToEnd(); Query.Focus(); };
    }

    // Only inspect visible saved text. PSReadLine history can include commands
    // from unrelated tabs; do not import it or invoke a shell to obtain history.
    private void PromptsClick(object sender, RoutedEventArgs e)
    {
        Output.Text = Prompts.IsChecked == true ? string.Join('\n', _original.Split('\n').Where(line =>
        {
            var prompt = line.TrimStart();
            if (prompt.StartsWith("PS ", StringComparison.OrdinalIgnoreCase)) prompt = prompt[3..];
            return prompt is [_, ':', '\\', ..] && prompt.IndexOf('>') is > 2 and var end && prompt[(end + 1)..].Trim().Length != 0;
        })) : _original;
        Output.Select(0, 0);
        Find(false, true);
        if (Output.Text.Length == 0) Status.Text = "No recognizable prompt lines in the saved text";
    }

    private void SearchChanged(object sender, RoutedEventArgs e) => Find(false, true);
    private void FindNext(object sender, RoutedEventArgs e) => Find(false);
    private void FindPrevious(object sender, RoutedEventArgs e) => Find(true);
    private void Find(bool reverse, bool reset = false)
    {
        var needle = Query.Text;
        if (needle.Length == 0) { Output.Select(0, 0); Status.Text = "Ctrl+F  Find     F3  Next     Ctrl+C  Copy selection     Esc  Close"; return; }
        var text = Output.Text;
        var index = reverse ? text.AsSpan(0, Output.SelectionStart).LastIndexOf(needle, StringComparison.OrdinalIgnoreCase)
            : text.IndexOf(needle, reset ? 0 : Output.SelectionStart + Output.SelectionLength, StringComparison.OrdinalIgnoreCase);
        if (index < 0) index = reverse ? text.LastIndexOf(needle, StringComparison.OrdinalIgnoreCase) : text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
        if (index < 0) { Status.Text = "No match"; Output.Select(0, 0); return; }
        Output.Select(index, needle.Length);
        var line = Output.GetLineIndexFromCharacterIndex(index);
        if (line >= 0) Output.ScrollToLine(line);
        Status.Text = $"Line {line + 1:N0}  ·  F3 next, Shift+F3 previous";
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Query.Focus(); Query.SelectAll(); }
        else if (e.Key == Key.F3 || e.Key == Key.Enter && Query.IsKeyboardFocused) Find(Keyboard.Modifiers == ModifierKeys.Shift);
        else return;
        e.Handled = true;
    }
}
