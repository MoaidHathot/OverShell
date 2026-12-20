using System.Windows;
using System.Windows.Controls;

namespace OverShell.App.Chrome;

public partial class RecoveryNotice : UserControl
{
    internal RecoveryNotice(string instance, string command, bool temporary)
    {
        InitializeComponent();
        Heading.Text = $"{instance} disconnected  ·  Input disabled";
        Copy.ToolTip = command;
        Review.Visibility = temporary ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void Update(string message, bool retrying, bool busy)
    {
        Status.Text = message;
        Status.SetResourceReference(TextBlock.ForegroundProperty, retrying ? "State.Reconnecting" : "Text.Support");
        Retry.Content = retrying ? "Stop retrying" : "Retry live connection";
        Retry.IsEnabled = !busy;
    }
}
