using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using OverShell.App.Input;
using OverShell.Core.Integrations;

namespace OverShell.App.Chrome;

public partial class ConnectAiWindow : Window
{
    private readonly Func<bool> _available;
    private CancellationTokenSource? _pending;

    internal ConnectAiWindow(Window owner, string searchPath, Func<bool> available)
    {
        _available = available;
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Agents.ItemsSource = McpRegistration.Discover(Path.Combine(AppContext.BaseDirectory, "OverShell.exe"), searchPath);
        Agents.SelectedIndex = 0;
        Loaded += (_, _) =>
        {
            AppIcon.Apply(Mark, 40);
            (Agents.ItemContainerGenerator.ContainerFromIndex(Agents.SelectedIndex) as ListBoxItem)?.Focus();
        };
        Closed += (_, _) => _pending?.Cancel();
    }

    private void SelectClient(object sender, SelectionChangedEventArgs e)
    {
        if (Agents.SelectedItem is not McpRegistration client) return;
        Preview.Text = client.Command;
        Setup.IsEnabled = client.Executable != null && _available();
        Status.Text = !_available() ? "Enable endpoint.control and blocks.allowControl to use workspace tools."
            : client.Executable == null ? $"If {client.Id} works in PowerShell, copy the command and run it there. After installing a client, reopen this dialog."
            : "After setup, ask: “Which OverShell modes can I use?”";
    }

    private async void CopyClick(object sender, RoutedEventArgs e)
    {
        var text = Preview.Text;
        try
        {
            await ClipboardAccess.RetryAsync(() => { Clipboard.SetText(text); return true; });
            if (Preview.Text == text) Status.Text = "Copied. Run the command in PowerShell to configure this client.";
        }
        catch (ExternalException) { Preview.Focus(); Preview.SelectAll(); Status.Text = "Clipboard busy. Press Ctrl+C to copy the command."; }
    }

    private async void SetupClick(object sender, RoutedEventArgs e)
    {
        if (_pending != null || Agents.SelectedItem is not McpRegistration { Executable: not null } client) return;
        if (!_available()) { Status.Text = "Workspace control is off. Enable it before setup."; return; }
        Agents.IsEnabled = Copy.IsEnabled = Setup.IsEnabled = false;
        Status.Text = $"Checking {client.Name}…";
        using var timeout = _pending = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var result = await client.RegisterAsync(timeout.Token);
            Status.Text = result switch
            {
                McpRegistration.Result.Registered => $"Registered. {client.Check}",
                McpRegistration.Result.Existing => $"Already registered. If you moved OverShell, check the path in {client.Name}. {client.Check}",
                _ => "The client couldn’t finish setup. Copy the command and run it in PowerShell for details."
            };
        }
        catch (OperationCanceledException) { Status.Text = "Setup timed out. " + client.Check; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or
            InvalidOperationException or System.Text.Json.JsonException or ArgumentException)
        {
            Status.Text = $"Couldn’t set up {client.Name}. Check its settings and the command paths, then try again.";
        }
        finally
        {
            _pending = null;
            Agents.IsEnabled = Copy.IsEnabled = true;
            Setup.IsEnabled = _available();
            if (IsVisible) Dismiss.Focus();
        }
    }
}
