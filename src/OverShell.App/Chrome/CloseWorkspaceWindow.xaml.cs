using System.Windows;
using System.Windows.Input;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

public partial class CloseWorkspaceWindow : Window
{
    internal WindowCloseAction? Choice { get; private set; }
    internal CloseWorkspaceWindow(MainWindow owner, string name, int tabs, int working, int waiting, bool temporary)
    {
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        Heading.Text = $"Close {name}?";
        Summary.Text = $"{tabs} terminal{(tabs == 1 ? "" : "s")}  ·  {working} agent{(working == 1 ? "" : "s")} working  ·  {waiting} waiting for input";
        if (!owner.CurrentSettings.Notifications.TrayIcon) ReconnectHint.Text = "Reconnect from the workspace switcher.";
        Hint.Text = $"Change later: {owner.HintFor("palette.commands") ?? "Command palette"} → Close behavior for this workspace";
        if (temporary) Remember.Visibility = Hint.Visibility = Visibility.Collapsed;
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Loaded += (_, _) => HideAction.Focus();
    }

    private void Decide(object sender, RoutedEventArgs e)
    {
        Choice = sender == EndAction ? WindowCloseAction.Terminate : WindowCloseAction.Disconnect;
        Close();
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.H: Decide(HideAction, e); break;
            case Key.E or Key.Down: EndAction.Focus(); break;
            case Key.Up: HideAction.Focus(); break;
            case Key.Return when EndAction.IsKeyboardFocused: Decide(EndAction, e); break;
            case Key.Return when HideAction.IsKeyboardFocused: Decide(HideAction, e); break;
            default: return;
        }
        e.Handled = true;
    }
}
