using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

internal sealed class FileBlock : IBlockContent
{
    private sealed record Entry(string Name, string Path, bool Folder, long Length)
    {
        public string Glyph => Folder ? "\uE8B7" : System.IO.Path.GetExtension(Name).ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".bmp" or ".jpeg" => "\uEB9F", ".md" => "\uE8A5", ".cs" or ".json" or ".py" => "\uE943", _ => "\uE7C3"
        };
        public string Detail => Folder ? "" : Length switch
        {
            < 1024 => $"{Length} B", < 1048576 => $"{Length / 1024.0:0.#} KB", _ => $"{Length / 1048576.0:0.#} MB"
        };
    }

    private readonly BlockHostContext _context;
    private readonly DockPanel _root = Surface(new DockPanel { AllowDrop = true });
    private readonly TextBox _filter = BlockControls.Input();
    private readonly TextBlock _path = Text("", 12, "Text.Secondary");
    private readonly TextBlock _foot = Text("", 12, "Text.Secondary");
    private readonly ListBox _list = new() { BorderThickness = new Thickness(), FontSize = 13, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private Entry[] _entries = [];
    private string _directory = "";
    private int _generation;
    private Point? _drag;
    public object View => _root;
    public IReadOnlyList<string> Capabilities => ["preview.open", "refresh", "files.dragSource", "files.dropTarget"];

    public FileBlock(BlockHostContext context)
    {
        _context = context;
        if (context.Plan.Input["multiple"]?.GetValue<bool>() == true) _list.SelectionMode = SelectionMode.Extended;
        if (context.IsPicker)
        {
            _root.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; context.Emit("cancel", new()); } };
            Dock(_root, Button("Choose selected files", Open, true), System.Windows.Controls.Dock.Bottom);
        }
        var header = new DockPanel { Margin = new(5, 4, 8, 3) };
        Dock(header, Icon("\uE74A", "Parent folder", Parent), System.Windows.Controls.Dock.Left);
        Dock(header, Icon("\uE72C", "Refresh", () => Load(_directory)), System.Windows.Controls.Dock.Right);
        header.Children.Add(_path);
        Dock(_root, header, System.Windows.Controls.Dock.Top);
        _filter.Margin = new(12, 0, 12, 7);
        _filter.ToolTip = "Filter files  /";
        _filter.Tag = "Filter files    /";
        AutomationProperties.SetName(_filter, "Filter files");
        _filter.TextChanged += (_, _) => Filter();
        _filter.KeyDown += (_, e) => { if (e.Key is Key.Down or Key.Enter) { Focus(); e.Handled = true; } };
        Dock(_root, _filter, System.Windows.Controls.Dock.Top);
        _foot.Margin = new(12, 7, 12, 8);
        Dock(_root, _foot, System.Windows.Controls.Dock.Bottom);
        _list.SetResourceReference(Control.ForegroundProperty, "Text.Primary");
        _list.SetResourceReference(Control.BackgroundProperty, "Surface.Base");
        _list.SetResourceReference(Control.FontFamilyProperty, "Font.Ui");
        _list.ItemContainerStyle = BlockControls.ListItemStyle();
        _list.SetResourceReference(ItemsControl.ItemTemplateProperty, "Block.FileRow");
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);
        _root.SizeChanged += (_, _) =>
        {
            var compact = _root.ActualHeight < 190;
            header.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            _foot.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            // Keep the field's focus outline clear of the pane marker when the breadcrumb is hidden.
            _filter.Margin = new(12, compact ? 6 : 0, 12, 7);
        };
        _list.SelectionChanged += (_, _) => { if (_list.SelectedItem is Entry e) Emit("selection.changed", e.Path); };
        _list.MouseDoubleClick += (_, _) => Open();
        _list.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Enter: Open(); break;
                case Key.Back: Parent(); break;
                case Key.OemQuestion: _filter.Focus(); break;
                case Key.Escape: _filter.Clear(); break;
                default: return;
            }
            e.Handled = true;
        };
        _list.PreviewMouseLeftButtonDown += (_, e) => _drag = e.GetPosition(_list);
        _list.PreviewMouseMove += (_, e) =>
        {
            if (_drag is not { } start || e.LeftButton != MouseButtonState.Pressed || (start - e.GetPosition(_list)).Length < 7 || _list.SelectedItem is not Entry item) return;
            _drag = null;
            DragDrop.DoDragDrop(_list, new DataObject(DataFormats.FileDrop, new[] { item.Path }), DragDropEffects.Copy);
        };
        _root.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths) { Load(paths[0]); e.Handled = true; } };
        _root.Children.Add(_list);
        Load(context.Plan.Input["path"]?.ToString() ?? context.Plan.Directory);
    }

    private void Parent() { if (Directory.GetParent(_directory) is { } parent) Load(parent.FullName); }
    private void Emit(string kind, string path) => _context.Emit(kind, new() { ["path"] = path });
    private void Open()
    {
        if (_list.SelectedItem is not Entry entry) return;
        if (entry.Folder) Load(entry.Path);
        else _context.Emit("file.opened", new() { ["path"] = entry.Path, ["paths"] = new JsonArray(_list.SelectedItems.Cast<Entry>().Where(e => !e.Folder).Select(e => (JsonNode?)JsonValue.Create(e.Path)).ToArray()) });
    }

    private void Filter()
    {
        var entries = _entries.Where(e => e.Name.Contains(_filter.Text, StringComparison.OrdinalIgnoreCase)).ToList();
        _list.ItemsSource = entries;
        _foot.Text = $"{entries.Count} items  ·  Enter  open    /  filter    ⌫  up";
    }

    private async void Load(string path)
    {
        var ticket = ++_generation;
        try
        {
            var folder = File.Exists(path) ? Path.GetDirectoryName(path)! : path;
            _directory = Path.GetFullPath(folder, _context.Plan.Directory);
            var info = new DirectoryInfo(_directory);
            _path.Text = info.Parent is null ? info.Name : $"{info.Parent.Name}   /   {info.Name}";
            _path.ToolTip = _directory;
            _filter.Clear();
            _list.ItemsSource = null;
            _entries = [];
            _foot.Text = "Reading directory…";
            var directory = _directory;
            var entries = await Task.Run(() => new DirectoryInfo(directory).EnumerateFileSystemInfos().Take(5000)
                .Select(f => new Entry(f.Name, f.FullName, f is DirectoryInfo, f is FileInfo file ? file.Length : 0)).OrderByDescending(e => e.Folder).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray());
            if (ticket != _generation) return;
            _entries = entries;
            Filter();
            Emit("directory.changed", directory);
            _list.SelectedItem = entries.FirstOrDefault(e => e.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (ticket == _generation) _foot.Text = e.Message; }
    }

    public bool Invoke(string action, JsonObject arguments)
    {
        if (action == "refresh") Load(_directory);
        else if (action == "find") { _filter.Text = arguments["text"]?.ToString() ?? ""; _filter.Focus(); }
        else if (action == "preview.open" && arguments["path"] is { } path) Load(path.GetValue<string>());
        else return false;
        return true;
    }

    public void Focus()
    {
        if (_list.Items.Count == 0) { _filter.Focus(); return; }
        if (_list.SelectedIndex < 0) _list.SelectedIndex = 0;
        if (_list.ItemContainerGenerator.ContainerFromIndex(_list.SelectedIndex) is ListBoxItem item) item.Focus();
        else _list.Focus();
    }

    public void Dispose() => _generation++;
}
