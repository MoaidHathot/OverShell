using System.Text;

namespace OverShell.Core.Appearance;

/// <summary>
/// Palette files written for the user to edit: a starting point that <c>extends</c> a palette and
/// lists every colour, commented out, at its current value - so the file is valid however much of
/// it is uncommented, and uncommenting one line changes exactly one colour. Used by
/// <c>Palette: Customize current...</c> and <c>OverShell palettes new</c>.
/// </summary>
public static class PaletteFiles
{
    /// <summary>The file's text. <paramref name="name"/> names a new palette; null keeps the one it extends (a replacement).</summary>
    public static string Template(PaletteDefinition palette, string extendsId, string? name)
    {
        var text = new StringBuilder();
        var title = name ?? palette.Name;
        text.Append("// ").Append(title).Append(" - starts from \"").Append(extendsId).AppendLine("\". Saved changes apply while OverShell runs.");
        text.AppendLine("// Uncomment a line and change it; whatever stays commented comes from \"extends\". A colour is");
        text.AppendLine("// #RRGGBB or #AARRGGBB (alpha first), or another colour's name, optionally at an opacity such");
        text.AppendLine("// as accent.base@20%; null brings back the derived colour. The guide's Appearance section");
        text.AppendLine("// has the details; three colours (surface.base, text.primary, accent.base) make a palette.");
        text.AppendLine("{");
        text.Append("  \"extends\": \"").Append(extendsId).AppendLine("\",");
        if (name is not null)
        {
            text.Append("  \"name\": \"").Append(Escape(name)).AppendLine("\",");
            text.AppendLine("  \"description\": \"\",");
        }
        else
        {
            text.Append("  // \"name\": \"").Append(Escape(palette.Name)).AppendLine("\",");
        }

        text.Append("  // \"kind\": \"").Append(palette.IsLight ? "light" : "dark").AppendLine("\",");
        text.AppendLine("  \"colors\": {");
        var lines = PaletteRoles.All.Select(role => (Line: $"    // \"{role.Path}\": \"{palette[role.Key].ToHex()}\",", role.Description)).ToList();
        var width = lines.Max(l => l.Line.Length);
        foreach (var (line, description) in lines)
        {
            text.Append(line.PadRight(width)).Append(" // ").AppendLine(description);
        }

        text.AppendLine("  },");
        text.Append("  // \"tabAccents\": [").Append(string.Join(", ", palette.TabAccents.Select(c => $"\"{c.ToHex()}\""))).AppendLine("],");
        text.AppendLine("  // The terminal while \"terminalColors\" is \"palette\": Windows Terminal's scheme names, or the");
        text.AppendLine("  // name of a scheme you have installed instead of this object: \"terminal\": \"One Half Dark\".");
        text.AppendLine("  \"terminal\": {");
        var terminal = palette.Terminal;
        var fields = new List<(string Name, PaletteColor Color)>
        {
            ("background", terminal.Background), ("foreground", terminal.Foreground),
            ("cursorColor", terminal.Cursor), ("selectionBackground", terminal.Selection),
        };
        fields.AddRange(PaletteRoles.AnsiNames.Select((ansi, i) => (ansi, terminal.Ansi[i])));
        foreach (var (field, color) in fields)
        {
            text.Append("    // \"").Append(field).Append("\": \"").Append(color.ToHex()).AppendLine("\",");
        }

        text.AppendLine("  }");
        text.AppendLine("}");
        return text.ToString();
    }

    /// <summary>
    /// Writes <paramref name="palette"/>'s template into <paramref name="directory"/> as <paramref name="id"/>.jsonc,
    /// never over an existing file. Returns the path, and whether it was written now.
    /// </summary>
    public static (string Path, bool Written) Write(string directory, string id, PaletteDefinition palette, string extendsId, string? name)
    {
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, PaletteCatalog.NormalizeId(id) + ".jsonc");
        if (File.Exists(path))
        {
            return (path, false);
        }

        File.WriteAllText(path, Template(palette, extendsId, name).Replace("\r\n", "\n", StringComparison.Ordinal), new UTF8Encoding(false));
        return (path, true);
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
