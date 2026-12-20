using System.Windows;

namespace OverShell.App.Chrome;

internal enum SessionChoice { Cancel, Alternative, Proceed }

/// <summary>Close, Escape and an unqualified Enter all leave the session alone.</summary>
public partial class SessionPrompt : Window
{
    private SessionChoice _choice;

    internal static SessionChoice ConfirmEnd(Window owner, string key, string title, bool attached,
        IReadOnlyList<(string Hint, string Label, string State, int? Pid)> tabs)
    {
        var count = tabs.Count == 1 ? "1 terminal" : $"all {tabs.Count} terminals";
        var scope = attached ? "Attached window" : "Running in the background";
        var errors = tabs.Count(t => t.State == "Error");
        var activity = $"{tabs.Count(t => t.State == "Working")} working · {tabs.Count(t => t.State == "Blocked")} waiting" +
            (errors == 0 ? "" : $" · {WorkspaceLists.Count(errors, "error")}");
        var list = string.Join('\n', tabs.Select(t => $"{t.Hint}  {t.Label} · {t.State} · PID {t.Pid?.ToString() ?? "—"}"));
        return new SessionPrompt(owner, $"End {title}?", $"This closes {count} in this workspace and may interrupt running jobs and agents." +
            (attached ? "" : " No window will open."),
            $"{key} · {scope}\n{activity}\n\n{list}",
            "End workspace", attached ? "Hide instead" : null, true).Ask();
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
