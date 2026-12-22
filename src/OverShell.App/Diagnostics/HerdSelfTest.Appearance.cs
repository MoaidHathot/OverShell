using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Appearance;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    /// <summary>
    /// The appearance system end to end (DESIGN.md §12.32), in the running window: the default
    /// palette pair and the modern style's geometry; classic, compact and the context bar's places,
    /// each live and back; every built-in palette applied from settings.jsonc and rendered; terminal
    /// colours read back from the native terminal's own snapshot; a palette file of the user's picked
    /// up, applied and edited while running; mistakes reported; the picker's preview, revert and
    /// choice; and every command through settings.jsonc and the file watcher. Renders (the chrome over
    /// the palette's base colour, standing in for the backdrop) land in %TEMP% as overshell-appearance-*.png.
    /// </summary>
    private static async Task RunAppearanceAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (appearance) start ===");
        var pass = true;
        void Check(bool ok, string what) { pass &= ok; Log($"  {(ok ? "PASS" : "FAIL")}  {what}"); }

        var settingsFile = AppPaths.SettingsFile;
        var original = File.Exists(settingsFile) ? File.ReadAllText(settingsFile) : null;
        Log($"  settings.jsonc at start: {(original is null ? "(none)" : Escape(original.Trim()))}");
        var mineFile = Path.Combine(AppPaths.PalettesDir, "selftest-mine.jsonc");
        var fixtures = new[] { mineFile }
            .Concat(new[] { "selftest-broken", "selftest-syntax", "frost" }.Select(id => Path.Combine(AppPaths.PalettesDir, id + ".jsonc")))
            .ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllText(path) : null);

        var root = (FrameworkElement)window.FindName("WindowRoot");
        var caption = (FrameworkElement)window.FindName("TitleBarSurface");
        var statusBar = (FrameworkElement)window.FindName("StatusBarSurface");
        var terminalHost = (FrameworkElement)window.FindName("TerminalHost");
        var terminalColumn = (FrameworkElement)window.FindName("TerminalColumn");
        var contextTop = (FrameworkElement)window.FindName("ContextTop");
        var statusContext = (FrameworkElement)window.FindName("StatusContext");
        var statusProfile = (FrameworkElement)window.FindName("StatusProfile");
        var statusProfileRight = (FrameworkElement)window.FindName("StatusProfileRight");
        var contextLabel = (TextBlock)window.FindName("TxtContextLabel");
        var viewSwitch = (FrameworkElement)window.FindName("ViewSwitch");
        var windowsLight = SystemTheme.AppsUseLightTheme();
        var side = windowsLight ? "light" : "dark";
        var builtIns = PaletteCatalog.LoadDefaults();

        static Color BrushColor(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;
        static Color Media(PaletteColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);
        static uint ColorRef(PaletteColor c) => (uint)(c.R | (c.G << 8) | (c.B << 16));
        Brush Base() => (Brush)Application.Current.FindResource("Surface.Base");
        Border TabRoot(TerminalTab tab) => FindAll<Border>(window.Strip).Single(b => b.Name == "TabRoot" && ReferenceEquals(b.DataContext, tab));
        int Named<T>(DependencyObject scope, string name) where T : FrameworkElement => FindAll<T>(scope).Count(e => e.Name == name);
        double BottomIn(FrameworkElement element, Visual ancestor) => element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize)).Bottom;
        double ViewButtonWidth() => ((FrameworkElement)viewSwitch.FindName("BtnHerd")).ActualWidth;

        async Task Settle(int ms = 150)
        {
            window.UpdateLayout();
            await Task.Delay(ms);
            window.UpdateLayout();
        }

        // Written and reloaded at once, as a save would be; the watcher's own reload follows and
        // reads the same file, so the two never disagree.
        async Task Write(string json)
        {
            File.WriteAllText(settingsFile, json);
            window.ReloadConfiguration(all: false, settings: true);
            await Settle();
        }

        string? Configured(params string[] path)
        {
            var node = Jsonc.Parse(File.ReadAllText(settingsFile), out _);
            foreach (var segment in path)
            {
                node = node is JsonObject o ? o[segment] : null;
            }

            return node is JsonValue v && v.TryGetValue<string>(out var text) ? text : node?.ToJsonString();
        }

        // What the native terminal paints most of its viewport with: its default background.
        uint? TerminalBackground(TerminalTab tab) =>
            tab.Surface.CapturePreview() is { Runs.Count: > 0 } frame
                ? frame.Runs.GroupBy(r => r.Background & 0xFFFFFF).OrderByDescending(g => g.Sum(r => r.Cells)).First().Key
                : null;

        // On the desktop the user sees (Invoke-SelfTest.ps1 -Visible): the screen itself, with the
        // acrylic and the native terminal that no WPF render contains. A private desktop shows the
        // user's desktop instead, so these captures and reads only run here.
        var onScreen = OnInputDesktop;
        async Task<bool> Front() => onScreen && (ShortcutRouter.ForegroundIsOurs() || await BringToFrontAsync(window));
        void CheckOnScreen(bool inFront, bool ok, string what)
        {
            if (inFront)
            {
                Check(ok, what);
            }
            else
            {
                Log($"  SKIP  {what} (another window holds the foreground; acrylic is painted for the active window)");
            }
        }

        // A capture once the window is in front and DWM has composed the change; whether it was in front.
        async Task<bool> Capture(string name, bool activate = true)
        {
            var inFront = !activate || await Front();
            await Task.Delay(350);
            SaveScreen(window, $"overshell-appearance-screen-{name}.png");
            return inFront;
        }

        // Two places one colour when the active tab joins its terminal: the tab's fill below its
        // text, and straight below it the terminal's first row, which the shell leaves empty (its
        // native window's own background). Close together, so the backdrop behind both is the same.
        Point TabSample()
        {
            var tab = TabRoot(first);
            return tab.PointToScreen(new Point(tab.ActualWidth / 2, tab.ActualHeight - 3));
        }

        Color TabPixel()
        {
            var at = TabSample();
            return ScreenPixel((int)at.X, (int)at.Y);
        }

        Color BodyPixel()
        {
            var below = first.View.PointFromScreen(TabSample());
            var at = first.View.PointToScreen(new Point(Math.Clamp(below.X, 2, Math.Max(2, first.View.ActualWidth - 2)), 6));
            return ScreenPixel((int)at.X, (int)at.Y);
        }

        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        var created = new List<TerminalTab>();
        try
        {
            window.ActiveTab = first;
            var second = window.AddTab(first.Profile with { CommandLine = "cmd.exe /d /q", Name = "Appearance fixture" }, activate: false, userLabel: "second");
            created.Add(second);
            Check(await TransferUntilAsync(() => second.IsRunning && first.IsRunning), "two tabs running (the active one and a fixture)");
            if (onScreen)
            {
                // Something for each palette's terminal colours to show in the captures: the sixteen
                // console colours and a listing, written by the shell like any program's output -
                // through the console API, so a shell without VT output shows them too. The first
                // two rows stay empty: the terminal's own background is read there, below the tab.
                window.Topmost = true;
                first.SendText("""Clear-Host; ''; ''; 'OverShell appearance: the console colours'; [Enum]::GetValues([ConsoleColor]) | % { Write-Host -NoNewline -BackgroundColor $_ '    ' }; ''; [Enum]::GetValues([ConsoleColor]) | % { Write-Host -NoNewline -ForegroundColor $_ "$_ " }; ''; Get-ChildItem $env:windir | Select-Object -First 5""" + "\r");
            }
            else
            {
                Log("  SKIP  the on-screen captures and pixel reads (private desktop: nothing is on screen; run with -Visible)");
            }

            await Task.Delay(2000);
            await Settle();

            // ---------------------------------------------------------------- defaults
            var start = ThemeManager.Palette;
            Log($"  start: palette={start.Id} style={StyleManager.Current}{(StyleManager.Compact ? " compact" : string.Empty)} theme={ThemeManager.Current.Theme} accent={ThemeManager.Current.Accent} from {ThemeManager.Current.AccentSource}; Windows apps {side}; caption={window.CaptionHeight} status={statusBar.ActualHeight}");
            Check(start.Id == (windowsLight ? PaletteCatalog.DefaultLight : PaletteCatalog.DefaultDark) && StyleManager.Current == "modern" && !StyleManager.Compact,
                $"defaults: the modern style with the {side} side of the pair ({start.Name})");
            var wrong = start.ThemeColors().Where(c => BrushColor(c.Key) != Media(c.Value)).Select(c => c.Key).ToList();
            Check(wrong.Count == 0, $"every one of the palette's {start.ThemeColors().Count()} colours is on its theme key{(wrong.Count > 0 ? " - not: " + string.Join(", ", wrong) : string.Empty)}");
            Check(SkinLoader.CurrentTheme == (start.IsLight ? "light" : "dark") && TerminalTab.PaletteScheme is null && window.Tabs.All(t => ReferenceEquals(t.EffectiveScheme, t.Scheme)),
                "the frame follows the palette's kind; terminals keep their profiles' schemes (terminalColors=profile)");

            var expectedCommands = new[]
            {
                "palette.pick", "palette.next", "palette.previous", "palette.customize", "palette.openFolder", "style.modern", "style.classic", "style.toggle",
                "density.toggle", "terminalColors.toggle", "contextBar.toggle", "contextBar.move",
            }.Concat(builtIns.All.Select(p => "palette.use." + p.Id)).ToList();
            var missing = expectedCommands.Where(id => window.Commands.All.All(c => c.Id != id)).ToList();
            Check(missing.Count == 0, $"the {expectedCommands.Count} appearance commands are registered, one per palette among them{(missing.Count > 0 ? " - missing: " + string.Join(", ", missing) : string.Empty)}");

            var active = TabRoot(first);
            var inactive = TabRoot(second);
            Log($"  modern geometry: caption={caption.ActualHeight} active={active.ActualHeight} bottom={BottomIn(active, caption):F1} inactive={inactive.ActualHeight} bottom={BottomIn(inactive, caption):F1} viewButton={ViewButtonWidth()}");
            Check(window.CaptionHeight == 48 && statusBar.ActualHeight == 28 && inactive.ActualHeight == 40 && active.ActualHeight == 44,
                "modern sizes: caption 48, status bar 28, tabs 40 and the active one 44");
            Check(Math.Abs(BottomIn(active, caption) - caption.ActualHeight) < 1 && Math.Abs(BottomIn(inactive, caption) - (caption.ActualHeight - 4)) < 1,
                "the active tab reaches the caption's bottom edge, joining the terminal; the others stop 4 px above it");
            Check(Named<Border>(window.Strip, "Fill") == window.Tabs.Count && Named<Border>(window.Strip, "ActiveBar") == 0 && Named<TextBlock>(window.Strip, "TabHint") == window.Tabs.Count
                && FindAll<System.Windows.Shapes.Path>(window.Strip).Count(p => p.IsVisible) == 2,
                "modern templates: a fill layer and a keycap hint per tab, concave corners on the active tab only");
            var activeFill = FindAll<Border>(active).Single(b => b.Name == "Fill");
            Check(ReferenceEquals(activeFill.Background, first.Background) && Math.Abs(activeFill.Opacity - window.BodyOpacity) < 0.001,
                $"the active tab is filled with its terminal's background at the body's opacity ({window.BodyOpacity:F2})");
            var captionChrome = (System.Windows.Shapes.Path)window.FindName("CaptionChrome");
            Point InCaption(FrameworkElement element, double x, double y) => element.TransformToVisual(caption).Transform(new Point(x, y));
            Check(window.BodyOpacity >= 0.999
                    ? !captionChrome.IsVisible
                    : captionChrome.IsVisible && captionChrome.Data is { } cut
                        && !cut.FillContains(InCaption(active, active.ActualWidth / 2, active.ActualHeight - 3))
                        && cut.FillContains(InCaption(inactive, inactive.ActualWidth / 2, inactive.ActualHeight - 3))
                        && cut.FillContains(new Point(4, 4)),
                "while the body is translucent the caption's chrome is cut around the active tab, which has the backdrop behind it as the terminal has");
            Check(ReferenceEquals(((Control)viewSwitch.FindName("BtnTerminal")).Background, Application.Current.FindResource("Segment.Selected")) && ViewButtonWidth() == 30,
                "the view switch: modern-sized buttons, the current view on the palette's selection");
            Check(statusContext.IsVisible && contextLabel.Text == first.DisplayLabel && statusProfileRight.IsVisible && !statusProfile.IsVisible && !contextTop.IsVisible,
                "the context bar's default place: leading the status bar, the profile moved to the right");
            Log($"  context line: '{Escape(contextLabel.Text)}' · '{Escape(first.ContextDetail)}'");
            SaveVisual(root, "overshell-appearance-style-modern.png", Base());
            if (onScreen)
            {
                var inFront = await Capture("modern");
                var (tabPixel, bodyPixel) = (TabPixel(), BodyPixel());
                Log($"  on screen: the active tab {Hex(tabPixel)}, its terminal {Hex(bodyPixel)}");
                CheckOnScreen(inFront, Distance(tabPixel, bodyPixel) <= 6, "on screen the active tab and its terminal are one surface: the same colour over the same backdrop");
            }

            var captionBefore = RenderVisual(caption, Base());

            // ------------------------------------------------------ classic, live and back
            await Write("""{ "style": "classic" }""");
            active = TabRoot(first);
            Log($"  classic geometry: caption={caption.ActualHeight} active={active.ActualHeight} status={statusBar.ActualHeight} viewButton={ViewButtonWidth()}");
            Check(StyleManager.Current == "classic" && window.CaptionHeight == 44 && statusBar.ActualHeight == 26 && active.ActualHeight == 40 && ViewButtonWidth() == 28,
                "style=classic applies live: caption 44, status bar 26, tabs 40, the narrower view switch");
            Check(Named<Border>(window.Strip, "ActiveBar") == window.Tabs.Count && Named<Border>(window.Strip, "Fill") == 0 && Named<TextBlock>(window.Strip, "TabHint") == window.Tabs.Count,
                "…with the classic templates (an accent bar, the hint under the dot) in place of the modern ones");
            Check(Application.Current.FindResource("Herd.SendBoxVisibility") is Visibility.Collapsed && Application.Current.FindResource("Chrome.GlassSidePanels") is false,
                "…and the classic sidebar: no send box, opaque side panels");
            Check(!((FrameworkElement)window.FindName("CaptionChrome")).IsVisible, "…and the caption whole: no cut around classic's tab");
            SaveVisual(root, "overshell-appearance-style-classic.png", Base());
            if (onScreen)
            {
                await Capture("classic");
            }

            await Write("{}");
            Check(StyleManager.Current == "modern" && window.CaptionHeight == 48 && Named<Border>(window.Strip, "Fill") == window.Tabs.Count, "back to modern live");
            if (captionBefore is not null && RenderVisual(caption, Base()) is { } captionAfter)
            {
                var (differing, total, box) = CompareBitmaps(captionBefore, captionAfter);
                Log($"  caption before/after the round trip: {differing} of {total} pixels differ{(differing > 0 ? $" in {box}" : string.Empty)}");
                Check(differing >= 0 && differing <= total / 500, "the caption after modern → classic → modern renders as it did before");
                if (differing > 0)
                {
                    SaveBitmap(captionBefore, "overshell-appearance-caption-before.png");
                    SaveBitmap(captionAfter, "overshell-appearance-caption-after.png");
                }
            }

            // ---------------------------------------------------------------- density
            await Write("""{ "density": "compact" }""");
            active = TabRoot(first);
            inactive = TabRoot(second);
            Check(StyleManager.Compact && window.CaptionHeight == 42 && statusBar.ActualHeight == 24 && inactive.ActualHeight == 34 && active.ActualHeight == 38
                && Math.Abs(BottomIn(active, caption) - caption.ActualHeight) < 1,
                "density=compact applies live: caption 42, status bar 24, tabs 34 (active 38, still joining the terminal)");
            SaveVisual(root, "overshell-appearance-style-compact.png", Base());
            if (onScreen)
            {
                await Capture("compact");
            }
            await Write("""{ "style": "classic", "density": "compact" }""");
            Check(window.CaptionHeight == 42 && TabRoot(first).ActualHeight == 34, "compact applies over classic too (caption 42, tabs 34)");
            await Write("{}");
            Check(!StyleManager.Compact && window.CaptionHeight == 48 && TabRoot(second).ActualHeight == 40, "comfortable again: the modern sizes are back");

            // -------------------------------------------------------------- context bar
            await Write("""{ "contextBar": { "placement": "top" } }""");
            var hostTop = terminalHost.TranslatePoint(new Point(0, 0), terminalColumn).Y;
            Check(contextTop.IsVisible && contextTop.ActualHeight == 36 && Math.Abs(hostTop - 36) < 0.5 && !statusContext.IsVisible && statusProfile.IsVisible && !statusProfileRight.IsVisible,
                "contextBar.placement=top: a 36 px bar above the terminal, which moves down by as much; the status bar shows the profile again");
            Check(FindAll<TextBlock>(contextTop).Any(t => t.Text == first.DisplayLabel) && FindAll<TextBlock>(contextTop).Any(t => t.Text == first.ContextDetail),
                "…naming the active tab and its context");
            SaveVisual(root, "overshell-appearance-context-top.png", Base());
            if (onScreen)
            {
                await Capture("context-top");
            }
            window.Commands.TryExecute("view.dashboard");
            await Settle();
            Check(!contextTop.IsVisible, "…not over the dashboard, which has no single terminal to describe");
            window.Commands.TryExecute("view.terminal");
            await Settle();
            Check(contextTop.IsVisible, "…and back with the terminal view");
            await Write("""{ "contextBar": { "visible": false } }""");
            Check(!contextTop.IsVisible && !statusContext.IsVisible && statusProfile.IsVisible && !statusProfileRight.IsVisible && terminalHost.TranslatePoint(new Point(0, 0), terminalColumn).Y == 0,
                "contextBar.visible=false: no context anywhere, the status bar as it was before context bars");

            // ------------------------------------------------------------------ accent
            await Write("""{ "palette": "rose", "accent": "#3366FF" }""");
            var rose = builtIns.Find("rose")!;
            Check(BrushColor("Accent.Base") == Color.FromRgb(0x33, 0x66, 0xFF) && BrushColor("State.Working") == Color.FromRgb(0x33, 0x66, 0xFF)
                && BrushColor("Accent.OnAccent") == Colors.White && BrushColor("Surface.Chrome") == Media(rose["Surface.Chrome"]) && BrushColor("State.Blocked") == Media(rose["State.Blocked"]),
                "accent=#3366FF replaces the accent family (working, text on the accent) and leaves the rest of Rosé alone");

            // -------------------------------------------------------- every built-in
            foreach (var palette in builtIns.All)
            {
                await Write($$"""{ "palette": "{{palette.Id}}" }""");
                var mismatched = palette.ThemeColors().Where(c => BrushColor(c.Key) != Media(c.Value)).Select(c => c.Key).ToList();
                var slot = Enumerable.Range(0, PaletteRoles.TabAccentCount).FirstOrDefault(i => ReferenceEquals(first.Accent, Application.Current.FindResource(PaletteRoles.TabAccentKey(i))), -1);
                Check(ThemeManager.Palette.Id == palette.Id && mismatched.Count == 0 && SkinLoader.CurrentTheme == (palette.IsLight ? "light" : "dark"),
                    $"palette={palette.Id}: all its colours applied live, {(palette.IsLight ? "a light" : "a dark")} frame{(mismatched.Count > 0 ? " - wrong: " + string.Join(", ", mismatched) : string.Empty)}");
                Check(slot >= 0 && ((SolidColorBrush)first.Accent).Color == Media(palette.TabAccents[slot]), $"…the profile's dot repainted in place with the palette's tab colour {slot}");
                SaveVisual(root, $"overshell-appearance-palette-{palette.Id}.png", Base());
            }

            // -------------------------------------------------------- terminal colours
            // Rosé's chrome for both reads: a light palette before would tint the acrylic differently.
            var frost = builtIns.Find("frost")!;
            await Write("""{ "palette": "rose" }""");
            var profileBackground = TerminalBackground(first);
            Log($"  native terminal background with the profile's scheme '{first.Scheme.Name}' ({first.Scheme.Background}): {(profileBackground is { } p0 ? $"0x{p0:X6}" : "no snapshot")}");
            var profileInFront = await Front();
            await Task.Delay(onScreen ? 350 : 0);
            var bodyWithProfile = onScreen ? BodyPixel() : default;
            await Write("""{ "palette": "rose", "terminalColors": "palette" }""");
            Check(TerminalTab.PaletteScheme is not null && window.Tabs.All(t => string.Equals(t.EffectiveScheme.Background, rose.Terminal.Background.ToHex(), StringComparison.OrdinalIgnoreCase)
                    && ((SolidColorBrush)t.Background).Color == Media(rose.Terminal.Background) && !ReferenceEquals(t.EffectiveScheme, t.Scheme)),
                "terminalColors=palette: every tab takes Rosé's terminal scheme, keeping its profile's to go back to");
            Check(await TransferUntilAsync(() => TerminalBackground(first) == ColorRef(rose.Terminal.Background)),
                $"…and the native terminal draws it: its own snapshot's background is {rose.Terminal.Background} (read 0x{TerminalBackground(first) ?? 0:X6})");
            if (onScreen)
            {
                // What the screen shows is the terminal's background at the body's opacity over the
                // backdrop; the backdrop is the same in both reads, so the change is exactly the
                // opacity times the change of background.
                var inFront = profileInFront && await Capture("terminal-rose");
                var (tabPixel, bodyWithPalette) = (TabPixel(), BodyPixel());
                var opacity = window.BodyOpacity;
                var before = PaletteColor.Parse(first.Scheme.Background);
                var after = rose.Terminal.Background;
                var expected = (R: opacity * (after.R - before.R), G: opacity * (after.G - before.G), B: opacity * (after.B - before.B));
                var actual = (R: bodyWithPalette.R - bodyWithProfile.R, G: bodyWithPalette.G - bodyWithProfile.G, B: bodyWithPalette.B - bodyWithProfile.B);
                Log($"  on screen, the terminal: {Hex(bodyWithProfile)} in the profile's scheme, {Hex(bodyWithPalette)} in Rosé's: a change of ({actual.R}, {actual.G}, {actual.B}) for ({expected.R:F1}, {expected.G:F1}, {expected.B:F1}) at opacity {opacity:F2}; the active tab {Hex(tabPixel)}");
                CheckOnScreen(inFront, Math.Abs(actual.R - expected.R) <= 6 && Math.Abs(actual.G - expected.G) <= 6 && Math.Abs(actual.B - expected.B) <= 6,
                    "on screen the native terminal changed by exactly Rosé's background at the body's opacity");
                CheckOnScreen(inFront, Distance(tabPixel, bodyWithPalette) <= 6, "…and the active tab changed with it: still one surface");
            }

            var born = window.AddTab(first.Profile with { CommandLine = "cmd.exe /d /q", Name = "Appearance fixture" }, activate: false, userLabel: "born in palette colours");
            created.Add(born);
            Check(string.Equals(born.EffectiveScheme.Background, rose.Terminal.Background.ToHex(), StringComparison.OrdinalIgnoreCase), "a tab opened now starts in the palette's scheme");
            await Write("""{ "palette": "frost", "terminalColors": "palette" }""");
            Check(window.Tabs.All(t => string.Equals(t.EffectiveScheme.Background, frost.Terminal.Background.ToHex(), StringComparison.OrdinalIgnoreCase))
                    && ReferenceEquals(FindAll<Border>(TabRoot(first)).Single(b => b.Name == "Fill").Background, first.Background)
                    && ((SolidColorBrush)first.Background).Color == Media(frost.Terminal.Background),
                "another palette re-themes every terminal, and the active tab's fill follows its terminal");
            Check(await TransferUntilAsync(() => TerminalBackground(first) == ColorRef(frost.Terminal.Background)), $"…the native terminal too ({frost.Terminal.Background})");
            SaveVisual(root, "overshell-appearance-terminal-palette.png", Base());
            await Write("""{ "palette": "frost" }""");
            Check(TerminalTab.PaletteScheme is null && window.Tabs.All(t => ReferenceEquals(t.EffectiveScheme, t.Scheme)), "terminalColors=profile: every tab back on its profile's scheme");
            Check(await TransferUntilAsync(() => TerminalBackground(first) == ColorRef(PaletteColor.Parse(first.Scheme.Background))),
                $"…the native terminal too ({first.Scheme.Background})");

            if (onScreen)
            {
                // Every palette as it is seen: its chrome over the acrylic, the terminal in its colours.
                foreach (var palette in builtIns.All)
                {
                    await Write($$"""{ "palette": "{{palette.Id}}", "terminalColors": "palette" }""");
                    await TransferUntilAsync(() => TerminalBackground(first) == ColorRef(palette.Terminal.Background));
                    var inFront = await Capture($"palette-{palette.Id}");
                    var (tabPixel, bodyPixel) = (TabPixel(), BodyPixel());
                    Log($"  on screen, {palette.Id}: the active tab {Hex(tabPixel)}, its terminal {Hex(bodyPixel)}");
                    CheckOnScreen(inFront, Distance(tabPixel, bodyPixel) <= 6, $"on screen, {palette.Id}: the active tab and its terminal are one surface");
                }
            }

            // ------------------------------------------------------------- your palettes
            Directory.CreateDirectory(AppPaths.PalettesDir);
            File.WriteAllText(mineFile, """
                // The self-test's own palette: three colours make a whole one.
                { "name": "Selftest Mine", "colors": { "background": "#202830", "foreground": "#F0F4F8", "accent": "#FF8800" } }
                """);
            Check(await TransferUntilAsync(() => ThemeManager.Catalog.Find("selftest-mine") is { IsBuiltIn: false }), "a new palettes\\selftest-mine.jsonc is picked up while running");
            Check(window.Commands.All.Any(c => c.Id == "palette.use.selftest-mine" && c.Title == "Palette: Selftest Mine"), "…and is a command straight away (Palette: Selftest Mine)");
            await Write("""{ "palette": "selftest-mine" }""");
            Check(BrushColor("Surface.Base") == Color.FromRgb(0x20, 0x28, 0x30) && BrushColor("Text.Primary") == Color.FromRgb(0xF0, 0xF4, 0xF8) && BrushColor("Accent.Base") == Color.FromRgb(0xFF, 0x88, 0x00)
                    && BrushColor("Surface.Chrome") != BrushColor("Surface.Base"),
                "settings naming it apply it: its three colours, every other one derived");
            SaveVisual(root, "overshell-appearance-palette-user.png", Base());
            if (onScreen)
            {
                await Capture("palette-user");
            }
            File.WriteAllText(mineFile, """{ "name": "Selftest Mine", "colors": { "background": "#202830", "foreground": "#F0F4F8", "accent": "#00C2A8" } }""");
            Check(await TransferUntilAsync(() => BrushColor("Accent.Base") == Color.FromRgb(0x00, 0xC2, 0xA8)), "editing the palette file repaints the window live: no restart, no rebuild");

            File.WriteAllText(Path.Combine(AppPaths.PalettesDir, "frost.jsonc"), """{ "extends": "frost", "colors": { "accent": "#FF00AA" } }""");
            Check(await TransferUntilAsync(() => ThemeManager.Catalog.Find("frost") is { ReplacesBuiltIn: true }), "palettes\\frost.jsonc replaces the built-in Frost");
            await Write("""{ "palette": "frost" }""");
            Check(BrushColor("Accent.Base") == Color.FromRgb(0xFF, 0x00, 0xAA) && BrushColor("Surface.Base") == Media(frost["Surface.Base"]) && ThemeManager.Palette.Name == frost.Name,
                "…extending the original: its own accent over Frost's surfaces and name");

            File.WriteAllText(Path.Combine(AppPaths.PalettesDir, "selftest-broken.jsonc"), """{ "colors": { "surface": { "bse": "#101010" } }, "flavour": 1 }""");
            File.WriteAllText(Path.Combine(AppPaths.PalettesDir, "selftest-syntax.jsonc"), """{ "colors": """);
            Check(await TransferUntilAsync(() => ThemeManager.Catalog.Problems.Any(p => p.Contains("unknown colour 'surface.bse'", StringComparison.Ordinal) && p.Contains("did you mean surface.base", StringComparison.Ordinal))
                    && ThemeManager.Catalog.Problems.Any(p => p.Contains("unknown key 'flavour'", StringComparison.Ordinal))
                    && ThemeManager.Catalog.Problems.Any(p => p.Contains("selftest-syntax.jsonc", StringComparison.Ordinal))),
                "mistakes in palette files are reported: a misspelt colour with a suggestion, an unknown key, a file that does not parse");
            foreach (var problem in ThemeManager.Catalog.Problems)
            {
                Log($"    problem: {Escape(problem)}");
            }

            Check(ThemeManager.Catalog.Find("selftest-broken") is not null && ThemeManager.Catalog.Find("selftest-syntax") is null && BrushColor("Accent.Base") == Color.FromRgb(0xFF, 0x00, 0xAA),
                "…the misspelt one still resolves, the unparsable one is left out, and the colours on screen are untouched");
            await Write("""{ "palette": "no-such-palette" }""");
            Check(ThemeManager.Palette.Id == (windowsLight ? PaletteCatalog.DefaultLight : PaletteCatalog.DefaultDark) && ThemeManager.Problem?.Contains("palette 'no-such-palette' not found", StringComparison.Ordinal) == true,
                $"an unknown palette name falls back to the {side} default and says why");

            // ------------------------------------------------------------------ picker
            await Write("{}");
            var settingsBefore = File.ReadAllText(settingsFile);
            window.Commands.TryExecute("palette.pick");
            await Settle();
            var picker = window.Palette;
            var rows = picker?.List.Items.OfType<PaletteItem>().ToList() ?? [];
            Check(picker is { IsVisible: true } && picker.List.SelectedItem is PaletteItem { Title: var selectedTitle } && selectedTitle == start.Name && window.PreviewPalette == start.Id,
                "Palette: Choose… opens on the current palette");
            Check(rows.Count == ThemeManager.Catalog.All.Count && rows.Any(r => r.Title == "Selftest Mine") && rows.All(r => r.Dot is not null),
                "…listing every palette, the user's among them, each with a swatch");
            if (picker is not null)
            {
                var graphite = builtIns.Find("graphite")!;
                picker.List.SelectedIndex = rows.FindIndex(r => r.Title == graphite.Name);
                await Settle();
                Check(window.PreviewPalette == "graphite" && BrushColor("Surface.Chrome") == Media(graphite["Surface.Chrome"]) && File.ReadAllText(settingsFile) == settingsBefore,
                    "moving the selection previews the palette on the whole window and writes nothing");
                SaveVisual(root, "overshell-appearance-picker-preview.png", Base());
                SaveVisual((FrameworkElement)picker.Content, "overshell-appearance-picker.png", Base());
                if (onScreen)
                {
                    // Not brought to the front: activating the window would close the picker over it.
                    await Capture("picker-preview", activate: false);
                }
                picker.Close();
                await Settle();
                Check(window.PreviewPalette is null && ThemeManager.Palette.Id == start.Id && BrushColor("Surface.Chrome") == Media(start["Surface.Chrome"]),
                    "closing without choosing goes back to the configured palette");

                window.Commands.TryExecute("palette.pick");
                await Settle();
                picker = window.Palette!;
                rows = picker.List.Items.OfType<PaletteItem>().ToList();
                var indigo = builtIns.Find("indigo-dusk")!;
                picker.List.SelectedIndex = rows.FindIndex(r => r.Title == indigo.Name);
                await Settle();
                Check(picker.InvokeSelected(), "choosing a row (Enter's action)");
                Check(await TransferUntilAsync(() => ThemeManager.Palette.Id == "indigo-dusk" && window.PreviewPalette is null && Configured("palette", side) == "indigo-dusk"),
                    $"…keeps it: written as the {side} side of the pair in settings.jsonc and applied by the reload");
                await Write("""{ "palette": "graphite" }""");
                Check(ThemeManager.Palette.Id == "graphite", "a later edit of settings.jsonc applies: the picker left no preview behind");
            }

            // --------------------------------------------------- commands, through the file
            await Write("{}");
            var order = ThemeManager.Catalog.All.Select(p => p.Id).ToList();
            var from = ThemeManager.Palette.Id;
            var next = order[(order.IndexOf(from) + 1) % order.Count];
            window.Commands.TryExecute("palette.next");
            Check(await TransferUntilAsync(() => ThemeManager.Palette.Id == next && Configured("palette", side) == next), $"palette.next: {from} → {next}, written to settings.jsonc and applied by the file watcher");
            window.Commands.TryExecute("palette.previous");
            Check(await TransferUntilAsync(() => ThemeManager.Palette.Id == from && Configured("palette", side) == from), "palette.previous goes back");
            window.Commands.TryExecute("palette.use.porcelain");
            Check(await TransferUntilAsync(() => ThemeManager.Palette.Id == "porcelain" && SkinLoader.CurrentTheme == "light"),
                "palette.use.porcelain: chosen for this side, shown light - the frame follows the palette, not the Windows mode");
            window.Commands.TryExecute("style.toggle");
            Check(await TransferUntilAsync(() => StyleManager.Current == "classic" && Configured("style") == "classic" && window.CaptionHeight == 44), "style.toggle: classic, written and applied");
            window.Commands.TryExecute("style.toggle");
            Check(await TransferUntilAsync(() => StyleManager.Current == "modern" && Configured("style") == "modern" && window.CaptionHeight == 48), "style.toggle again: modern");
            window.Commands.TryExecute("density.toggle");
            Check(await TransferUntilAsync(() => StyleManager.Compact && Configured("density") == "compact"), "density.toggle: compact");
            window.Commands.TryExecute("density.toggle");
            Check(await TransferUntilAsync(() => !StyleManager.Compact && Configured("density") == "comfortable"), "density.toggle again: comfortable");
            window.Commands.TryExecute("contextBar.move");
            Check(await TransferUntilAsync(() => contextTop.IsVisible && Configured("contextBar", "placement") == "top"), "contextBar.move: to the top");
            window.Commands.TryExecute("contextBar.move");
            Check(await TransferUntilAsync(() => statusContext.IsVisible && !contextTop.IsVisible && Configured("contextBar", "placement") == "bottom"), "contextBar.move again: back into the status bar");
            window.Commands.TryExecute("contextBar.toggle");
            Check(await TransferUntilAsync(() => !statusContext.IsVisible && Configured("contextBar", "visible") == "false"), "contextBar.toggle: hidden");
            window.Commands.TryExecute("contextBar.toggle");
            Check(await TransferUntilAsync(() => statusContext.IsVisible && Configured("contextBar", "visible") == "true"), "contextBar.toggle again: shown");
            window.Commands.TryExecute("terminalColors.toggle");
            Check(await TransferUntilAsync(() => TerminalTab.PaletteScheme is not null && Configured("terminalColors") == "palette"), "terminalColors.toggle: the palette's");
            window.Commands.TryExecute("terminalColors.toggle");
            Check(await TransferUntilAsync(() => TerminalTab.PaletteScheme is null && Configured("terminalColors") == "profile"), "terminalColors.toggle again: each profile's");

            // -------------------------------------------------------------------- herd
            await Write("{}");
            window.Commands.TryExecute("view.herd");
            await Settle(300);
            var sendBox = (FrameworkElement)window.Sidebar.FindName("SendBox");
            var sendKeys = (ItemsControl)window.Sidebar.FindName("SendKeys");
            Log($"  herd: send box {(sendBox.IsVisible ? "shown" : "hidden")} with {sendKeys.Items.Count} keycap(s): {string.Join(" ", sendKeys.Items.Cast<object>())}");
            Check(sendBox.IsVisible, "the modern Herd sidebar has its Compose message… entry");
            SaveVisual(root, "overshell-appearance-herd.png", Base());
            if (onScreen)
            {
                await Capture("herd");
            }
            await Write("""{ "style": "classic" }""");
            await Settle(300);
            Check(!sendBox.IsVisible, "…which the classic sidebar does not");
            SaveVisual(root, "overshell-appearance-herd-classic.png", Base());
            if (onScreen)
            {
                await Capture("herd-classic");
            }
            window.Commands.TryExecute("view.terminal");
            await Settle();
        }
        finally
        {
            foreach (var (path, text) in fixtures)
            {
                if (text is null)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllText(path, text);
                }
            }

            if (original is null)
            {
                File.Delete(settingsFile);
            }
            else
            {
                File.WriteAllText(settingsFile, original);
            }

            window.Topmost = false;

            window.ReloadConfiguration(all: true);
            foreach (var tab in created.Where(window.Tabs.Contains).ToList())
            {
                window.CloseTab(tab);
            }

            await Settle();
        }

        Check(ThemeManager.Catalog.Find("selftest-mine") is null && ThemeManager.Catalog.Find("frost") is { IsBuiltIn: true } && StyleManager.Current == "modern" && !StyleManager.Compact
                && TerminalTab.PaletteScheme is null && ThemeManager.Palette.Id == (windowsLight ? PaletteCatalog.DefaultLight : PaletteCatalog.DefaultDark),
            "restored: the start palette and style, the fixtures' palettes gone");
        Log($"=== selftest (appearance) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>Pixels whose channels differ by more than a rounding step, out of all, and the box they fall in.</summary>
    private static (int Differing, int Total, Int32Rect Box) CompareBitmaps(BitmapSource a, BitmapSource b)
    {
        if (a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight)
        {
            return (-1, a.PixelWidth * a.PixelHeight, default);
        }

        var stride = a.PixelWidth * 4;
        var left = new byte[stride * a.PixelHeight];
        var right = new byte[left.Length];
        a.CopyPixels(left, stride, 0);
        b.CopyPixels(right, stride, 0);
        int differing = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (var i = 0; i < left.Length; i += 4)
        {
            if (Math.Abs(left[i] - right[i]) > 2 || Math.Abs(left[i + 1] - right[i + 1]) > 2 || Math.Abs(left[i + 2] - right[i + 2]) > 2 || Math.Abs(left[i + 3] - right[i + 3]) > 2)
            {
                differing++;
                var x = i / 4 % a.PixelWidth;
                var y = i / 4 / a.PixelWidth;
                (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
            }
        }

        return (differing, a.PixelWidth * a.PixelHeight, differing == 0 ? default : new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1));
    }

    private static void SaveBitmap(BitmapSource bitmap, string fileName)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path = Path.Combine(Path.GetTempPath(), fileName);
        using var stream = File.Create(path);
        encoder.Save(stream);
        Log($"  bitmap saved: {path}");
    }
}
