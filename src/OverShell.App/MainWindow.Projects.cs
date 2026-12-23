using System.IO;
using System.Text.Json.Nodes;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    private AppCatalog CatalogFor(string cwd)
    {
        // Most projects have no local contributions. Avoid reading unapproved files
        // on every selection change, and never let a broken project disable local apps.
        if (!Directory.Exists(Path.Combine(AppPaths.StateRoot, "trusted-projects"))) return _apps;
        try
        {
            var project = ProjectTools.Discover(cwd);
            return project?.Approved(AppPaths.StateRoot) == true ? _apps.WithProject(project) : _apps;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _trace.Write("project: " + ex.Message);
            return _apps;
        }
    }

    private void InitializeProjects()
    {
        _commands.Register("project.trust", "Project: Review trust…", "Projects", () => ChooseTask(trust: true));
        _commands.Register("project.tasks", "Project: Run a task…", "Projects", () => ChooseTask(false));
        _commands.Register("project.workspaces", "Project: Open a workspace recipe…", "Projects", () => ChooseTask(false, workspaces: true));
        _commands.Register("project.task", "Project: Run a named task", "Projects", invocation =>
        {
            if (invocation.Arguments["id"] == null) ChooseTask(false);
            else
            {
                invocation.Arguments["source"] ??= CommandBlock(invocation);
                NotifyBlockResult(BlockRequest("task", invocation.Arguments));
            }
            return true;
        });
    }

    private async void ChooseTask(bool trust, bool workspaces = false)
    {
        try
        {
            if (CurrentBlock is not { } source) return;
            var cwd = Block(source).Directory;
            var project = await Task.Run(() => ProjectTools.Discover(cwd)) ?? throw new ArgumentException("No .overshell configuration here");
            if (trust || !project.Approved(AppPaths.StateRoot))
            {
                var approved = project.Approved(AppPaths.StateRoot);
                var choice = await _shell.Ui.AskAsync($"{project.Root} · {project.Tasks.Count} tasks · {project.Apps.Count} apps · {project.Workspaces.All.Count} workspaces · executable configuration",
                    ["Cancel", "Inspect folder", approved ? "Revoke trust" : "Trust this version"]);
                if (choice == 1) OpenFolder(Path.Combine(project.Root, ".overshell"));
                if (choice != 2) return;
                if (!approved) _ = _apps.WithProject(project);
                project.SetApproved(AppPaths.StateRoot, !approved);
                if (trust || approved) { ShowStatusMessage(approved ? "Project trust revoked" : "Project configuration trusted"); return; }
            }
            var items = workspaces ? project.Workspaces.All.Select(w => new PickItem(w.Name, w.Description, $"{w.Tabs.Count} tabs", Tag: Workspace.Slug(w.Name))) :
                project.Tasks.Select(p => new PickItem(p.Key, p.Value.Command ?? p.Value.Process?.CommandLine ?? p.Value.App, Tag: p.Key));
            var item = await _shell.Ui.PickAsync("▶", workspaces ? "No project workspaces" : "No project tasks", items.ToList());
            if (item?.Tag is string id) NotifyBlockResult(BlockRequest(workspaces ? "project" : "task", new() { ["id"] = id, ["cwd"] = cwd,
                ["source"] = source, ["activate"] = true, ["revision"] = project.Revision }));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }

    private JsonObject ProjectAction(JsonObject args, bool controlled, bool workspaces = false)
    {
        var source = SourceId(args) ?? throw new ArgumentException("No source block");
        var origin = Block(source);
        if (controlled) CheckControl(origin);
        var cwd = Path.GetFullPath(Field(args, "cwd") ?? ".", origin.Directory);
        var project = ProjectTools.Discover(cwd) ?? throw new ArgumentException("No .overshell project configuration here");
        var id = Required(args, "id");
        if (id == "list") return new() { ["tasks"] = Node(project.Tasks.Where(p => !controlled || p.Value.AllowControl).Select(p => p.Key)),
            ["workspaces"] = Node(project.Workspaces.All.Select(w => new { Id = Workspace.Slug(w.Name), w.Name, w.Description })),
            ["trusted"] = project.Approved(AppPaths.StateRoot) };
        if (!project.Approved(AppPaths.StateRoot) || Field(args, "revision") is { } revision && revision != project.Revision)
            throw new ArgumentException("Review this version with Project: Review trust… first");
        var catalog = _apps.WithProject(project);
        var activate = args["activate"]?.GetValue<bool>() ?? !controlled;
        if (workspaces)
        {
            var recipe = project.Workspaces.Find(id) ?? throw new ArgumentException("No project workspace named " + id);
            if (recipe.Blocks is not null || recipe.Tabs.Count is < 1 or > 32)
                throw new ArgumentException("Use 1–32 tab entries, including layout apps, in a shared workspace");
            var plans = new List<PreparedOpen>();
            foreach (var tab in recipe.Tabs)
            {
                var directory = project.ProjectDirectory(tab.Cwd);
                var app = tab.App;
                if (app is null && tab.Intent is null)
                {
                    var shell = catalog.Resolve("terminal", null, new(source, "", "main", directory, _live.Name, controlled));
                    if (tab.Profile is not null)
                    {
                        app = "project.shell." + plans.Count;
                        catalog.AddProjectApp(shell with { Id = app, Profile = tab.Profile, Provides = null }, project);
                    }
                    else app = shell.Id;
                }
                if (tab.Command?.Any(char.IsControl) == true || tab.Command is not null && (tab.App is not null || tab.Intent is not null))
                    throw new ArgumentException("Use a single command line in a shell tab");
                var prepared = PrepareOpen(new(app, tab.Intent, source, directory, tab.Input, tab.Label,
                    new(tab.Detached ? "detached" : "tab"), Activate: activate && plans.Count == 0, New: true), controlled, false, catalog);
                plans.Add(prepared with { Command = tab.Command, Group = tab.Group, Prompt = tab.Prompt, PreserveOrder = true });
            }
            var opened = new JsonArray();
            ApplyBlockBatch(_ =>
            {
                foreach (var prepared in plans) opened.Add(OpenPrepared(prepared).Id);
            }, track: !controlled);
            return new() { ["blocks"] = opened };
        }
        if (!project.Tasks.TryGetValue(id, out var task) || controlled && !task.AllowControl) throw new ArgumentException("Task unavailable: " + id);
        var working = project.WorkingDirectory(task);
        var taskApp = task.App ?? "terminal";
        if (task.Process is not null)
        {
            taskApp = "task." + id;
            catalog.AddProjectApp(new AppManifest(taskApp, "terminal", id, Process: task.Process, OnExit: TabExitBehavior.Keep, AllowControl: task.AllowControl), project);
        }
        var launch = PrepareOpen(new(taskApp, Source: source, Cwd: working, Title: id, Activate: activate, Presentation: task.Presentation,
            New: task.App == null), controlled, false, catalog);
        var companion = task.Companion is { } spec ? spec with { Cwd = working, Source = source,
            Companion = new(Key: spec.Companion?.Key ?? "preview", Follow: spec.Companion?.Follow ?? true), Activate = false } : null;
        if (companion != null)
        {
            var validation = companion with { Companion = new(Key: "check-" + Guid.NewGuid().ToString("N")) };
            _ = PrepareOpen(validation, controlled, false, catalog);
        }
        LiveBlock? result = null;
        ApplyBlockBatch(initial =>
        {
            result = OpenPrepared(launch with { Command = task.Command });
            if (companion != null) OpenContent(companion with { Source = result.Id }, controlled, catalog: catalog);
            if (!task.AllowControl)
                foreach (var created in _blocks.Values.Where(b => !initial.Contains(b.Id))) created.ControlDenied = true;
        }, track: !controlled);
        return DescribeBlock(result!);
    }
}
