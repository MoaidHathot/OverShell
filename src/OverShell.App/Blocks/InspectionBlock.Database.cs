using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

internal sealed partial class InspectionBlock
{
    private const int PageSize = 200;
    private string? _relation, _databasePath;
    private int _page;
    private Button? _tables, _rows, _nextPage, _prevPage;

    private void AddDatabaseNavigation()
    {
        var nav = new WrapPanel { Margin = new(12, 0, 12, 8) };
        nav.Children.Add(_tables = Button("Tables", () => Browse(null, 0)));
        nav.Children.Add(_rows = Button("View rows", BrowseSelection));
        nav.Children.Add(_prevPage = Button("Previous", () => Browse(_relation, _page - 1)));
        nav.Children.Add(_nextPage = Button("Next", () => Browse(_relation, _page + 1)));
        foreach (Button b in nav.Children) b.Margin = new(0, 0, 6, 4);
        Dock(_root, nav, System.Windows.Controls.Dock.Top);
        _grid.SelectionChanged += (_, _) => UpdateDatabaseActions(_work != null);
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(_grid, d) is DataGridRow) BrowseSelection();
        };
        _grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _relation == null) { BrowseSelection(); e.Handled = true; }
            else if (e.Key == Key.Back && _relation != null) { Browse(null, 0); e.Handled = true; }
        };
        UpdateDatabaseActions(false);
    }

    private void BrowseSelection()
    {
        if (_relation == null && _grid.SelectedItem is DataRowView row) Browse((string)row[0], 0);
    }

    private void Browse(string? name, int page)
    {
        if (_work != null || page < 0) return;
        _relation = name;
        _page = page;
        _table = null;
        _grid.ItemsSource = null;
        _query.Clear();
        _summary.Text = "Reading…";
        Load();
    }

    private void UpdateDatabaseActions(bool loading)
    {
        _tables!.Visibility = _relation == null ? Visibility.Collapsed : Visibility.Visible;
        _tables.IsEnabled = !loading;
        _rows!.Visibility = _relation == null ? Visibility.Visible : Visibility.Collapsed;
        _rows.IsEnabled = !loading && _grid.SelectedItem is DataRowView;
        _prevPage!.IsEnabled = !loading && _page > 0;
        _nextPage!.IsEnabled = !loading && _table?.ExtendedProperties["more"] is true;
        _query.Tag = _relation == null ? "Filter tables on this page…" : "Filter rows on this page…";
    }

    internal static DataTable ReadDatabase(string file, string? relation, int page, CancellationToken token)
    {
        static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
        var table = new DataTable();
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false,
            Mode = SqliteOpenMode.ReadOnly, DefaultTimeout = 3 }.ToString());
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "PRAGMA query_only=ON; PRAGMA trusted_schema=OFF;";
        sql.ExecuteNonQuery();
        using var stop = token.Register(() => SQLitePCL.raw.sqlite3_interrupt(db.Handle!));
        var note = "";
        if (relation == null)
        {
            sql.CommandText = "SELECT name, type, substr(sql,1,8000) FROM sqlite_schema WHERE type IN ('table','view') ORDER BY name";
            table.Columns.Add("Name"); table.Columns.Add("Kind"); table.Columns.Add("Schema");
        }
        else
        {
            // Quote identifiers, not values. Limit text and BLOBs in SQLite
            // itself, before allocating any managed strings for a row.
            var from = " FROM main." + Quote(relation);
            sql.CommandText = "SELECT *" + from + " LIMIT 0";
            var expressions = new List<string>();
            using (var fields = sql.ExecuteReader())
            {
                if (fields.FieldCount > 64) note = "  ·  first 64 columns";
                for (var i = 0; i < Math.Min(fields.FieldCount, 64); i++)
                {
                    var name = fields.GetName(i);
                    table.Columns.Add("Field" + i).Caption = name;
                    var column = Quote(name);
                    expressions.Add($"CASE typeof({column}) WHEN 'blob' THEN '[BLOB · ' || length({column}) || ' bytes]' " +
                        $"WHEN 'text' THEN substr({column},1,1024) || CASE WHEN length({column}) > 1024 THEN '…' ELSE '' END ELSE {column} END");
                }
            }
            sql.CommandText = "SELECT " + string.Join(',', expressions) + from;
        }
        var offset = checked(page * PageSize);
        sql.CommandText += " LIMIT $size OFFSET $offset";
        sql.Parameters.AddWithValue("$size", PageSize + 1);
        sql.Parameters.AddWithValue("$offset", offset);
        using var reader = sql.ExecuteReader();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (table.Rows.Count >= PageSize) { table.ExtendedProperties["more"] = true; break; }
            var row = table.NewRow();
            for (var i = 0; i < reader.FieldCount; i++) row[i] = reader.IsDBNull(i) ? "NULL" : reader.GetValue(i).ToString();
            table.Rows.Add(row);
        }
        var rows = table.Rows.Count == 0 ? "No rows" : $"{offset + 1:N0}–{offset + table.Rows.Count:N0}";
        table.TableName = $"{Path.GetFileName(file)}  /  {relation ?? "Tables and views"}  ·  {rows}  ·  read-only{note}";
        return table;
    }
}
