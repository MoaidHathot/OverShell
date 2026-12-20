using System.Windows;
using System.Windows.Controls;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

public partial class NewerWindow : Window
{
    internal string? Decision { get; private set; }
    internal NewerWindow(string name, DirectoryInstance target, HostHealth host, string incoming)
    {
        InitializeComponent();
        Workspace.Text = $"{name}   /   {target.Tabs.Count} terminals   ·   {target.Tabs.Count(t => t.Harness is not null)} agents";
        Versions.Text = $"OverShell {target.Version?.Split('+')[0]}  →  {incoming}";
        Detail.Text = $"The window can update while host {host.Version.Split('+')[0]} keeps your terminals running. Input stays with the current window until the new one is ready.\n\n{Hosting.UiUpdates.Capabilities(host)}";
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Loaded += (_, _) => Keep.Focus();
    }

    private void Decide(object sender, RoutedEventArgs e)
    {
        var choice = (string)((Button)sender).Tag;
        if (Remember.IsChecked == true && !SettingsFiles.SetShared(["updates", "onNewerLaunch"], Core.Jsonc.Serialize(choice), "OverShell", out var error))
        {
            Problem.Text = error;
            return;
        }
        Decision = choice;
        Close();
    }
}
