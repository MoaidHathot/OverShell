using System.Globalization;
using System.Text;

namespace OverShell.Core.Agents;

internal static class ProgramText
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static bool TryDecode(ReadOnlySpan<char> encoded, int maximum, out string value)
    {
        value = "";
        if (encoded.Length > (maximum + 2) / 3 * 4 || encoded.Length % 4 == 1 ||
            encoded.ContainsAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=") ||
            encoded.Length % 4 != 0 && encoded.Contains('=')) return false;
        if (encoded.Length % 4 != 0) encoded = encoded.ToString().PadRight((encoded.Length + 3) / 4 * 4, '=');
        Span<byte> bytes = stackalloc byte[maximum];
        if (!Convert.TryFromBase64Chars(encoded, bytes, out var length)) return false;
        try { value = Utf8.GetString(bytes[..length]); }
        catch (DecoderFallbackException) { return false; }
        return !value.Any(char.IsControl);
    }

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
