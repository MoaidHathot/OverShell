using System.Windows;

namespace OverShell.App.Chrome;

internal enum SessionChoice { Cancel, Alternative, Proceed }

/// <summary>Close, Escape and an unqualified Enter all leave the session alone.</summary>
public partial class SessionPrompt : Window
{
    private SessionChoice _choice;

    internal SessionPrompt(Window owner, string heading, string summary, string details, string proceed,
        string? alternative = null, bool destructive = false)
    {
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        Title = destructive ? "End processes — OverShell" : "OverShell";
        Heading.Text = heading;
        Summary.Text = summary;
        Details.Text = details;
        Alternative.Content = alternative;
        Alternative.Visibility = alternative is null ? Visibility.Collapsed : Visibility.Visible;
        Proceed.Content = proceed;
        if (destructive) Proceed.SetResourceReference(StyleProperty, "DialogDanger");
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Loaded += (_, _) => Cancel.Focus();
    }

    internal SessionChoice Ask()
    {
        ShowDialog();
        return _choice;
    }

    private void Decide(object sender, RoutedEventArgs e)
    {
        _choice = sender == Proceed ? SessionChoice.Proceed : SessionChoice.Alternative;
        Close();
    }
}
