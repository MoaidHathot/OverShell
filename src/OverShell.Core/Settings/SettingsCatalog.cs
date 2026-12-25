using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OverShell.Core.Input;

namespace OverShell.Core.Settings;

/// <summary>How a setting is chosen in the palette.</summary>
public enum SettingKind
{
    /// <summary>One of a fixed list of values.</summary>
    Choice,

    /// <summary>On or off.</summary>
    Toggle,

    /// <summary>A number: the presets listed, or one typed into the box.</summary>
    Number,

    /// <summary>Text: the presets listed, or what is typed when <see cref="SettingKnob.Validate"/> accepts it.</summary>
    Text,
}

/// <summary>One value a setting can take, in JSON form, with what to call it.</summary>
public sealed record SettingChoice(string Json, string Label, string? Detail = null);

/// <summary>
/// A setting the palette can change: where it lives in <c>settings.jsonc</c>, what to call it,
/// one line on what it does, and the values it takes. <see cref="Validate"/> judges typed text
/// for <see cref="SettingKind.Text"/> and returns the JSON to write, or null to refuse it.
/// </summary>
public sealed record SettingKnob(string Path, string Title, string Description, SettingKind Kind, IReadOnlyList<SettingChoice> Choices)
{
    /// <summary>
    /// The key path in the file. Split on dots by default; an extension's section is keyed by
    /// its whole id (<c>extensions["herd.mode"].hints</c>), so those name their segments.
    /// </summary>
    public string[] Segments { get; init; } = Path.Split('.');

    public double Min { get; init; } = double.NegativeInfinity;

    public double Max { get; init; } = double.PositiveInfinity;

    public Func<string, string?>? Validate { get; init; }

    /// <summary>Extra choices computed when the picker opens (the skin files on disk).</summary>
    public Func<IEnumerable<SettingChoice>>? MoreChoices { get; init; }

    /// <summary>What to show for a JSON null when null means something for this setting ("same as the body opacity"); "none" otherwise.</summary>
    public string? NullDisplay { get; init; }

    /// <summary>A value as the picker shows it for this knob: <see cref="NullDisplay"/> for null, else <see cref="Display(JsonNode?)"/>.</summary>
    public string DisplayValue(JsonNode? value) => value is null && NullDisplay is not null ? NullDisplay : Display(value);

    /// <summary>The same for a JSON literal.</summary>
    public string DisplayValue(string json) => DisplayValue(string.Equals(json, "null", StringComparison.Ordinal) ? null : JsonNode.Parse(json));
    /// <summary>
    /// The JSON to write for text typed into the box, or null when it is not a value for this
    /// setting: a number within range for <see cref="SettingKind.Number"/>, what <see cref="Validate"/>
    /// accepts for <see cref="SettingKind.Text"/>, nothing for the other kinds.
    /// </summary>
    public string? JsonForTyped(string typed)
    {
        var text = typed.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        switch (Kind)
        {
            case SettingKind.Number:
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) || number < Min || number > Max)
                {
                    return null;
                }

                return JsoncEdit.ToJson(number == Math.Floor(number) && Min >= 0 && Max > 1 ? (object)(long)number : number);
            case SettingKind.Text:
                return Validate?.Invoke(text);
            default:
                return null;
        }
    }

    /// <summary>A value as the picker shows it: the JSON without a string's quotes; "none" for null.</summary>
    public static string Display(JsonNode? value) => value switch
    {
        null => "none",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<double>(out var d) => d.ToString("0.0###", CultureInfo.InvariantCulture),
        _ => value.ToJsonString(),
    };

    /// <summary>The same for a JSON literal as it is written in the file.</summary>
    public static string Display(string json) => Display(string.Equals(json, "null", StringComparison.Ordinal) ? null : JsonNode.Parse(json));
}

/// <summary>
/// The settings the palette offers (<c>Change a setting</c>, and one command per entry). A
/// curated list rather than every key: these are the ones that get turned, each with a line
/// that says what it does and the values that make sense, so the palette can explain where a
/// file would only show a name. Anything else is a line in <c>settings.jsonc</c>, which
/// <c>Open settings.jsonc</c> writes from the commented defaults when it does not exist yet.
/// </summary>
public static class SettingsCatalog
{
    private static readonly SettingChoice On = new("true", "On");
    private static readonly SettingChoice Off = new("false", "Off");

    private static readonly Regex HexColour = new("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<SettingKnob> Knobs { get; } =
    [
        new("terminal.commandBlocks", "Keep command blocks in memory", "Remember recent shell results in this window for command blocks and failure questions. Switching off clears them.", SettingKind.Toggle, [On, Off]),
        new("terminal.fontSizeStep", "Terminal font size step", "Points added/removed by the font-size shortcuts. Reset uses the profile's size.", SettingKind.Number,
            [new("1", "1 point"), new("2", "2 points"), new("4", "4 points")]) { Min = 1, Max = 16 },
        new("scratch.profile", "Scratch terminal profile", "Profile name or ID; empty follows OverShell's default. Applies to new scratch tabs.", SettingKind.Text,
            [new("null", "default profile")]) { Validate = JsoncEdit.ToJson },
        new("scratch.inheritDirectory", "Scratch inherits directory", "Start scratch terminals in the invoking tab's working directory.", SettingKind.Toggle, [On, Off]),
        new("scratch.restore", "Restore scratch terminals", "Include new scratch tabs in session restoration; runtime aliases and shortcuts still expire.", SettingKind.Toggle, [On, Off]),
        new("scratch.history", "Remember closed scratch terminals", "Include new scratch tabs in closed-tab history. Off by default.", SettingKind.Toggle, [On, Off]),
        new("scratch.onExit", "Scratch process exit behavior", "Keep output, close only on success, or close on every root-process exit. Applies to new tabs.", SettingKind.Choice,
            [new("\"keep\"", "keep output"), new("\"closeOnSuccess\"", "close on success"), new("\"closeAlways\"", "always close")]),
        new("scratch.commandShell", "Scratch command shell", "Executable for the one-shot command picker; scratch.commandArguments configures its prefix arguments.", SettingKind.Text,
            [new("\"powershell.exe\"", "Windows PowerShell"), new("\"pwsh.exe\"", "PowerShell Core")]) { Validate = JsoncEdit.ToJson },
        new("floating.widthRatio", "Floating terminal width", "Fraction of the existing window's content width. The inset panel stays inside its owner. Applies live.", SettingKind.Number,
            [new("0.6", "60%"), new("0.8", "80%"), new("0.95", "95%")]) { Min = 0.25, Max = 1 },
        new("floating.heightRatio", "Floating terminal height", "Fraction of the existing window's content height. The inset panel stays inside its owner. Applies live.", SettingKind.Number,
            [new("0.5", "50%"), new("0.75", "75%"), new("0.95", "95%")]) { Min = 0.25, Max = 1 },
        new("floating.position", "Floating terminal position", "Placement relative to its owner; terminals can also be moved and resized interactively.", SettingKind.Choice,
            [new("\"center\"", "center"), new("\"topRight\"", "top right"), new("\"bottomRight\"", "bottom right")]),
        new("floating.maxWidth", "Floating terminal maximum width", "Maximum initial width in DIPs; 0 uses only the width ratio. Expansion is still available.", SettingKind.Number,
            [new("960", "960"), new("1200", "1200"), new("0", "no limit")]) { Min = 0, Max = 10000 },
        new("floating.maxHeight", "Floating terminal maximum height", "Maximum initial height in DIPs; 0 uses only the height ratio.", SettingKind.Number,
            [new("600", "600"), new("800", "800"), new("0", "no limit")]) { Min = 0, Max = 10000 },
        new("floating.hideOnFocusLoss", "Hide floats on focus loss", "Dismiss a float when focus leaves it and its owned pickers; the session keeps running.", SettingKind.Toggle, [On, Off]),
        new("attention.presentation", "Attention jump presentation", "Switch tabs or interact in a floating terminal; Return goes back to the interrupted work.", SettingKind.Choice,
            [new("\"tab\"", "tab"), new("\"floating\"", "floating")]),
        new("notifications.backgroundToast", "Background agent notifications", "Windows alerts for background workspaces. Respects mute and toast filters.", SettingKind.Toggle, [On, Off]),
        new("notifications.trayIcon", "Session host tray icon", "Shared by host pools. Right-click the Windows notification icon to see workspaces and manage background terminals.", SettingKind.Toggle, [On, Off]),
        new("notifications.openMode", "Open notifications as", "How a notification click presents its tab. Open floating is also an explicit toast action.", SettingKind.Choice,
            [new("\"tab\"", "tab"), new("\"floating\"", "floating"), new("\"preview\"", "read-only preview")]),
        new("dashboard.previewMode", "Dashboard previews", "Live mirrors, styled snapshots or legacy text for dashboard cards, switchers and enlarged previews. Applies live.", SettingKind.Choice,
        [new("\"auto\"", "auto", "live renderer with styled fallback (default)"), new("\"styled\"", "styled", "colours and formatting from terminal cells"), new("\"text\"", "text", "legacy last rows")]),
        new("dashboard.previewFraming", "Preview framing", "Size terminal output in the tab picker, Ctrl+Tab, dashboard cards and enlarged previews.", SettingKind.Choice,
            [new("\"smart\"", "smart", "zoom past unused space without cropping output (default)"),
             new("\"readable\"", "readable", "larger text; follow recent lines, clipping older rows and long lines"),
             new("\"fit\"", "fit", "show the entire terminal grid")]),
        new("dashboard.snapshotIntervalMs", "Preview snapshot interval", "Minimum interval between changed styled snapshots; live mirrors share renderer frames.", SettingKind.Number,
            [new("250", "250 ms"), new("500", "500 ms"), new("1000", "1 second", "default"), new("2000", "2 seconds")]) { Min = 250, Max = 10000 },
        new("dashboard.hoverPreview", "Enlarge previews on hover", "Hover over a dashboard card for a larger read-only terminal preview. Space on a keyboard-selected card also opens it.", SettingKind.Toggle, [On, Off]),
        new("dashboard.hoverDelayMs", "Preview hover delay", "How long the pointer rests on a dashboard card before its enlarged preview appears.", SettingKind.Number,
            [new("300", "300 ms"), new("500", "500 ms", "default"), new("800", "800 ms")]) { Min = 150, Max = 3000 },
        new("profiles.source", "Profile source", "Windows Terminal configuration to import. settingsPath and OVERSHELL_WT_SETTINGS take precedence.", SettingKind.Choice,
        [
            new("\"auto\"", "auto", "Stable, then Preview, then unpackaged (default)"),
            new("\"stable\"", "stable", "Windows Terminal"),
            new("\"preview\"", "preview", "Windows Terminal Preview"),
            new("\"unpackaged\"", "unpackaged", "Unpackaged Windows Terminal"),
        ]),
        new("profiles.settingsPath", "Profile settings file", "An explicit Windows Terminal settings file; environment variables expand and relative paths use OverShell's configuration directory.", SettingKind.Text,
            [new("null", "use the selected source")]) { NullDisplay = "use the selected source", Validate = JsoncEdit.ToJson },
        new("profiles.defaultProfile", "Default profile", "Profile name or ID for new tabs; choose one from the loaded source or follow Windows Terminal.", SettingKind.Text,
            [new("null", "follow Windows Terminal")]) { NullDisplay = "follow Windows Terminal", Validate = JsoncEdit.ToJson },
        new("window.terminalOpacity", "Terminal body opacity",
            "How much the backdrop shows through the terminal's default background; 1 is opaque. Crossing 1 takes a restart.",
            SettingKind.Number,
            [
                new("1.0", "1.0", "opaque"),
                new("0.95", "0.95"),
                new("0.9", "0.9"),
                new("0.85", "0.85", "default"),
                new("0.8", "0.8"),
                new("0.75", "0.75"),
                new("0.7", "0.7"),
                new("0.6", "0.6"),
                new("0.5", "0.5"),
            ]) { Min = 0.0, Max = 1.0 },
        new("window.terminalOpacityUnfocused", "Terminal body opacity when the window is not active",
            "The body while another window is active. Same as the body opacity: an inactive window looks exactly like an active one, acrylic and all, like Windows Terminal; 1 makes it the theme's own background, opaque, so the inactive window shows as such.",
            SettingKind.Number,
            [
                new("null", "same as the body opacity", "stays translucent (default)"),
                new("1.0", "1.0", "opaque, the theme's background"),
                new("0.95", "0.95"),
                new("0.9", "0.9"),
                new("0.7", "0.7"),
            ]) { Min = 0.0, Max = 1.0, NullDisplay = "same as the body opacity" },
        new("window.wpfRendering", "WPF rendering", "Rendering preference for this UI's chrome. Applies live; independent of the terminal engine.", SettingKind.Choice,
            [new("\"adaptive\"", "Adaptive", "Use software after repeated slow window opens"),
             new("\"system\"", "System", "Always use WPF's default"),
             new("\"software\"", "Software", "Avoid graphics synchronization stalls; may increase CPU usage")]),
        new("window.backdrop", "Window backdrop",
            "The Windows 11 material behind the window - and behind a translucent terminal body.",
            SettingKind.Choice,
            [
                new("\"acrylic\"", "acrylic", "what is behind the window, blurred (default)"),
                new("\"mica\"", "mica", "the wallpaper, tinted; nothing behind the window shows"),
                new("\"micaalt\"", "micaalt", "the wallpaper, tinted - the alternate, darker material"),
                new("\"none\"", "none", "a solid window; the terminal body stays opaque"),
            ]),
        new("theme", "Theme",
            "Which side of the palette pair shows: follow the Windows app mode, or dark, or light. Live.",
            SettingKind.Choice,
            [
                new("\"system\"", "system", "follow Windows (default)"),
                new("\"dark\"", "dark"),
                new("\"light\"", "light"),
            ]),
        new("style", "Style",
            "The chrome's shapes and sizes: modern, or classic - the look before palettes. Live.",
            SettingKind.Choice,
            [
                new("\"modern\"", "modern", "rounded tabs with key hints, compact switch (default)"),
                new("\"classic\"", "classic", "the earlier tab strip and sidebar"),
            ]),
        new("palette.dark", "Palette in dark mode",
            "The colours while the theme is dark. Live; Palette: Choose... previews them as you move.",
            SettingKind.Choice,
            [new("\"rose\"", "Rosé", "dark · default · warm aubergine with a rose accent")])
        {
            MoreChoices = () => PaletteChoices(light: false, except: "rose"),
        },
        new("palette.light", "Palette in light mode",
            "The colours while the theme is light. Live.",
            SettingKind.Choice,
            [new("\"porcelain\"", "Porcelain", "light · default · warm white with a cobalt accent")])
        {
            MoreChoices = () => PaletteChoices(light: true, except: "porcelain"),
        },
        new("accent", "Accent colour",
            "The accent of the chrome: the palette's own, the Windows accent, or a colour of yours (#RRGGBB). Live.",
            SettingKind.Text,
            [
                new("\"palette\"", "palette", "the palette's own accent (default)"),
                new("\"system\"", "system", "the Windows accent colour"),
            ]) { Validate = text => HexColour.IsMatch(text) ? JsoncEdit.ToJson(text.ToUpperInvariant()) : null },
        new("terminalColors", "Terminal colours",
            "Keep each profile's Windows Terminal colour scheme, or paint every terminal with the palette's own scheme. Live.",
            SettingKind.Choice,
            [
                new("\"profile\"", "profile", "each profile's own scheme (default)"),
                new("\"palette\"", "palette", "the palette's scheme, one colour system"),
            ]),
        new("density", "Density",
            "Tab, caption and status bar heights and row padding. Live.",
            SettingKind.Choice,
            [
                new("\"comfortable\"", "comfortable", "default"),
                new("\"compact\"", "compact", "shorter tabs and bars"),
                new("\"adaptive\"", "adaptive", "reduce tab details as the strip fills, without resizing the terminal"),
            ]),
        new("contextBar.visible", "Context bar", "The active tab's task, project, branch, agent and time.", SettingKind.Toggle, [On, Off]),
        new("contextBar.placement", "Context bar placement",
            "In the status bar, where there is room, or as a slim bar above the terminal.",
            SettingKind.Choice,
            [
                new("\"bottom\"", "bottom", "in the status bar (default)"),
                new("\"top\"", "top", "a bar above the terminal"),
            ]),
        new("skin", "Skin",
            "A ResourceDictionary under skins\\ overriding the theme's brushes, fonts and metrics; colours apply live, the rest at the next start.",
            SettingKind.Choice,
            [new("null", "none", "the theme as it is (default)")])
        {
            MoreChoices = () => Directory.Exists(AppPaths.SkinsDir)
                ? Directory.EnumerateFiles(AppPaths.SkinsDir, "*.xaml").Select(f => System.IO.Path.GetFileNameWithoutExtension(f)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => new SettingChoice(JsoncEdit.ToJson(n), n, "skins\\" + n + ".xaml"))
                : [],
        },
        new("view", "View at start",
            "Which view the window opens in.",
            SettingKind.Choice,
            [
                new("\"terminal\"", "terminal", "the tab strip on top, the live tab below (default)"),
                new("\"herd\"", "herd", "the tab list beside the terminal"),
                new("\"dashboard\"", "dashboard", "one card per tab"),
                new("\"zen\"", "zen", "the terminal alone"),
            ]),
        new("tabs.twoLine", "Two-line tabs", "A second line under each tab's label with its state and project.", SettingKind.Toggle, [On, Off]),
        new("extensions.tabs.hints.display", "Tab hints", "Small automatic navigation markers below status dots. Ctrl+Shift+Q picks by hint. Applies live.", SettingKind.Choice,
            [new("\"always\"", "always", "subtle hints, emphasized while picking"), new("\"onDemand\"", "on demand", "show only while picking")]) { Segments = ["extensions", "tabs.hints", "display"] },
        new("extensions.tabs.hints.directModifiers", "Direct tab hint shortcuts", "Generate modifier + hint bindings on unoccupied chords, beneath your keybindings. Multi-key hints become sequences. Applies live.", SettingKind.Choice,
            [new("null", "off", "keep the picker and existing Alt+1–9"), new("\"alt\"", "Alt + hint"), new("\"ctrl+alt\"", "Ctrl+Alt + hint", "can conflict with AltGr on some keyboard layouts")]) { Segments = ["extensions", "tabs.hints", "directModifiers"] },
        new("extensions.tabs.hints.timeoutMs", "Tab hint selection timeout", "Milliseconds to wait while choosing a tab by hint.", SettingKind.Number,
            [new("5000", "5 seconds"), new("10000", "10 seconds"), new("30000", "30 seconds")]) { Min = 1000, Max = 60000, Segments = ["extensions", "tabs.hints", "timeoutMs"] },
        new("tabs.showDuplicateIds", "Identifiers on duplicate tab labels", "Show stable short IDs on otherwise identical automatic labels. Off keeps everyday names clean.", SettingKind.Toggle, [On, Off]),
        new("tabs.showPickerNumbers", "Tab selector numbers", "Show small tab-order numbers in tab pickers; @number selects one. Numbers are never added to tab names.", SettingKind.Toggle, [On, Off]),
        new("tabs.aliasDisplay", "Tab alias display", "Show the runtime alias beside the label, as the primary name, or only in discovery and tooltips.", SettingKind.Choice,
            [new("\"badge\"", "badge"), new("\"primary\"", "primary"), new("\"hidden\"", "hidden")]),
        new("tabs.newTabPosition", "New tab position", "Where new tabs open in the strip. Applies live unless a Lua placement rule decides.", SettingKind.Choice,
            Tabs.TabPlacement.Strategies.Select(s => new SettingChoice(JsoncEdit.ToJson(s.Id), s.Title, s.Detail)).ToArray()),
        new("tabs.labelMode", "Tab labels", "Automatic tab names. Manual names take priority; duplicate names are qualified. Applies live.", SettingKind.Choice,
        [
            new("\"session\"", "session", "Session/task title first (default)"),
            new("\"project\"", "project", "Project, followed by the session/task title"),
            new("\"harness\"", "harness", "The agent or harness name"),
        ]),
        new("tabs.showHarnessGlyph", "Harness icons on tabs", "The OpenCode / Copilot / Claude / Codex icon on agent tabs.", SettingKind.Toggle, [On, Off]),
        new("attention.order", "Order of waiting tabs",
            "Which waiting tab a jump goes to.",
            SettingKind.Choice,
            [
                new("\"age\"", "age", "the one that has waited longest (default)"),
                new("\"strip\"", "strip", "the next one in tab order"),
            ]),
        new("session.restore", "Restore the session", "Reopen the last run's tabs, view and windows at start - after a crash too.", SettingKind.Toggle, [On, Off]),
        new("session.resumeAgents", "Resume agents", "Bring a restored tab's agent back, by session id when one is known.", SettingKind.Toggle, [On, Off]),
        new("session.resumeWithoutId", "Resume without a session id", "No id known: use the tool's own 'most recent session' form (opencode --continue).", SettingKind.Toggle, [On, Off]),
        new("session.restoreWindows", "Restore window placement", "Main window and tear-offs back where they were.", SettingKind.Toggle, [On, Off]),
        new("session.recoveryRows", "Recovery output rows", "Keep this many lines of encrypted output above a fresh shell after a crash or restart (up to 64K characters).", SettingKind.Number,
            [new("30", "30 lines"), new("200", "200 lines"), new("1000", "1,000 lines")]) { Min = 1, Max = 2000 },
        new("session.showPreviousScreen", "Previous screen above the prompt",
            "After a restart, what each tab showed last time, dimmed, above the new prompt.",
            SettingKind.Choice,
            [
                new("\"interrupted\"", "interrupted", "only after a crash or sign-out (default)"),
                new("\"always\"", "always"),
                new("\"never\"", "never"),
            ]),
        new("updates.preferredVersion", "Preferred UI package version", "Pin a package for update actions. Bare launches still use the chosen executable.", SettingKind.Text,
            [new("null", "Latest")]) { Validate = text => UpdateCatalog.Valid(text) ? JsoncEdit.ToJson(text) : null },
        new("updates.onNewerLaunch", "When launching a newer version", "When a plain launch finds an older attached UI. The session host keeps the live processes.", SettingKind.Choice,
            [new("\"ask\"", "Ask", "Once per newer version on this live workspace"), new("\"keep\"", "Keep current window"),
             new("\"upgrade\"", "Upgrade compatible window"), new("\"separate\"", "Try in a separate temporary host")]),
        new("updates.prerelease", "Include prerelease builds", "Include prerelease versions during an explicit update check.", SettingKind.Toggle, [On, Off]),
        new("updates.localFeed", "Local UI update feed", "Folder of OverShell packages for offline testing.", SettingKind.Text,
            [new("null", "NuGet.org")]) { Validate = JsoncEdit.ToJson },
        new("instances.onLaunch", "When launching OverShell", "Choose what a plain launch does. Explicit command-line options take precedence.", SettingKind.Choice,
            [new("\"smart\"", "Smart", "Preferred, sole workspace or Main; choose when ambiguous"),
             new("\"main\"", "Main workspace", "Always open, reconnect or focus Main"),
             new("\"reuse\"", "Reuse existing", "Use the most recent workspace"),
             new("\"new\"", "New workspace", "Always open an independent window"),
             new("\"ask\"", "Ask", "Choose a workspace before opening a window")]),
        new("instances.showIdentity", "Workspace identity", "Show workspace details on the OverShell button.", SettingKind.Toggle, [On, Off]),
        new("instances.identityStyle", "Workspace identity style", "How much room the workspace switcher takes in the caption.", SettingKind.Choice,
            [new("\"auto\"", "Automatic", "An integrated badge, with custom names when space permits"),
             new("\"integrated\"", "Integrated", "Badge on the OverShell icon"), new("\"minimal\"", "Minimal", "A slim workspace color accent"),
             new("\"separate\"", "Separate", "A full-size tile beside the logo"), new("\"name\"", "Name"),
             new("\"full\"", "Full", "Name and environment"), new("\"hidden\"", "Hidden", "Only the OverShell icon")]),
        new("instances.globalAddresses", "Global tab addressing", "Search workspace:hint, workspace:name or *:name in the command palette.", SettingKind.Toggle, [On, Off]),
        new("instances.allPools", "Include other session hosts", "Show other pools in the switcher, global search and Workspace Hub terminal lists.", SettingKind.Toggle, [On, Off]),
        new("instances.refreshMs", "Workspace Hub refresh", "Refresh interval for the live inventory, in milliseconds.", SettingKind.Number,
            [new("1000", "1 second"), new("2000", "2 seconds"), new("5000", "5 seconds")]) { Min = 500, Max = 60000 },
        new("performance.enabled", "Interaction timings", "Record numeric UI timings in a bounded window. No input or terminal contents.", SettingKind.Toggle, [On, Off]),
        new("performance.stallMs", "UI stall threshold", "Input dispatcher delay budget in milliseconds.", SettingKind.Number,
            [new("50", "50 ms"), new("100", "100 ms"), new("200", "200 ms")]) { Min = 10, Max = 10000 },
        new("sessionHost.historyMiB", "Retained output per terminal", "Maximum MiB of terminal replay text per terminal.", SettingKind.Number,
            [new("4", "4 MiB"), new("8", "8 MiB"), new("32", "32 MiB")]) { Min = 1, Max = 256 },
        new("sessionHost.memoryMiB", "Shared history memory", "Fair-share MiB budget across terminals on this host.", SettingKind.Number,
            [new("64", "64 MiB"), new("128", "128 MiB"), new("256", "256 MiB")]) { Min = 4, Max = 4096 },
        new("sessionHost.diskMiB", "Compressed disk scrollback", "Extra history per terminal, encrypted for this run only. Zero disables disk overflow.", SettingKind.Number,
            [new("0", "Off"), new("8", "8 MiB"), new("32", "32 MiB")]) { Min = 0, Max = 128 },
        new("sessionHost.checkpointSeconds", "Host checkpoint interval", "Seconds between changed recovery snapshots, including background workspaces.", SettingKind.Number,
            [new("5", "5 seconds"), new("30", "30 seconds")]) { Min = 1, Max = 300 },
        new("sessionHost.heartbeatSeconds", "Host heartbeat interval", "Seconds between low-cost health checks.", SettingKind.Number,
            [new("5", "5 seconds"), new("15", "15 seconds")]) { Min = 2, Max = 60 },
        new("sessionHost.reconnect", "Automatically reconnect", "Reconnect to the exact live instance after a transport interruption.", SettingKind.Toggle, [On, Off]),
        new("sessionHost.reconnectSeconds", "Reconnect timeout", "How long to wait for the original host.", SettingKind.Number,
            [new("30", "30 seconds"), new("60", "1 minute")]) { Min = 5, Max = 300 },
        new("shelf.afterSave", "Saved for later: after saving", "The default action in the save dialog. Only background keeps a hidden terminal running.", SettingKind.Choice,
            [new("\"close\"", "Save and close"), new("\"open\"", "Keep tab open"), new("\"background\"", "Keep running in background")]),
        new("shelf.confirmPartial", "Saved for later: confirm partial recovery", "Ask before closing terminals that can only recover context. Busy work always asks.", SettingKind.Toggle, [On, Off]),
        new("shelf.mcp", "Saved for later: MCP access", "Optional saved-work tools on the control API. Manage includes live workspace actions in this pool.", SettingKind.Choice,
            [new("\"off\"", "Off"), new("\"read\"", "Read this workspace"), new("\"write\"", "Read and write this workspace"), new("\"manage\"", "Manage work and windows")]),
        new("shelf.mcpOutput", "Saved for later: MCP transcript access", "Allow saved-work tools to read protected terminal text.", SettingKind.Toggle, [On, Off]),
        new("shelf.mcpDestructive", "Saved for later: MCP destructive actions", "With Manage: permit deleting archived entries and stopping reviewed background work.", SettingKind.Toggle, [On, Off]),
        new("shelf.output", "Saved for later: terminal output", "Protected for this Windows user. Choose what to capture when saving.", SettingKind.Choice,
            [new("\"none\"", "No output"), new("\"screen\"", "Current screen"), new("\"scrollback\"", "Recent scrollback"), new("\"selection\"", "Selected text")]),
        new("shelf.outputChars", "Saved for later: output limit", "Keep this many recent characters per saved terminal.", SettingKind.Number,
            [new("16384", "16K"), new("131072", "128K"), new("1048576", "1M")]) { Min = 1024, Max = 1048576 },
        new("session.onWindowClose", "When closing a window", "Default for persistent windows. Workspace-specific choices take priority.", SettingKind.Choice,
            [new("\"ask\"", "Ask every time", "default"), new("\"disconnect\"", "Hide and keep running", "disconnect"), new("\"terminate\"", "End workspace", "terminate all terminals")]),
        new("session.confirmTerminate", "Confirm ending a workspace", "Ask before ending the current workspace. The switcher and Hub always ask.", SettingKind.Toggle, [On, Off]),
        new("session.confirmCloseWithAgents", "Ask before ending a busy workspace", "Ask before a window close ends running shell commands or active agents.", SettingKind.Toggle, [On, Off]),
        new("session.confirmCloseBusyTabs", "Ask before closing a busy tab", "Check before ending a job, a waiting program or a terminal with unseen results.", SettingKind.Toggle, [On, Off]),
        new("session.programResume", "Review program resumes", "Let programs in new terminals suggest how to reopen after a restart (OSC 7577). Review each launch.", SettingKind.Toggle, [On, Off]),
        new("session.restartWithWindows", "Restart with Windows", "Ask Windows to start OverShell again after a restart or sign-out.", SettingKind.Toggle, [On, Off]),
        new("session.autosaveMinutes", "Autosave interval",
            "Minutes between copies of the session while its tabs change; Session autosaves opens one again. 0 turns autosaves off.",
            SettingKind.Number,
            [new("0", "off"), new("5", "5 minutes"), new("10", "10 minutes", "default"), new("30", "30 minutes")]) { Min = 0, Max = 1440 },
        new("session.autosaveDays", "Autosaves kept for",
            "Days of autosaves to keep: every one of the last hour, one an hour for a day, one a day after that.",
            SettingKind.Number,
            [new("1", "1 day"), new("7", "7 days", "default"), new("30", "30 days")]) { Min = 1, Max = 365 },
        new("detection.injectShellIntegration", "Shell integration on the command line", "A plain PowerShell profile announces its directory from the first prompt, with no profile edit.", SettingKind.Toggle, [On, Off]),
        new("detection.cwdFromProcess", "Directory from the shell process", "Follow cd in shells that do not announce their directory (cmd, bash, wrapped shells).", SettingKind.Toggle, [On, Off]),
        new("detection.treatUnknownAsAgent", "Treat every tab as an agent", "Watch every tab for agent states even when no harness is recognised.", SettingKind.Toggle, [On, Off]),
        new("compatibility.reloadEnvironmentVariables", "Environment from the registry", "Every new tab's environment as a fresh logon would have it, so a tool installed after OverShell is on PATH.", SettingKind.Toggle, [On, Off]),
        new("git.branch", "Git branch on tabs", "The branch name from .git/HEAD; no process spawned.", SettingKind.Toggle, [On, Off]),
        new("git.dirty", "Git dirty marker", "A '*' when the repository has changes - runs git status per repository.", SettingKind.Toggle, [On, Off]),
        new("endpoint.control", "Control API", "Read screens, send text, reply and open tabs over the loopback endpoint; off keeps it to the integrations' reports.", SettingKind.Toggle, [On, Off]),
        new("endpoint.confirmInput", "Review external terminal input", "Ask before external input reaches a terminal the caller does not own.", SettingKind.Toggle, [On, Off]),
        new("endpoint.recordActivity", "Keep AI and client activity", "Keep a local, in-memory preview of recent control input in this window. Switching off clears the list.", SettingKind.Toggle, [On, Off]),
        new("protocol.register", "Register overshell://", "Register the URL scheme for this user at start, so toast clicks find their tab.", SettingKind.Toggle, [On, Off]),
        new("prompts.delivery", "Message delivery", "Default for the message composer and agent broadcasts.", SettingKind.Choice,
            [new("\"whenReady\"", "When ready", "wait for idle · default"), new("\"sendNow\"", "Send now", "immediate"),
             new("\"queueNext\"", "Queue next", "native queue where available"), new("\"draft\"", "Draft", "paste without Enter")]),
        new("prompts.waitMinutes", "Message wait limit", "Expire locally queued messages after this many minutes.", SettingKind.Number,
            [new("5", "5 minutes"), new("30", "30 minutes", "default"), new("120", "2 hours")]) { Min = 1, Max = 1440 },
        new("keys.leader", "Workspace leader key", "The prefix for panes, apps, modes and <leader> bindings. Use a free chord, not a typing key.",
            SettingKind.Text, [new("\"ctrl+shift+semicolon\"", "Ctrl+Shift+;", "default"), new("\"ctrl+shift+period\"", "Ctrl+Shift+."), new("\"f12\"", "F12")])
            { Validate = Leader },
        new("keys.altFree", "Keep Alt for the window manager", "Move built-in Alt shortcuts to the workspace leader. Personal bindings still win.", SettingKind.Toggle, [On, Off]),
        new("keys.vimNavigation", "Vim pane motions", "After the workspace leader, H J K L focus panes and Shift swaps them. Yield leaders to Vim and Neovim.", SettingKind.Toggle, [On, Off]),
        new("keys.hints", "Key sequence hints", "Show the next keys while a leader sequence is pending.", SettingKind.Toggle, [On, Off]),
        new("keys.sequenceTimeoutMs", "Key sequence timeout",
            "How long a key sequence waits for its next chord, in milliseconds.",
            SettingKind.Number,
            [new("1500", "1500"), new("3000", "3000", "default"), new("5000", "5000"), new("10000", "10000")]) { Min = 300, Max = 60000 },
        new("extensions.herd.mode.hints", "Herd mode hint bar", "The bar listing the keys while a herd-mode sequence is pending.", SettingKind.Toggle, [On, Off]) { Segments = ["extensions", "herd.mode", "hints"] },
        new("extensions.herd.mode.leader", "Herd mode leader key",
            "The chord that starts a herd-mode sequence.",
            SettingKind.Text,
            [new("\"ctrl+shift+k\"", "ctrl+shift+k", "default")]) { Validate = Leader, Segments = ["extensions", "herd.mode", "leader"] },
        new("extensions.tabs.mru.switcherMode", "Ctrl+Tab order",
            "What Ctrl+Tab walks. Takes effect at the next start (the keys are bound then).",
            SettingKind.Choice,
            [
                new("\"inOrder\"", "inOrder", "the strip, left to right; Ctrl+Shift+Tab goes left; wraps (default)"),
                new("\"mru\"", "mru", "most recently used first, with the overlay: hold Ctrl, tap Tab, release to land"),
            ]) { Segments = ["extensions", "tabs.mru", "switcherMode"] },
        new("extensions.summon.keys", "Summon key",
            "The global hotkey that brings OverShell to the front from anywhere.",
            SettingKind.Text,
            [new("\"win+backtick\"", "win+backtick", "default"), new("\"ctrl+alt+backtick\"", "ctrl+alt+backtick"), new("\"ctrl+shift+f12\"", "ctrl+shift+f12")]) { Validate = Chord },
        new("extensions.summon.toggle", "Summon toggles", "Pressing the summon key while OverShell is in front minimizes it.", SettingKind.Toggle, [On, Off]),
        new("extensions.summon.to", "Summon lands on",
            "Which tab the window shows when summoned.",
            SettingKind.Choice,
            [
                new("\"attention\"", "attention", "the tab that has waited longest (default)"),
                new("\"current\"", "current", "whatever was active"),
            ]),
        new("notifications.sinks.overlay.enabled", "In-window toasts", "A toast over the terminal when a background tab needs you.", SettingKind.Toggle, [On, Off]),
        new("notifications.sinks.taskbar.enabled", "Taskbar badge", "The number of waiting tabs on the taskbar icon, and a flash when the window is not in front.", SettingKind.Toggle, [On, Off]),
        new("notifications.sinks.sound.enabled", "Sounds", "System sounds while you are away from the window.", SettingKind.Toggle, [On, Off]),
        new("notifications.sinks.toast.enabled", "Windows toasts", "Action Center toasts; a click focuses the tab. Off by default in favour of Palantir.", SettingKind.Toggle, [On, Off]),
        new("notifications.sinks.palantir.enabled", "Palantir toasts", "Windows toasts through Palantir, when it is installed.", SettingKind.Toggle, [On, Off]),
    ];

    /// <summary>The knob at a path, if the catalog has it.</summary>
    public static SettingKnob? Find(string path) =>
        Knobs.FirstOrDefault(k => string.Equals(k.Path, path, StringComparison.OrdinalIgnoreCase));

    private static string? Chord(string text) => KeyChord.TryParse(text, out _) ? JsoncEdit.ToJson(text.ToLowerInvariant()) : null;
    private static string? Leader(string text) => KeyProfile.IsLeader(text) ? Chord(text) : null;

    /// <summary>
    /// Every palette - built in and the user's - for one mode's knob: those made for the mode first,
    /// then the rest, since a light palette in dark mode is a legitimate choice.
    /// </summary>
    private static IEnumerable<SettingChoice> PaletteChoices(bool light, string except)
    {
        var catalog = OverShell.Core.Appearance.PaletteCatalog.Load(AppPaths.PalettesDir);
        return catalog.All
            .Where(p => !p.Id.Equals(except, StringComparison.OrdinalIgnoreCase) || !p.IsBuiltIn)
            .OrderBy(p => p.IsLight == light ? 0 : 1)
            .Select(p => new SettingChoice(
                JsoncEdit.ToJson(p.Id),
                p.Name,
                $"{(p.IsLight ? "light" : "dark")}{(p.IsBuiltIn ? string.Empty : p.ReplacesBuiltIn ? " · your version" : " · yours")}{(string.IsNullOrEmpty(p.Description) ? string.Empty : " · " + p.Description)}"));
    }
}
