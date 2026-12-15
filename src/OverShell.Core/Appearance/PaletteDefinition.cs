using OverShell.Config;

namespace OverShell.Core.Appearance;

/// <summary>
/// A palette resolved to every colour the chrome needs: each <see cref="PaletteRoles"/> key,
/// the per-profile tab colours, and the terminal scheme used when <c>terminalColors</c> is
/// <c>palette</c>. Built by <see cref="PaletteCatalog"/> from a built-in or a user file.
/// </summary>
public sealed class PaletteDefinition
{
    /// <summary>The file name without <c>.jsonc</c>, lower case: what <c>settings.jsonc</c> names.</summary>
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>Light chrome: decides Windows' frame mode and which side of a dark/light pair it suits.</summary>
    public required bool IsLight { get; init; }

    public required IReadOnlyDictionary<string, PaletteColor> Colors { get; init; }

    /// <summary>Exactly <see cref="PaletteRoles.TabAccentCount"/> colours; a profile's dot is one of them.</summary>
    public required IReadOnlyList<PaletteColor> TabAccents { get; init; }

    public required PaletteTerminal Terminal { get; init; }

    /// <summary><c>built-in</c>, or the user file it came from.</summary>
    public required string Source { get; init; }

    public bool IsBuiltIn { get; init; }

    /// <summary>A user file that took a built-in's name, replacing it (usually extending it).</summary>
    public bool ReplacesBuiltIn { get; init; }

    public PaletteColor this[string key] => Colors[key];

    /// <summary>Every theme key with its colour, the tab colours included - what the chrome applies.</summary>
    public IEnumerable<KeyValuePair<string, PaletteColor>> ThemeColors() =>
        Colors.Concat(TabAccents.Select((color, i) => KeyValuePair.Create(PaletteRoles.TabAccentKey(i), color)));
}

/// <summary>
/// The terminal colours a palette brings: Windows Terminal's scheme shape. When the palette file
/// names a scheme instead (<c>"terminal": "One Half Dark"</c>), <see cref="SchemeName"/> says which,
/// and the colours here are the fallback used when no such scheme is installed.
/// </summary>
public sealed record PaletteTerminal(
    string? SchemeName,
    PaletteColor Background,
    PaletteColor Foreground,
    PaletteColor Cursor,
    PaletteColor Selection,
    IReadOnlyList<PaletteColor> Ansi)
{
    /// <summary>The scheme the native control takes. Its colours are opaque: <c>COLORREF</c> has no alpha.</summary>
    public ColorScheme ToColorScheme(string name) => new()
    {
        Name = name,
        Background = Opaque(Background),
        Foreground = Opaque(Foreground),
        CursorColor = Opaque(Cursor),
        SelectionBackground = Opaque(Selection),
        Palette = Ansi.Select(Opaque).ToList(),
    };

    private static string Opaque(PaletteColor color) => color.WithAlpha(255).ToHex();
}
