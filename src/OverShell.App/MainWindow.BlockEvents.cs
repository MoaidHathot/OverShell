using System.Text.Json.Nodes;
using System.Windows.Threading;
using OverShell.Core.Blocks;

namespace OverShell.App;

public partial class MainWindow
{
    // The dispatcher unwinds while a Lua callback runs on the worker. Keep the edge
    // ancestry on the logical operation rather than on the UI thread's call stack.
    private sealed record EventPath(string Name, EventPath? Parent, bool Controlled)
    {
        public int Depth { get; } = 1 + (Parent?.Depth ?? 0);
        public bool Contains(string name) => Name.Equals(name, StringComparison.OrdinalIgnoreCase) || Parent?.Contains(name) == true;
    }
    private readonly AsyncLocal<EventPath?> _eventPath = new();
    private readonly List<Action> _batchEvents = [];

    private void PostBlockEvent(Action dispatch)
    {
        if (_batchDepth != 0) _batchEvents.Add(dispatch);
        else if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(dispatch, DispatcherPriority.Background);
    }

    private void RaiseBlockEvent(BlockEvent change)
    {
        if (_closingBlocks || BlockEventRaised is not { } handlers) return;
        foreach (Action<BlockEvent> handler in handlers.GetInvocationList())
        {
            try { handler(change); }
            catch (Exception e) when (e is not OutOfMemoryException) { _trace.Write($"block event listener: {e.Message}"); }
        }
    }

    // Harnesses can change conversations in-place. Park only companions that were
    // actually following the source; a manually dismissed one must stay dismissed.
    private void SyncBlockSession(TerminalTab terminal)
    {
        foreach (var request in _pickRequests.Values.Where(p => p.Source == terminal.Id && p.Session != terminal.SessionId)) request.Cancel();
        if (_closingBlocks || _buildingBlocks || _layout.Find(terminal.Id) is not { } page) return;
        var session = terminal.SessionId;
        QueueBlockEvent(terminal.Id, "session.changed", new() { ["session"] = session });
        if (_layout.Links.Values.Any(l => l.Source == terminal.Id && l.Session != session)) { _undo.Clear(); _redo.Clear(); }
        var changed = false;
        foreach (var (id, link) in _layout.Links.Where(l => l.Value.Source == terminal.Id).ToArray())
        {
            var block = Block(id);
            if (link.Session is null)
            {
                if (session is null) continue;
                if (_layout.Links.Values.Any(l => l.Source == terminal.Id && l.Key == link.Key && l.Session == session)) continue;
                var adopted = link with { Session = session };
                _layout.Link(id, adopted);
                block.ReuseKey = adopted.InstanceKey();
                continue;
            }
            if (!link.Follow) continue;
            if (session != link.Session && page.Root.Contains(id))
            {
                var parked = _layout.Move(id, new());
                parked.ReturnTo = terminal.Id;
                parked.Hidden = true;
                _layout.Link(id, link with { Parking = CompanionParking.Session });
                parked.Placement = block.Plan?.Placement is { Mode: "split" } split ? split : new("split", Size: _apps.Defaults.Width);
                changed = true;
            }
            else if (session == link.Session && link.Parking == CompanionParking.Session && _layout.Page(id).Hidden)
            {
                var sibling = _layout.Links.FirstOrDefault(l => l.Value.Source == terminal.Id && l.Value.Session == session && l.Value.Follow && page.Root.Contains(l.Key)).Key;
                if (sibling == null && page.Root.Depth() >= 24) continue;
                _layout.Move(id, _layout.Page(id).Placement, sibling ?? terminal.Id, focus: false, stack: sibling is not null);
                _layout.Link(id, link with { Parking = CompanionParking.None });
                changed = true;
            }
        }
        if (changed && (page == _page || page.Pinned || page.Placement.Mode == "detached")) RenderBlocks(_focusedBlock, false);
        else if (changed) RefreshBlockHeaders();
    }

    // Deliver after input/callbacks unwind; each hop in a cycle inherits a strictly increasing depth.
    private void QueueBlockEvent(string id, string name, JsonObject data, bool controlled = false)
    {
        if (Dispatcher.HasShutdownStarted) return;
        var path = new EventPath(name, _eventPath.Value, controlled || _eventPath.Value?.Controlled == true);
        if (path.Depth > 8) { _trace.Write("blocks: connection depth exceeded"); return; }
        var copy = data.DeepClone().AsObject();
        PostBlockEvent(() =>
        {
            var previous = _eventPath.Value;
            _eventPath.Value = path;
            try { EmitBlock(id, name, copy); }
            finally { _eventPath.Value = previous; }
        });
    }

    private void EmitBlock(string id, string name, JsonObject data)
    {
        if (_closingBlocks || !_blocks.TryGetValue(id, out var source)) return;
        try
        {
            var controlled = source.Controlled || _eventPath.Value?.Controlled == true;
            var path = data["path"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            if (name is "viewport.choose" or "viewport.beside" or "capture.before" or "capture.after") PreviewAction(source, name, data);
            if (name == "link.open") { data["source"] = id; data["activate"] = true; NotifyBlockResult(BlockRequest("smart", data, controlled)); }
            if (_pickRequests.TryGetValue(id, out var request))
            {
                if (name == "cancel") request.Cancel();
                else if (name is "submit" or "file.opened") request.Reply.TrySetResult(data.DeepClone().AsObject());
                return;
            }
            if (name == "directory.changed" && path is not null && System.IO.Path.IsPathFullyQualified(path))
            {
                source.ContentDirectory = path;
                if (source.Host == "files" && source.Plan is { } plan) plan.Input["path"] = path;
                _liveDirty = true;
            }
            if (name is "submit" or "file.opened" && source.Content is not Blocks.PanelBlock { Private: true }) source.Result = data.DeepClone().AsObject();
            if (name == "intent.open")
                NotifyBlockResult(BlockRequest("open", new() { ["intent"] = Required(data, "intent"), ["source"] = id,
                    ["input"] = data["input"]?.DeepClone(), ["activate"] = true }, controlled));
            var handled = false;
            foreach (var wire in _connections.Where(w => w.From == id && w.Event == name).ToArray())
            {
                var args = wire.Arguments is null ? data : AppCatalog.Transform(wire.Arguments, s =>
                {
                    foreach (var (key, value) in data) s = s.Replace("{event." + key + "}", value?.ToString());
                    return s;
                });
                var target = Block(wire.To);
                InvokeContent(target, wire.Action, args, controlled || target.Controlled);
                handled = true;
            }
            var catalog = name is "opened" or "selection.changed" or "file.changed" or "file.opened" ? CatalogFor(source.Directory) : _apps;
            if (name == "file.opened" && !handled && path is not null)
                Preview("files.preview", "file", catalog.Defaults.Placement, true);
            if (name is "opened" or "selection.changed" or "file.changed")
            {
                foreach (var rule in catalog.Companions.Rules ?? [])
                {
                    if (!rule.When.App.Equals(source.AppId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (rule.When.FileType is { } type && (path is null || !Matches(type, path))) continue;
                    var t = rule.Companion;
                    if (name != "opened" && !t.Follow) continue;
                    Preview(t.Intent, t.Key ?? t.Intent, t.Placement, t.Follow);
                }
            }
            RaiseBlockEvent(new(id, name, data));

            void Preview(string intent, string key, string placement, bool follow)
            {
                // Automatic rules may link different app types in both directions. Never grow a chain recursively.
                if (name != "file.opened" && (_layout.Links.ContainsKey(id) || _eventPath.Value?.Depth > 1)) return;
                var input = new JsonObject();
                if (path is not null) input["path"] = path;
                var request = new OpenBlock(Intent: intent, Source: id, Input: input, Companion: new(Key: key, Follow: follow),
                    Presentation: AppCatalog.CompanionPlacement(placement, catalog.Defaults.Width), Activate: false);
                OpenContent(request, controlled, catalog: catalog);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _trace.Write($"blocks: {name}: {e.Message}");
            ShowStatusMessage(e.Message);
        }
    }

    private static bool Matches(string type, string path)
    {
        var extension = System.IO.Path.GetExtension(path).TrimStart('.');
        return type.Equals(extension, StringComparison.OrdinalIgnoreCase) || type == "markdown" && extension.Equals("md", StringComparison.OrdinalIgnoreCase);
    }
}
