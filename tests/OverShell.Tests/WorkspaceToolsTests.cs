using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public sealed class WorkspaceToolsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private string Project => Path.Combine(_root, "repo");
    private string Personal => Path.Combine(_root, "dotfiles");
    private string State => Path.Combine(_root, "state");
    public void Dispose() => Directory.Delete(_root, true);

    private string Write(string name, string value)
    {
        var path = Path.GetFullPath(name, _root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, value);
        return path;
    }

    [Theory]
    [InlineData("ready at http://127.0.0.1:8080/cart?x=1 (dev)", "http://127.0.0.1:8080/cart?x=1")]
    [InlineData("\u001b[1mhttps://[::1]:5173/\u001b[0m", "https://[::1]:5173/")]
    [InlineData("http://localhost:123456", null)]
    [InlineData("http://localhost:0", null)]
    [InlineData("http://localhost:1234.example.com/", null)]
    [InlineData("https://example.com:3000", null)]
    [InlineData("http://localhost:90000 or http://localhost:5555", "http://localhost:5555")]
    public void Server_discovery_only_offers_a_complete_loopback_authority(string line, string? expected) =>
        Assert.Equal(expected, SmartOpen.Server(line));

    [Fact]
    public void Open_location_retains_the_literal_file_and_line_across_rule_and_process_resolution()
    {
        var path = Write("repo/source file.cs", "class C {}");
        OpenRule[] rules = [new(new(Extensions: [".cs"]), "files.edit", "neovim", "left"), new(new(), "files.preview")];
        var request = SmartOpen.Resolve("source file.cs:15:8", Project, rules);
        Assert.Equal("left", request.Presentation?.Direction);
        var catalog = new AppCatalog(Personal) { HasExecutable = _ => true };
        var plan = catalog.Plan(request, new("id", "tab", "main", Project));
        Assert.Equal(["+call cursor(15,8)", "--", path], plan.Process!.Arguments);
        Assert.Equal("files.browse", SmartOpen.Resolve(".", Project).Intent);
        Assert.Equal("code.view", SmartOpen.Resolve(new Uri(path).AbsoluteUri, Project).Intent);
        Assert.Equal("code.view", SmartOpen.Resolve(path + ":3", Project).Intent);
        Assert.Throws<ArgumentException>(() => SmartOpen.Resolve("https://example.org/", Project, rules, localOnly: true));
        Assert.Throws<ArgumentException>(() => SmartOpen.Resolve("file://server/test.md", Project, rules, localFilesOnly: true));
    }

    [Theory]
    [InlineData("report.TRX", "tests.inspect")]
    [InlineData("log.jsonl", "logs.view")]
    [InlineData("README.md", "markdown.preview")]
    [InlineData("values.yaml", "data.inspect")]
    [InlineData("steps.ipynb", "notebook.view")]
    [InlineData("changes.csv", "table.view")]
    [InlineData("diagram.mmd", "diagram.view")]
    public void Routed_file_has_an_installed_default_provider(string name, string expected)
    {
        Write("repo/" + name, "");
        var request = SmartOpen.Resolve(name, Project);
        Assert.Equal(expected, request.Intent);
        Assert.Contains(expected, new AppCatalog(Personal).Plan(request, new("a", "p", "w", Project)).App.Provides!);
    }

    [Fact]
    public void Project_revision_includes_workspaces_tasks_and_companion_settings_and_stops_at_git_boundaries()
    {
        var file = Write("repo/.overshell/tasks.jsonc", """{"build":{"command":"dotnet build","cwd":"src"}}""");
        var src = Directory.CreateDirectory(Path.Combine(Project, "src")).FullName;
        var first = ProjectTools.Discover(src)!;
        Assert.False(first.Approved(State));
        first.SetApproved(State, true);
        Assert.True(ProjectTools.Discover(Project)!.Approved(State));
        Assert.Equal(src, first.WorkingDirectory(first.Tasks["build"]));
        File.WriteAllText(file, """{"build":{"command":"dotnet test"}}""");
        var next = ProjectTools.Discover(Project)!;
        Assert.Equal("dotnet build", first.Tasks["build"].Command);
        Assert.False(next.Approved(State));
        next.SetApproved(State, true);
        Write("repo/.overshell/workspaces/ship.jsonc", """{"tabs":[{"app":"project-explorer"}]}""");
        next = ProjectTools.Discover(Project)!;
        Assert.Equal("project-explorer", next.Workspaces.Find("ship")!.Tabs.Single().App);
        Assert.False(next.Approved(State));
        next.SetApproved(State, true);
        Write("repo/.overshell/companions.jsonc", """{"defaults":{"placement":"below"}}""");
        Assert.False(ProjectTools.Discover(Project)!.Approved(State));
        first.SetApproved(State, false);
        Assert.False(first.Approved(State));
        Write("repo/src/.git", "gitdir: ../.git/worktrees/sample");
        Assert.Null(ProjectTools.Discover(src));
    }

    [Fact]
    public void Project_overlay_keeps_personal_paths_providers_and_controls_but_resolves_project_apps_under_project_root()
    {
        Write("dotfiles/apps/personal.jsonc", """{"host":"terminal","process":{"executable":"tools/pick.exe","arguments":["{configDir}"]},"provides":["files.browse"]}""");
        Write("dotfiles/settings.jsonc", """{"intents":{"files.browse":"personal"},"blocks":{"allowControl":false}}""");
        Write("repo/.overshell/apps/shared.jsonc", """{"host":"terminal","process":{"executable":"tools/shared.exe","arguments":["{configDir}"]},"provides":["files.pick","files.browse"]}""");
        Write("repo/.overshell/settings.jsonc", """{"intents":{"files.browse":"shared","files.pick":"shared"},"blocks":{"allowControl":true}}""");
        Write("repo/.overshell/companions.jsonc", """{"rules":[{"when":{"app":"shared"},"companion":{"intent":"files.preview"}}]}""");
        var personal = AppCatalog.Load(Personal);
        personal.HasExecutable = _ => true;
        var apps = personal.WithProject(ProjectTools.Discover(Project)!);
        Assert.False(apps.Settings.AllowControl);
        Assert.Equal("shared", apps.Companions.Rules!.Single().When.App);
        var context = new BlockContext("a", "t", "w", Project);
        var fromHome = apps.Plan(new(Intent: "files.browse"), context).Process!;
        Assert.Equal(Path.Combine(Personal, "tools", "pick.exe"), fromHome.Executable);
        Assert.Equal(Personal, fromHome.Arguments!.Single());
        var shared = apps.Plan(new(Intent: "files.pick"), context).Process!;
        Assert.Equal(Path.Combine(Project, ".overshell", "tools", "shared.exe"), shared.Executable);
        Assert.Equal(Path.Combine(Project, ".overshell"), shared.Arguments!.Single());
        Assert.DoesNotContain(personal.Apps, a => a.Id == "shared");
    }

    [Theory]
    [InlineData("{\"run\":{\"app\":\"browser\",\"command\":\"test\"}}")]
    [InlineData("{\"run\":{\"command\":\"test\",\"cwd\":\"../sibling\"}}")]
    [InlineData("{\"run\":{\"command\":\"one\\ntwo\"}}")]
    public void Invalid_project_tasks_are_rejected_before_approval(string json)
    {
        Write("repo/.overshell/tasks.jsonc", json);
        Assert.Throws<ArgumentException>(() => ProjectTools.Discover(Project));
    }

    [Fact]
    public void Picker_state_is_host_owned_and_controlled_paths_are_local_even_with_remote_web_enabled()
    {
        Write("dotfiles/settings.jsonc", """{"blocks":{"allowRemoteWeb":true}}""");
        var apps = AppCatalog.Load(Personal);
        var context = new BlockContext("test", "p", "main", _root, Controlled: true);
        foreach (var field in new[] { "picker", "chooser", "Chooser" })
            Assert.Throws<ArgumentException>(() => apps.Plan(new("builtin.files", Input: new JsonObject { [field] = true }), context));
        Assert.Throws<ArgumentException>(() => apps.Plan(new("builtin.preview", Input: new JsonObject { ["path"] = @"\\server\share\file.txt" }), context));
        Assert.Equal("browser", apps.Plan(new("browser", Input: new JsonObject { ["url"] = "https://example.test" }), context).App.Id);
    }

    [Fact]
    public void Nested_geometry_prefers_shared_edges_and_never_targets_hidden_stack_entries()
    {
        var layout = new BlockLayout();
        var page = layout.Add(PaneTree.Leaf("left"));
        layout.Place(PaneTree.Leaf("top"), new("split", Size: "60%"), "left", false);
        layout.Place(PaneTree.Leaf("bottom"), new("split", "below", "67%"), "top", false);
        layout.Place(PaneTree.Leaf("hidden"), new("split"), "bottom", false, true);
        Assert.Equal("bottom", page.Root.Neighbor("left", "right"));
        Assert.Equal("top", page.Root.Neighbor("bottom", "above"));
        Assert.Null(page.Root.Neighbor("hidden", "left"));
        page.Swap("left", "bottom");
        Assert.Equal("bottom", page.Root.Neighbor("left", "left"));
        Assert.Equal("left", page.Focused);
        page.Balance();
        Assert.Equal(.5, page.Root.Second!.Ratio);
        Assert.Equal("top", page.Root.Neighbor("bottom", "right"));
        Assert.Equal("above", PaneTree.DropZone(.5, .01));
        Assert.Equal("stack", PaneTree.DropZone(.5, .5));
        Assert.Equal("right", PaneTree.DropZone(.99, .4));
    }

    [Fact]
    public void Reopening_keeps_subsequent_tabs_links_and_resizes_and_undo_only_parks_new_participants()
    {
        var layout = new BlockLayout();
        var page = layout.Add(PaneTree.Leaf("source"));
        layout.Place(PaneTree.Leaf("preview"), new("split"), "source", true);
        layout.Place(PaneTree.Leaf("tests"), new("split"), "preview", true, true);
        layout.Link("tests", new("source", "report", "session", true));
        var before = layout.Capture("tests");
        layout.Remove("tests");
        Assert.Equal("preview", page.Focused);
        page.Resize("source", .23);
        var other = layout.Add(PaneTree.Leaf("other"));
        layout.Add(PaneTree.Leaf("reopened"));
        layout.Reopen(before, "tests", "reopened");
        Assert.Same(other, layout.Page("other"));
        Assert.True(other.IsTab);
        Assert.Equal(.23, page.Root.Ratio, 4);
        Assert.Equal("report", layout.Links["reopened"].Key);
        Assert.Equal(["source", "reopened"], page.Root.Visible());
        var undo = layout.Capture("reopened");
        layout.Place(PaneTree.Leaf("split"), new("split"), "source", true);
        var redo = layout.Capture("split");
        var later = layout.Add(PaneTree.Leaf("later"));
        var live = layout.Pages.SelectMany(p => p.Root.Ids()).ToArray();
        layout.Restore(undo, live, new HashSet<string> { "split" });
        Assert.True(layout.Page("split").Hidden);
        Assert.True(later.IsTab);
        Assert.Same(later, layout.Page("later"));
        layout.Restore(redo, live);
        Assert.Same(layout.Page("source"), layout.Page("split"));
        Assert.Equal(live.Order(), layout.Pages.SelectMany(p => p.Root.Ids()).Order());
    }

    [Fact]
    public void A_saved_stack_recipe_round_trips_without_silently_overwriting_another_definition()
    {
        var app = new AppManifest("source-and-tests", "layout", Layout: new(Split: "stack", Children:
            [new("source", Intent: "code.view"), new("tests", Intent: "tests.inspect")]), Instance: new("worktree"));
        var file = WorkspaceDoctor.WriteRecipe(Personal, app);
        Assert.True(File.Exists(file));
        Assert.Throws<IOException>(() => WorkspaceDoctor.WriteRecipe(Personal, app));
        var catalog = AppCatalog.Load(Personal);
        var context = new BlockContext("a", "t", "w", _root);
        var recipe = BlockRecipe.Compile(catalog, catalog.Plan(new(app.Id), context), context);
        Assert.Equal(2, recipe.Leaves.Count);
        Assert.Single(recipe.Tree.Visible());
        Assert.True(WorkspaceDoctor.Inspect(Personal, ["settings", "validate"], _root).Ok);
    }

    [Fact]
    public void Cli_options_reach_the_correct_mode_task_picker_and_viewport_fields()
    {
        var (op, args) = BlockClient.Parse(["mode", "review", "--tests", "suite.xml", "--plan", "Notes", "--source", "abc"], _root);
        Assert.Equal("mode", op);
        Assert.Equal("abc", args["source"]!.ToString());
        Assert.Equal("suite.xml", args["input"]!["tests"]!.ToString());
        Assert.Equal("task", BlockClient.Parse(["task", "build"], _root).Operation);
        Assert.Equal("project", BlockClient.Parse(["project", "list"], _root).Operation);
        var picker = BlockClient.Parse(["pick", "files", "--multiple", "--json"], _root).Body;
        Assert.True(picker["input"]!["multiple"]!.GetValue<bool>());
        Assert.Equal(390, BlockClient.Parse(["block", "viewport", "--width", "390", "--height", "844"], _root).Body["width"]!.GetValue<int>());
        var initial = BlockClient.Parse(["open", "web.browse", "--html", "<title>Cart</title>"], _root).Body;
        var update = BlockClient.Parse(["block", "html.update", "--id", "target", "--html", "<title>Cart</title>"], _root).Body;
        Assert.Equal("<title>Cart</title>", initial["input"]!["html"]!.ToString());
        Assert.Equal(initial["input"]!["html"]!.ToString(), update["html"]!.ToString());
        Assert.Equal(8, BlockClient.Parse(["block", "preview.open", "--path", "a.cs", "--line", "8"], _root).Body["line"]!.GetValue<int>());
    }

    [Fact]
    public void Structured_preview_handles_document_boundaries_quoted_keys_and_multiline_values_without_expanding_aliases()
    {
        var yaml = StructuredDocument.Parse("job: &step [a, b]\n'copy: job': *step\nlog: |\n  a\n  b\n---\n- {result: passed}\n", true).Root!;
        Assert.Equal("a", yaml[0]!["job"]![0]!.ToString());
        Assert.Equal("*step", yaml[0]!["copy: job"]!.ToString());
        Assert.Equal("a\nb\n", yaml[0]!["log"]!.ToString());
        Assert.Equal("passed", yaml[1]![0]!["result"]!.ToString());
        Assert.Throws<SharpYaml.YamlException>(() => StructuredDocument.Parse(new string('[', 40) + new string(']', 40), true));
        Assert.Throws<ArgumentException>(() => StructuredDocument.Parse(string.Concat(Enumerable.Repeat("- item\n", 8500)), true));
    }

    [Fact]
    public void A_nonterminal_only_workspace_is_archived_and_a_layout_change_is_an_autosave_boundary()
    {
        var now = DateTimeOffset.Now;
        SessionSnapshot Snapshot(double ratio) => new()
        {
            SavedAt = now, CloseReason = SessionCloseReason.Closed,
            Blocks = new([new("a", "builtin.files", "files"), new("b", "browser", "browser")],
                [new(PaneTree.Pair(PaneTree.Leaf("a"), PaneTree.Leaf("b"), "right", ratio), "b", new(), false, false, null, null)], "b", new(), [])
        };
        Assert.NotNull(SessionHistory.Archive(State, Snapshot(.4), out _));
        Assert.True(Assert.Single(SessionHistory.List(State)).HasContent);
        Assert.NotNull(SessionAutosaves.Write(State, Snapshot(.4), 7, out _));
        Assert.Null(SessionAutosaves.Write(State, Snapshot(.4), 7, out _));
        Assert.NotNull(SessionAutosaves.Write(State, Snapshot(.6), 7, out _));
    }

    [Fact]
    public void Exported_sdk_contains_cross_referenced_schemas_and_editor_types_but_no_executable_modes()
    {
        var sdk = WorkspaceDoctor.WriteSdk(Personal);
        Assert.True(File.Exists(Path.Combine(sdk, "contracts.json")));
        Assert.True(File.Exists(Path.Combine(sdk, "overshell.lua")));
        Assert.False(Directory.Exists(Path.Combine(Personal, "modes")));
        foreach (var schema in Directory.EnumerateFiles(sdk, "*.json")) Assert.NotNull(JsonNode.Parse(File.ReadAllText(schema))!["$schema"]);
        File.WriteAllText(Path.Combine(sdk, "overshell.lua"), "-- My edits");
        WorkspaceDoctor.WriteSdk(Personal);
        Assert.Equal("-- My edits", File.ReadAllText(Path.Combine(sdk, "overshell.lua")));
    }

    [Theory]
    [InlineData("lua")]
    [InlineData("jsonc")]
    public async Task Manager_templates_load_on_disk_and_do_not_override_an_existing_mode(string format)
    {
        var path = WorkspaceDoctor.WriteMode(Personal, "reviewers-desk", "Reviewer's desk", format);
        var modes = Core.Modes.ModeCatalog.Load(Personal);
        var command = modes.Commands.Single(c => c.Id == "mode.reviewers-desk");
        Assert.Equal("Reviewer's desk", command.Title);
        Assert.Equal(path, modes.Source(command.Id));
        var effect = Assert.Single(await modes.InvokeAsync(command.Id, new() { ["cwd"] = Project }));
        Assert.Equal("files.browse", effect.Arguments["intent"]!.ToString());
        Assert.Equal(Project, effect.Arguments["input"]!["path"]!.ToString());
        Assert.Throws<IOException>(() => WorkspaceDoctor.WriteMode(Personal, "reviewers-desk", "Other", format));
    }
}
