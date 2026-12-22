using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Tabs;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

/// <summary>Both published panels and dotfiles use this closed set of controls. Only installed apps supply processes.</summary>
internal sealed class PanelBlock : IBlockContent
{
    private readonly BlockHostContext _context;
    private readonly ScrollViewer _root = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(22) };
    private readonly CancellationTokenSource _lifetime = new();
    private JsonObject _schema;
    private JsonObject _data;
    private JsonObject _values = new();
    private JsonObject? _draft;
    private Dictionary<string, TextBox> _editors = [];
    private int _count;
    private int _version;
    public object View => _root;
    internal bool Private => _schema["private"]?.GetValue<bool>() == true;
    public IReadOnlyList<string> Capabilities => _context.Plan.App.DataSource == null ? ["ui.update", "ui.data"] : ["ui.update", "ui.data", "refresh"];

    public PanelBlock(BlockHostContext context)
    {
        _context = context;
        _root.SetResourceReference(Control.BackgroundProperty, "Surface.Base");
        _root.SetResourceReference(Control.ForegroundProperty, "Text.Primary");
        _schema = context.Plan.Content ?? throw new ArgumentException("Supply a UI content object");
        _data = context.Plan.Input["data"] as JsonObject ?? new();
        Render(_schema, _data);
        if (context.Plan.App.DataSource is { } command) ReadSource(command);
    }

    internal static void Validate(JsonObject? schema)
    {
        var count = 0;
        Visit(schema ?? throw new ArgumentException("Supply a UI content object"), 0);
        void Visit(JsonObject node, int depth)
        {
            if (depth > 10 || ++count > 300) throw new ArgumentException("Panel exceeds 10 levels or 300 controls");
            if (node["private"] is { } flag) _ = flag.GetValue<bool>();
            var type = node["type"]?.GetValue<string>() ?? "stack";
            if (type is not ("stack" or "row" or "form" or "card" or "heading" or "text" or "icon" or "image" or "markdown" or
                "button" or "menu" or "input" or "textbox" or "select" or "checkbox" or "list" or "table" or "tree" or "chart" or "progress" or "caption"))
                throw new ArgumentException($"Unknown UI component '{type}'");
            if ((node["children"] ?? node["fields"]) is { } children)
                foreach (var child in children.AsArray()) Visit(child?.AsObject() ?? throw new ArgumentException("Missing component"), depth + 1);
        }
    }

    private void Render(JsonObject schema, JsonObject data, bool preserve = false)
    {
        Validate(schema);
        if (preserve && JsonNode.DeepEquals(schema, _schema) && JsonNode.DeepEquals(data, _data)) return;
        // A change from private to publishable content must never carry over private input.
        if (Private && schema["private"]?.GetValue<bool>() != true) preserve = false;
        _count = 0;
        var previous = _values;
        var editors = _editors;
        var focused = preserve ? editors.FirstOrDefault(pair => pair.Value.IsKeyboardFocused) : default;
        var selection = (Start: focused.Value?.SelectionStart ?? 0, Length: focused.Value?.SelectionLength ?? 0);
        _draft = preserve ? previous : null;
        _values = new();
        _editors = [];
        try
        {
            var view = Element(schema, data, 0);
            _root.Content = view;
            _schema = schema;
            _data = data;
            _version++;
        }
        catch { _values = previous; _editors = editors; throw; }
        finally { _draft = null; }
        if (focused.Value != null && _root.IsVisible && _editors.TryGetValue(focused.Key, out var replacement))
        {
            // Commit this render before returning to the dispatcher. A queued focus
            // request could interrupt an unrelated click or a change of conversation.
            _root.UpdateLayout();
            replacement.Select(selection.Start, selection.Length);
            replacement.Focus();
        }
    }

    private static string Bind(string text, JsonObject data) => Regex.Replace(text, @"\{data\.([\w.-]+)\}",
        m => data[m.Groups[1].Value]?.ToString() ?? "", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));

    private FrameworkElement Element(JsonObject node, JsonObject data, int depth)
    {
        if (depth > 10 || ++_count > 300) throw new ArgumentException("Panel exceeds 10 levels or 300 controls");
        string Read(string key, string fallback = "") => node[key] is { } value ? Bind(value.ToString(), data) : fallback;
        if (node["when"] is { } when && data[when.ToString()]?.ToString().ToLowerInvariant() is not ("true" or "1")) return new Border();
        var type = node["type"]?.GetValue<string>() ?? "stack";
        var name = Read("id", Read("label", $"field{_count}"));
        var label = Read("label", name);
        var text = Read("text", Read("label"));
        var items = node["items"] as JsonArray ?? data[Read("itemsFrom")] as JsonArray ?? node["options"] as JsonArray ?? [];
        FrameworkElement view;
        switch (type)
        {
            case "stack": case "row": case "form": case "card":
                Panel group = type == "row" ? new WrapPanel() : new StackPanel();
                if (node["title"] is not null) group.Children.Add(Text(Read("title"), 20));
                foreach (var child in (node["children"] ?? node["fields"])?.AsArray() ?? [])
                {
                    var item = Element(child?.AsObject() ?? throw new ArgumentException("Missing component"), data, depth + 1);
                    item.Margin = type == "row" ? new(0, 0, 10, 0) : new(0, 5, 0, 6);
                    group.Children.Add(item);
                }
                if (type == "form") group.Children.Add(Button(Read("submit", "Submit"), () => Submit(node), true));
                if (type == "card")
                {
                    var border = new Border { CornerRadius = new(10), Padding = new(16), Child = group };
                    border.SetResourceReference(Border.BackgroundProperty, "Surface.Raised");
                    view = border;
                }
                else view = group;
                break;
            case "heading": case "text": case "icon": case "caption":
                var title = Text(text, type == "heading" ? 22 : type == "caption" ? 12 : 14, type == "caption" ? "Text.Secondary" : "Text.Primary");
                title.TextWrapping = TextWrapping.Wrap;
                if (type == "heading") title.FontWeight = FontWeights.SemiBold;
                if (type == "icon") title.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Icons");
                view = title;
                break;
            case "image":
                var path = Path.GetFullPath(Read("path"), _context.Plan.Directory);
                if (!Path.IsPathFullyQualified(path) || path.StartsWith("\\\\") || !File.Exists(path)) throw new ArgumentException("Expected a local image");
                var bitmap = new BitmapImage();
                using (var file = File.OpenRead(path))
                {
                    bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.DecodePixelWidth = 900; bitmap.StreamSource = file; bitmap.EndInit();
                }
                view = new Image { Source = bitmap, MaxHeight = 360, Stretch = Stretch.Uniform };
                break;
            case "markdown": view = DocumentViews.MarkdownView(text); break;
            case "button":
                view = Button(text, () => Submit(node), Read("style") == "primary");
                break;
            case "menu":
                var menu = new ContextMenu();
                menu.SetResourceReference(FrameworkElement.StyleProperty, "ShellContextMenu");
                foreach (var item in items.Take(50).OfType<JsonObject>())
                {
                    var choice = new MenuItem { Header = Bind(item["text"]?.ToString() ?? item["id"]?.ToString() ?? "Choose", data) };
                    choice.SetResourceReference(FrameworkElement.StyleProperty, "ShellMenuItem");
                    choice.Click += (_, _) => Submit(item);
                    menu.Items.Add(choice);
                }
                var open = Button(text + "   ▾", () => menu.IsOpen = true);
                menu.PlacementTarget = open;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                view = open;
                break;
            case "input": case "textbox":
                var input = BlockControls.Input(_draft?[name]?.ToString() ?? Read("value"));
                _editors[name] = input;
                input.Tag = Read("placeholder");
                input.MaxLength = 32768;
                if (node["multiline"]?.GetValue<bool>() == true)
                {
                    input.AcceptsReturn = true;
                    input.TextWrapping = TextWrapping.Wrap;
                    input.MinHeight = 84;
                    input.MaxHeight = 180;
                    input.VerticalContentAlignment = VerticalAlignment.Top;
                    input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                }
                _values[name] = input.Text;
                input.TextChanged += (_, _) => _values[name] = input.Text;
                AutomationProperties.SetName(input, label);
                var field = new StackPanel();
                field.Children.Add(Text(label, 12, "Text.Secondary"));
                field.Children.Add(input);
                view = field;
                break;
            case "select":
                var options = items.Take(500).Select(i => i?.ToString()).ToArray();
                var picker = new ComboBox { ItemsSource = options, MinHeight = 28, SelectedIndex = Math.Max(0, Array.IndexOf(options, _draft?[name]?.ToString() ?? Read("value"))) };
                AutomationProperties.SetName(picker, label);
                _values[name] = picker.SelectedItem?.ToString();
                picker.SelectionChanged += (_, _) => _values[name] = picker.SelectedItem?.ToString();
                var select = new StackPanel();
                select.Children.Add(Text(label, 12, "Text.Secondary"));
                select.Children.Add(picker);
                view = select;
                break;
            case "checkbox":
                var check = new CheckBox { Content = label, IsChecked = _draft?[name] is JsonValue old && old.TryGetValue<bool>(out var selected) ? selected : node["value"]?.GetValue<bool>() ?? false };
                check.SetResourceReference(FrameworkElement.StyleProperty, "Block.Toggle");
                _values[name] = check.IsChecked;
                check.Click += (_, _) => _values[name] = check.IsChecked;
                view = check;
                break;
            case "list": case "table": case "chart": case "tree":
                var rows = new StackPanel();
                if (node["columns"] is JsonArray columns) rows.Children.Add(TableRow(columns.Select(s => s?.ToString() ?? ""), true));
                foreach (var entry in items.Take(150))
                {
                    if (type == "chart" && entry is JsonObject point)
                    {
                        rows.Children.Add(Text(point["label"]?.ToString() ?? ""));
                        rows.Children.Add(Bar(double.TryParse(point["value"]?.ToString(), out var amount) ? amount : 0));
                    }
                    else if (entry is JsonArray cells) rows.Children.Add(TableRow(cells.Select(s => s?.ToString() ?? ""), false));
                    else if (type == "tree" && entry is JsonObject branch)
                        rows.Children.Add(new Expander { Header = branch["text"]?.ToString(), Content = Element(new JsonObject
                            { ["type"] = "tree", ["items"] = branch["items"]?.DeepClone() }, data, depth + 1), Padding = new(12, 0, 0, 0) });
                    else rows.Children.Add(Text("•  " + entry));
                }
                view = rows;
                break;
            case "progress": view = Bar(double.TryParse(Read("value"), out var number) ? number : 0); break;
            default: throw new ArgumentException($"Unknown UI component '{type}'");
        }
        return view;
    }

    private static Grid TableRow(IEnumerable<string> cells, bool header)
    {
        var row = new Grid();
        if (header) Surface(row, "Surface.Hover");
        foreach (var cell in cells.Take(12))
        {
            var value = Text(cell);
            if (header) value.FontWeight = FontWeights.SemiBold;
            value.Margin = new(8, 5, 8, 5);
            Grid.SetColumn(value, row.ColumnDefinitions.Count);
            row.ColumnDefinitions.Add(new());
            row.Children.Add(value);
        }
        return row;
    }

    private static ProgressBar Bar(double value)
    {
        var bar = new ProgressBar { Height = 7, Value = Math.Clamp(value, 0, 100), Margin = new Thickness(0, 5, 0, 8), ToolTip = $"{value:N0}%" };
        bar.SetResourceReference(FrameworkElement.StyleProperty, "Block.Progress");
        bar.SetResourceReference(Control.ForegroundProperty, "Accent.Base");
        bar.SetResourceReference(Control.BackgroundProperty, "Surface.Hover");
        return bar;
    }

    private void Submit(JsonObject node)
    {
        var values = _values.DeepClone().AsObject();
        values["button"] = node["id"]?.ToString() ?? node["text"]?.ToString();
        _context.Emit("submit", values);
        if (node["intent"] is { } intent)
        {
            var input = AppCatalog.Transform(node["arguments"] as JsonObject ?? new(), s => Bind(s, _values));
            _context.Emit("intent.open", new() { ["intent"] = intent.ToString(), ["input"] = input });
        }
    }

    private async void ReadSource(ProcessLaunch command)
    {
        var version = ++_version;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var start = new ProcessStartInfo(command.Executable) { UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = _context.Plan.Directory, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
            foreach (var arg in command.Arguments ?? []) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException("Could not start panel data source");
            try
            {
                var text = new char[131073];
                var count = await process.StandardOutput.ReadBlockAsync(text.AsMemory(), timeout.Token);
                if (count == text.Length) throw new ArgumentException("Panel data exceeds 128K");
                await process.WaitForExitAsync(timeout.Token);
                if (process.ExitCode != 0) throw new IOException($"Panel data source exited with {process.ExitCode}");
                if (version == _version && !_lifetime.IsCancellationRequested) Render(_schema, JsonNode.Parse(new string(text, 0, count))!.AsObject());
            }
            finally { if (!process.HasExited) process.Kill(true); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (!_lifetime.IsCancellationRequested && version == _version) _root.Content = Text(ex.Message); }
    }

    public bool Invoke(string action, JsonObject arguments)
    {
        switch (action)
        {
            case "ui.update" when arguments["content"] is JsonObject schema:
                Render(schema.DeepClone().AsObject(), (arguments["data"] as JsonObject)?.DeepClone().AsObject() ?? _data, arguments["preserve"]?.GetValue<bool>() == true);
                return true;
            case "ui.data": Render(_schema, (arguments["data"] as JsonObject ?? arguments).DeepClone().AsObject(), preserve: true); return true;
            case "refresh" when _context.Plan.App.DataSource is { } command: ReadSource(command); return true;
            default: return false;
        }
    }

    public void Focus()
    {
        if (!_root.IsKeyboardFocusWithin && _editors.Values.FirstOrDefault(t => t.IsVisible) is { } input) input.Focus();
        else if (!_root.IsKeyboardFocusWithin) _root.Focus();
    }
    public void Dispose() { _lifetime.Cancel(); _lifetime.Dispose(); }
}
