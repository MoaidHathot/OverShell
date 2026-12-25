using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.App.Blocks;
using OverShell.App.Chrome;
using OverShell.App.Overlay;
using OverShell.Core.Blocks;
using OverShell.Core.Input;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    private readonly List<LayoutCheckpoint> _undo = [], _redo = [];
    private sealed record ClosedContent(DateTimeOffset When, LayoutCheckpoint Layout, string Id, OpenBlock Request, string Host, bool ControlDenied);
    private readonly List<ClosedContent> _closedContent = [];
    private readonly Dictionary<string, LayoutCheckpoint> _closedLocations = [];
    private readonly List<string> _blockRecency = [];
    internal sealed record PaneDrop(Window Owner, Rect Bounds, string Zone, string? Destination);
    private PaneDrop? _paneDrop;
    private OverlayHost? _dockPreview;
    private FrameworkElement? _dragHeader;

    private void InitializePaneActions()
    {
        foreach (var direction in new[] { "left", "right", "above", "below" })
            foreach (var op in new[] { "focus", "swap" })
                _commands.Register($"block.{op}.{direction}", $"{(op == "focus" ? "Focus" : "Move")} pane {direction}", "Panes", invocation =>
                {
                    if (CommandBlock(invocation) is { } id) NotifyBlockResult(BlockRequest("manage", new() { ["action"] = op == "focus" ? "neighbor" : "swap", ["block"] = id, ["direction"] = direction }));
                    return true;
                });
        _commands.Register("block.hints", "Pick pane by hint", "Panes", () => ShowPaneHints(false));
        _commands.Register("block.tabHints", "Pick workspace tab by hint", "Panes", () => ShowPaneHints(true));
        _commands.Register("block.hintActivate", "Activate pane hint", "Panes", c => { if (Field(c.Arguments, "id") is { } id) RunBlock(id, "focus"); return true; });
        _commands.Register("block.balance", "Balance panes", "Panes", () => { if (CurrentBlock is { } id) RunBlock(id, "balance"); });
        _commands.Register("block.stack", "Stack with another block…", "Panes", () => PickBlock("stack"));
        _commands.Register("block.hidden", "Hidden apps and companions…", "Panes", () => PickBlock("hidden"));
        _commands.Register("layout.undo", "Undo layout change", "Panes", () => ReplayLayout(_undo, _redo), () => _undo.Count > 0);
        _commands.Register("layout.redo", "Redo layout change", "Panes", () => ReplayLayout(_redo, _undo), () => _redo.Count > 0);
        _commands.Register("block.recent", "Switch to last block", "Panes", () =>
        {
            if (_blockRecency.FirstOrDefault(k => k != CurrentBlock && _blocks.ContainsKey(k)) is { } id) ShowBlock(id, true);
        });
        _commands.Register("block.closeTab", "Close all blocks in this tab…", "Panes", ClosePage);
        _commands.Register("block.help", "Pane shortcuts…", "Panes", ShowPaneKeys);
        _commands.Register("block.find", "Find in focused content…", "Panes", FindInBlock);
    }

    private void TouchBlock(string id)
    {
        _blockRecency.Remove(id);
        _blockRecency.Insert(0, id);
    }

    private async void ClosePage()
    {
        if (_layout.Find(CurrentBlock) is not { } page) return;
        var ids = page.Root.Ids().ToArray();
        if (ids.Length > 1)
        {
            var active = ids.Select(i => _blocks[i].Terminal).OfType<TerminalTab>().Where(NeedsCloseReview).ToArray();
            var note = active.Length == 0 ? "" : " This ends work in: " + string.Join(", ", active.Select(t => t.DisplayLabel)) + ".";
            if (await _shell.Ui.AskAsync($"Close {ids.Length} blocks in this tab?{note}", ["Cancel", "Close blocks"]) != 1) return;
            if (_handoff != null || _superseded || !ids.SequenceEqual(page.Root.Ids()) || ids.Any(i => _layout.Find(i) != page ||
                _blocks[i].Terminal is { } t && NeedsCloseReview(t) && !active.Contains(t)))
            { ShowStatusMessage("The tab changed. Close cancelled."); return; }
        }
        foreach (var id in ids.Where(i => _layout.Find(i) == page)) CloseBlock(id, reviewed: ids.Length > 1);
    }

    private async void ShowPaneKeys()
    {
        var items = (from item in _keybindings.Continuations([_keybindings.Profile.Leader])
                     let command = _commands.Find(item.Binding.Command)
                     where command != null
                     select new Core.Extensibility.PickItem(command.Title, command.Category, item.Binding.Keys.ToString(), Tag: item.Binding)).ToArray();
        if ((await _shell.Ui.PickAsync("⌨", "Pane shortcuts", items))?.Tag is BoundCommand binding) _commands.TryExecute(binding.Command, binding.Arguments);
    }

    private void ShowPaneHints(bool tabs)
    {
        var targets = tabs ? StripPages().Select(p => p.Focused).ToArray() : _layout.Find(CurrentBlock)?.Root.Visible().ToArray() ?? [];
        if (targets.Length == 0) return;
        var hints = TabHints.Assign(targets);
        var bindings = hints.Select(h => new Keybinding(string.Join(' ', h.Text.ToCharArray()), "block.hintActivate", Arguments: new() { ["id"] = h.TabId })).ToArray();
        foreach (var stage in _stages) stage.Hints(hints);
        var bar = new WrapPanel { Margin = new Thickness(8, 4, 8, 4) };
        foreach (var hint in hints)
        {
            var key = BlockControls.Text(hint.Text, 13, "Accent.Base");
            key.FontWeight = FontWeights.Bold;
            bar.Children.Add(key);
            var label = BlockControls.Text(Block(hint.TabId).Title, 12);
            label.MaxWidth = 180; label.Margin = new(6, 2, 18, 2);
            bar.Children.Add(label);
        }
        var container = new Border { Child = bar };
        container.SetResourceReference(Border.BackgroundProperty, "Surface.Raised");
        Bars.Children.Add(container);
        EnterKeyMode(bindings, () => { foreach (var stage in _stages) stage.Hints([]); Bars.Children.Remove(container); }, TimeSpan.FromSeconds(6));
    }

    private async void FindInBlock()
    {
        if (CurrentBlock is not { } id || !_blocks.TryGetValue(id, out var b)) return;
        if (b.Terminal is not null) { _commands.TryExecute("terminal.find"); return; }
        if (b.Content is BrowserBlock browser) { browser.Invoke("find", new()); return; }
        var text = await _shell.Ui.PromptAsync("Find in " + b.Title);
        if (string.IsNullOrEmpty(text) || !_blocks.ContainsKey(id)) return;
        if (b.Content?.Invoke("find", new() { ["text"] = text }) == true) return;
        var hit = Descendants<TextBlock>(b.View).FirstOrDefault(t => t.Text.Contains(text, StringComparison.OrdinalIgnoreCase));
        if (hit is null) ShowStatusMessage("No match");
        else { hit.BringIntoView(); ShowStatusMessage(hit.Text); }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T t) yield return t;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var item in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return item;
    }

    private void TrackLayout(LayoutCheckpoint before)
    {
        var created = _blocks.Keys.Except(before.Pages.SelectMany(p => p.Root.Ids())).ToHashSet();
        _undo.Add(before with { Created = created });
        if (_undo.Count > 40) _undo.RemoveAt(0);
        _redo.Clear();
        _liveDirty = true;
    }

    private void ReplayLayout(List<LayoutCheckpoint> from, List<LayoutCheckpoint> to)
    {
        if (from.Count == 0) return;
        var previous = from[^1];
        to.Add(_layout.Capture(CurrentBlock) with { Created = previous.Created });
        from.RemoveAt(from.Count - 1);
        RestoreGeometry(previous);
    }

    private void RestoreGeometry(LayoutCheckpoint checkpoint, string? old = null, string? fresh = null)
    {
        string? id;
        if (old is not null && fresh is not null)
        {
            _layout.Reopen(checkpoint, old, fresh);
            id = fresh;
        }
        else id = _layout.Restore(checkpoint, _blocks.Keys, checkpoint.Created);
        foreach (var b in _blocks.Values)
        {
            if (_layout.Links.TryGetValue(b.Id, out var link))
            {
                b.ReuseKey = link.InstanceKey();
                if (link.Parking == CompanionParking.Mode && _layout.Page(b.Id) is { Hidden: true, Placement.Mode: "tab" } parked)
                {
                    parked.ReturnTo = link.Source;
                    parked.Placement = b.Plan?.Placement is { Mode: "split" } split ? split : new("split", Size: _apps.Defaults.Width);
                }
            }
            else if (b.ReuseKey?.StartsWith("link:", StringComparison.Ordinal) == true) b.ReuseKey = null;
        }
        _page = _layout.Find(id) is { IsTab: true } page ? page : _layout.Pages.FirstOrDefault(p => p.IsTab);
        _floatPage = _layout.Find(id) is { Placement.Mode: "floating" } f ? f : null;
        if (_floatPage != null) { _floatOrder.Remove(_floatPage); _floatOrder.Add(_floatPage); }
        RenderBlocks(id);
    }

    private void RememberContent(LiveBlock b)
    {
        if (b.Plan is not { } plan || b.Controlled || _buildingBlocks || _closingBlocks || plan.App.DataSource is not null || plan.App.Instance?.Restore == false ||
            !RestorableHost(b.Host) || b.Host == "ui" && plan.App.Content == null || plan.Input["html"] != null) return;
        var input = plan.Input.DeepClone().AsObject();
        if (b.Content is BrowserBlock { Url: { } url }) input["url"] = url;
        var request = new OpenBlock(b.AppId, Cwd: b.Directory, Input: input, Title: b.Title, Presentation: new(), New: true,
            Content: plan.Content?.DeepClone().AsObject());
        _closedContent.Add(new(NextCloseTime(), _layout.Capture(b.Id), b.Id, request, b.Host, !Controllable(b)));
        if (_closedContent.Count > Core.Settings.SessionSnapshot.RecentlyClosedLimit) _closedContent.RemoveAt(0);
        HistoryChanged?.Invoke();
    }

    private bool ReopenContent(string? id)
    {
        var index = _closedContent.FindLastIndex(c => c.Id == id);
        if (index < 0) return false;
        var entry = _closedContent[index];
        if (!CanReopenContent(id)) return false;
        string reopened;
        try { reopened = OpenPrepared(PrepareOpen(entry.Request, false, false) with { PreserveOrder = true }).Id; }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); return false; }
        _closedContent.RemoveAll(c => c.Id == id);
        Block(reopened).ControlDenied |= entry.ControlDenied;
        RestoreGeometry(entry.Layout, entry.Id, reopened);
        HistoryChanged?.Invoke();
        return true;
    }

    private void WireDocking(string id, FrameworkElement header)
    {
        Point? start = null;
        header.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount > 1 || !_blocks.TryGetValue(id, out var current) || current.Picker ||
                e.OriginalSource is DependencyObject node && header is not Button && FindButton(node)) return;
            start = e.GetPosition(header);
            if (header is not Button) header.CaptureMouse();
        };
        header.PreviewMouseMove += (_, e) =>
        {
            if (start is not { } origin || e.LeftButton != MouseButtonState.Pressed || !header.IsMouseCaptured ||
                _dragHeader == null && (e.GetPosition(header) - origin).Length < 7) return;
            _dragHeader = header;
            e.Handled = true;
            var drop = DockTarget(id, header.PointToScreen(e.GetPosition(header)));
            if (drop == _paneDrop) return;
            _paneDrop = drop;
            if (drop == null) { _dockPreview?.HideOverlay(); return; }
            if (_dockPreview?.Owner != drop.Owner)
            {
                _dockPreview?.Close();
                _dockPreview = new OverlayHost(drop.Owner);
            }
            var label = drop.Zone switch
            {
                "detach" => "Detach window", "tab" => "New tab", "stack" => "Stack here", "above" => "Split above",
                "below" => "Split below", "left" => "Split left", _ => "Split right"
            };
            _dockPreview.ShowDock(drop.Bounds, label);
        };
        header.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (start is null) return;
            start = null;
            if (_dragHeader != header) { if (header is not Button) header.ReleaseMouseCapture(); return; }
            var drop = DockTarget(id, header.PointToScreen(e.GetPosition(header)));
            e.Handled = true;
            CancelDock();
            if (drop is not null) ApplyDrop(id, drop);
        };
        header.LostMouseCapture += (_, _) =>
        {
            start = null;
            if (_dragHeader == header) CancelDock();
        };
        static bool FindButton(DependencyObject? node)
        {
            while (node is Visual) { if (node is Button) return true; node = VisualTreeHelper.GetParent(node); }
            return false;
        }
    }

    private void CancelDock()
    {
        var header = _dragHeader;
        _dragHeader = null;
        _paneDrop = null;
        _dockPreview?.Close();
        _dockPreview = null;
        if (header?.IsMouseCaptured == true) header.ReleaseMouseCapture();
    }

    internal PaneDrop? DockTarget(string moving, Point screen)
    {
        if (!_blocks.ContainsKey(moving)) return null;
        static Rect Bounds(FrameworkElement target) => new(target.PointToScreen(new()), target.PointToScreen(new(target.ActualWidth, target.ActualHeight)));
        foreach (var window in _blockWindows.Values.Append(this).Where(w => w.IsVisible).OrderByDescending(w => w.IsActive))
        {
            if (!Bounds(window).Contains(screen)) continue;
            if (window == this && _tabStrip.IsVisible && Bounds(_tabStrip).Contains(screen))
            {
                var hit = _tabStrip.InputHitTest(_tabStrip.PointFromScreen(screen)) as DependencyObject;
                for (var node = hit; node is Visual && node != _tabStrip; node = VisualTreeHelper.GetParent(node))
                    if (node is ContentPresenter presenter)
                    {
                        var destination = presenter.Content switch
                        {
                            TerminalTab { Detached: false } tab => tab.Id,
                            BlockHeader h => _layout.Pages.FirstOrDefault(p => p.Id == h.Id)?.Focused, _ => null
                        };
                        if (destination != null) return moving == destination ? null : new(this, Bounds(presenter), "stack", destination);
                    }
                return new(this, Bounds(_tabStrip), "tab", null);
            }
            foreach (var b in _blocks.Values)
            {
                if (b.Id == moving || !b.View.IsVisible || b.Picker || Window.GetWindow(b.View) != window || b.View.Parent is not Grid host || host.Parent is not DockPanel root) continue;
                var bounds = Bounds(root);
                if (bounds.Width < 2 || bounds.Height < 2 || !bounds.Contains(screen)) continue;
                var zone = PaneTree.DropZone((screen.X - bounds.X) / bounds.Width, (screen.Y - bounds.Y) / bounds.Height);
                if (zone == "left" || zone == "right") { bounds.Width /= 2; if (zone == "right") bounds.X += bounds.Width; }
                if (zone == "above" || zone == "below") { bounds.Height /= 2; if (zone == "below") bounds.Y += bounds.Height; }
                return new(window, bounds, zone, b.Id);
            }
            return null;
        }
        return new(this, new Rect(screen.X - 98, screen.Y + 14, 196, 54), "detach", null);
    }

    internal void ApplyDrop(string id, PaneDrop drop)
    {
        var action = drop.Zone switch { "tab" => "promote", "detach" => "detach", "stack" => "stack", _ => "move" };
        var result = BlockRequest("manage", new() { ["block"] = id, ["action"] = action, ["to"] = drop.Destination,
            ["size"] = "50%", ["direction"] = action == "move" ? drop.Zone : "right" });
        if (!NotifyBlockResult(result) || action != "detach" || !_blockWindows.TryGetValue(_layout.Page(id), out var window)) return;
        var position = window.PointFromScreen(new(drop.Bounds.Left, drop.Bounds.Top));
        window.Left += position.X;
        window.Top += position.Y;
    }
}
