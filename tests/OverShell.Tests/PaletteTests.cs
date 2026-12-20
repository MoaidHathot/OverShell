using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Appearance;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public class PaletteColorTests
{
    [Theory]
    [InlineData("#1F1D2E", 255, 0x1F, 0x1D, 0x2E)]
    [InlineData("#CC1F1D2E", 0xCC, 0x1F, 0x1D, 0x2E)]
    [InlineData("#fff", 255, 255, 255, 255)]
    [InlineData("  #0a0B0c  ", 255, 10, 11, 12)]
    public void Parses_the_forms_palette_files_use(string text, int a, int r, int g, int b)
    {
        Assert.True(PaletteColor.TryParse(text, out var color));
        Assert.Equal(new PaletteColor((byte)a, (byte)r, (byte)g, (byte)b), color);
    }

    [Theory]
    [InlineData("1F1D2E")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("rgb(1,2,3)")]
    [InlineData("")]
    public void Refuses_anything_else(string text) => Assert.False(PaletteColor.TryParse(text, out _));

    [Fact]
    public void Round_trips_and_measures_contrast_the_WCAG_way()
    {
        Assert.Equal("#1F1D2E", PaletteColor.Parse("#1f1d2e").ToHex());
        Assert.Equal("#801F1D2E", PaletteColor.Parse("#801F1D2E").ToHex());
        Assert.Equal(21, PaletteColor.Contrast(PaletteColor.Black, PaletteColor.White), 3);
        Assert.Equal(1, PaletteColor.Contrast(PaletteColor.White, PaletteColor.White), 3);

        // Half-transparent white over black is the middle grey the eye sees.
        Assert.Equal(PaletteColor.Rgb(128, 128, 128), PaletteColor.White.WithAlpha(128).Over(PaletteColor.Black));
        Assert.Equal(PaletteColor.Rgb(128, 128, 128), PaletteColor.Black.Mix(PaletteColor.White, 0.5));
    }
}

public class PaletteCatalogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "overshell-palette-tests-" + Guid.NewGuid().ToString("N"));

    public PaletteCatalogTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private PaletteCatalog With(params (string Name, string Text)[] files)
    {
        foreach (var (name, text) in files)
        {
            File.WriteAllText(Path.Combine(_dir, name + ".jsonc"), text);
        }

        return PaletteCatalog.Load(_dir);
    }

    private static PaletteColor C(string hex) => PaletteColor.Parse(hex);

    [Fact]
    public void Built_ins_load_cleanly_complete_and_in_the_picker_order()
    {
        var catalog = PaletteCatalog.LoadDefaults();
        Assert.Empty(catalog.Problems);
        Assert.Equal(PaletteCatalog.BuiltInOrder, catalog.All.Select(p => p.Id).Take(PaletteCatalog.BuiltInOrder.Count));

        foreach (var palette in catalog.All)
        {
            Assert.True(palette.IsBuiltIn);
            Assert.Equal(PaletteRoles.All.Count, palette.Colors.Count);
            Assert.Equal(PaletteRoles.TabAccentCount, palette.TabAccents.Count);
            Assert.Equal(16, palette.Terminal.Ansi.Count);
            Assert.False(string.IsNullOrWhiteSpace(palette.Name));
            Assert.False(string.IsNullOrWhiteSpace(palette.Description));
            Assert.All(palette.Terminal.Ansi, c => Assert.Equal(255, c.A));
        }

        Assert.False(catalog.Find(PaletteCatalog.DefaultDark)!.IsLight);
        Assert.True(catalog.Find(PaletteCatalog.DefaultLight)!.IsLight);
    }

    [Fact]
    public void The_defaults_carry_the_approved_mockup_colours()
    {
        var rose = PaletteCatalog.LoadDefaults().Find("rose")!;
        Assert.Equal("Rosé", rose.Name);
        Assert.Equal(C("#1F1D2E"), rose["Surface.Chrome"]);
        Assert.Equal(C("#EBBCBA"), rose["Accent.Base"]);
        Assert.Equal(C("#C4A7E7"), rose["State.Working"]);
        Assert.Equal(C("#F6C177"), rose["State.Blocked"]);
        Assert.Equal(C("#191724"), rose.Terminal.Background);
        Assert.Equal(C("#EBBCBA").WithAlpha(51), rose["Segment.Selected"]);

        var porcelain = PaletteCatalog.LoadDefaults().Find("porcelain")!;
        Assert.True(porcelain.IsLight);
        Assert.Equal(C("#2F5BEA"), porcelain["Accent.Base"]);
        Assert.Equal(C("#FDFCFA"), porcelain.Terminal.Background);
    }

    [Fact]
    public void Classic_is_the_earlier_theme_colour_for_colour()
    {
        var catalog = PaletteCatalog.LoadDefaults();
        var dark = catalog.Find("classic")!;
        var expectedDark = new Dictionary<string, string>
        {
            ["Surface.Base"] = "#101216", ["Surface.Chrome"] = "#171A20", ["Surface.Raised"] = "#1E222A", ["Surface.Hover"] = "#262B34",
            ["Surface.Pressed"] = "#2E343E", ["Surface.Border"] = "#262A33", ["Surface.ChromeTranslucent"] = "#A6171A20", ["Surface.StatusTranslucent"] = "#A6171A20",
            ["Text.Primary"] = "#E8EAED", ["Text.Secondary"] = "#9AA3B0", ["Text.Disabled"] = "#5C646F",
            ["Accent.Base"] = "#4C8DFF", ["Accent.Muted"] = "#2E5FB0", ["Accent.OnAccent"] = "#0B1020", ["Danger.Base"] = "#E5484D",
            ["Scroll.Thumb"] = "#40FFFFFF", ["Scroll.ThumbHover"] = "#70FFFFFF", ["Scroll.ThumbActive"] = "#90FFFFFF",
            ["State.Working"] = "#4C8DFF", ["State.Blocked"] = "#F5A524", ["State.Done"] = "#3DD68C", ["State.Error"] = "#E5484D",
            ["State.Idle"] = "#6B7480", ["State.Exited"] = "#4A5058",
            // Today's view switch: the base well, the raised current button.
            ["Segment.Background"] = "#101216", ["Segment.Selected"] = "#1E222A", ["Segment.SelectedText"] = "#E8EAED",
        };
        foreach (var (key, hex) in expectedDark)
        {
            Assert.True(C(hex) == dark[key], $"classic {key}: {dark[key]} instead of {hex}");
        }

        Assert.Equal(PaletteResolver_DefaultTabAccents, dark.TabAccents.Select(c => c.ToHex()));

        var light = catalog.Find("classic-light")!;
        Assert.True(light.IsLight);
        Assert.Equal(C("#ECEEF2"), light["Surface.Chrome"]);
        Assert.Equal(C("#B8ECEEF2"), light["Surface.ChromeTranslucent"]);
        Assert.Equal(C("#1F6FEB"), light["Accent.Base"]);
        Assert.Equal(C("#1F6FEB"), light["State.Working"]);
        Assert.Equal(C("#40000000"), light["Scroll.Thumb"]);
    }

    private static readonly string[] PaletteResolver_DefaultTabAccents = ["#4C8DFF", "#3FB950", "#D29922", "#DB6D28", "#A371F7", "#39C5CF", "#F778BA", "#7EE787"];

    /// <summary>
    /// A readability gate for every palette the shell ships. The classic pair is exempt from the
    /// stricter lines on purpose: it reproduces the earlier colours exactly, contrast and all.
    /// </summary>
    [Fact]
    public void Every_built_in_palette_keeps_text_and_states_readable()
    {
        foreach (var p in PaletteCatalog.LoadDefaults().All)
        {
            var chrome = p["Surface.Chrome"];
            void AtLeast(double minimum, PaletteColor front, PaletteColor back, string what)
            {
                var ratio = PaletteColor.Contrast(front.Over(back), back);
                Assert.True(ratio >= minimum, $"{p.Id}: {what} contrast {ratio:F2} < {minimum}");
            }

            AtLeast(7, p["Text.Primary"], p["Surface.Base"], "text on base");
            AtLeast(7, p["Text.Primary"], chrome, "text on chrome");
            AtLeast(4.5, p["Text.Primary"], p["Surface.Raised"], "text on raised");
            AtLeast(4.5, p["Text.Secondary"], chrome, "secondary text on chrome");
            AtLeast(2.5, p["Text.Disabled"], chrome, "quiet text on chrome");
            AtLeast(4.5, p["Accent.OnAccent"], p["Accent.Base"], "text on the accent");
            AtLeast(7, p.Terminal.Foreground, p.Terminal.Background, "terminal text");
            AtLeast(4.5, p["Segment.SelectedText"], p["Segment.Selected"].Over(chrome), "the current view's icon");

            if (p.Id.StartsWith("classic", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var state in new[] { "State.Working", "State.Blocked", "State.Done", "State.Error" })
            {
                AtLeast(3, p[state], chrome, $"{state} on chrome");
            }

            AtLeast(4.5, p["Attention.Text"], p["State.Blocked"], "the attention count");
            AtLeast(3, p["Keycap.Text"].Over(p["Keycap.Background"].Over(chrome)), p["Keycap.Background"].Over(chrome), "a tab hint");
        }
    }

    [Fact]
    public void New_chrome_roles_follow_the_accent_and_retain_legibility_across_all_palettes()
    {
        var catalog = PaletteCatalog.LoadDefaults();
        foreach (var original in catalog.All)
        {
            foreach (var p in new[] { original, catalog.WithAccent(original, original["Surface.Raised"]), catalog.WithAccent(original, C("#777777")) })
            {
                void Check(string foreground, string surface, double minimum)
                {
                    var ratio = PaletteColor.Contrast(p[foreground].Over(p[surface]), p[surface]);
                    Assert.True(ratio >= minimum, $"{p.Id}: {foreground} on {surface} is {ratio:F2}");
                }
                Check("Border.Focus", "Surface.Raised", 3);
                Check("Border.Selected", "Surface.Selected", 3);
                Check("Text.Support", "Surface.Selected", 4.5);
                Check("Text.Danger", "Surface.Danger", 4.5);
                Check("Accent.OnAccent", "Accent.Base", 4.5);
                foreach (var role in new[] { "Disconnected", "Reconnecting", "Transferring", "Success", "Warning" })
                    Check("State." + role, "Surface.Chrome", 4.5);
            }
        }
        var custom = With(("custom", """{"extends":"rose","colors":{"surface.selected":"#334455","border.focus":"#FFFFFF"}}"""));
        Assert.Empty(custom.Problems);
        Assert.Equal(C("#334455"), custom.Find("custom")!["Surface.Selected"]);
        Assert.Equal(PaletteColor.White, custom.Find("custom")!["Border.Focus"]);
    }

    [Fact]
    public void Three_colours_make_a_whole_palette()
    {
        var catalog = With(("mini", """{ "colors": { "background": "#202020", "foreground": "#F0F0F0", "accent": "#FF8800" } }"""));
        Assert.Empty(catalog.Problems);
        var mini = catalog.Find("mini")!;

        Assert.False(mini.IsLight);
        Assert.Equal("Mini", mini.Name);
        Assert.False(mini.IsBuiltIn);
        Assert.Equal(C("#FF8800"), mini["State.Working"]);
        Assert.Equal(C("#0B1020"), mini["Accent.OnAccent"]);
        Assert.Equal(C("#202020"), mini.Terminal.Background);
        Assert.Equal(C("#F0F0F0"), mini.Terminal.Foreground);
        Assert.Equal(PaletteResolver_DefaultTabAccents, mini.TabAccents.Select(c => c.ToHex()));

        // The chrome sits between the background and the text, a step lighter than the base.
        var chrome = mini["Surface.Chrome"];
        Assert.True(chrome.R > 0x20 && chrome.R < 0x30, chrome.ToHex());
        Assert.True(mini["Surface.Raised"].R > chrome.R);
    }

    [Fact]
    public void A_light_background_makes_a_light_palette_unless_the_file_says_otherwise()
    {
        var catalog = With(("paper", """{ "colors": { "background": "#FAFAF7", "text": "#222222" } }"""), ("forced", """{ "kind": "dark", "colors": { "background": "#FAFAF7" } }"""));
        Assert.True(catalog.Find("paper")!.IsLight);
        Assert.False(catalog.Find("forced")!.IsLight);
    }

    [Fact]
    public void Extends_starts_from_another_and_null_asks_for_the_derived_colour()
    {
        var rose = PaletteCatalog.LoadDefaults().Find("rose")!;
        var catalog = With(("my rose", """{ "extends": "rose", "colors": { "accent": "#00AAFF", "surface": { "chrome": null } } }"""));
        Assert.Empty(catalog.Problems);
        var mine = catalog.Find("my-rose")!;

        Assert.Equal("My Rose", mine.Name);
        Assert.Null(mine.Description);
        Assert.Equal(C("#00AAFF"), mine["Accent.Base"]);
        Assert.Equal(rose["Surface.Base"], mine["Surface.Base"]);
        Assert.Equal(rose["State.Working"], mine["State.Working"]);
        Assert.NotEqual(rose["Surface.Chrome"], mine["Surface.Chrome"]);
        Assert.Equal(rose.Terminal.Background, mine.Terminal.Background);
        Assert.Equal(rose.Terminal.Ansi, mine.Terminal.Ansi);
        Assert.Equal(rose.TabAccents, mine.TabAccents);
        Assert.Equal(C("#00AAFF").WithAlpha(51), mine["Segment.Selected"]);
    }

    [Fact]
    public void A_file_named_like_a_built_in_replaces_it_and_can_extend_the_original()
    {
        var builtIns = PaletteCatalog.LoadDefaults();
        var catalog = With(("rose", """{ "extends": "rose", "colors": { "accent": "#FF0000" } }"""));
        Assert.Empty(catalog.Problems);
        Assert.Equal(builtIns.All.Count, catalog.All.Count);

        var rose = catalog.Find("rose")!;
        Assert.True(rose.ReplacesBuiltIn);
        Assert.False(rose.IsBuiltIn);
        Assert.Equal("Rosé", rose.Name);
        Assert.Equal(C("#FF0000"), rose["Accent.Base"]);
        Assert.Equal(builtIns.Find("rose")!["Surface.Base"], rose["Surface.Base"]);
    }

    [Fact]
    public void Colours_can_name_other_colours_at_an_opacity()
    {
        var catalog = With(("refs", """{ "colors": { "accent": "#3366FF", "keycap.text": "accent.base", "segment": { "selected": "accent@50%" }, "surface.border": "Text.Secondary" } }"""));
        Assert.Empty(catalog.Problems);
        var refs = catalog.Find("refs")!;
        Assert.Equal(C("#3366FF"), refs["Keycap.Text"]);
        Assert.Equal(C("#803366FF"), refs["Segment.Selected"]);
        Assert.Equal(refs["Text.Secondary"], refs["Surface.Border"]);
    }

    [Fact]
    public void Mistakes_are_reported_and_the_palette_still_resolves()
    {
        var catalog = With(
            ("bad", """{ "colors": { "surface": { "bse": "#101010", "chrome": "#12345" }, "accent": "#FF8800", "text.secondary": "nothing" }, "flavour": 1, "kind": "dusk" }"""),
            ("loop", """{ "colors": { "surface.base": "surface.chrome", "surface.chrome": "surface.base" } }"""),
            ("a", """{ "extends": "b" }"""),
            ("b", """{ "extends": "a" }"""),
            ("orphan", """{ "extends": "nowhere" }"""),
            ("broken", """{ "colors": """));

        string Problem(string fragment) => Assert.Single(catalog.Problems, p => p.Contains(fragment, StringComparison.Ordinal));
        Assert.Contains("did you mean surface.base", Problem("unknown colour 'surface.bse'"));
        Problem("surface.chrome = '#12345' is not a colour");
        Problem("text.secondary = 'nothing' is neither a colour nor the name of one");
        Problem("unknown key 'flavour'");
        Problem("kind 'dusk'");
        Assert.Contains(catalog.Problems, p => p.Contains("refers back to itself", StringComparison.Ordinal));
        Assert.Contains(catalog.Problems, p => p.Contains("which extends it back", StringComparison.Ordinal));
        Problem("extends 'nowhere', which is not a palette");
        Problem("broken.jsonc");

        Assert.Equal(C("#FF8800"), catalog.Find("bad")!["Accent.Base"]);
        Assert.NotNull(catalog.Find("loop"));
        Assert.NotNull(catalog.Find("a"));
        Assert.Null(catalog.Find("broken"));
    }

    [Fact]
    public void An_accent_from_settings_replaces_the_accent_family_and_nothing_else()
    {
        var catalog = PaletteCatalog.LoadDefaults();
        var rose = catalog.Find("rose")!;
        var windows = catalog.WithAccent(rose, C("#0078D4"));

        Assert.Equal(C("#0078D4"), windows["Accent.Base"]);
        Assert.Equal(C("#0078D4"), windows["State.Working"]);
        Assert.Equal(PaletteColor.White, windows["Accent.OnAccent"]);
        Assert.Equal(rose["Surface.Chrome"], windows["Surface.Chrome"]);
        Assert.Equal(rose["State.Blocked"], windows["State.Blocked"]);

        // Classic's working colour is the accent itself, as the earlier theme recomputed it.
        var classic = catalog.WithAccent(catalog.Find("classic")!, C("#C0392B"));
        Assert.Equal(C("#C0392B"), classic["State.Working"]);
        Assert.Equal(PaletteColor.White, classic["Accent.OnAccent"]);
    }

    [Fact]
    public void A_terminal_can_be_a_scheme_object_or_an_installed_scheme_name()
    {
        var catalog = With(
            ("named", """{ "terminal": "One Half Dark" }"""),
            ("magenta", """{ "terminal": { "magenta": "#FF00FF", "brightMagenta": "#FF77FF", "background": "#000000", "selectionBackground": "#80FFFFFF" } }"""));
        Assert.Empty(catalog.Problems);

        Assert.Equal("One Half Dark", catalog.Find("named")!.Terminal.SchemeName);
        var magenta = catalog.Find("magenta")!.Terminal;
        Assert.Equal(C("#FF00FF"), magenta.Ansi[5]);
        Assert.Equal(C("#FF77FF"), magenta.Ansi[13]);
        Assert.Equal(PaletteColor.Rgb(128, 128, 128), magenta.Selection);

        var scheme = magenta.ToColorScheme("magenta");
        Assert.Equal("#000000", scheme.Background);
        Assert.Equal(16, scheme.Palette.Count);
        Assert.All(scheme.Palette, hex => Assert.Equal(7, hex.Length));
    }

    [Fact]
    public void An_unknown_name_falls_back_to_the_default_for_the_mode_with_the_reason()
    {
        var catalog = PaletteCatalog.LoadDefaults();
        Assert.Equal("rose", catalog.Resolve("nope", light: false, out var problem).Id);
        Assert.Contains("palette 'nope' not found", problem);
        Assert.Equal("porcelain", catalog.Resolve(null, light: true, out problem).Id);
        Assert.Null(problem);
        Assert.Equal("frost", catalog.Resolve("Frost", light: true, out _).Id);
    }

    /// <summary>
    /// The file Palette: Customize current... and <c>OverShell palettes new</c> write: valid as written
    /// (it only extends), and with every line uncommented the very same palette - so each listed value
    /// is the colour in force, and uncommenting one line changes nothing until it is edited.
    /// </summary>
    [Fact]
    public void A_template_is_valid_as_written_and_uncommented_reproduces_its_palette()
    {
        static void Same(PaletteDefinition expected, PaletteDefinition actual)
        {
            Assert.Equal(expected.IsLight, actual.IsLight);
            Assert.Equal(expected.ThemeColors().OrderBy(c => c.Key, StringComparer.Ordinal), actual.ThemeColors().OrderBy(c => c.Key, StringComparer.Ordinal));
            Assert.Equal(expected.Terminal.Ansi, actual.Terminal.Ansi);
            Assert.Equal(
                (expected.Terminal.Background, expected.Terminal.Foreground, expected.Terminal.Cursor, expected.Terminal.Selection),
                (actual.Terminal.Background, actual.Terminal.Foreground, actual.Terminal.Cursor, actual.Terminal.Selection));
        }

        static string Uncomment(string template) =>
            System.Text.RegularExpressions.Regex.Replace(template, @"^(\s*)// ("".*)$", "$1$2", System.Text.RegularExpressions.RegexOptions.Multiline);

        static void NoProblems(PaletteCatalog catalog, string what) =>
            Assert.True(catalog.Problems.Count == 0, $"{what}: {string.Join(" | ", catalog.Problems)}");

        foreach (var palette in PaletteCatalog.LoadDefaults().All)
        {
            // A palette of the user's own, starting from this one.
            var template = PaletteFiles.Template(palette, palette.Id, name: "Mine");
            var catalog = With(("mine", template));
            NoProblems(catalog, $"{palette.Id} as written");
            Assert.Equal("Mine", catalog.Find("mine")!.Name);
            Same(palette, catalog.Find("mine")!);

            catalog = With(("mine", Uncomment(template)));
            NoProblems(catalog, $"{palette.Id} uncommented");
            Same(palette, catalog.Find("mine")!);

            // The built-in's replacement (Customize current...), keeping its name.
            File.Delete(Path.Combine(_dir, "mine.jsonc"));
            template = PaletteFiles.Template(palette, palette.Id, name: null);
            catalog = With((palette.Id, Uncomment(template)));
            NoProblems(catalog, $"{palette.Id} replacement uncommented");
            Assert.True(catalog.Find(palette.Id)!.ReplacesBuiltIn);
            Assert.Equal(palette.Name, catalog.Find(palette.Id)!.Name);
            Same(palette, catalog.Find(palette.Id)!);
            File.Delete(Path.Combine(_dir, palette.Id + ".jsonc"));
        }
    }

    [Fact]
    public void Write_never_replaces_an_existing_file()
    {
        var rose = PaletteCatalog.LoadDefaults().Find("rose")!;
        var (path, written) = PaletteFiles.Write(_dir, "My Rose", rose, "rose", "My Rose");
        Assert.True(written);
        Assert.Equal(Path.Combine(_dir, "my-rose.jsonc"), path);
        Assert.DoesNotContain("\r", File.ReadAllText(path), StringComparison.Ordinal);

        File.WriteAllText(path, "{ }");
        Assert.False(PaletteFiles.Write(_dir, "my-rose", rose, "rose", null).Written);
        Assert.Equal("{ }", File.ReadAllText(path));
    }
}

public class AppearanceSettingsTests
{
    [Fact]
    public void Defaults_are_modern_rose_and_porcelain_with_the_palette_accent()
    {
        var settings = AppSettings.LoadDefaults();
        Assert.Empty(settings.Problems);
        Assert.Equal("modern", settings.Style);
        Assert.Equal("palette", settings.Accent);
        Assert.Equal("system", settings.Theme);
        Assert.False(settings.PaletteTerminalColors);
        Assert.False(settings.CompactDensity);
        Assert.True(settings.ContextBar.InStatusBar);
        Assert.False(settings.ContextBar.OnTop);
        Assert.Equal(new PaletteSelection("rose", "porcelain", Single: false), settings.PaletteChoice);
    }

    [Fact]
    public void A_palette_is_a_name_for_both_modes_or_a_pair()
    {
        Assert.Equal(PaletteSelection.Default, PaletteSelection.From(null, out _));
        Assert.Equal(new PaletteSelection("graphite", "graphite", Single: true), PaletteSelection.From(JsonValue.Create("graphite"), out _));
        Assert.Equal(new PaletteSelection("frost", "porcelain", Single: false), PaletteSelection.From(JsonNode.Parse("""{ "Dark": "frost" }"""), out _));
        Assert.Equal(PaletteSelection.Default, PaletteSelection.From(JsonValue.Create(3), out var problem));
        Assert.NotNull(problem);
    }

    [Fact]
    public void A_user_file_layers_onto_the_defaults_and_mistakes_are_named()
    {
        var file = Path.Combine(Path.GetTempPath(), "overshell-appearance-" + Guid.NewGuid().ToString("N") + ".jsonc");
        try
        {
            File.WriteAllText(file, """{ "palette": { "dark": "frost" }, "style": "retro", "density": "tiny", "terminalColors": "palette", "contextBar": { "placement": "top" } }""");
            var settings = AppSettings.Load(file);
            Assert.Equal(new PaletteSelection("frost", "porcelain", Single: false), settings.PaletteChoice);
            Assert.True(settings.PaletteTerminalColors);
            Assert.True(settings.ContextBar.OnTop);
            Assert.Contains(settings.Problems, p => p.StartsWith("style: unknown value 'retro'", StringComparison.Ordinal));
            Assert.Contains(settings.Problems, p => p.StartsWith("density: unknown value 'tiny'", StringComparison.Ordinal));

            File.WriteAllText(file, """{ "palette": "graphite", "contextBar": { "visible": false } }""");
            settings = AppSettings.Load(file);
            Assert.Equal(new PaletteSelection("graphite", "graphite", Single: true), settings.PaletteChoice);
            Assert.False(settings.ContextBar.InStatusBar);
            Assert.False(settings.ContextBar.OnTop);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void The_palette_knobs_offer_every_palette()
    {
        var dark = SettingsCatalog.Find("palette.dark")!;
        var offered = dark.Choices.Concat(dark.MoreChoices!.Invoke()).Select(c => SettingKnob.Display(c.Json)).ToList();
        foreach (var id in PaletteCatalog.BuiltInOrder)
        {
            Assert.Contains(id, offered);
        }

        Assert.Equal(offered.Count, offered.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.NotNull(SettingsCatalog.Find("style"));
        Assert.NotNull(SettingsCatalog.Find("terminalColors"));
        Assert.NotNull(SettingsCatalog.Find("contextBar.placement"));
    }
}
