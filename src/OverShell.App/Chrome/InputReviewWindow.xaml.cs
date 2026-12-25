using System.Windows;
using System.Windows.Input;
using OverShell.App.Input;

namespace OverShell.App.Chrome;

internal partial class InputReviewWindow : Window
{
    private readonly TaskCompletionSource<bool> _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _approved;

    internal InputReviewWindow(Window owner, TerminalTab tab, string text, string consequence, bool paste = false)
    {
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Kicker.Text = paste ? "CLIPBOARD" : "WORKSPACE CONTROL";
        Heading.Text = paste ? "Paste into this terminal?" : "Allow input in this terminal?";
        Destination.ToolTip = Destination.Text = $"{tab.Label}  ·  {tab.WorkingDirectory}";
        Preview.Text = text.Length <= 65536 ? text : text[..32768] + "\n… preview shortened …\n" + text[^32768..];
        Explanation.Text = consequence;
        if (paste) Allow.Content = "Paste";
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closed += (_, _) => _decision.TrySetResult(_approved);
        Activated += (_, _) => { if (!IsKeyboardFocusWithin) Reject.Focus(); };
    }

    private void AllowClick(object sender, RoutedEventArgs e) { _approved = true; Close(); }
    private void CancelClick(object sender, RoutedEventArgs e) => Close();

    internal async Task<bool> AskAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ShowActivated = false;
        Show();
        try { return await _decision.Task.WaitAsync(token); }
        finally { if (IsVisible) Close(); }
    }

    internal bool ConfirmPaste() { ShowDialog(); return _approved; }
}
