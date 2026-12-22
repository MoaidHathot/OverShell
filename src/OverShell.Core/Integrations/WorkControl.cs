using System.Text.Json;
using System.Text.Json.Nodes;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using OverShell.Core.Shelf;

namespace OverShell.Core.Integrations;

/// <summary>Capabilities describe the selected endpoint, not the machine. The
/// same permission check is performed on every request, including offline reads.</summary>
public sealed record WorkAccess(ShelfSettings Settings, string Workspace, bool Isolated, bool Online)
{
    private int Level => Settings.Mcp?.ToLowerInvariant() switch { "manage" => 3, "write" => 2, "read" => 1, _ => 0 };
    public bool Includes(SavedWork item) => Level > 0 && !item.Tab.ControlDenied && (item.Workspace == Workspace || Level == 3 && !Isolated);
    public bool Includes(DirectoryInstance item) => item.Name == Workspace || !Isolated && !item.Isolated;
    public bool Allows(string operation) => operation switch
    {
        "list_saved" or "get_saved" or "list_collections" => Level >= 1,
        "read_saved_output" => Level >= 1 && Settings.McpOutput,
        "save_for_later" or "update_saved" or "archive_saved" => Online && Level >= 2,
        "resume_saved" or "list_workspaces" or "get_workspace" or "get_resource_usage" => Online && Level == 3,
        "open_workspace" or "move_tabs" => Online && Level == 3 && !Isolated,
        "stop_saved" or "close_workspace" or "remove_saved" => Online && !Isolated && Level == 3 && Settings.McpDestructive,
        _ => false,
    };
}

public sealed record WorkResponse(int Status, JsonObject Body)
{
    public static WorkResponse Ok(object data) => new(200, JsonSerializer.SerializeToNode(data, Jsonc.SerializerOptions)!.AsObject());
    public static WorkResponse Error(string message, int status = 409) => new(status, new() { ["error"] = message });
}

/// <summary>Fixed vocabulary shared by MCP discovery and the authenticated UI
/// endpoint. Output and handoffs are data, never launch commands.</summary>
public sealed class WorkControl(ShelfStore store, WorkAccess access)
{
    public Func<Task<WorkRow[]>>? Inventory { get; init; }
    public Func<string, ShelfIndex, SavedWork>? Snapshot { get; init; }
    public Action<SavedWork>? Saved { get; init; }
    public Func<string, JsonObject, WorkRow?, Task<WorkResponse>>? Live { get; init; }

    public static string Required(JsonObject args, string name) => args[name]?.GetValue<string>() is { Length: > 0 } value
        ? value : throw new ArgumentException($"{name} is required");

    public async Task<WorkResponse> RunAsync(string operation, JsonObject args)
    {
        try
        {
            if (operation == "capabilities") return WorkResponse.Ok(new { tools = McpServer.WorkOperations.Where(access.Allows).ToArray() });
            if (!access.Allows(operation)) return WorkResponse.Error("This saved-work operation is disabled or not available offline", 403);
            if (operation is "list_workspaces" or "get_workspace" or "open_workspace" or "move_tabs" or "close_workspace" or "get_resource_usage")
                return await Live!(operation, args, null);
            var index = await store.ReadAsync();
            var visible = index.Items.Where(access.Includes).ToArray();
            if (operation == "list_collections") return WorkResponse.Ok(new
            {
                collections = visible.SelectMany(i => i.Collections).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray(),
                searches = access.Isolated || access.Settings.Mcp.Equals("manage", StringComparison.OrdinalIgnoreCase) ? index.Searches : [],
            });
            if (operation == "save_for_later")
            {
                var item = Snapshot!(Required(args, "tab"), index with { Items = visible });
                if (!access.Includes(item)) return WorkResponse.Error("Terminal unavailable in this scope", 403);
                var next = await store.SaveAsync([Edit(item, args)]);
                var stored = next.Items.Single(i => i.Id == item.Id);
                Saved?.Invoke(stored);
                return WorkResponse.Ok(new { stored.Id, stored.Revision, stored.Title, terminal = "kept open" });
            }
            if (operation == "list_saved")
            {
                var rows = Inventory is not null ? (await Inventory()).Where(r => access.Includes(r.Item)) : visible.Select(Offline);
                var results = ShelfListing.Search(rows, args["query"]?.GetValue<string>(), DateTimeOffset.Now);
                var limit = Math.Clamp(args["limit"]?.GetValue<int>() ?? 40, 1, 100);
                var offset = Math.Max(0, args["offset"]?.GetValue<int>() ?? 0);
                return WorkResponse.Ok(new { total = results.Length, offset, items = results.Skip(offset).Take(limit).Select(r => new
                {
                    r.Item.Id, r.Item.Revision, r.Title, r.Item.Tags, r.Item.Collections, r.Item.SavedAt, r.Item.Pinned, r.Item.Workspace,
                    r.Item.Tab.Project, r.Item.Tab.Harness, status = access.Online ? r.Status : "offline", output = r.Item.Output?.Characters,
                }) });
            }
            if (!Guid.TryParse(Required(args, "id"), out var id) || visible.FirstOrDefault(i => i.Id == id) is not { } current)
                return WorkResponse.Error("Unknown saved work in this scope", 404);
            if (args["revision"] is not null && (!Guid.TryParse(Required(args, "revision"), out var revision) || revision != current.Revision))
                return WorkResponse.Error("The entry changed. Review it again.");
            switch (operation)
            {
                case "get_saved":
                    var row = Inventory is not null ? (await Inventory()).FirstOrDefault(x => x.Item.Id == id) : null;
                    return WorkResponse.Ok(new { current.Id, current.Revision, current.Title, current.Note, current.Tags, current.Collections, current.Handoff,
                        current.Pinned, current.Archived, current.SavedAt, current.LastOpened, current.Workspace, current.Branch, current.Tab.WorkingDirectory,
                        current.Tab.Project, current.Tab.ProfileName, current.Tab.Harness, current.Tab.SessionId, output = current.Output?.Characters,
                        status = row?.Status ?? "offline", recovery = row?.Readiness, liveTab = row?.Live?.Address.Id });
                case "read_saved_output":
                    if (current.Output is not { } output) return WorkResponse.Error("This entry has no saved terminal output", 404);
                    var text = await store.TextAsync(output);
                    var offset = Math.Clamp(args["offset"]?.GetValue<int>() ?? 0, 0, text.Length);
                    var end = Math.Min(text.Length, offset + Math.Clamp(args["limit"]?.GetValue<int>() ?? 4000, 1, 16000));
                    return WorkResponse.Ok(new { output.Kind, output.Truncated, total = text.Length, offset, text = text[offset..end] });
                case "archive_saved" or "update_saved":
                    var changed = operation == "archive_saved" ? current with { Archived = args["archived"]?.GetValue<bool>() ?? true } : Edit(current, args);
                    var saved = (await store.SaveAsync([changed])).Items.Single(i => i.Id == id);
                    Saved?.Invoke(saved);
                    return WorkResponse.Ok(new { saved.Id, saved.Revision, saved.Title, saved.Archived });
                case "remove_saved":
                    if (!current.Archived || args["revision"] is null) return WorkResponse.Error("Review an archived item and supply its revision");
                    await store.RemoveAsync(current);
                    return WorkResponse.Ok(new { removed = id });
                default:
                    var task = (await Inventory!()).FirstOrDefault(r => r.Item.Id == id && r.Item.Revision == current.Revision);
                    return task is null ? WorkResponse.Error("The entry changed. Review it again.") : await Live!(operation, args, task);
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidCastException or FormatException or JsonException) { return WorkResponse.Error(e.Message, 400); }
        catch (Exception e) when (e is not OutOfMemoryException) { return WorkResponse.Error(e.Message); }
    }

    private static WorkRow Offline(SavedWork i) => new(i, SavedWork.ValidSessionId(i.Tab.SessionId) ? RecoveryKind.Conversation : RecoveryKind.Context, null, false);

    private static SavedWork Edit(SavedWork work, JsonObject args)
    {
        var handoff = work.Handoff;
        if (args["handoff"] is { } node)
        {
            var fields = node.AsObject();
            handoff = new(Required(fields, "summary"), fields["completed"]?.GetValue<string>(), fields["remaining"]?.GetValue<string>(),
                fields["files"]?.GetValue<string>(), fields["validation"]?.GetValue<string>(), fields["next"]?.GetValue<string>());
        }
        return work with
        {
            Title = args["title"]?.GetValue<string>() ?? work.Title, Note = args["note"]?.GetValue<string>() ?? work.Note,
            Tags = args["tags"] is { } tags ? SavedWork.Labels(tags.GetValue<string>()) : work.Tags,
            Collections = args["collections"] is { } groups ? SavedWork.Labels(groups.GetValue<string>()) : work.Collections,
            Pinned = args["pinned"]?.GetValue<bool>() ?? work.Pinned, Handoff = handoff,
        };
    }
}
