using System.Text.Json.Nodes;
using OverShell.App.Hosting;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;
using OverShell.Core.Shelf;
using Xunit;

namespace OverShell.Tests;

public sealed class WorkControlTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private ShelfStore Store => new(_root.FullName, new WindowsShelf());
    public void Dispose() => _root.Delete(true);
    private static SavedWork Work(string window) => new(Guid.NewGuid(), $"task-{window}", new() { Id = window }, window, DateTimeOffset.Now);

    [Fact]
    public async Task Offline_mcp_has_scoped_metadata_and_does_not_launch_or_mutate()
    {
        var main = Work("main");
        var other = Work("private");
        await Store.SaveAsync([main, other]);
        var server = McpServer.OverHttp(() => null, "test", () => new(Store, new(new() { Mcp = "write" }, "main", false, false)));
        Task<JsonNode?> Request(string method, string? tool = null, object? args = null) => server.HandleAsync(
            System.Text.Json.JsonSerializer.SerializeToNode(new { id = 1, jsonrpc = "2.0", method, @params = new { name = tool, arguments = args ?? new { } } }), CancellationToken.None);
        var catalog = (await Request("tools/list"))!.ToJsonString();
        Assert.Contains("overshell_list_saved", catalog);
        Assert.DoesNotContain("overshell_save_for_later", catalog);
        var result = (await Request("tools/call", "overshell_list_saved"))!.ToJsonString();
        Assert.Contains("task-main", result);
        Assert.DoesNotContain("task-private", result);
        Assert.True((await Request("tools/call", "overshell_get_saved", new { id = other.Id }))!["result"]!["isError"]!.GetValue<bool>());
        Assert.True((await Request("tools/call", "overshell_resume_saved", new { id = main.Id }))!["result"]!["isError"]!.GetValue<bool>());
        Assert.True((await Request("tools/call", "overshell_archive_saved", new { id = main.Id }))!["result"]!["isError"]!.GetValue<bool>());
        Assert.All((await Store.ReadAsync()).Items, i => Assert.False(i.Archived));
    }

    [Fact]
    public async Task A_local_only_app_stays_local_in_saved_work_even_with_management_access()
    {
        var item = Work("main") with { Tab = SavedWork.Capture(new() { Id = "local", ControlDenied = true }, false) };
        var access = new WorkAccess(new() { Mcp = "manage", McpOutput = true, McpDestructive = true }, "main", false, true);
        var control = new WorkControl(Store, access) { Snapshot = (_, _) => item };
        Assert.Equal(403, (await control.RunAsync("save_for_later", new() { ["tab"] = "local" })).Status);
        Assert.Empty((await Store.ReadAsync()).Items);
        await Store.SaveAsync([item]);
        var offline = new WorkControl(Store, access with { Online = false });
        Assert.Equal(0, (await offline.RunAsync("list_saved", new())).Body["total"]!.GetValue<int>());
        Assert.Equal(404, (await control.RunAsync("get_saved", new() { ["id"] = item.Id.ToString() })).Status);
    }

    [Fact]
    public async Task Transcript_and_deletion_permissions_are_independent_of_management_and_stale_revisions_fail()
    {
        var item = Work("main");
        var stored = (await Store.SaveAsync([item], new Dictionary<Guid, CapturedOutput> { [item.Id] = new("not metadata", "screen") })).Items.Single();
        var manage = new WorkControl(Store, new(new() { Mcp = "manage" }, "main", false, true));
        JsonObject args = new() { ["id"] = item.Id.ToString(), ["revision"] = stored.Revision.ToString() };
        Assert.Equal(403, (await manage.RunAsync("read_saved_output", args)).Status);
        Assert.Equal(403, (await manage.RunAsync("remove_saved", args)).Status);
        var extra = new WorkControl(Store, new(new() { Mcp = "manage", McpDestructive = true, McpOutput = true }, "main", false, true));
        Assert.Equal("not metadata", (await extra.RunAsync("read_saved_output", args)).Body["text"]!.GetValue<string>());
        Assert.Equal(409, (await extra.RunAsync("remove_saved", args)).Status);
        var archive = await manage.RunAsync("archive_saved", args);
        Assert.Equal(200, archive.Status);
        Assert.Equal(409, (await extra.RunAsync("remove_saved", args)).Status);
        args["revision"] = archive.Body["revision"]!.ToString();
        Assert.Equal(200, (await extra.RunAsync("remove_saved", args)).Status);
        Assert.Empty((await Store.ReadAsync()).Items);
    }
}
