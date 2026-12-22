using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OverShell.App.Blocks;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Chrome;

/// <summary>A mode's public input contract doubles as its native launch form.</summary>
internal sealed class ModeInputs : Window
{
    public JsonObject Result { get; }

    public ModeInputs(Window owner, string name, Dictionary<string, IntentInput> schema, JsonObject input, string directory)
    {
        Owner = owner;
        Title = name + " · OverShell";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Style = (Style)FindResource("WorkspaceWindow");
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        ShowInTaskbar = false;
        Width = 520;
        MinWidth = 325;
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 60);
        Result = input.DeepClone().AsObject();
        WindowWorkArea.Read(owner)?.Fit(this);
        var panel = new DockPanel();
        Content = new Border { Child = panel, Padding = new(22) };
        Dock(panel, new TextBlock { Text = name, Style = (Style)FindResource("WindowHeading"), Margin = new(0, 0, 0, 8) }, System.Windows.Controls.Dock.Top);
        var footer = new DockPanel { Margin = new(0, 18, 0, 0) };
        var accept = new Button { Content = "Run", Style = (Style)FindResource("DialogPrimary"), IsDefault = true, MinWidth = 72 };
        Dock(footer, accept, System.Windows.Controls.Dock.Right);
        Dock(footer, new Button { Content = "Cancel", Style = (Style)FindResource("DialogButton"), IsCancel = true, Margin = new(0, 0, 8, 0) }, System.Windows.Controls.Dock.Right);
        var issue = Text("", 12, "State.Error");
        issue.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(issue);
        Dock(panel, footer, System.Windows.Controls.Dock.Bottom);
        var fields = new StackPanel { Margin = new(0, 0, 6, 0) };
        panel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = fields });
        var editors = new Dictionary<string, TextBox>();
        foreach (var (key, field) in schema)
        {
            var label = Text((field.Label ?? key) + (field.Required ? "  *" : ""), 13);
            label.Margin = new(0, 11, 0, 5);
            label.FontWeight = FontWeights.SemiBold;
            fields.Children.Add(label);
            var row = new DockPanel();
            var value = input[key] ?? field.Default;
            var editor = BlockControls.Input(field.Type is "string" or "path" or "url" ? value?.ToString() ?? "" : value?.ToJsonString() ?? "");
            editor.Name = "Value" + editors.Count;
            editor.Tag = field.Description ?? field.Type;
            editor.ToolTip = field.Description ?? key + " · " + field.Type;
            editor.MinHeight = 34;
            if (field.Multiline)
            {
                editor.MinHeight = 79;
                editor.MaxHeight = 155;
                editor.TextWrapping = TextWrapping.Wrap;
                editor.VerticalContentAlignment = VerticalAlignment.Top;
                editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                editor.AcceptsReturn = true;
            }
            AutomationProperties.SetName(editor, key);
            if (field.Type == "path") Dock(row, Icon("\uE8E5", "Choose " + key, () =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { InitialDirectory = directory };
                if (dialog.ShowDialog(this) == true) editor.Text = dialog.FileName;
            }, 32), System.Windows.Controls.Dock.Right);
            row.Children.Add(editor);
            fields.Children.Add(row);
            editors.Add(key, editor);
        }
        Loaded += (_, _) => editors.Values.FirstOrDefault()?.Focus();
        accept.Click += (_, _) =>
        {
            foreach (var (key, field) in schema)
            {
                var editor = editors[key];
                var raw = editor.Text.Trim();
                if (raw.Length == 0 && !field.Required) { Result.Remove(key); continue; }
                try
                {
                    if (raw.Length == 0) throw new ArgumentException("Required");
                    JsonNode? value = field.Type is "string" or "url" or "path" ? JsonValue.Create(raw) : JsonNode.Parse(raw);
                    var kind = value?.GetValueKind();
                    if (!(field.Type switch
                    {
                        "boolean" => kind is JsonValueKind.True or JsonValueKind.False,
                        "object" => kind == JsonValueKind.Object, "array" => kind == JsonValueKind.Array,
                        "integer" => kind == JsonValueKind.Number && long.TryParse(raw, out _), "number" => kind == JsonValueKind.Number,
                        "url" => WebPolicy.Allowed(raw, false), _ => true
                    })) throw new ArgumentException("Invalid value");
                    Result[key] = value;
                }
                catch (Exception e) when (e is ArgumentException or System.Text.Json.JsonException)
                {
                    issue.Text = $"{key} needs a {field.Type}";
                    editor.Focus(); editor.SelectAll(); return;
                }
            }
            DialogResult = true;
        };
    }
}
