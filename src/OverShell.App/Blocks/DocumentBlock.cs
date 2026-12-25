using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OverShell.Core;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

internal sealed class DocumentBlock : IBlockContent
{
    private const int MaxText = 512 * 1024;
    private readonly BlockHostContext _context;
    internal string BaseDirectory { get; set; }
    private readonly DockPanel _root = Surface(new DockPanel { AllowDrop = true, Focusable = true });
    private readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly TextBlock _path = Text("", 12, "Text.Secondary");
    private readonly DispatcherTimer _refresh = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private CancellationTokenSource? _reader;
    private FileSystemWatcher? _watch;
    private string? _file;
    private bool _disposed;
    private bool _sideBySide;
    private readonly bool _reloadEnvironment;
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(60) };
    private double _zoom = 1;
    private int _line, _column;
    public object View => _root;
    public IReadOnlyList<string> Capabilities => ["preview.open", "refresh", "find", "files.dropTarget", "zoomIn", "zoomOut", "zoomReset"];
    internal string? Selected => _body.Content is RichTextBox box ? box.Selection.Text : null;

    public DocumentBlock(BlockHostContext context, bool reloadEnvironment = true)
    {
        _reloadEnvironment = reloadEnvironment;
        _context = context;
        BaseDirectory = context.Plan.Directory;
        _line = context.Plan.Input["line"]?.GetValue<int>() ?? 0;
        _column = context.Plan.Input["column"]?.GetValue<int>() ?? 1;
        var row = new DockPanel { Margin = new Thickness(14, 1, 6, 1) };
        if (context.Plan.App.Host == "diff") Dock(row, Button("Split / unified", () => { _sideBySide = !_sideBySide; Refresh(); }), System.Windows.Controls.Dock.Right);
        Dock(row, Icon("\uE72C", "Refresh", Refresh), System.Windows.Controls.Dock.Right);
        Dock(row, Icon("\uE8E5", "Choose a file…", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { InitialDirectory = BaseDirectory };
            if (dialog.ShowDialog(Window.GetWindow(_root)) == true) Open(dialog.FileName);
        }), System.Windows.Controls.Dock.Right);
        row.Children.Add(_path);
        Dock(_root, row, System.Windows.Controls.Dock.Top);
        _root.Children.Add(_body);
        _root.PreviewDrop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths) { e.Handled = true; Open(paths[0]); } };
        _root.PreviewDragOver += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
        _refresh.Tick += (_, _) => { _refresh.Stop(); Refresh(); };
        _idle.Tick += (_, _) => { _idle.Stop(); if (!_root.IsVisible) { _refresh.Stop(); _reader?.Cancel(); _body.Content = null; _watch?.Dispose(); _watch = null; } };
        _root.IsVisibleChanged += (_, _) =>
        {
            _idle.Stop();
            if (_disposed) return;
            if (_root.IsVisible && _body.Content is null) Open(_file);
            else if (!_root.IsVisible) _idle.Start();
        };
        _file = context.Plan.Input["path"]?.ToString();
    }

    private void Open(string? file)
    {
        _file = string.IsNullOrWhiteSpace(file) ? null : Path.GetFullPath(file, BaseDirectory);
        _context.Plan.Input["path"] = _file;
        _path.Text = _file is null ? _context.Plan.App.Host == "diff" ? $"{new DirectoryInfo(BaseDirectory).Name}   /   Working tree" : "File preview" : Path.GetFileName(_file);
        _path.ToolTip = _file ?? BaseDirectory;
        _watch?.Dispose();
        _watch = null;
        if (!_root.IsVisible) { _reader?.Cancel(); _body.Content = null; return; }
        if (_file is not null && File.Exists(_file))
        {
            try
            {
                _watch = new FileSystemWatcher(Path.GetDirectoryName(_file)!, Path.GetFileName(_file));
                _watch.Changed += Watch;
                _watch.Created += Watch;
                _watch.Deleted += Watch;
                _watch.Renamed += Watch;
                _watch.EnableRaisingEvents = true;
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { _watch?.Dispose(); _watch = null; }
        }
        Refresh();
    }

    private void Watch(object sender, FileSystemEventArgs e) => _root.Dispatcher.BeginInvoke(() =>
    {
        if (_disposed || !ReferenceEquals(sender, _watch)) return;
        _refresh.Stop();
        _refresh.Start();
    });

    private async void Refresh()
    {
        if (_disposed) return;
        if (!_root.IsVisible) { _reader?.Cancel(); _body.Content = null; return; }
        _reader?.Cancel();
        _reader?.Dispose();
        _reader = new();
        var token = _reader.Token;
        var file = _file;
        var directory = BaseDirectory;
        try
        {
            var diff = _context.Plan.App.Host == "diff";
            var result = await Task.Run(() => diff ? Diff(directory, file, token, _reloadEnvironment) : Read(file, token), token);
            if (token.IsCancellationRequested) return;
            if (result is BitmapSource source)
                _body.Content = DocumentViews.Picture(source);
            else if (result is StructuredDocument data) _body.Content = DocumentViews.Tree(data.Root);
            else
            {
                var text = (string)result;
                var type = Path.GetExtension(file)?.ToLowerInvariant();
                if (diff && _sideBySide)
                {
                    var lines = text.ReplaceLineEndings("\n").Split('\n');
                    var old = Document(string.Join('\n', lines.Select(l => l.StartsWith('+') ? "" : l)), true);
                    var updated = Document(string.Join('\n', lines.Select(l => l.StartsWith('-') ? "" : l)), true);
                    Synchronize(old, updated);
                    _body.Content = BlockStage.Split(old, updated, false, .5, _ => { });
                }
                else if (diff || type is ".diff" or ".patch") _body.Content = Document(text, true);
                else if (_context.Plan.App.Host == "code") _body.Content = DocumentViews.Code(text, _line, _column);
                else if (type is ".md" or ".markdown" or ".mdx") _body.Content = DocumentViews.MarkdownView(text, target =>
                    _context.Emit("link.open", new() { ["target"] = target, ["cwd"] = Path.GetDirectoryName(file) }));
                else if (type is ".json" or ".jsonc" or ".yaml" or ".yml") _body.Content = DocumentViews.Code(text);
                else if (type == ".ipynb" && Jsonc.Parse(text, out _)?["cells"] is JsonArray cells)
                {
                    var notebook = new StackPanel();
                    foreach (var cell in cells.Take(50).OfType<JsonObject>())
                    {
                        var code = cell["source"] is JsonArray parts ? string.Concat(parts.Select(s => s?.ToString())) : cell["source"]?.ToString() ?? "";
                        notebook.Children.Add(cell["cell_type"]?.ToString() == "markdown" ? DocumentViews.MarkdownView(code) : DocumentViews.Code(code));
                    }
                    _body.Content = new ScrollViewer { Content = notebook };
                }
                else if (type is ".cs" or ".lua" or ".js" or ".ts" or ".py" or ".rs") _body.Content = DocumentViews.Code(text, _line, _column);
                else _body.Content = Document(text);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested) _body.Content = Text("  " + e.Message, 13, "Text.Secondary");
        }
    }

    private object Read(string? file, CancellationToken token)
    {
        if (file is null) return "Drop a file here or choose one above.";
        if (Directory.Exists(file)) return string.Join('\n', Directory.EnumerateFileSystemEntries(file).Take(200).Select(Path.GetFileName));
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var extension = Path.GetExtension(file).ToLowerInvariant();
        if (extension is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".ico")
        {
            if (stream.Length > 64 * 1024 * 1024) return "Image exceeds the 64 MB preview limit";
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if ((long)frame.PixelHeight * frame.PixelWidth > 60000000) return "This image is too large to preview";
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = Math.Min(3072, frame.PixelWidth);
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        var buf = new char[Math.Min(MaxText, stream.Length + 1)];
        var text = new string(buf, 0, reader.ReadBlock(buf, 0, buf.Length));
        token.ThrowIfCancellationRequested();
        if (text.Contains('\0')) return "Binary file · no text preview";
        if (!reader.EndOfStream) return text + "\n… Preview truncated";
        if (_context.Plan.App.Host != "code" && extension is ".json" or ".jsonc" or ".yaml" or ".yml")
        {
            try { return StructuredDocument.Parse(text, extension is ".yaml" or ".yml", token); }
            catch (Exception e) when (e is SharpYaml.YamlException or System.Text.Json.JsonException or ArgumentException)
            { return text; } // Editing a half-written file should still show its source.
        }
        return text;
    }

    internal static string Diff(string directory, string? file, CancellationToken token, bool reload = true)
    {
        var path = Terminal.ConPty.UserEnvironment.ToolPath(reload);
        var git = Terminal.ConPty.UserEnvironment.FindTool("git", path) ?? throw new IOException("Install Git and refresh this view.");
        var root = Core.Git.GitRepository.FindRoot(directory) ?? directory;
        var untracked = Git(["ls-files", "--others", "--exclude-standard", "-z"]);
        if (untracked.ExitCode != 0) return untracked.Text;
        var text = new StringBuilder();
        foreach (var name in untracked.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            token.ThrowIfCancellationRequested();
            if (text.Length >= MaxText / 2) { text.AppendLine("… New file list truncated"); break; }
            text.Append("+ New file  ·  ").AppendLine(name);
            if (file != null && Path.GetFullPath(name, root).Equals(file, StringComparison.OrdinalIgnoreCase))
                return text.AppendLine().Append(ReadNewFile(file)).ToString();
        }
        var changes = Git(["diff", "--no-ext-diff", "--no-textconv", "--no-color", "HEAD"]);
        if (changes.ExitCode != 0 && Git(["rev-parse", "--verify", "--quiet", "HEAD"], includePath: false).ExitCode != 0)
        {
            // An unborn branch has no HEAD. Include both the index and edits since staging.
            changes = Git(["diff", "--cached", "--no-ext-diff", "--no-textconv", "--no-color"]);
            text.Append(changes.Text);
            changes = Git(["diff", "--no-ext-diff", "--no-textconv", "--no-color"]);
        }
        text.Append(changes.Text);
        return text.Length == 0 ? "Clean working tree." : text.ToString();

        (int ExitCode, string Text) Git(string[] arguments, bool includePath = true) => ReadGit(git, path, root, arguments, includePath ? file : null, token);
    }

    private static string ReadNewFile(string file)
    {
        if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) return "Link · open the target explicitly";
        using var reader = new StreamReader(file, Encoding.UTF8, true);
        var chars = new char[MaxText];
        var text = new string(chars, 0, reader.ReadBlock(chars, 0, chars.Length));
        return text.Contains('\0') ? "Binary file" : reader.EndOfStream ? text : text + "\n… Preview truncated";
    }

    private static (int ExitCode, string Text) ReadGit(string git, string path, string directory, string[] arguments, string? file, CancellationToken token)
    {
        var start = new ProcessStartInfo(git) { WorkingDirectory = directory, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["PATH"] = path;
        start.ArgumentList.Add("--no-pager");
        start.ArgumentList.Add("--literal-pathspecs");
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        if (file is not null) { start.ArgumentList.Add("--"); start.ArgumentList.Add(file); }
        using var process = Process.Start(start) ?? throw new IOException("Could not start Git");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var stop = timeout.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var error = process.StandardError.ReadToEndAsync();
        var buffer = new char[MaxText];
        var count = process.StandardOutput.ReadBlock(buffer, 0, buffer.Length);
        if (count == buffer.Length) { timeout.Cancel(); return (0, new string(buffer) + "\n… Preview truncated"); }
        process.WaitForExit();
        token.ThrowIfCancellationRequested();
        if (timeout.IsCancellationRequested) throw new IOException("Git took longer than ten seconds. Refresh to retry.");
        return (process.ExitCode, process.ExitCode != 0 ? error.GetAwaiter().GetResult() : new string(buffer, 0, count));
    }

    private static void Synchronize(RichTextBox a, RichTextBox b)
    {
        var busy = false;
        void Scroll(object sender, ScrollChangedEventArgs args)
        {
            if (busy || args.VerticalChange == 0 || args.ExtentHeightChange != 0) return;
            busy = true;
            try { (sender == a ? b : a).ScrollToVerticalOffset(args.VerticalOffset); }
            finally { busy = false; }
        }
        a.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Scroll));
        b.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Scroll));
    }

    internal static RichTextBox Document(string text, bool diff = false)
    {
        var box = new RichTextBox { IsReadOnly = true, IsDocumentEnabled = false, BorderThickness = new Thickness(),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Brushes.Transparent, Padding = new Thickness(12, 6, 12, 10),
            FontSize = 13 };
        box.SetResourceReference(Control.FontFamilyProperty, "Font.Mono");
        box.SetResourceReference(Control.ForegroundProperty, "Text.Primary");
        var doc = box.Document;
        doc.Blocks.Clear();
        var margin = new Thickness(0);
        if (!diff || text.Length > 90000 || text.AsSpan().Count('\n') >= 3500)
        {
            doc.Blocks.Add(new Paragraph(new Run(text)) { Margin = margin });
            return box;
        }
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var para = new Paragraph(new Run(line)) { Margin = margin };
            if (line.Length > 0) para.SetResourceReference(TextElement.ForegroundProperty, line[0] switch
            { '+' => "State.Done", '-' => "State.Error", '@' => "Accent.Base", _ => "Text.Primary" });
            doc.Blocks.Add(para);
        }
        return box;
    }

    public bool Invoke(string action, JsonObject arguments)
    {
        if (action == "find" && _body.Content is RichTextBox box && arguments["text"]?.ToString() is { Length: > 0 } search)
        {
            var start = box.Document.ContentStart;
            while (start != null)
            {
                var index = start.GetTextInRun(LogicalDirection.Forward).IndexOf(search, StringComparison.OrdinalIgnoreCase);
                if (index >= 0)
                {
                    box.Selection.Select(start.GetPositionAtOffset(index)!, start.GetPositionAtOffset(index + search.Length)!);
                    start.Paragraph?.BringIntoView(); box.Focus(); return true;
                }
                start = start.GetNextContextPosition(LogicalDirection.Forward);
            }
            return false;
        }
        if (action == "preview.open")
        {
            _line = arguments["line"]?.GetValue<int>() ?? 0;
            _column = arguments["column"]?.GetValue<int>() ?? 1;
            Open(arguments["path"]?.GetValue<string>());
        }
        else if (action == "refresh") Refresh();
        else if (action is "zoomIn" or "zoomOut" or "zoomReset")
        {
            _zoom = action == "zoomReset" ? 1 : Math.Clamp(_zoom + (action == "zoomIn" ? .1 : -.1), .4, 3);
            _body.LayoutTransform = new ScaleTransform(_zoom, _zoom);
        }
        else return false;
        return true;
    }

    public void Focus() { if (_body.Content is RichTextBox box) box.Focus(); else _root.Focus(); }
    public void Dispose() { _disposed = true; _reader?.Cancel(); _reader?.Dispose(); _watch?.Dispose(); _refresh.Stop(); _idle.Stop(); }
}
