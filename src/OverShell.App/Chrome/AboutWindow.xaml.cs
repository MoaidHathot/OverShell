using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using OverShell.App.Input;
using OverShell.App.Terminal;
using OverShell.App.Terminal.WindowsTerminal;
using OverShell.Core;

namespace OverShell.App.Chrome;

/// <summary>Persistent, selectable details for the running process, including its exact build and executable.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow(Window owner, string previewMode, string? instance = null)
    {
        InitializeComponent();
        Owner = owner;
        TxtVersion.Text = $"Version {App.DisplayVersion}";
        TxtDetails.Text = $"""
            Build: {App.InformationalVersion}

            {instance}

            Executable: {Environment.ProcessPath}

            Runtime: {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})
            WPF rendering: {ChromeRendering.Description}
            Terminal renderer: {(TerminalFactory.Composition.Enabled ? "composed" : "opaque")}
            Preview mode: {previewMode}
            Native preview API: {(NativeTerminalPreview.Available ? "available" : "unavailable (text fallback)")}

            Settings: {AppPaths.ConfigRoot}
            State: {AppPaths.StateRoot}
            """;
        Loaded += (_, _) => { AppIcon.Apply(AppMark, 44); TxtDetails.Focus(); };
        DpiChanged += (_, _) => AppIcon.Apply(AppMark, 44);
    }

    internal string Details => $"OverShell {App.DisplayVersion}\n{TxtDetails.Text}";
    internal bool ReturnFocus { get; private set; }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        BtnCopy.IsEnabled = false;
        try
        {
            await ClipboardAccess.RetryAsync(() => { Clipboard.SetText(Details); return true; });
            TxtCopyStatus.Text = "Copied";
        }
        catch (ExternalException)
        {
            TxtCopyStatus.Text = "The clipboard is busy. Select the details and use Ctrl+C, or try again.";
        }
        finally { BtnCopy.IsEnabled = true; }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        ReturnFocus = IsActive;
        base.OnClosing(e);
    }
}
