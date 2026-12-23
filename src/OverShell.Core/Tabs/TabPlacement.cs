using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OverShell.Core.Tabs;

/// <summary>One strategy or one live anchor. Never silently substitute a label, hint or recycled slot.</summary>
[JsonConverter(typeof(TabPositionConverter))]
public sealed record TabPosition(string? Strategy = null, string? Before = null, string? After = null)
{
    public static TabPosition Parse(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue<string>(out var key) => new TabPosition(key).Checked(),
        JsonObject { Count: 1 } o when o["before"] is JsonValue b && b.TryGetValue<string>(out var before) => new TabPosition(Before: before).Checked(),
        JsonObject { Count: 1 } o when o["after"] is JsonValue a && a.TryGetValue<string>(out var after) => new TabPosition(After: after).Checked(),
        _ => throw new ArgumentException("position must be a strategy, {before: id} or {after: id}"),
    };

    public TabPosition Checked()
    {
        if (Strategy != null && Before == null && After == null && TabPlacement.Named(Strategy) is { } name)
            return name == Strategy ? this : new(name);
        if (Strategy == null && (Before == null) != (After == null) && (Before ?? After) is { Length: > 0 and <= 128 } id && id.All(c => !char.IsWhiteSpace(c)))
            return this;
        throw new ArgumentException("Invalid tab position. Use " + string.Join(", ", TabPlacement.Strategies.Select(s => s.Id)) + " or a single before/after ID.");
    }
}

public sealed class TabPositionConverter : JsonConverter<TabPosition>
{
    public override TabPosition Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        try { return TabPosition.Parse(JsonNode.Parse(ref reader)); }
        catch (ArgumentException ex) { throw new JsonException(ex.Message, ex); }
    }

    public override void Write(Utf8JsonWriter writer, TabPosition value, JsonSerializerOptions options)
    {
        if (value.Checked().Strategy is { } strategy) { writer.WriteStringValue(strategy); return; }
        writer.WriteStartObject();
        writer.WriteString(value.Before != null ? "before" : "after", value.Before ?? value.After);
        writer.WriteEndObject();
    }
}

public sealed record TabSlot(string Id, string? Group = null, string? ProjectRoot = null);
public sealed record TabInsertion(int Index, string? Group);
public sealed record TabStrategy(string Id, string Title, string Detail);

/// <summary>Calculate the insertion before publishing a terminal. Group order follows first appearance.</summary>
public static class TabPlacement
{
    public const string Default = "end";
    public static IReadOnlyList<TabStrategy> Strategies { get; } =
    [
        new("start", "At the beginning", "First in the strip or requested group"),
        new("beforeCurrent", "Before current tab", "Immediately to its left, in the same group"),
        new("afterCurrent", "After current tab", "Immediately to its right, in the same group"),
        new("groupStart", "Start of group", "Before the first member of the current group"),
        new("groupEnd", "End of group", "After the last member of the current group"),
        new("projectEnd", "End of project", "After the last tab in the same worktree or folder"),
        new(Default, "At the end", "Append in opening order (default)"),
    ];

    public static string? Named(string? name) => Strategies.FirstOrDefault(s => s.Id.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id;

    public static IEnumerable<T> Display<T>(IEnumerable<T> tabs, Func<T, string?> group) =>
        tabs.GroupBy(t => group(t) ?? "", StringComparer.Ordinal).SelectMany(g => g);

    // Pass source slots, excluding the moved tab for a reorder. An explicit
    // group wins over implicit inheritance. Empty means explicitly ungrouped.
    public static TabInsertion Resolve(IReadOnlyList<TabSlot> slots, string? current, TabPosition position,
        string? requestedGroup = null, string? projectRoot = null)
    {
        position = position.Checked();
        var strategy = position.Strategy;
        var group = string.IsNullOrWhiteSpace(requestedGroup) ? null : requestedGroup.Trim();
        var anchor = position.Before ?? position.After;
        int Index(string? id)
        {
            for (var i = 0; i < slots.Count; i++) if (slots[i].Id == id) return i;
            return -1;
        }

        var at = Index(anchor ?? current);
        if (anchor != null && at < 0) throw new ArgumentException("The tab placement anchor is no longer open");
        if (strategy == "projectEnd" && !string.IsNullOrWhiteSpace(projectRoot))
        {
            var last = Display(slots, t => t.Group).LastOrDefault(t => (requestedGroup == null || t.Group == group) &&
                t.ProjectRoot != null && Path.TrimEndingDirectorySeparator(t.ProjectRoot).Equals(
                    Path.TrimEndingDirectorySeparator(projectRoot), StringComparison.OrdinalIgnoreCase));
            if (last != null) return new(Index(last.Id) + 1, last.Group);
        }
        if (at >= 0 && (anchor != null || strategy is "beforeCurrent" or "afterCurrent" or "groupStart" or "groupEnd"))
        {
            var targetGroup = slots[at].Group;
            if (requestedGroup == null) group = targetGroup;
            if (anchor != null && group != targetGroup) throw new ArgumentException("Tab group conflicts with the placement anchor");
            if (group == targetGroup && (anchor != null || strategy is "beforeCurrent" or "afterCurrent"))
                return new(at + (position.Before != null || strategy == "beforeCurrent" ? 0 : 1), group);
        }
        if (requestedGroup == null && strategy == "start") return new(0, slots.FirstOrDefault()?.Group);
        var first = strategy is "groupStart" or "beforeCurrent" or "start";
        if (requestedGroup != null || at >= 0 && strategy is "groupStart" or "groupEnd")
        {
            for (var i = 0; i < slots.Count; i++)
            {
                var target = first ? i : slots.Count - 1 - i;
                if (slots[target].Group == group) return new(first ? target : target + 1, group);
            }
        }
        return new(strategy == "start" ? 0 : slots.Count, group);
    }

    // C is selected, B–E form one group, and D is the last matching project.
    public static int PreviewIndex(string strategy) => Resolve(
        [new("A", "a"), new("B", "work"), new("C", "work", "app"), new("D", "work", "app"), new("E", "work"), new("F", "f")],
        "C", new(strategy), projectRoot: "app").Index;
}
