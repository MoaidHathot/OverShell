using System.Text.Json.Nodes;

namespace OverShell.Core.Appearance;

/// <summary>
/// What <c>settings.jsonc</c>'s <c>"palette"</c> asks for: one palette for both modes
/// (<c>"palette": "graphite"</c>), or a pair that <c>"theme"</c> picks from
/// (<c>"palette": { "dark": "rose", "light": "porcelain" }</c>, the default). A side the pair
/// leaves out keeps the default for that side.
/// </summary>
public sealed record PaletteSelection(string Dark, string Light, bool Single)
{
    public static readonly PaletteSelection Default = new(PaletteCatalog.DefaultDark, PaletteCatalog.DefaultLight, Single: false);

    public string For(bool light) => light ? Light : Dark;

    public static PaletteSelection From(JsonNode? node, out string? problem)
    {
        problem = null;
        switch (node)
        {
            case null:
                return Default;
            case JsonValue value when value.TryGetValue<string>(out var name) && !string.IsNullOrWhiteSpace(name):
                return new PaletteSelection(name.Trim(), name.Trim(), Single: true);
            case JsonObject pair:
                return new PaletteSelection(Side(pair, "dark") ?? Default.Dark, Side(pair, "light") ?? Default.Light, Single: false);
            default:
                problem = "palette: expected a palette name or { \"dark\": ..., \"light\": ... }; using rose and porcelain";
                return Default;
        }

        static string? Side(JsonObject pair, string side) =>
            pair.FirstOrDefault(p => p.Key.Equals(side, StringComparison.OrdinalIgnoreCase)).Value is JsonValue v && v.TryGetValue<string>(out var name) && !string.IsNullOrWhiteSpace(name)
                ? name.Trim()
                : null;
    }
}
