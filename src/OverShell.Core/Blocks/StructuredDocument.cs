using System.Text.Json.Nodes;
using SharpYaml;
using SharpYaml.Events;

namespace OverShell.Core.Blocks;

/// <summary>A display tree, never a deserialized object graph. Tags are not activated and
/// aliases are rendered literally, so displaying one cannot expand a referenced subtree.</summary>
public sealed record StructuredDocument(JsonNode? Root)
{
    public static StructuredDocument Parse(string text, bool yaml, CancellationToken token = default)
    {
        if (text.Length > 512 * 1024) throw new ArgumentException("Document exceeds the 512K character limit");
        if (!yaml) return new(JsonNode.Parse(text, documentOptions: Jsonc.DocumentOptions));
        using var reader = new StringReader(text);
        var events = Parser.CreateParser(reader, maxDepth: 32);
        var documents = new List<JsonNode>();
        var remaining = 8192;
        while (events.MoveNext())
        {
            if (events.Current is DocumentStart) documents.Add(Node(Next()));
        }
        return documents.Count == 1 ? new(documents[0]) : new(new JsonArray(documents.ToArray()));

        ParsingEvent Next()
        {
            token.ThrowIfCancellationRequested();
            if (--remaining < 0) throw new ArgumentException("YAML exceeds the preview limit");
            return events.MoveNext() && events.Current is { } next ? next : throw new ArgumentException("Incomplete YAML document");
        }

        JsonNode Node(ParsingEvent item)
        {
            switch (item)
            {
                case Scalar scalar: return JsonValue.Create(scalar.Value)!;
                case AnchorAlias alias: return JsonValue.Create("*" + alias.Value);
                case MappingStart:
                    var obj = new JsonObject();
                    while (Next() is not MappingEnd)
                    {
                        if (events.Current is not Scalar key) throw new ArgumentException("Complex YAML keys need the source view");
                        obj.Add(key.Value, Node(Next()));
                    }
                    return obj;
                case SequenceStart:
                    var array = new JsonArray();
                    while (Next() is not SequenceEnd) array.Add(Node(events.Current!));
                    return array;
                default: throw new ArgumentException("Expected a YAML node");
            }
        }
    }
}
