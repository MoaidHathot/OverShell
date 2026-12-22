using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.VisualBasic.FileIO;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

/// <summary>Read-only inspectors share a searchable, virtualized table and a detail pane.</summary>
internal sealed class InspectionBlock : IBlockContent
{
    private readonly DockPanel _root = Surface(new DockPanel());
    private readonly TextBox _query = BlockControls.Input();
    private readonly TextBlock _summary = Text("", 12, "Text.Secondary");
    private readonly DataGrid _grid = new() { IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
        HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        BorderThickness = new(0), RowHeight = 31, ColumnHeaderHeight = 32, EnableColumnVirtualization = true, EnableRowVirtualization = true,
        MaxColumnWidth = 430, MinColumnWidth = 92, SelectionMode = DataGridSelectionMode.Single, FontSize = 13 };
    private readonly TextBox _detail = BlockControls.Input();
    private readonly string _host;
    internal string BaseDirectory { get; set; }
    private readonly JsonObject _input;
    private readonly Func<DataTable>? _resources;
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private CancellationTokenSource? _work;
    private string? _path;
    private bool _disposed;
    private DataTable? _table;
    public object View => _root;
    public IReadOnlyList<string> Capabilities => ["refresh", "find", "preview.open"];

    public InspectionBlock(BlockHostContext context, Func<DataTable>? resources = null)
    {
        _host = context.Plan.App.Host;
        BaseDirectory = context.Plan.Directory;
        _input = context.Plan.Input;
        _path = context.Plan.Input["path"]?.ToString();
        _resources = resources;
        var bar = new DockPanel { Margin = new(12, 10, 12, 8) };
        if (_host != "resources") Dock(bar, Icon("\uE8E5", "Choose a file", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { InitialDirectory = BaseDirectory };
            if (dlg.ShowDialog(Window.GetWindow(_root)) == true) { _input["path"] = _path = dlg.FileName; Load(); }
        }), System.Windows.Controls.Dock.Right);
        Dock(bar, Icon("\uE72C", "Refresh", Load), System.Windows.Controls.Dock.Right);
        _query.Tag = "Filter rows…";
        _query.TextChanged += (_, _) => Filter();
        bar.Children.Add(_query);
        Dock(_root, bar, System.Windows.Controls.Dock.Top);
        _summary.Margin = new(16, 4, 12, 10);
        Dock(_root, _summary, System.Windows.Controls.Dock.Top);
        _detail.IsReadOnly = true;
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _detail.Height = 108;
        _detail.Visibility = Visibility.Collapsed;
        _detail.Margin = new(10);
        Dock(_root, _detail, System.Windows.Controls.Dock.Bottom);
        _grid.SetResourceReference(Control.BackgroundProperty, "Surface.Base");
        _grid.SetResourceReference(Control.ForegroundProperty, "Text.Primary");
        _grid.SetResourceReference(DataGrid.RowBackgroundProperty, "Surface.Base");
        _grid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "Surface.Chrome");
        _grid.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "Surface.Border");
        _grid.ColumnHeaderStyle = (Style)Application.Current.FindResource("Block.Column");
        _grid.CellStyle = (Style)Application.Current.FindResource("Block.Cell");
        _grid.AutoGeneratingColumn += (_, e) =>
        {
            if (e.Column is not DataGridTextColumn text) return;
            var outcome = _host == "tests" && e.PropertyName == "Outcome";
            text.ElementStyle = (Style)Application.Current.FindResource(outcome ? "Block.Outcome" : "Block.CellText");
            if (_host == "tests" && e.PropertyName == "Test" || _host == "log" && e.PropertyName == "Message")
                text.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            if (_host == "tests" && e.PropertyName == "Detail") e.Cancel = true; // failure text is in the expandable detail panel
        };
        _grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _grid.SelectedItem != null) { _grid.UnselectAll(); _query.Focus(); e.Handled = true; }
        };
        _grid.SelectionChanged += (_, _) =>
        {
            if (_grid.SelectedItem is not DataRowView item) { _detail.Visibility = Visibility.Collapsed; return; }
            _detail.Text = string.Join("\n", item.Row.Table.Columns.Cast<DataColumn>().Select(c => $"{c.ColumnName}:  {item.Row[c]}"));
            _detail.Visibility = Visibility.Visible;
            _detail.ToolTip = "Esc in the table clears the selection and resumes automatic refresh";
        };
        _root.Children.Add(_grid);
        _timer.Tick += (_, _) => { if (_work is null && _grid.SelectedItem == null) Load(); };
        _root.IsVisibleChanged += (_, _) =>
        {
            if (!_root.IsVisible || _disposed) { _timer.Stop(); _work?.Cancel(); return; }
            if (_host is "log" or "resources" or "tests") _timer.Start();
            if (_table is null || _timer.IsEnabled) Load();
        };
    }

    private async void Load()
    {
        if (_disposed) return;
        _work?.Cancel();
        using var work = _work = new CancellationTokenSource();
        var path = _path;
        var directory = BaseDirectory;
        try
        {
            var result = _resources?.Invoke() ?? await Task.Run(() => Read(directory, path, work.Token), work.Token);
            if (_disposed || work.IsCancellationRequested) return;
            _table = result;
            Filter();
            if (_host == "log" && _grid.Items.Count > 0) _grid.ScrollIntoView(_grid.Items[^1]);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!_disposed && !work.IsCancellationRequested) { _summary.Text = e.Message; _summary.ToolTip = e.Message; _grid.ItemsSource = null; _table = null; }
        }
        finally { if (_work == work) _work = null; }
    }

    private void Filter()
    {
        if (_table is null) return;
        var query = _query.Text.Trim();
        var visible = _table;
        if (query.Length > 0)
        {
            visible = _table.Clone();
            foreach (DataRow row in _table.Rows)
                if (row.ItemArray.Any(v => v?.ToString()?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)) visible.ImportRow(row);
        }
        _grid.ItemsSource = visible.DefaultView;
        _summary.Text = query.Length == 0 && _host == "tests" ? _table.TableName : $"{_table.TableName}    ·    {visible.Rows.Count:N0} rows";
        _summary.ToolTip = _path ?? _table.TableName;
    }

    private DataTable Read(string directory, string? path, CancellationToken token)
    {
        if (path is null && _host == "tests")
        {
            var dir = Path.Combine(directory, "TestResults");
            if (Directory.Exists(dir)) path = Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2,
                    AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }).Take(1000)
                .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".trx" or ".xml").MaxBy(File.GetLastWriteTimeUtc);
        }
        if (path is null) return new(_host == "tests" ? "Choose a TRX or JUnit report to see results" : "Choose a file to inspect");
        path = Path.GetFullPath(path, directory);
        var table = new DataTable(Path.GetFileName(path));
        if (_host == "database")
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = "PRAGMA trusted_schema = OFF; SELECT name, type, sql FROM sqlite_schema WHERE type IN ('table','view') ORDER BY name LIMIT 200";
            table.Columns.Add("Name"); table.Columns.Add("Kind"); table.Columns.Add("Schema");
            using var rows = sql.ExecuteReader();
            while (rows.Read()) table.Rows.Add(rows.GetString(0), rows.GetString(1), rows[2].ToString());
            return table;
        }
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (_host == "log")
        {
            table.Columns.Add("Line", typeof(int)); table.Columns.Add("Message");
            if (stream.Length > 262144) stream.Seek(-262144, SeekOrigin.End);
            using var log = new StreamReader(stream);
            var lines = log.ReadToEnd().ReplaceLineEndings("\n").Split('\n').TakeLast(1200);
            foreach (var line in lines) table.Rows.Add(table.Rows.Count + 1, line);
            return table;
        }
        if (stream.Length > 16 * 1024 * 1024) throw new IOException("Choose a file smaller than 16 MiB");
        if (_host == "tests")
        {
            using var reader = XmlReader.Create(stream, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16000000 });
            var xml = XDocument.Load(reader);
            table.Columns.Add("Outcome"); table.Columns.Add("Test"); table.Columns.Add("Duration"); table.Columns.Add("Detail");
            foreach (var test in xml.Descendants().Where(x => x.Name.LocalName is "UnitTestResult" or "testcase").Take(5000))
            {
                token.ThrowIfCancellationRequested();
                var problem = test.Descendants().FirstOrDefault(n => n.Name.LocalName is "failure" or "error" or "ErrorInfo");
                var result = test.Attribute("outcome")?.Value ?? (problem != null ? "Failed" : test.Elements().Any(c => c.Name.LocalName == "skipped") ? "Skipped" : "Passed");
                var seconds = test.Attribute("time")?.Value;
                var duration = test.Attribute("duration")?.Value ?? (double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var time) ?
                    time < 1 ? $"{time * 1000:0.##} ms" : $"{time:0.##} s" : seconds);
                table.Rows.Add(result, test.Attribute("testName")?.Value ?? test.Attribute("name")?.Value, duration,
                    problem?.Attribute("message")?.Value ?? problem?.Value);
            }
            var failed = table.Rows.Cast<DataRow>().Count(r => r[0].ToString() is "Failed" or "Error" or "Timeout" or "Aborted");
            var passed = table.Rows.Cast<DataRow>().Count(r => r[0].ToString() == "Passed");
            var skipped = table.Rows.Count - passed - failed;
            table.TableName = $"{passed} passed   ·   {failed} failed" + (skipped > 0 ? $"   ·   {skipped} other" : "") + $"   ·   {table.TableName}";
            return table;
        }
        using var parser = new TextFieldParser(stream, Encoding.UTF8) { HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(path.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase) ? "\t" : ",");
        foreach (var column in (parser.ReadFields() ?? []).Take(64))
        {
            var name = column;
            for (var i = 2; table.Columns.Contains(name); i++) name = column + "_" + i;
            table.Columns.Add(name);
        }
        while (!parser.EndOfData && table.Rows.Count < 5000)
        {
            token.ThrowIfCancellationRequested();
            if (parser.ReadFields() is { } fields) table.Rows.Add(fields.Take(table.Columns.Count).ToArray());
        }
        return table;
    }

    public bool Invoke(string action, JsonObject args)
    {
        if (action == "find") { _query.Text = args["text"]?.ToString() ?? ""; return true; }
        if (action is not ("refresh" or "preview.open")) return false;
        if (args["path"] is { } path) _input["path"] = _path = Path.GetFullPath(path.ToString(), BaseDirectory);
        else if (action == "preview.open") { _input.Remove("path"); _path = null; }
        if (_root.IsVisible) Load(); else _table = null;
        return true;
    }
    public void Focus() => _query.Focus();
    public void Dispose() { _disposed = true; _timer.Stop(); _work?.Cancel(); }
}
