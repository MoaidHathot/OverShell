using System.Windows;
using System.Windows.Input;
using OverShell.Core.Shelf;

namespace OverShell.App.Chrome;

public partial class SaveWorkWindow : Window
{
    private readonly SavedWork[] _items;
    internal SavedWork[]? Result { get; private set; }
    internal string After => Park.IsChecked == true ? "background" : Stay.IsChecked == true ? "open" : "close";
    internal string OutputKind => Selected.IsChecked == true ? "selection" : Scrollback.IsChecked == true ? "scrollback" : Screen.IsChecked == true ? "screen" : "none";

    internal SaveWorkWindow(Window owner, SavedWork[] items, string scope, int resumable, string? after, bool canPark = false)
    {
        _items = items;
        InitializeComponent();
        Owner = owner;
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        var first = items[0];
        Scope.Text = scope;
        Scope.ToolTip = string.Join('\n', items.Select(t => $"{t.Title} · {t.Tab.WorkingDirectory}"));
        if (items.Length == 1)
        {
            WorkTitle.Text = first.Title;
            Note.Text = first.Note ?? "";
            Tags.Text = string.Join(", ", first.Tags);
            Collections.Text = string.Join(", ", first.Collections);
        }
        else
        {
            Single.Visibility = Visibility.Collapsed;
            Heading.Text = $"Save {items.Length} tabs for later";
            Note.Tag = "Append a note to each item (optional)";
        }
        Recovery.Text = resumable == 0 ? "Context only" : items.Length == resumable ? "Resume by conversation ID" : $"{resumable} conversations · {items.Length - resumable} context only";
        Explanation.Text = (resumable > 0 ? "Exact conversations can reopen while the agent retains them. " : "") +
            "A fresh shell cannot restore running jobs or variables.";
        if (items.Any(t => t.Tab.Harness == "opencode")) Explanation.Text += " OpenCode manages its own background service.";
        Park.Visibility = canPark ? Visibility.Visible : Visibility.Collapsed;
        if (after is null)
        {
            Heading.Text = "Edit saved work";
            if (items.Length == 1) { PathEditor.Visibility = Visibility.Visible; Folder.Text = first.Tab.WorkingDirectory ?? ""; }
            Actions.Visibility = Visibility.Collapsed;
            Save.Content = "Save changes";
        }
        else
        {
            var settings = ((MainWindow)Application.Current.MainWindow).CurrentSettings.Shelf;
            var option = settings.Output?.ToLowerInvariant() switch { "screen" => Screen, "scrollback" => Scrollback, "selection" => Selected, _ => None };
            option.IsChecked = true;
            Limit.Text = $"Private to your Windows account  ·  Last {Math.Clamp(settings.OutputChars, 1024, 1048576):N0} characters per tab";
            if (after == "background" && canPark) Park.IsChecked = true;
            else if (after != "close") Stay.IsChecked = true;
            Refresh();
        }
        Loaded += (_, _) => { if (items.Length == 1) { WorkTitle.Focus(); WorkTitle.SelectAll(); } else Note.Focus(); };
    }

    private void Changed(object sender, RoutedEventArgs e) { if (IsInitialized) Refresh(); }
    private void Refresh()
    {
        (Save.Content, ResourcesHint.Text) = After switch
        {
            "background" => ("Save and hide", "Keeps processes running and using resources until you stop them."),
            "open" => ("Save a copy", "Your tabs stay open. The saved entry remains until you remove it."),
            _ => ("Save and close", "Closes the selected terminals after verifying the saved copy."),
        };
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        var many = _items.Length > 1;
        var tags = SavedWork.Labels(Tags.Text);
        var collections = SavedWork.Labels(Collections.Text);
        var path = Folder.Text.Trim();
        var relocate = PathEditor.IsVisible && path != (_items[0].Tab.WorkingDirectory ?? "");
        if (relocate && (!System.IO.Path.IsPathFullyQualified(path) || !System.IO.Directory.Exists(path)))
        { Problem.Text = "Choose an existing absolute folder"; Folder.Focus(); return; }
        try
        {
            Result = _items.Select(i => (i with
            {
                Title = many ? i.Title : WorkTitle.Text,
                Tab = relocate ? i.Tab with { WorkingDirectory = path, Project = TerminalTab.FindProjectName(path) } : i.Tab,
                Branch = relocate ? null : i.Branch,
                Tags = many ? i.Tags.Union(tags, StringComparer.OrdinalIgnoreCase).ToArray() : tags,
                Collections = many ? i.Collections.Union(collections, StringComparer.OrdinalIgnoreCase).ToArray() : collections,
                Note = many && !string.IsNullOrWhiteSpace(i.Note) ? $"{i.Note}\n{Note.Text}".Trim() : Note.Text.Trim(),
            }).Validate()).ToArray();
        }
        catch (ArgumentException ex) { Problem.Text = ex.Message; return; }
        Close();
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter && (Keyboard.Modifiers == ModifierKeys.Control || WorkTitle.IsKeyboardFocused)) Accept(sender, e);
        else return;
        e.Handled = true;
    }
}
