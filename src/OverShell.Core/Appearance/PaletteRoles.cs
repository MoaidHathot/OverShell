namespace OverShell.Core.Appearance;

/// <summary>
/// The colours a palette sets: each one a theme key the chrome paints with (the same keys a
/// XAML skin overrides), the name a palette file writes it under, and what it is for. A palette
/// file may set any subset; <see cref="PaletteResolver"/> derives the rest, so three colours
/// make a usable palette and every other line is a refinement.
/// </summary>
public static class PaletteRoles
{
    /// <summary>One colour: the theme key (<c>Surface.Base</c>) and the file path (<c>surface.base</c>).</summary>
    public sealed record Role(string Key, string Description)
    {
        public string Path { get; } = ToPath(Key);
    }

    /// <summary>How many per-profile tab colours a palette carries; profiles hash onto them.</summary>
    public const int TabAccentCount = 8;

    public static IReadOnlyList<Role> All { get; } =
    [
        new("Surface.Base", "the window behind everything; the backdrop's tint when it is off"),
        new("Surface.Chrome", "caption bar, side panels and status bar when there is no backdrop"),
        new("Surface.ChromeTranslucent", "caption bar and side panels over the acrylic or mica backdrop"),
        new("Surface.StatusTranslucent", "status bar over the backdrop"),
        new("Surface.Raised", "selected rows, cards, menus and pickers"),
        new("Surface.Hover", "whatever is under the pointer"),
        new("Surface.Pressed", "a button while it is pressed"),
        new("Surface.Border", "hairlines between regions"),
        new("Surface.Selected", "the current row or filter, distinct from pointer hover"),
        new("Surface.SelectedInactive", "the current row when focus is elsewhere"),
        new("Surface.Danger", "destructive actions and their confirmation area"),
        new("Border.Focus", "keyboard focus outline"),
        new("Border.Selected", "selection marker on lists and active sections"),
        new("Text.Primary", "labels and titles"),
        new("Text.Secondary", "secondary labels, idle icons"),
        new("Text.Support", "readable secondary text on selected rows"),
        new("Text.Danger", "destructive actions on a tinted surface"),
        new("Text.Disabled", "quiet text: details, ages, hints"),
        new("Accent.Base", "selection, the active tab's line, focus rings"),
        new("Accent.Muted", "an accent button while it is pressed"),
        new("Accent.OnAccent", "text and glyphs on an accent fill"),
        new("Danger.Base", "the close button under the pointer"),
        new("State.Working", "an agent at work: dots, progress"),
        new("State.Blocked", "an agent that needs you"),
        new("State.Done", "an agent that finished while you were away"),
        new("State.Error", "an agent that failed"),
        new("State.Idle", "an agent with nothing to do"),
        new("State.Exited", "a tab whose shell has exited"),
        new("State.Disconnected", "an unavailable renderer, distinct from a process exit"),
        new("State.Reconnecting", "checking a live connection"),
        new("State.Transferring", "staging a live terminal transfer"),
        new("State.Success", "a completed operation"),
        new("State.Warning", "a warning that needs review"),
        new("Scroll.Thumb", "the terminal's scroll bar"),
        new("Scroll.ThumbHover", "the scroll bar under the pointer"),
        new("Scroll.ThumbActive", "the scroll bar while dragged"),
        new("Keycap.Background", "the boxes around tab hints and key names"),
        new("Keycap.Border", "their outline"),
        new("Keycap.Text", "their text"),
        new("Segment.Background", "the view switch's well"),
        new("Segment.Border", "its outline"),
        new("Segment.Selected", "the current view's button"),
        new("Segment.SelectedText", "the current view's icon"),
        new("Attention.Text", "the count on the Herd button, drawn on the state colour"),
    ];

    /// <summary>Shorthands for the three colours everything else derives from.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["background"] = "Surface.Base",
        ["foreground"] = "Text.Primary",
        ["text"] = "Text.Primary",
        ["accent"] = "Accent.Base",
    };

    /// <summary>Windows Terminal's scheme names for the sixteen console colours, in table order.</summary>
    public static IReadOnlyList<string> AnsiNames { get; } =
    [
        "black", "red", "green", "yellow", "blue", "purple", "cyan", "white",
        "brightBlack", "brightRed", "brightGreen", "brightYellow", "brightBlue", "brightPurple", "brightCyan", "brightWhite",
    ];

    private static readonly Dictionary<string, Role> ByName = BuildIndex();

    /// <summary>The theme key for a file path (<c>surface.base</c>), a key (<c>Surface.Base</c>) or an alias; null when unknown.</summary>
    public static string? KeyFor(string name) =>
        Aliases.TryGetValue(name.Trim(), out var aliased) ? aliased : ByName.GetValueOrDefault(name.Trim())?.Key;

    public static Role? Find(string key) => ByName.GetValueOrDefault(key);

    public static string TabAccentKey(int index) => $"TabAccent.{index}";

    /// <summary>Known names close to an unknown one - a typo, or a bare tail like <c>chrome</c> - for "did you mean".</summary>
    public static IEnumerable<string> Suggest(string unknown)
    {
        var tail = "." + unknown.Split('.')[^1];
        return All
            .Select(role => (role.Path, Distance: Distance(role.Path, unknown)))
            .Where(c => c.Distance <= Math.Max(2, unknown.Length / 5) || c.Path.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Distance)
            .Select(c => c.Path)
            .Take(3);
    }

    private static int Distance(string a, string b)
    {
        a = a.ToLowerInvariant();
        b = b.ToLowerInvariant();
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            previous = current;
        }

        return previous[b.Length];
    }

    private static Dictionary<string, Role> BuildIndex()
    {
        var index = new Dictionary<string, Role>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in All)
        {
            index[role.Key] = role;
            index[role.Path] = role;
        }

        return index;
    }

    private static string ToPath(string key) =>
        string.Join('.', key.Split('.').Select(part => char.ToLowerInvariant(part[0]) + part[1..]));
}
