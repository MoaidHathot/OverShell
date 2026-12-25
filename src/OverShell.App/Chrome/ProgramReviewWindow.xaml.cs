using System.Globalization;
using System.Text;
using System.Windows;
using OverShell.App.Hosting;

namespace OverShell.App.Chrome;

internal partial class ProgramReviewWindow : Window
{
    internal ProgramReviewWindow(ReviewedLaunch launch, string label)
    {
        InitializeComponent();
        MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 48);
        MaxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width - 48);
        Heading.Text = $"Resume {Escape(label)}?";
        var details = new StringBuilder().AppendLine("EXECUTABLE").AppendLine(Escape(launch.Executable))
            .AppendLine().AppendLine("FOLDER").AppendLine(Escape(launch.Program.Directory!))
            .AppendLine().Append("ARGUMENTS");
        for (var i = 0; i < launch.Program.Argv.Length; i++)
            details.AppendLine().Append($"[{i}]  \"{Escape(launch.Program.Argv[i])}\"");
        Preview.Text = details.ToString();
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Loaded += (_, _) => Skip.Focus();
    }

    // An argument is a single data element. Make invisible characters and
    // quotes explicit, without rewriting the data that will reach the program.
    internal static string Escape(string text)
    {
        var result = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or
                UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.NonSpacingMark)
                result.Append($"<U+{rune.Value:X4}>");
            else if (rune.Value == '"') result.Append("<U+0022>");
            else result.Append(rune);
        }
        return result.ToString();
    }

    private void Approve(object sender, RoutedEventArgs e) => DialogResult = true;
}
