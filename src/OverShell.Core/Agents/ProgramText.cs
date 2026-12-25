using System.Globalization;
using System.Text;

namespace OverShell.Core.Agents;

internal static class ProgramText
{
    // Single-line text outside the grid. A terminal owns its cells, not the
    // direction of adjacent chrome, provenance labels or other toast content.
    public static string Display(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format or
                UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) result.Append(' ');
            else result.Append(r);
        }
        return result.ToString().Trim();
    }
}
