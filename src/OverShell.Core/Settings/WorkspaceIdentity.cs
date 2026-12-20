using System.Globalization;

namespace OverShell.Core.Settings;

/// <summary>Names are routing keys. Numbers and monograms are presentation only.</summary>
public static class WorkspaceIdentity
{
    public static bool Temporary(string name) => name.StartsWith("temp-", StringComparison.OrdinalIgnoreCase) && Suffix(name.AsSpan(5));
    public static bool Parked(string name) => name.StartsWith("park-", StringComparison.OrdinalIgnoreCase) && Suffix(name.AsSpan(5));
    public static bool Generated(string name) => Temporary(name) || Parked(name) || Number(name) is not null;

    public static int? Number(string name)
    {
        if (!name.StartsWith("window-", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = name.AsSpan(7);
        var dash = rest.IndexOf('-');
        if (dash > 0 && Suffix(rest[(dash + 1)..]) && int.TryParse(rest[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 2)
            return n;
        // 0.9.0 did not allocate numbers. Give those existing addresses a
        // stable short badge, independent of the order in which windows focus.
        return Suffix(rest) ? 100 + int.Parse(rest[..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture) % 900 : null;
    }

    public static int NextNumber(IEnumerable<string> live)
    {
        var taken = live.Select(Number).ToHashSet();
        var next = 2;
        while (taken.Contains(next)) next++;
        return next;
    }

    private static bool Suffix(ReadOnlySpan<char> value) => value.Length == 12 && !value.ContainsAnyExcept("0123456789ABCDEFabcdef");
}
