using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OverShell.App.Chrome;
using OverShell.Config;
using OverShell.Core;
using OverShell.Core.Appearance;
using OverShell.Core.Search;
using OverShell.Core.Settings;

namespace OverShell.App;

/// <summary>
/// The look, live (DESIGN.md §12.32): style, density, palette, accent, terminal colours and the
/// context bar from settings.jsonc; the palette picker with its preview; a command per palette.
/// Every path - the start, a saved settings or palette file, Windows switching between dark and
/// light, a command, the picker - ends in <see cref="ApplyAppearance"/>, so none can disagree.
/// Commands write settings.jsonc and let the reload apply it, as the settings picker does.
/// </summary>
public partial class MainWindow
{
    private const string PaletteGlyph = "\uE790"; // Fluent "Color"

    /// <summary>The palette the picker is previewing, or null when the configured one shows.</summary>
    private string? _previewPalette;

    /// <summary>The scheme handed to the terminals last; reused while equal, so a reload re-themes no terminal needlessly.</summary>
    private ColorScheme? _paletteScheme;

    internal string? PreviewPalette => _previewPalette;

    /// <summary>
    /// The terminal body's opacity in this window right now (1 unless the body is composed, 12.20):
    /// what the modern active tab binds its fill to, so the tab and the body it joins are one surface.
    /// </summary>
    public static readonly DependencyProperty BodyOpacityProperty =
        DependencyProperty.Register(nameof(BodyOpacity), typeof(double), typeof(MainWindow), new PropertyMetadata(1.0));

    public double BodyOpacity
    {
        get => (double)GetValue(BodyOpacityProperty);
        private set => SetValue(BodyOpacityProperty, value);
    }

    /// <summary>The caption's chrome brush: translucent over a backdrop, opaque without one.</summary>
    private Brush? _captionChrome;

    /// <summary>What the caption was last cut around, so a layout pass that moved nothing costs a comparison.</summary>
    private (Rect Fill, Rect Left, Rect Right, Rect Viewport, Size Caption)? _captionCut;

    /// <summary>The brush the caption is painted with, as its background or as the cut shape.</summary>
    private Brush CaptionBrush => _captionChrome ?? TitleBarSurface.Background;

    /// <summary>
    /// A translucent body (12.20) shows the backdrop through the terminal, and through the modern
    /// active tab that joins it. Painted over the caption's tinted chrome, the tab showed that tint
    /// where the terminal showed the backdrop: a seam the visible self-test measured, plainest over a
    /// coloured desktop and with light palettes. So while the tab joins a translucent body, the
    /// chrome is drawn as a shape with the tab cut out (CaptionChrome), and the tab has the backdrop
    /// behind it as the terminal does. The cut is the tab's fill and its concave corners, clipped to
    /// the strip's viewport; it is redrawn after a layout pass only when one of them moved.
    /// </summary>
    private void UpdateCaptionCut()
    {
        if (_captionChrome is null)
        {
            return;
        }

        if (ActiveTabParts() is not var (fill, left, right))
        {
            if (_captionCut is not null || CaptionChrome.Visibility == Visibility.Visible)
            {
                _captionCut = null;
                CaptionChrome.Visibility = Visibility.Collapsed;
                CaptionChrome.Data = null;
                TitleBarSurface.Background = _captionChrome;
            }

            return;
        }

        Rect Bounds(FrameworkElement element) => element.TransformToVisual(TitleBarSurface).TransformBounds(new Rect(element.RenderSize));
        (Rect Fill, Rect Left, Rect Right, Rect Viewport, Size Caption) cut =
            (Bounds(fill), left.IsVisible ? Bounds(left) : Rect.Empty, right.IsVisible ? Bounds(right) : Rect.Empty, Bounds(_tabStrip.Viewport), TitleBarSurface.RenderSize);
        if (_captionCut == cut && ReferenceEquals(CaptionChrome.Fill, _captionChrome) && CaptionChrome.Visibility == Visibility.Visible)
        {
            return;
        }

        _captionCut = cut;
        var tab = RoundedTop(cut.Fill, fill.CornerRadius.TopLeft);
        foreach (var corner in new[] { left, right })
        {
            if (corner.IsVisible && corner.TransformToVisual(TitleBarSurface) is Transform place)
            {
                var shape = corner.RenderedGeometry.Clone();
                shape.Transform = place;
                tab = Geometry.Combine(tab, shape, GeometryCombineMode.Union, null);
            }
        }

        tab = Geometry.Combine(tab, new RectangleGeometry(cut.Viewport), GeometryCombineMode.Intersect, null);
        var chrome = Geometry.Combine(new RectangleGeometry(new Rect(cut.Caption)), tab, GeometryCombineMode.Exclude, null);
        chrome.Freeze();
        CaptionChrome.Data = chrome;
        CaptionChrome.Fill = _captionChrome;
        CaptionChrome.Visibility = Visibility.Visible;
        TitleBarSurface.Background = Brushes.Transparent;
    }

    /// <summary>
    /// The active tab's fill and concave corners when it is a modern tab joining a translucent body
    /// from the caption; null otherwise - an opaque body, another place or style, or a skin's
    /// template without those parts, which keeps the caption's plain background.
    /// </summary>
    private (Border Fill, System.Windows.Shapes.Shape Left, System.Windows.Shapes.Shape Right)? ActiveTabParts()
    {
        // Mixed terminal and block headers use a selector. WPF leaves
        // ContentTemplate null even after laying out the selected template.
        if (BodyOpacity >= 0.999 || !_tabStrip.IsInCaption || !_tabStrip.IsVisible || ActiveTab is not { } tab
            || _tabStrip.ContainerOf(tab) is not ContentPresenter item || VisualTreeHelper.GetChildrenCount(item) == 0
            || (item.ContentTemplate ?? item.ContentTemplateSelector?.SelectTemplate(item.Content, item)) is not { } template
            || template.FindName("Fill", item) is not Border { IsVisible: true } fill
            || template.FindName("CornerLeft", item) is not System.Windows.Shapes.Shape left
            || template.FindName("CornerRight", item) is not System.Windows.Shapes.Shape right)
        {
            return null;
        }

        return (fill, left, right);
    }

    /// <summary>A rectangle with its top corners rounded, as a Border draws a <c>9,9,0,0</c> corner radius.</summary>
    private static Geometry RoundedTop(Rect bounds, double radius)
    {
        radius = Math.Max(0, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2));
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(bounds.BottomLeft, isFilled: true, isClosed: true);
            draw.LineTo(new Point(bounds.Left, bounds.Top + radius), isStroked: false, isSmoothJoin: false);
            draw.ArcTo(new Point(bounds.Left + radius, bounds.Top), new Size(radius, radius), 0, false, SweepDirection.Clockwise, false, false);
            draw.LineTo(new Point(bounds.Right - radius, bounds.Top), false, false);
            draw.ArcTo(new Point(bounds.Right, bounds.Top + radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, false, false);
            draw.LineTo(bounds.BottomRight, false, false);
        }

        shape.Freeze();
        return shape;
    }

    /// <summary>
    /// Applies the configured look - or <paramref name="previewPalette"/> in place of the configured
    /// palette - to everything this window owns: the style's templates and sizes, the colours under
    /// any skin, every terminal's scheme, the context bar, the backdrop bands, tear-offs and floats.
    /// </summary>
    internal void ApplyAppearance(string? previewPalette = null)
    {
        _previewPalette = previewPalette;
        var styleChanged = StyleManager.Apply(_settings);
        _trace.Write($"theme: {ThemeManager.Apply(_settings, previewPalette)}");
        if (previewPalette is null)
        {
            ApplySkinFromSettings();
        }

        TerminalTab.PaletteScheme = _settings.PaletteTerminalColors ? PaletteSchemeFor(ThemeManager.Palette) : null;
        foreach (var tab in Tabs)
        {
            tab.ApplyPaletteScheme();
        }

        if (styleChanged)
        {
            _tabStrip.RefreshStyle();
            _trace.Write($"style: {StyleManager.Current}{(StyleManager.Compact ? ", compact" : string.Empty)}");
        }

        UpdateCaptionHeight();
        RefreshWorkspace();
        if (_hub is not null) WindowChromeInterop.StyleDialog(_hub);
        ApplyContextBar();
        if (IsLoaded)
        {
            ApplyBackdrop();
            foreach (var tearOff in _tearOffs)
            {
                tearOff.ReapplyBackdrop();
            }
        }

        foreach (var panel in FloatingPanels)
        {
            panel.ApplyAppearance();
        }

        Dashboard.InvalidatePreviews();
        if (previewPalette is null && ThemeManager.Problem is { } problem)
        {
            ShowStatusMessage(problem);
        }
    }

    /// <summary>The caption's height for the layout: the style's (and density's) taller form with tabs in it, the slim one without.</summary>
    private void UpdateCaptionHeight() =>
        CaptionHeight = CurrentLayout.TabsInCaption ? Token("Metrics.CaptionHeight", 44) : Token("Metrics.CaptionSlimHeight", 38);

    private double Token(string key, double fallback) => TryFindResource(key) is double value ? value : fallback;

    /// <summary>
    /// Where the active tab's context shows (12.32): in the status bar, where the profile then moves
    /// beside the grid size; as a bar above the terminal; or nowhere. The top bar never shows over
    /// the dashboard, which has no active terminal to describe.
    /// </summary>
    private void ApplyContextBar()
    {
        var context = _settings.ContextBar;
        var dashboard = Dashboard.Visibility == Visibility.Visible;
        ContextTop.Visibility = context.OnTop && !dashboard ? Visibility.Visible : Visibility.Collapsed;
        StatusContext.Visibility = context.InStatusBar ? Visibility.Visible : Visibility.Collapsed;
        StatusProfile.Visibility = context.InStatusBar ? Visibility.Collapsed : Visibility.Visible;
        FitChrome();
    }

    private void Workspace_Click(object sender, RoutedEventArgs e)
    {
        if (HostConnected) _commands.TryExecute("instance.switch");
        else ShowHub(HubSection.Hosts);
    }

    private int? _backgroundWorkspaces;
    private async void Workspace_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        var key = HintFor("instance.switch");
        var agents = Tabs.Count(t => t.IsAgent);
        TipTitle.Text = string.Join("  ·  ", new[] { WorkspaceTitle, WorkspaceScope.Text }.Where(s => s.Length > 0));
        TipActivity.Text = $"{Tabs.Count} terminal{(Tabs.Count == 1 ? "" : "s")}  ·  {agents} agent{(agents == 1 ? "" : "s")}\n" +
            $"{Tabs.Count(t => t.State == Core.Agents.AgentState.Working)} working  ·  {Tabs.Count(t => t.State == Core.Agents.AgentState.Blocked)} waiting";
        var background = _backgroundWorkspaces is { } n ? $"{n} in background  ·  " : "";
        TipBackground.Text = background + (_live.Launch.Pool ?? "default") + " pool";
        var hostVersion = _live.Welcome.Version?.Split('+')[0];
        TipVersion.Text = $"OverShell UI {App.DisplayVersion}  ·  Session host {hostVersion}\n{WorkspaceKey}";
        if (hostVersion != null && hostVersion != App.DisplayVersion)
            TipVersion.Text += "\nThe arrows indicate different versions. Your terminals stay on their original host during a live UI upgrade.";
        TipKeys.Text = (HostConnected ? $"Click to switch{(key is null ? "" : $" ({key})")}" : "Click to inspect session hosts") + "\nRight-click for the OverShell menu";
        try
        {
            var saved = (await Shelf.ReadAsync()).Items.Count(i => !i.Archived);
            if (IsVisible) TipBackground.Text = $"{background}{saved} saved for later";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _trace.Write($"Workspace summary unavailable: {ex.Message}"); }
    }

    private void RefreshWorkspace()
    {
        var pool = _live.Launch.Pool;
        var badge = _settings.Instances.Badge(pool, _live.Name);
        var mark = WorkspaceMark.For(badge, pool, _live.Name);
        TipMark.Content = WorkspaceTile.Content = CornerBadge.DataContext = mark;
        AccentLine.Background = mark.Fill;
        WorkspaceName.Text = badge.Title(_live.Name);
        WorkspaceScope.Text = _live.Launch.Temporary ? "TEMP" : badge.Environment?.Trim() is { Length: > 0 } scope ? scope : pool ?? "";
        WorkspaceScope.SetResourceReference(TextBlock.ForegroundProperty, _live.Launch.Temporary ? "State.Warning" : "Text.Support");
        if (HostConnected && ActiveTab is { } active) Title = WindowTitle(active);
        System.Windows.Automation.AutomationProperties.SetName(WorkspaceButton, $"Switch workspace, {WorkspaceName.Text} {WorkspaceScope.Text}. Right-click for OverShell menu.");
        _tabStrip.AdaptiveDensity = _settings.AdaptiveDensity;
        FitChrome();
    }

    // Reserve space for status feedback and tab actions even on narrow tiled windows.
    private void FitChrome()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var style = _settings.Instances.ShowIdentity ? _settings.Instances.IdentityStyle?.ToLowerInvariant() : "hidden";
        var automatic = style is not ("integrated" or "minimal" or "separate" or "icon" or "full" or "name" or "hidden");
        var badge = _settings.Instances.Badge(_live.Launch.Pool, _live.Name);
        var plainMain = _live.Name == "main" && _live.Launch.Pool is null && badge.Automatic(_live.Name) &&
            string.IsNullOrWhiteSpace(badge.Icon) && string.IsNullOrWhiteSpace(badge.Color);
        var crowded = CurrentLayout.TabsInCaption && Tabs.Count > 1 && (width - 380) / Tabs.Count < 145;
        var corner = !plainMain && (automatic || style is "integrated" or "icon" or "full" or "name");
        var extra = CornerBadge.DataContext is WorkspaceMark { Glyph.Length: > 1 };
        Brand.Width = corner ? extra ? 35 : 29 : 24;
        CaptionIcon.HorizontalAlignment = corner ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        CaptionIcon.Margin = corner ? new Thickness(0, 0, 0, 4) : default;
        CornerBadge.Visibility = corner ? Visibility.Visible : Visibility.Collapsed;
        AccentLine.Visibility = style == "minimal" ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceTile.Visibility = style == "separate" ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceCaret.Visibility = style == "hidden" ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceName.Visibility = width >= 730 && (style is "full" or "name" || (automatic || style == "separate") && !badge.Automatic(_live.Name) && !crowded)
            ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceScope.Visibility = (automatic || style is "full" or "separate") && WorkspaceScope.Text.Length > 0 &&
            (_live.Launch.Temporary || width >= 930 && (!crowded || !string.IsNullOrWhiteSpace(badge.Environment))) ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceVersion.Visibility = (style is "full" or "separate" || automatic && !crowded && width >= 930) &&
            _live.Welcome.Version?.Split('+')[0] is { } version && version != App.DisplayVersion ? Visibility.Visible : Visibility.Collapsed;
        TxtGrid.Visibility = width >= 720 ? Visibility.Visible : Visibility.Collapsed;
        TxtBranch.Visibility = width >= 900 ? Visibility.Visible : Visibility.Collapsed;
        StatusProfileRight.Visibility = _settings.ContextBar.InStatusBar && width >= 1040 ? Visibility.Visible : Visibility.Collapsed;
        TxtContextLabel.MaxWidth = Math.Min(320, width * 0.22);
        TxtContextDetail.MaxWidth = Math.Clamp(width * 0.35 - 240, 0, 520);
        TxtAttention.MaxWidth = Math.Max(125, width * 0.25);
    }

    /// <summary>The scheme a palette brings to the terminals: the installed scheme it names, else its own colours.</summary>
    private ColorScheme PaletteSchemeFor(PaletteDefinition palette)
    {
        var scheme = palette.Terminal.SchemeName is { } name && _catalog.Schemes.FirstOrDefault(s => s.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { } installed
            ? installed
            : palette.Terminal.ToColorScheme($"{palette.Name} (palette)");
        if (palette.Terminal.SchemeName is { } wanted && !scheme.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
        {
            _trace.Write($"theme: palette {palette.Id} names the terminal scheme '{wanted}', which Windows Terminal does not have; using the palette's own colours");
        }

        if (_paletteScheme is { } previous && previous.Background == scheme.Background && previous.Foreground == scheme.Foreground
            && previous.CursorColor == scheme.CursorColor && previous.SelectionBackground == scheme.SelectionBackground && previous.Palette.SequenceEqual(scheme.Palette))
        {
            return previous;
        }

        return _paletteScheme = scheme;
    }

    // ---------------------------------------------------------------- commands

    private static readonly SettingKnob PaletteKnob = new("palette", "Palette", "The palette for both modes.", SettingKind.Choice, []);

    private void RegisterAppearanceCommands()
    {
        _commands.Register("palette.pick", "Palette: Choose\u2026", "Appearance", OpenPalettePicker,
            description: "Every palette, previewed as you move; Enter keeps it (written to settings.jsonc), Esc goes back");
        _commands.Register("palette.next", "Palette: Next", "Appearance", () => StepPalette(1), description: "The next palette in the picker's order, for this mode");
        _commands.Register("palette.previous", "Palette: Previous", "Appearance", () => StepPalette(-1), description: "The previous palette, for this mode");
        _commands.Register("palette.customize", "Palette: Customize current\u2026", "Appearance", CustomizePalette,
            description: "Writes palettes\\<name>.jsonc extending the current palette, every colour listed commented out, and opens it; saved changes apply live");
        _commands.Register("palette.openFolder", "Palette: Open palettes folder", "Appearance", () =>
        {
            Directory.CreateDirectory(AppPaths.PalettesDir);
            OpenFolder(AppPaths.PalettesDir);
        }, description: "Your palettes: one .jsonc each; a built-in's name replaces it");
        _commands.Register("style.modern", "Style: Modern", "Appearance", () => SetChoice("style", "modern"), description: "Rounded tabs with key hints and the compact switch (the default)");
        _commands.Register("style.classic", "Style: Classic", "Appearance", () => SetChoice("style", "classic"), description: "The tab strip and sidebar as they were before styles");
        _commands.Register("style.toggle", "Style: Switch between modern and classic", "Appearance",
            () => SetChoice("style", _settings.ClassicStyle ? "modern" : "classic"), description: "Live; settings.jsonc keeps the choice");
        _commands.Register("density.toggle", "Density: Switch between comfortable and compact", "Appearance",
            () => SetChoice("density", _settings.CompactDensity ? "comfortable" : "compact"), description: "Tab, caption and status bar heights");
        _commands.Register("density.adaptive", "Density: Adaptive", "Appearance", () => SetChoice("density", "adaptive"),
            description: "Simplify crowded tab strips and restore details when space returns");
        _commands.Register("terminalColors.toggle", "Terminal colours: Switch between the palette's and each profile's", "Appearance",
            () => SetChoice("terminalColors", _settings.PaletteTerminalColors ? "profile" : "palette"),
            description: "palette paints every terminal with the palette's scheme; profile keeps Windows Terminal's");
        _commands.Register("contextBar.toggle", "Context bar: Show or hide", "Appearance",
            () => SetToggle("contextBar.visible", !_settings.ContextBar.Visible), description: "The active tab's task, project, branch, agent and time");
        _commands.Register("contextBar.move", "Context bar: Move between the status bar and the top", "Appearance",
            () => SetChoice("contextBar.placement", _settings.ContextBar.OnTop ? "bottom" : "top"), description: "bottom: in the status bar; top: a bar above the terminal");

        RegisterPaletteCommands();
    }

    /// <summary>One command per palette, re-registered when palettes\ changes, so typing a palette's name in the palette switches to it.</summary>
    private void RegisterPaletteCommands()
    {
        foreach (var stale in _commands.All.Where(c => c.Id.StartsWith("palette.use.", StringComparison.Ordinal)).Select(c => c.Id).ToArray())
        {
            _commands.Remove(stale);
        }

        foreach (var palette in ThemeManager.Catalog.All)
        {
            var id = palette.Id;
            _commands.Register($"palette.use.{id}", $"Palette: {palette.Name}", "Appearance", () => SetPalette(id),
                description: $"{(palette.IsLight ? "Light" : "Dark")}{(palette.IsBuiltIn ? string.Empty : palette.ReplacesBuiltIn ? ", your version" : ", yours")}{(string.IsNullOrEmpty(palette.Description) ? string.Empty : " - " + palette.Description)}");
        }
    }

    private void SetChoice(string path, string value)
    {
        if (SettingsCatalog.Find(path) is { } knob)
        {
            ApplySetting(knob, JsoncEdit.ToJson(value));
        }
    }

    private void SetToggle(string path, bool value)
    {
        if (SettingsCatalog.Find(path) is { } knob)
        {
            ApplySetting(knob, value ? "true" : "false");
        }
    }

    /// <summary>The side of the palette pair on screen: the theme setting, or Windows' app mode for <c>system</c>.</summary>
    private bool LightSideShowing() => _settings.Theme?.ToLowerInvariant() switch
    {
        "light" => true,
        "dark" => false,
        _ => SystemTheme.AppsUseLightTheme(),
    };

    /// <summary>
    /// Makes <paramref name="id"/> the palette: the one name when settings name one for both modes,
    /// else the side of the pair on screen - a palette chosen in dark mode is the dark one.
    /// </summary>
    internal bool SetPalette(string id)
    {
        var json = JsoncEdit.ToJson(id);
        if (_settings.PaletteChoice.Single)
        {
            return ApplySetting(PaletteKnob, json);
        }

        return SettingsCatalog.Find(LightSideShowing() ? "palette.light" : "palette.dark") is { } knob && ApplySetting(knob, json);
    }

    private void StepPalette(int step)
    {
        var all = ThemeManager.Catalog.All;
        if (all.Count == 0)
        {
            return;
        }

        var at = all.ToList().FindIndex(p => p.Id.Equals(ThemeManager.Palette.Id, StringComparison.OrdinalIgnoreCase));
        var next = all[((at < 0 ? 0 : at) + step + all.Count) % all.Count];
        SetPalette(next.Id);
    }

    private void OpenPalettePicker()
    {
        var owner = CommandOwner();
        if (_palette is { IsVisible: true })
        {
            _palette.Close();
        }

        var configured = ThemeManager.Palette.Id;
        var picker = PaletteWindow.Picker(owner, PaletteGlyph, "No such palette - yours go in palettes\\ (Palette: Open palettes folder)", query =>
            ThemeManager.Catalog.All
                .Select((palette, order) => (palette, order, score: FuzzyMatcher.Score(query.Text, palette.Name, palette.Id, palette.Description ?? string.Empty)))
                .Where(c => c.score is not null)
                .OrderByDescending(c => string.IsNullOrWhiteSpace(query.Text) ? 0 : c.score)
                .ThenBy(c => c.order)
                .Select(c => new PaletteItem
                {
                    Title = c.palette.Name,
                    Detail = $"{(c.palette.IsLight ? "light" : "dark")}{(c.palette.IsBuiltIn ? string.Empty : c.palette.ReplacesBuiltIn ? " · your version" : " · yours")}{(string.IsNullOrEmpty(c.palette.Description) ? string.Empty : " · " + c.palette.Description)}",
                    Hint = c.palette.Id.Equals(configured, StringComparison.OrdinalIgnoreCase) ? "current" : null,
                    Dot = Swatch(c.palette),
                    Keywords = c.palette.Id,
                    Preferred = c.palette.Id.Equals(configured, StringComparison.OrdinalIgnoreCase),
                    Selected = () => ApplyAppearance(previewPalette: c.palette.Id),
                    Invoke = () =>
                    {
                        if (!SetPalette(c.palette.Id))
                        {
                            ApplyAppearance();
                        }
                    },
                }).ToList(), literalQuery: true, context: "Previews as you move · Enter keeps it · Esc goes back");
        _palette = picker;
        picker.Closed += (_, _) =>
        {
            if (ReferenceEquals(_palette, picker))
            {
                _palette = null;
            }

            // The preview ends with the picker either way, or every later reload would keep
            // showing it. Kept: the row writes settings.jsonc after this, and that reload shows
            // the same palette. Not kept: back to what settings.jsonc says now.
            var previewing = _previewPalette is not null;
            _previewPalette = null;
            if (!picker.Accepted && previewing)
            {
                ApplyAppearance();
            }

            RefocusOwner(owner);
        };
    }

    /// <summary>The picker's dot for a palette: its accent on its chrome, as a small two-tone disc.</summary>
    private static Brush Swatch(PaletteDefinition palette)
    {
        static Color Media(PaletteColor c) => Color.FromArgb(255, c.R, c.G, c.B);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(Media(palette["Accent.Base"]), 0.5),
                new GradientStop(Media(palette["Surface.Chrome"]), 0.5),
            },
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// A palette file to edit, extending the current palette: written as palettes\&lt;id&gt;.jsonc, so it
    /// replaces the built-in in place and the settings keep naming it. An existing file is opened as it is.
    /// </summary>
    private void CustomizePalette()
    {
        var palette = ThemeManager.Catalog.Find(ThemeManager.Palette.Id) ?? ThemeManager.Palette;
        try
        {
            var (path, written) = PaletteFiles.Write(AppPaths.PalettesDir, palette.Id, palette, palette.Id, name: null);
            ShowStatusMessage(written
                ? $"Wrote {Path.GetFileName(path)}: every colour of {palette.Name}, commented out - uncomment and change; saving applies it"
                : $"Opening your {Path.GetFileName(path)}; saving applies it");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowStatusMessage($"Could not open the palette file ({e.Message}); opening the folder");
            OpenFolder(AppPaths.PalettesDir);
        }
    }
}
