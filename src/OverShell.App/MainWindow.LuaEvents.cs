using System.Text.Json.Nodes;
using OverShell.Core.Blocks;
using OverShell.Core.Modes;

namespace OverShell.App;

public partial class MainWindow
{
    private string? _lastFocusedPage;
    private bool _workspaceReady;

    private void NotifyWorkspaceReady()
    {
        // A replacement UI loads before the old owner releases its terminals.
        // Only the committed owner gets to run startup automations.
        if (_workspaceReady || !IsLoaded || _handoff != null || !HostConnected || CurrentBlock is not { } id) return;
        _workspaceReady = true;
        if (_modes?.Listens("workspace.ready") == true)
            QueueBlockEvent(id, "workspace.ready", new() { ["reconnected"] = Reconnecting });
    }

    private void NoteTabFocus(string? id)
    {
        if (_layout.Find(id) is not { IsTab: true } page || _lastFocusedPage == page.Id) return;
        _lastFocusedPage = page.Id;
        TabEvent(page, "focused", "focus");
    }

    // Strip events describe pages, not individual leaves. Don't replay startup,
    // incoming transfers, or geometry reconstruction as user-created tabs.
    private void TabEvent(BlockPage page, string kind, string reason, bool controlled = false, int? from = null)
    {
        var name = "tab." + kind;
        if (_modes?.Listens(name) != true || !IsLoaded || _handoff != null || _buildingBlocks || _closingBlocks ||
            !page.IsTab || _eventPath.Value?.Contains(name) == true || !_blocks.TryGetValue(page.Focused, out var source) || source.Picker) return;
        controlled |= source.Controlled || _eventPath.Value?.Controlled == true;
        var index = LuaPages(controlled).ToList().IndexOf(page) + 1;
        if (index == 0) return;
        var data = new JsonObject { ["tab"] = LuaTab(page, index, TabPage(CurrentBlock)?.Id), ["reason"] = reason, ["from"] = controlled ? null : from };
        if (kind == "closed")
        {
            var catalog = _modes;
            var path = new EventPath(name, _eventPath.Value, controlled);
            if (path.Depth <= 8) PostBlockEvent(() => ClosedTabEvent(catalog, path, data));
        }
        else QueueBlockEvent(source.Id, name, data, controlled);
    }

    // No substitute origin for a closed page: deliver its last description,
    // let scripts update their own state or notify, never act on a reused slot.
    private async void ClosedTabEvent(ModeCatalog catalog, EventPath path, JsonObject data)
    {
        if (_closingBlocks || !HostConnected || _handoff != null || catalog != _modes || _pendingModes >= 64) return;
        _pendingModes++;
        try
        {
            var tab = data["tab"]!.AsObject();
            var context = new JsonObject
            {
                ["id"] = Field(tab, "block"), ["tab"] = Field(tab, "id"), ["cwd"] = Field(tab, "cwd"), ["app"] = Field(tab, "app"),
                ["host"] = Field(tab, "host"), ["title"] = Field(tab, "title"), ["focused"] = false, ["event"] = path.Name,
                ["input"] = data.DeepClone(), ["data"] = data, ["companions"] = new JsonObject(),
            };
            var token = _workspaceLifetime.Token;
            var queries = LuaQueries(context, CurrentBlock, Required(tab, "cwd"), path.Controlled, token);
            var effects = await catalog.InvokeAsync("event:" + path.Name, context, token, queries);
            if (_closingBlocks || catalog != _modes || !HostConnected) return;
            foreach (var effect in effects)
            {
                if (effect.Operation == "notify") ShowStatusMessage(Required(effect.Arguments, "text"));
                else _trace.Write("tab.closed: " + (Field(effect.Arguments, "text") ?? "Only notifications are available after close"));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _trace.Write("tab.closed: " + ModeCatalog.Message(e)); }
        finally { _pendingModes--; }
    }
}
