using System.Globalization;
using System.Text.Json.Nodes;

namespace OverShell.Core.Appearance;

/// <summary>
/// Turns a palette file's JSON - its <c>extends</c> already merged in by <see cref="PaletteCatalog"/>
/// - into a <see cref="PaletteDefinition"/>. Colours written in the file win; every other one is
/// derived from the background, the text and the accent, so a palette names only what makes it
/// itself and stays whole when the chrome later grows a colour the file never heard of.
/// <para>
/// A value is <c>#RRGGBB</c>, <c>#AARRGGBB</c>, or another colour's name with an optional opacity
/// (<c>"accent.base@24%"</c>); a JSON <c>null</c> in a file that extends another drops the parent's
/// value, which is how a palette asks for the derived colour back.
/// </para>
/// </summary>
internal sealed class PaletteResolver
{
    private static readonly HashSet<string> TopLevelKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "name", "description", "kind", "extends", "colors", "tabAccents", "terminal", "$schema",
    };

    /// <summary>The per-profile dot colours the shell shipped with before palettes; also every palette's default.</summary>
    internal static readonly IReadOnlyList<string> DefaultTabAccents =
        ["#4C8DFF", "#3FB950", "#D29922", "#DB6D28", "#A371F7", "#39C5CF", "#F778BA", "#7EE787"];

    /// <summary>The accent and its other forms: an accent from settings replaces all of them.</summary>
    private static readonly string[] AccentFamily = ["Accent.Muted", "Accent.OnAccent", "State.Working"];

    private readonly Dictionary<string, string> _explicit = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PaletteColor> _resolved = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _visiting = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _problems;
    private readonly string _source;
    private bool _light;

    private PaletteResolver(string source, List<string> problems)
    {
        _source = source;
        _problems = problems;
    }

    public static PaletteDefinition Resolve(
        string id,
        JsonObject spec,
        string source,
        string fallbackName,
        bool isBuiltIn,
        bool replacesBuiltIn,
        PaletteColor? accentOverride,
        List<string> problems)
    {
        var resolver = new PaletteResolver(source, problems);
        foreach (var (key, _) in spec)
        {
            if (!TopLevelKeys.Contains(key))
            {
                problems.Add($"{source}: unknown key '{key}' (a palette has name, description, kind, extends, colors, tabAccents and terminal)");
            }
        }

        resolver.Collect(spec["colors"], prefix: null);

        // The Windows accent or a "#RRGGBB" from settings replaces the palette's accent and the
        // colours that are the accent in another form - what the shell has always recomputed from
        // it. Everything else the file chose stays; derived colours follow the new accent anyway.
        if (accentOverride is { } accent)
        {
            foreach (var key in AccentFamily)
            {
                resolver._explicit.Remove(key);
            }

            resolver._explicit["Accent.Base"] = accent.ToHex();
        }

        resolver._light = resolver.DecideKind(spec["kind"]);
        var colors = PaletteRoles.All.ToDictionary(role => role.Key, role => resolver.Get(role.Key), StringComparer.OrdinalIgnoreCase);

        return new PaletteDefinition
        {
            Id = id,
            Name = Text(spec["name"]) is { Length: > 0 } name ? name : fallbackName,
            Description = Text(spec["description"]),
            IsLight = resolver._light,
            Colors = colors,
            TabAccents = resolver.TabAccents(spec["tabAccents"]),
            Terminal = resolver.Terminal(spec["terminal"]),
            Source = source,
            IsBuiltIn = isBuiltIn,
            ReplacesBuiltIn = replacesBuiltIn,
        };
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : null;

    private void Problem(string message) => _problems.Add($"{_source}: {message}");

    private static string PathOf(string key) => PaletteRoles.Find(key)?.Path ?? key;

    /// <summary>Flattens <c>colors</c> - nested objects or dotted names, both are fine - into theme keys.</summary>
    private void Collect(JsonNode? node, string? prefix)
    {
        if (node is null)
        {
            return;
        }

        if (node is not JsonObject colors)
        {
            Problem($"{prefix ?? "colors"} must be an object of colours");
            return;
        }

        foreach (var (name, value) in colors)
        {
            var path = prefix is null ? name : $"{prefix}.{name}";
            switch (value)
            {
                case null:
                    break;
                case JsonObject nested:
                    Collect(nested, path);
                    break;
                case JsonValue text when text.TryGetValue<string>(out var colour):
                    if (PaletteRoles.KeyFor(path) is { } key)
                    {
                        _explicit[key] = colour;
                    }
                    else
                    {
                        var suggestions = PaletteRoles.Suggest(path).ToList();
                        Problem($"unknown colour '{path}'{(suggestions.Count > 0 ? $" - did you mean {string.Join(" or ", suggestions)}?" : string.Empty)}");
                    }

                    break;
                default:
                    Problem($"'{path}' must be a colour string such as \"#1F1D2E\"");
                    break;
            }
        }
    }

    private bool DecideKind(JsonNode? kind)
    {
        switch (Text(kind)?.ToLowerInvariant())
        {
            case "light":
                return true;
            case "dark":
                return false;
            case { } other:
                Problem($"kind '{other}': expected dark or light; deciding from the background");
                break;
        }

        // Unsaid: a light background makes a light palette. Only a written colour can say so;
        // with no background at all the defaults are the dark ones.
        return _explicit.TryGetValue("Surface.Base", out var written)
            && PaletteColor.TryParse(written, out var background)
            && background.RelativeLuminance > 0.4;
    }

    private PaletteColor Get(string key)
    {
        if (_resolved.TryGetValue(key, out var known))
        {
            return known;
        }

        if (!_visiting.Add(key))
        {
            Problem($"{PathOf(key)} refers back to itself; using the derived colour");
            return Default(key);
        }

        try
        {
            var color = _explicit.TryGetValue(key, out var written) && TryValue(written, PathOf(key), out var parsed)
                ? parsed
                : Derive(key);
            _resolved[key] = color;
            return color;
        }
        finally
        {
            _visiting.Remove(key);
        }
    }

    /// <summary>A literal colour or a reference to another colour, optionally at an opacity.</summary>
    private bool TryValue(string text, string what, out PaletteColor color)
    {
        color = default;
        var value = text.Trim();
        if (value.StartsWith('#'))
        {
            if (PaletteColor.TryParse(value, out color))
            {
                return true;
            }

            Problem($"{what} = '{text}' is not a colour (#RRGGBB, or #AARRGGBB with the alpha first)");
            return false;
        }

        var at = value.IndexOf('@');
        var name = at < 0 ? value : value[..at].Trim();
        if (PaletteRoles.KeyFor(name) is not { } referenced)
        {
            Problem($"{what} = '{text}' is neither a colour nor the name of one");
            return false;
        }

        color = Get(referenced);
        if (at < 0)
        {
            return true;
        }

        var amount = value[(at + 1)..].Trim().TrimEnd('%').Trim();
        if (!double.TryParse(amount, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) || percent is < 0 or > 100)
        {
            Problem($"{what} = '{text}': the opacity after @ must be 0% to 100%");
            return false;
        }

        color = color.WithAlpha((byte)Math.Round(color.A * percent / 100, MidpointRounding.AwayFromZero));
        return true;
    }

    // What an unresolvable reference falls back to: the derivation with no input but the kind.
    private PaletteColor Default(string key) => key switch
    {
        "Surface.Base" => _light ? Hex("#F6F7F9") : Hex("#101216"),
        "Text.Primary" => _light ? Hex("#1A1E25") : Hex("#E8EAED"),
        "Accent.Base" => _light ? Hex("#1F6FEB") : Hex("#4C8DFF"),
        _ => _light ? PaletteColor.Black : PaletteColor.White,
    };

    /// <summary>
    /// The colour a role takes when the file does not set it. The ratios reproduce the relations
    /// between the classic palette's own colours, so a palette that names only a background, a
    /// text and an accent looks like the classic one in its own hue.
    /// </summary>
    private PaletteColor Derive(string key)
    {
        var dark = !_light;
        PaletteColor Base() => Get("Surface.Base");
        PaletteColor Fore() => Get("Text.Primary");
        PaletteColor Accent() => Get("Accent.Base");

        return key switch
        {
            "Surface.Base" or "Text.Primary" or "Accent.Base" => Default(key),
            "Surface.Chrome" => Base().Mix(Fore(), dark ? 0.035 : 0.045),
            "Surface.Raised" => dark ? Base().Mix(Fore(), 0.065) : Base().Mix(PaletteColor.White, 0.7),
            "Surface.Hover" => Base().Mix(Fore(), dark ? 0.10 : 0.08),
            "Surface.Pressed" => Base().Mix(Fore(), dark ? 0.14 : 0.12),
            "Surface.Border" => Base().Mix(Fore(), dark ? 0.09 : 0.12),
            "Surface.Selected" => Get("Surface.Raised").Mix(Accent(), dark ? 0.16 : 0.10),
            "Surface.SelectedInactive" => Get("Surface.Raised").Mix(Accent(), dark ? 0.09 : 0.06),
            "Surface.Danger" => Get("Surface.Raised").Mix(Get("Danger.Base"), dark ? 0.13 : 0.07),
            "Border.Focus" => Accent().ReadableOn(Get("Surface.Raised"), 3.5),
            "Border.Selected" => Accent().ReadableOn(Get("Surface.Selected"), 3),
            "Surface.ChromeTranslucent" => Get("Surface.Chrome").WithAlpha(dark ? (byte)0xA6 : (byte)0xB8),
            "Surface.StatusTranslucent" => Get("Surface.ChromeTranslucent"),
            "Text.Secondary" => Fore().Mix(Base(), 0.35),
            "Text.Support" => Get("Text.Secondary").ReadableOn(Get("Surface.Selected")),
            "Text.Danger" => Get("Danger.Base").ReadableOn(Get("Surface.Danger")),
            "Text.Disabled" => Fore().Mix(Base(), 0.6),
            "Accent.Muted" => dark ? Accent().Mix(PaletteColor.Black, 0.35) : Accent().Mix(PaletteColor.White, 0.55),
            "Accent.OnAccent" => (Accent().Lightness > 0.45 ? Hex("#0B1020") : PaletteColor.White).ReadableOn(Accent()),
            "Danger.Base" => Get("State.Error"),
            "State.Working" => Accent(),
            "State.Blocked" => dark ? Hex("#F5A524") : Hex("#C97A00"),
            "State.Done" => dark ? Hex("#3DD68C") : Hex("#1A9E5C"),
            "State.Error" => dark ? Hex("#E5484D") : Hex("#D93025"),
            "State.Idle" => Fore().Mix(Base(), 0.55),
            "State.Exited" => Fore().Mix(Base(), 0.72),
            "State.Disconnected" => Get("State.Error").ReadableOn(Get("Surface.Chrome")),
            "State.Reconnecting" => Get("State.Working").ReadableOn(Get("Surface.Chrome")),
            "State.Transferring" => Accent().ReadableOn(Get("Surface.Chrome")),
            "State.Success" => Get("State.Done").ReadableOn(Get("Surface.Chrome")),
            "State.Warning" => Get("State.Blocked").ReadableOn(Get("Surface.Chrome")),
            "Scroll.Thumb" => Fore().WithAlpha(0x40),
            "Scroll.ThumbHover" => Fore().WithAlpha(dark ? (byte)0x70 : (byte)0x66),
            "Scroll.ThumbActive" => Fore().WithAlpha(dark ? (byte)0x90 : (byte)0x88),
            "Keycap.Background" => Fore().WithAlpha(0x0D),
            "Keycap.Border" => Fore().WithAlpha(0x22),
            "Keycap.Text" => Get("Text.Secondary"),
            "Segment.Background" => dark ? Base().Mix(PaletteColor.Black, 0.25).WithAlpha(0x8C) : Fore().WithAlpha(0x0D),
            "Segment.Border" => Get("Surface.Border"),
            "Segment.Selected" => dark ? Accent().WithAlpha(0x3D) : PaletteColor.White,
            "Segment.SelectedText" => Fore(),
            "Attention.Text" => Get("State.Blocked").Lightness > 0.5 ? Hex("#1F1400") : PaletteColor.White,
            _ => Default(key),
        };
    }

    private static PaletteColor Hex(string text) => PaletteColor.Parse(text);

    private IReadOnlyList<PaletteColor> TabAccents(JsonNode? node)
    {
        var colors = new List<PaletteColor>();
        switch (node)
        {
            case null:
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (Text(array[i]) is { } text && TryValue(text, $"tabAccents[{i}]", out var color))
                    {
                        colors.Add(color.A == 255 ? color : color.Over(Get("Surface.Chrome")));
                    }
                    else if (Text(array[i]) is null)
                    {
                        Problem($"tabAccents[{i}] must be a colour string");
                    }
                }

                break;
            default:
                Problem("tabAccents must be an array of colours");
                break;
        }

        if (colors.Count == 0)
        {
            colors.AddRange(DefaultTabAccents.Select(Hex));
        }

        // Fewer than eight repeat: profiles hash onto eight slots whatever the palette lists.
        return Enumerable.Range(0, PaletteRoles.TabAccentCount).Select(i => colors[i % colors.Count]).ToList();
    }

    private PaletteTerminal Terminal(JsonNode? node)
    {
        string? schemeName = null;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        switch (node)
        {
            case null:
                break;
            case JsonValue value when value.TryGetValue<string>(out var name):
                schemeName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
                break;
            case JsonObject scheme:
                foreach (var (name, field) in scheme)
                {
                    if (TerminalField(name) is not { } canonical)
                    {
                        if (!name.Equals("name", StringComparison.OrdinalIgnoreCase))
                        {
                            Problem($"terminal: unknown colour '{name}' (Windows Terminal's scheme names: background, foreground, cursorColor, selectionBackground, black ... brightWhite)");
                        }

                        continue;
                    }

                    if (Text(field) is { } text)
                    {
                        fields[canonical] = text;
                    }
                    else if (field is not null)
                    {
                        Problem($"terminal.{name} must be a colour string");
                    }
                }

                break;
            default:
                Problem("terminal must be a Windows Terminal scheme object or the name of an installed scheme");
                break;
        }

        var dark = !_light;
        var background = (fields.TryGetValue("background", out var written) && TryValue(written, "terminal.background", out var given) ? given : Get("Surface.Base")).WithAlpha(255);
        var foreground = Field("foreground", () => Get("Text.Primary"));

        // The derived scheme reads the palette's own state colours as the console's: red is the
        // error colour, green done, yellow blocked, blue the accent - a palette with no "terminal"
        // still paints a terminal that belongs to it.
        PaletteColor Brighten(PaletteColor c) => dark ? c.Mix(PaletteColor.White, 0.2) : c.Mix(PaletteColor.Black, 0.15);
        var red = Field("red", () => Get("State.Error"));
        var green = Field("green", () => Get("State.Done"));
        var yellow = Field("yellow", () => Get("State.Blocked"));
        var blue = Field("blue", () => Get("Accent.Base"));
        var purple = Field("purple", () => Get("Accent.Base").Mix(Get("State.Error"), 0.5));
        var cyan = Field("cyan", () => Get("Accent.Base").Mix(Get("State.Done"), 0.5));
        var black = Field("black", () => dark ? background.Mix(foreground, 0.12) : foreground.Mix(background, 0.1));
        var white = Field("white", () => dark ? foreground.Mix(background, 0.15) : background.Mix(foreground, 0.12));

        var ansi = new List<PaletteColor>
        {
            black, red, green, yellow, blue, purple, cyan, white,
            Field("brightBlack", () => foreground.Mix(background, 0.55)),
            Field("brightRed", () => Brighten(red)),
            Field("brightGreen", () => Brighten(green)),
            Field("brightYellow", () => Brighten(yellow)),
            Field("brightBlue", () => Brighten(blue)),
            Field("brightPurple", () => Brighten(purple)),
            Field("brightCyan", () => Brighten(cyan)),
            Field("brightWhite", () => dark ? foreground.Mix(PaletteColor.White, 0.3) : PaletteColor.White),
        };

        return new PaletteTerminal(
            schemeName,
            background,
            foreground,
            Field("cursorColor", () => Get("Accent.Base")),
            Field("selectionBackground", () => Get("Accent.Base").WithAlpha(0x4D)),
            ansi);

        // A translucent terminal colour is painted over the terminal background here: the native
        // control's colours are COLORREFs, which have no alpha to carry it.
        PaletteColor Field(string name, Func<PaletteColor> derive)
        {
            var color = fields.TryGetValue(name, out var text) && TryValue(text, $"terminal.{name}", out var parsed) ? parsed : derive();
            return color.A == 255 ? color : color.Over(background);
        }
    }

    private static readonly string[] TerminalExtras = ["background", "foreground", "cursorColor", "selectionBackground"];

    /// <summary>A scheme field's canonical name; <c>magenta</c> is accepted for Windows Terminal's <c>purple</c>.</summary>
    private static string? TerminalField(string name)
    {
        if (name.Equals("magenta", StringComparison.OrdinalIgnoreCase))
        {
            return "purple";
        }

        if (name.Equals("brightMagenta", StringComparison.OrdinalIgnoreCase))
        {
            return "brightPurple";
        }

        return TerminalExtras.Concat(PaletteRoles.AnsiNames).FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
    }
}
