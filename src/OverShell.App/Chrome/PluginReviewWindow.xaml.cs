using System.Windows;
using System.Windows.Controls;
using OverShell.Core.Plugins;

namespace OverShell.App.Chrome;

internal partial class PluginReviewWindow : Window
{
    private readonly PluginReview _review;

    internal PluginReviewWindow(Window? owner, PluginReview review, bool readOnly = false)
    {
        _review = review;
        InitializeComponent();
        if (owner == null) { WindowStartupLocation = WindowStartupLocation.CenterScreen; ShowInTaskbar = true; }
        else { Owner = owner; WindowWorkArea.Read(owner)?.Fit(this); }
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        var info = review.Package.Manifest();
        Kicker.Text = readOnly ? "INSTALLED SOURCE" : review.Previous == null ? "REVIEW PLUGIN" : "REVIEW CHANGES";
        Heading.ToolTip = Heading.Text = $"{info.Name}   ·   " + (review.Previous == null ? "" : review.Previous.Manifest().Version + " → ") + info.Version;
        var pin = review.Package.Pin;
        var hash = pin.Revision == "local" ? pin.Digest : pin.Revision;
        Source.Text = $"{review.Id}   ·   {hash[..12]}   ·   {pin.Source}";
        Source.ToolTip = $"{pin.Source}\n{hash}";
        Previous.Visibility = review.Previous == null ? Visibility.Collapsed : Visibility.Visible;
        Files.ItemsSource = new[] { "Overview" }.Concat(review.Changes.Split('\n')).ToArray();
        Files.SelectedIndex = 0;
        if (readOnly) { Trust.Visibility = Hint.Visibility = Visibility.Collapsed; Cancel.Content = "Close"; }
        else if (review.Previous != null) Trust.Content = "Trust this revision";
        Loaded += (_, _) => Files.Focus();
    }

    private void PickFile(object sender, SelectionChangedEventArgs args) => Display();
    private void Toggle(object sender, RoutedEventArgs args) => Display();
    private void Display()
    {
        if (Files.SelectedItem is not string selected) return;
        var package = Previous.IsChecked == true ? _review.Previous! : _review.Package;
        Code.TextWrapping = selected == "Overview" ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Code.Text = selected == "Overview" ? package.Summary() : package.Files.GetValueOrDefault(selected[2..]) ?? "Absent in this revision";
        Code.ScrollToHome();
    }
    private void Accept(object sender, RoutedEventArgs args) => DialogResult = true;
}
