using System.Text.Json.Nodes;

namespace OverShell.Core.Blocks;

/// <summary>Immutable tree: a split or a stack of interchangeable blocks at a leaf. No pixel coordinates in saved layouts.</summary>
public sealed record PaneTree(string[]? Stack = null, string? Selected = null, PaneTree? First = null, PaneTree? Second = null,
    bool Rows = false, double Ratio = .5)
{
    public static PaneTree Leaf(string id) => new([id], id);
    public static PaneTree Pair(PaneTree a, PaneTree b, string direction, double size) => direction switch
    {
        "left" or "above" => new(First: b, Second: a, Rows: direction == "above", Ratio: Clamp(size)),
        "right" or "below" => new(First: a, Second: b, Rows: direction == "below", Ratio: Clamp(1 - size)),
        _ => throw new ArgumentException("Unknown split direction")
    };

    public static double Clamp(double size) => double.IsFinite(size) ? Math.Clamp(size, .05, .95) : .5;
    public IEnumerable<string> Ids() => Stack ?? First!.Ids().Concat(Second!.Ids());
    public IEnumerable<string> Visible() => Stack is not null ? [Selected!] : First!.Visible().Concat(Second!.Visible());
    public bool Contains(string id) => Stack?.Contains(id) ?? (First!.Contains(id) || Second!.Contains(id));
    public int Depth() => Stack is not null ? 1 : 1 + Math.Max(First!.Depth(), Second!.Depth());

    public PaneTree At(string id, Func<PaneTree, PaneTree> edit)
    {
        if (Stack is not null) return Stack.Contains(id) ? edit(this) : throw new ArgumentException("Unknown pane");
        return First!.Contains(id) ? this with { First = First.At(id, edit) } : this with { Second = Second!.At(id, edit) };
    }

    public PaneTree Select(string id) => At(id, leaf => leaf with { Selected = id });
    public PaneTree Balanced() => Stack is not null ? this : this with { Ratio = .5, First = First!.Balanced(), Second = Second!.Balanced() };

    /// <summary>Rank candidates by shared edge, distance, then centre line. Uses normalized pane
    /// geometry so a command works before the next WPF arrange pass and in headless clients.</summary>
    public string? Neighbor(string id, string direction)
    {
        if (direction is not ("left" or "right" or "above" or "below")) throw new ArgumentException("Unknown direction");
        var boxes = new List<(string Id, double X, double Y, double W, double H)>();
        void Visit(PaneTree n, double x, double y, double width, double height)
        {
            if (n.Stack is not null) { boxes.Add((n.Selected!, x, y, width, height)); return; }
            var dx = n.Rows ? width : width * n.Ratio;
            var dy = n.Rows ? height * n.Ratio : height;
            Visit(n.First!, x, y, dx, dy);
            if (n.Rows) Visit(n.Second!, x, y + dy, width, height - dy);
            else Visit(n.Second!, x + dx, y, width - dx, height);
        }
        Visit(this, 0, 0, 1, 1);
        var a = boxes.FirstOrDefault(b => b.Id == id);
        if (a.Id is null) return null;
        var horizontal = direction is "left" or "right";
        return boxes.Where(b => b.Id != id).Select(b =>
        {
            var distance = direction switch
            {
                "left" => a.X - b.X - b.W, "right" => b.X - a.X - a.W,
                "above" => a.Y - b.Y - b.H, "below" => b.Y - a.Y - a.H,
                _ => throw new ArgumentException("Unknown direction")
            };
            var overlap = horizontal ? Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y) : Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X);
            var offset = horizontal ? Math.Abs(a.Y + a.H / 2 - b.Y - b.H / 2) : Math.Abs(a.X + a.W / 2 - b.X - b.W / 2);
            return (b.Id, distance, overlap, offset);
        }).Where(t => t.distance >= -1e-8 && t.overlap > 1e-8).OrderBy(t => Math.Round(t.distance, 7))
            .ThenByDescending(t => Math.Round(t.overlap, 7)).ThenBy(t => Math.Round(t.offset, 7)).Select(t => t.Id).FirstOrDefault();
    }

    /// <summary>Normalized cursor position within the destination pane. The closest
    /// edge owns a corner; the centre stacks without creating a new divider.</summary>
    public static string DropZone(double x, double y)
    {
        if (x is not (>= 0 and <= 1) || y is not (>= 0 and <= 1)) throw new ArgumentException("Invalid drop position");
        var dx = Math.Min(x, 1 - x);
        var dy = Math.Min(y, 1 - y);
        if (Math.Min(dx, dy) > .25) return "stack";
        return dx < dy ? x < .5 ? "left" : "right" : y < .5 ? "above" : "below";
    }

    public PaneTree Swap(string id, string other) => Prune(i => i == id ? other : i == other ? id : i)!;

    public PaneTree Resize(string id, double ratio)
    {
        if (Stack is not null) throw new ArgumentException("This block has no divider");
        var first = First!.Contains(id);
        var child = first ? First : Second!;
        if (!child.Contains(id)) throw new ArgumentException("Unknown pane");
        if (child.Stack is not null) return this with { Ratio = Clamp(first ? ratio : 1 - ratio) };
        return first ? this with { First = child.Resize(id, ratio) } : this with { Second = child.Resize(id, ratio) };
    }

    public PaneTree Replace(PaneTree node, PaneTree replacement) => ReferenceEquals(this, node) ? replacement :
        Stack is not null ? this : this with { First = First!.Replace(node, replacement), Second = Second!.Replace(node, replacement) };

    public PaneTree? Prune(Func<string, string?> map)
    {
        if (Stack is not null)
        {
            var kept = Stack.Select(map).OfType<string>().ToArray();
            var current = Selected is null ? null : map(Selected);
            return kept.Length == 0 ? null : new(kept, kept.Contains(current) ? current : kept[0]);
        }
        var left = First?.Prune(map);
        var right = Second?.Prune(map);
        return left is null ? right : right is null ? left : this with { First = left, Second = right, Ratio = Clamp(Ratio) };
    }
}

public enum CompanionParking { None, Mode, Session }

// Group membership belongs to the relationship, not the view. A checkpoint can restore
// a link even when its content has been reopened with a different block ID.
public sealed record BlockLink(string Source, string Key, string? Session, bool Follow)
{
    public string? Mode { get; init; }
    public CompanionParking Parking { get; init; }
    public string InstanceKey() => $"link:{Source}:{Session}:{Key}";
}

/// <summary>Moving a view transfers ownership once. A hidden page is still alive and addressable.</summary>
public sealed class BlockPage(PaneTree root, Placement placement)
{
    public string Id { get; } = Guid.NewGuid().ToString("N")[..12];
    public PaneTree Root { get; internal set; } = root;
    public Placement Placement { get; set; } = placement;
    public string Focused { get; internal set; } = root.Visible().First();
    public bool Hidden { get; set; }
    public bool Zoomed { get; set; }
    public bool Pinned { get; set; }
    public string? ReturnTo { get; set; }
    public string? Name { get; set; }
    // A content-only tab has no terminal from which to obtain its strip group.
    public string? Group { get; set; }
    public bool IsTab => !Hidden && !Pinned && Placement.Mode == "tab";
    public void Focus(string id)
    {
        if (!Root.Visible().Contains(id)) Root = Root.Select(id);
        Focused = id;
    }

    public void Resize(string id, double fraction) => Root = Root.Resize(id, fraction);
    public void Balance() => Root = Root.Balanced();
    public void Swap(string id, string other)
    {
        if (!Root.Contains(id) || !Root.Contains(other)) throw new ArgumentException("Both blocks must be on this page");
        Root = Root.Swap(id, other);
        Focus(id);
    }
    public void ResizePair(string left, string right, double fraction)
    {
        var node = Root;
        while (node.Stack is null)
        {
            if (node.First!.Contains(left) && node.Second!.Contains(right))
            {
                Root = Root.Replace(node, node with { Ratio = PaneTree.Clamp(fraction) });
                return;
            }
            node = node.First.Contains(left) ? node.First : node.Second!;
        }
    }
}

public sealed class BlockLayout
{
    private readonly List<BlockPage> _pages = [];
    private readonly Dictionary<string, BlockLink> _links = [];
    public IReadOnlyList<BlockPage> Pages => _pages;
    public IReadOnlyDictionary<string, BlockLink> Links => _links;
    public BlockPage? Find(string? id) => id is null ? null : _pages.Find(p => p.Root.Contains(id));
    public BlockPage Page(string id) => Find(id) ?? throw new ArgumentException($"Block '{id}' has closed");

    public LayoutCheckpoint Capture(string? focus) => new(_pages.Select(p => new PageCheckpoint(p, p.Root, p.Focused, p.Placement, p.Hidden, p.Zoomed, p.Pinned, p.ReturnTo, p.Name) { Group = p.Group }).ToArray(), new(_links), focus);

    public string? Restore(LayoutCheckpoint snapshot, IReadOnlyCollection<string> live, IReadOnlySet<string>? park = null)
    {
        var available = live.ToHashSet();
        string? Remap(string? id) => id != null && available.Contains(id) ? id : null;
        var seen = new HashSet<string>();
        var current = Capture(null);
        _pages.Clear();
        _links.Clear();
        foreach (var item in snapshot.Pages)
        {
            if (item.Root.Prune(Remap) is not { } root) continue;
            var page = item.Page;
            seen.UnionWith(root.Ids());
            page.Root = root;
            page.Focused = Remap(item.Focused) is { } selected && root.Contains(selected) ? selected : root.Visible().First();
            page.Placement = item.Placement;
            page.Hidden = item.Hidden;
            page.Zoomed = item.Zoomed;
            page.Pinned = item.Pinned;
            page.ReturnTo = Remap(item.ReturnTo);
            page.Name = item.Name;
            page.Group = item.Group;
            _pages.Add(page);
        }
        // Preserve independent work opened since this checkpoint. Only blocks created
        // by the operation being undone are parked for redo, never restarted.
        foreach (var existing in current.Pages)
        {
            var extra = existing.Root.Prune(id => !seen.Contains(id) && park?.Contains(id) != true ? Remap(id) : null);
            if (extra == null) continue;
            if (!_pages.Contains(existing.Page) && extra.Ids().SequenceEqual(existing.Root.Ids())) _pages.Add(existing.Page);
            else Add(extra);
            seen.UnionWith(extra.Ids());
        }
        foreach (var id in live.Except(seen)) Add(PaneTree.Leaf(id)).Hidden = park?.Contains(id) == true;
        foreach (var pair in snapshot.Links)
            if (Remap(pair.Key) is { } child && Remap(pair.Value.Source) is { } source) Link(child, pair.Value with { Source = source });
        var known = snapshot.Pages.SelectMany(p => p.Root.Ids()).ToHashSet();
        foreach (var (child, link) in current.Links)
        {
            if (known.Contains(child) || Remap(child) == null || Remap(link.Source) == null) continue;
            // Undo of a mode launch parks its new companions for redo or a later show.
            var parked = park?.Contains(child) == true && link is { Mode: not null, Follow: true } &&
                current.Pages.Any(p => p.Root.Contains(child) && p.Root.Contains(link.Source));
            TryRestoreLink(child, parked ? link with { Parking = CompanionParking.Mode } : link);
        }
        return Remap(snapshot.Focus);
    }

    /// <summary>Reopen only the lost leaf. Replaying the full historic checkpoint here
    /// would erase later resizes, move unrelated tabs and revive links the user removed.</summary>
    public void Reopen(LayoutCheckpoint snapshot, string previous, string replacement)
    {
        var old = snapshot.Pages.FirstOrDefault(p => p.Root.Contains(previous));
        if (old == null || Page(replacement).Root.Stack?.Length != 1) return;
        var page = Page(replacement);
        if (old.Root.Stack?.Length == 1)
        {
            page.Name = old.Name;
            page.Group = old.Group;
            var index = Array.IndexOf(snapshot.Pages, old);
            var next = snapshot.Pages.Skip(index + 1).Select(p => p.Page).FirstOrDefault(_pages.Contains);
            var previousPage = snapshot.Pages.Take(index).Select(p => p.Page).LastOrDefault(_pages.Contains);
            if (next != null || previousPage != null)
            {
                var slot = next != null ? _pages.IndexOf(next) : _pages.IndexOf(previousPage!) + 1;
                InsertAt(page, slot > _pages.IndexOf(page) ? slot - 1 : slot);
            }
            page.Placement = old.Placement.Mode == "split" ? new() : old.Placement;
            page.ReturnTo = Find(old.ReturnTo) != null ? old.ReturnTo : null;
            page.Pinned = old.Pinned && !_pages.Any(p => p.Pinned);
        }
        else
        {
            var node = old.Root;
            var anchors = new Stack<(PaneTree Other, string Side, double Size)>();
            while (node.Stack == null)
            {
                var first = node.First!.Contains(previous);
                anchors.Push((first ? node.Second! : node.First, node.Rows ? first ? "above" : "below" : first ? "left" : "right", first ? node.Ratio : 1 - node.Ratio));
                node = first ? node.First : node.Second!;
            }
            bool StillHere(string id) => id != previous && Find(id) is { Hidden: false } current && current == old.Page;
            if (node.Stack.FirstOrDefault(StillHere) is { } member) Move(replacement, new("split"), member, stack: true);
            else foreach (var (other, side, size) in anchors)
            {
                if (other.Ids().FirstOrDefault(StillHere) is not { } target || Page(target).Root.Depth() >= 24) continue;
                Move(replacement, new("split", side, (size * 100).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "%"), target);
                break;
            }
        }
        foreach (var (child, link) in snapshot.Links)
        {
            if (child == previous && Find(link.Source) != null) TryRestoreLink(replacement, link with { Parking = CompanionParking.None });
            else if (link.Source == previous && Find(child) != null && !_links.ContainsKey(child)) TryRestoreLink(child, link with { Source = replacement });
        }
    }

    private void TryRestoreLink(string child, BlockLink link)
    {
        try { Link(child, link); }
        catch (ArgumentException) { /* A later assignment of the same key wins. */ }
    }

    public void Link(string id, BlockLink link)
    {
        if (!AppCatalog.Identifier(link.Key)) throw new ArgumentException("Invalid companion key");
        if (link.Mode != null && !AppCatalog.Identifier(link.Mode)) throw new ArgumentException("Invalid companion mode");
        var parent = link.Source;
        Page(id);
        Page(parent);
        while (true)
        {
            if (parent == id) throw new ArgumentException("A companion cannot be its own ancestor");
            if (!_links.TryGetValue(parent, out var existing)) break;
            parent = existing.Source;
        }
        if (_links.Any(p => p.Key != id && p.Value.Source == link.Source && p.Value.Session == link.Session && p.Value.Key == link.Key))
            throw new ArgumentException("This source already has a companion with that key");
        _links[id] = link;
    }

    public void Unlink(string id) => _links.Remove(id);

    public void InsertAt(BlockPage page, int index)
    {
        var old = _pages.IndexOf(page);
        if (old < 0 || index < 0 || index >= _pages.Count) throw new ArgumentException("Invalid page position");
        if (old == index) return;
        _pages.RemoveAt(old);
        _pages.Insert(index, page);
    }

    public BlockPage Add(PaneTree root, Placement? placement = null)
    {
        placement?.Check();
        if (root.Depth() > 24) throw new ArgumentException("Use another tab for layouts deeper than 24 levels");
        var seen = new HashSet<string>();
        if (root.Ids().Any(id => Find(id) is not null || !seen.Add(id))) throw new ArgumentException("Block already hosted");
        var page = new BlockPage(root, placement ?? new());
        _pages.Add(page);
        return page;
    }

    public BlockPage? Remove(string id, bool close = true)
    {
        var page = Page(id);
        if (close)
        {
            foreach (var other in _pages.Where(p => p.ReturnTo == id)) other.ReturnTo = null;
            Unlink(id);
            foreach (var child in _links.Where(p => p.Value.Source == id).Select(p => p.Key).ToArray()) Unlink(child);
        }
        var leaf = page.Root;
        while (leaf.Stack == null) leaf = leaf.First!.Contains(id) ? leaf.First : leaf.Second!;
        var sibling = leaf.Stack.FirstOrDefault(k => k != id);
        var remaining = page.Root.Prune(k => k == id ? null : k);
        if (remaining is null) { _pages.Remove(page); return null; }
        page.Root = remaining;
        if (page.Focused == id) page.Focus(sibling ?? remaining.Visible().First());
        page.Zoomed = false;
        return page;
    }

    public BlockPage Move(string id, Placement placement, string? target = null, bool focus = true, bool stack = false)
    {
        placement.Check();
        var from = Page(id);
        if (placement.Mode == "split")
        {
            if (target is null || target == id) throw new ArgumentException("Choose another block to split");
            var destination = Page(target);
            if (!stack && destination.Root.Depth() >= 24) throw new ArgumentException("Use another tab for layouts deeper than 24 levels");
        }
        if (from.Root.Stack?.Length == 1 && placement.Mode != "split")
        {
            from.Hidden = from.Pinned = from.Zoomed = false;
            from.Placement = placement;
            return from;
        }
        Remove(id, close: false);
        return Place(PaneTree.Leaf(id), placement, target, focus, stack);
    }

    public BlockPage Place(PaneTree tree, Placement placement, string? target, bool focus, bool stack = false)
    {
        placement.Check();
        if (placement.Mode != "split") return Add(tree, placement);
        var host = Page(target ?? throw new ArgumentException("A split requires a target block"));
        var incoming = new HashSet<string>();
        if (tree.Ids().Any(id => !incoming.Add(id) || Find(id) is not null)) throw new ArgumentException("Block already hosted");
        var root = host.Root.At(target, leaf => stack && tree.Stack is not null
            ? new PaneTree([..leaf.Stack!, ..tree.Stack], focus ? tree.Selected : leaf.Selected)
            : PaneTree.Pair(leaf, tree, placement.Direction, Placement.Fraction(placement.Size)));
        if (root.Depth() > 24) throw new ArgumentException("Use another tab for layouts deeper than 24 levels");
        host.Zoomed = false;
        host.Root = root;
        if (focus) host.Focus(tree.Visible().First());
        return host;
    }
}

/// <summary>Expand and validate the entire recipe before starting any processes. Node IDs have local scope.</summary>
public sealed record BlockRecipe(PaneTree Tree, Dictionary<string, LaunchPlan> Leaves, IReadOnlyList<BlockConnection> Connections)
{
    public static BlockRecipe Compile(AppCatalog catalog, LaunchPlan plan, BlockContext context)
    {
        var leaves = new Dictionary<string, LaunchPlan>();
        var wires = new List<BlockConnection>();
        var chain = new HashSet<string>();
        var nodes = 0;

        PaneTree Build(LaunchPlan launch, string name, int depth)
        {
            if (depth > 12 || ++nodes > 64) throw new ArgumentException("Layout is too large");
            if (launch.App.Host != "layout")
            {
                if (!leaves.TryAdd(name, launch)) throw new ArgumentException($"Duplicate layout block '{name}'");
                return PaneTree.Leaf(name);
            }
            if (!chain.Add(launch.App.Id)) throw new ArgumentException($"Recursive layout: {launch.App.Id}");
            var prefix = name + "/";
            var tree = Visit(launch.App.Layout!, depth);
            foreach (var wire in launch.App.Connections ?? [])
            {
                if (wire is null || !leaves.ContainsKey(prefix + wire.From) || !leaves.ContainsKey(prefix + wire.To) ||
                    !AppCatalog.Identifier(wire.Action) || !AppCatalog.Identifier(wire.Event)) throw new ArgumentException("Invalid layout connection");
                wires.Add(wire with { From = prefix + wire.From, To = prefix + wire.To });
            }
            chain.Remove(launch.App.Id);
            return tree;

            PaneTree Visit(LayoutSpec spec, int level)
            {
                if (level > 12 || spec is null) throw new ArgumentException("Invalid layout depth or child");
                if (spec.Children is not { } children)
                {
                    var id = spec.Id ?? $"leaf{nodes}";
                    if (!AppCatalog.Identifier(id)) throw new ArgumentException("Invalid layout node ID");
                    var input = (spec.Input ?? launch.Input).DeepClone().AsObject();
                    var child = catalog.Plan(new(spec.App, spec.Intent, Input: input, Title: spec.Title), context with { Cwd = launch.Directory });
                    return Build(child, prefix + id, level + 1);
                }
                if (spec.Split is not ("horizontal" or "vertical" or "stack") || children.Length is < 2 or > 16 || children.Any(c => c is null))
                    throw new ArgumentException("Use horizontal, vertical or stack with 2–16 children");
                var parts = children.Select(c => Visit(c, level + 1)).ToArray();
                if (spec.Split == "stack")
                {
                    if (parts.Any(p => p.Stack is null)) throw new ArgumentException("Stack children must be blocks");
                    return new(parts.SelectMany(p => p.Stack!).ToArray(), parts[0].Selected);
                }
                var result = parts[^1];
                for (var i = parts.Length - 2; i >= 0; i--)
                {
                    var ratio = children[i].Size is { } s ? Placement.Fraction(s) : 1.0 / (parts.Length - i);
                    result = PaneTree.Pair(parts[i], result, spec.Split == "vertical" ? "below" : "right", 1 - ratio);
                }
                return result;
            }
        }
        return new(Build(plan, "root", 0), leaves, wires);
    }
}

public sealed record PageCheckpoint(BlockPage Page, PaneTree Root, string Focused, Placement Placement, bool Hidden, bool Zoomed, bool Pinned, string? ReturnTo, string? Name)
{
    public string? Group { get; init; }
}
public sealed record LayoutCheckpoint(PageCheckpoint[] Pages, Dictionary<string, BlockLink> Links, string? Focus)
{
    public IReadOnlySet<string>? Created { get; init; }
}
