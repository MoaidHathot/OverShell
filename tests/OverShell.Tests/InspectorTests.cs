using System.Diagnostics;
using Microsoft.Data.Sqlite;
using OverShell.App.Blocks;
using OverShell.Core.Blocks;
using Xunit;

namespace OverShell.Tests;

public sealed class InspectorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("OverShell preview ").FullName;
    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, true);
    }

    [Fact]
    public void Database_pages_preserve_column_names_and_limit_cell_data_without_modifying_the_file()
    {
        var path = Path.Combine(_root, "data.db");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE "a"".b" ("c.d" INTEGER, "long text" TEXT, content BLOB);
                WITH RECURSIVE numbers(n) AS (VALUES(1) UNION ALL SELECT n+1 FROM numbers WHERE n<201)
                INSERT INTO "a"".b" SELECT n, printf('%2000d', n), zeroblob(1024) FROM numbers;
                CREATE VIEW "Nulls" AS SELECT NULL AS "empty";
                """;
            command.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(path);
        var page = InspectionBlock.ReadDatabase(path, "a\".b", 0, default);
        Assert.Equal(200, page.Rows.Count);
        Assert.Equal(true, page.ExtendedProperties["more"]);
        Assert.Equal("c.d", page.Columns[0].Caption);
        Assert.True(page.Rows[0][1].ToString()!.Length < 1100);
        Assert.Contains("1024 bytes", page.Rows[0][2].ToString());
        Assert.Equal("201", Assert.Single(InspectionBlock.ReadDatabase(path, "a\".b", 1, default).Rows.Cast<System.Data.DataRow>())[0]);
        Assert.Equal("NULL", InspectionBlock.ReadDatabase(path, "Nulls", 0, default).Rows[0][0]);
        Assert.Throws<SqliteException>(() => InspectionBlock.ReadDatabase(path, "Nulls\"; DROP VIEW Nulls; --", 0, default));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Working_tree_includes_new_files_but_not_ignored_files_and_does_not_stage_them()
    {
        void Git(params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = _root, UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var p = Process.Start(start)!;
            Assert.True(p.WaitForExit(10000) && p.ExitCode == 0);
        }
        Git("init", "-q");
        File.WriteAllText(Path.Combine(_root, ".gitignore"), "ignored.txt\n");
        File.WriteAllText(Path.Combine(_root, "ignored.txt"), "ignored");
        Git("add", ".gitignore");
        var file = Path.Combine(_root, "new [one] café.txt");
        File.WriteAllText(file, "Untracked content");
        Assert.Contains("new [one] café.txt", DocumentBlock.Diff(_root, null, default));
        Git("-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "initial");
        var summary = DocumentBlock.Diff(_root, null, default);
        Assert.Contains("+ New file  ·  new [one] café.txt", summary);
        Assert.DoesNotContain("ignored.txt", summary);
        Assert.Contains("Untracked content", DocumentBlock.Diff(_root, file, default));
        Git("diff", "--exit-code", "--cached");
        File.WriteAllText(Path.Combine(_root, "settings.jsonc"), """{"intents":{"git.diff":{"default":"lazygit"}}}""");
        var apps = AppCatalog.Load(_root);
        var origin = new BlockContext("shell", "page", "main", _root);
        apps.HasExecutable = _ => true;
        Assert.Equal("lazygit", apps.Plan(new(Intent: "git.diff"), origin).App.Id);
        apps.HasExecutable = _ => false;
        Assert.Equal("builtin.diff", apps.Plan(new(Intent: "git.diff"), origin).App.Id);
    }
}
