using System.Windows;

namespace OverShell.App.Chrome;

internal enum SessionChoice { Cancel, Alternative, Proceed }

/// <summary>Close, Escape and an unqualified Enter all leave the session alone.</summary>
public partial class SessionPrompt : Window
{
    private SessionChoice _choice;

    internal static SessionChoice ConfirmEnd(Window owner, string? pool, Core.Extensibility.DirectoryInstance workspace, string? title = null)
    {
        var key = $"{pool ?? "default"}/{workspace.Name}";
        var tabs = workspace.Tabs;
        var count = tabs.Count == 1 ? "1 terminal" : $"all {tabs.Count} terminals";
        var scope = workspace.UiPid.HasValue ? "Attached window" : "Running in the background";
        var list = string.Join('\n', tabs.Select(t => $"{t.Hint}  {t.Label} · {t.State} · PID {t.ProcessId?.ToString() ?? "—"}"));
        return new SessionPrompt(owner, $"End {title ?? key}?", $"This closes {count} in this workspace and may interrupt running jobs and agents." +
            (workspace.UiPid.HasValue ? "" : " The workspace will not reconnect."),
            $"{key} · {scope}\n{tabs.Count(t => t.State == "Working")} working · {tabs.Count(t => t.Waiting)} waiting\n\n{list}",
            "End workspace", workspace.UiPid.HasValue ? "Hide instead" : null, true).Ask();
    }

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
