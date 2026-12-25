using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.App.Notifications;
using OverShell.App.Terminal;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Commands;
using OverShell.Core.Layout;
using OverShell.Core.Settings;

namespace OverShell.App;

/// <summary>
/// Views and layouts (DESIGN.md §12.5): which chrome surrounds the terminal and what the
/// middle shows, plus live reload of every configuration file. The tab strip and the
/// Herd sidebar are single instances moved between hosts; the terminal never moves.
/// </summary>
public partial class MainWindow
{
    /// <summary>The caption's application icon, in DIPs: the small-icon size, as a system caption draws it.</summary>
    private const double CaptionIconDip = 20;

    private readonly TabStrip _tabStrip = new();
    private readonly HerdSidebar _sidebar = new();
    private LayoutCatalog _layouts = null!;
    private GitStatusService? _gitStatus;
    private FileSystemWatcher? _configWatcher;
    private DispatcherTimer? _reloadTimer;
    private readonly HashSet<string> _pendingReloads = new(StringComparer.OrdinalIgnoreCase);
    private string _viewId = "terminal";
    private string _previousViewId = "herd";

    /// <summary>Views shown before the current one, most recent first, each once: where a view's command, run again, returns.</summary>
    private readonly List<string> _viewHistory = [];

    // The style's caption heights (Metrics.CaptionHeight, Metrics.CaptionSlimHeight) replace it before the first layout.
    private double _captionHeight = 44;
    private bool _statusVisible = true;

    /// <summary>Height of the caption bar: tall when it carries the tab strip, slim otherwise.</summary>
    public double CaptionHeight
    {
        get => _captionHeight;
        private set
        {
            if (Math.Abs(_captionHeight - value) < 0.5)
            {
                return;
            }

            _captionHeight = value;
            Raise();
        }
    }

    /// <summary>The current view id: terminal, herd, dashboard or zen.</summary>
    public string ViewId => _viewId;

    /// <summary>Whether the current layout shows the sidebar.</summary>
    internal bool SidebarVisible => CurrentLayout.Sidebar.Placement != SidePlacement.Hidden;

    /// <summary>The dashboard control, for the self-test's renders.</summary>
    internal Chrome.DashboardView DashboardView => Dashboard;

    /// <summary>Whether the middle shows the dashboard cards.</summary>
    internal bool DashboardVisible => _settings.ViewFor(_viewId).Content == ViewContent.Dashboard;

    /// <summary>The tabs in the sidebar's order, top to bottom; empty when it is hidden.</summary>
    internal IReadOnlyList<TerminalTab> SidebarOrder => SidebarVisible ? _sidebar.Items.SelectMany(g => g.Tabs).ToList() : [];

    /// <summary>Switches views by id; unknown ids are ignored.</summary>
    internal void ShowViewById(string id)
    {
        if (AppSettings.ViewOrder.Contains(id, StringComparer.OrdinalIgnoreCase))
        {
            ApplyView(id);
        }
    }
    internal ChromeLayout CurrentLayout { get; private set; } = new() { Name = LayoutCatalog.DefaultName };

    internal HerdSidebar Sidebar => _sidebar;

    internal TabStrip Strip => _tabStrip;

    private void InitializeViews()
    {
        _layouts = LayoutCatalog.Load(AppPaths.LayoutsDir, _plugins);
        foreach (var problem in _layouts.Problems)
        {
            _trace.Write($"layouts: {problem}");
        }

        _tabStrip.Tabs = Tabs;
        _tabStrip.TabSelected += tab => ActiveTab = tab;
        _tabStrip.OverflowRequested += ShowTabOverflowMenu;
        _tabStrip.EdgeFadeBrush = CaptionBrush;
        _tabStrip.TabCloseRequested += CloseTab;
        _tabStrip.TabMenuRequested += ShowTabMenu;
        _tabStrip.NewTabRequested += NewDefaultTab;
        _tabStrip.ProfilesRequested += ShowProfilesMenu;
        _tabStrip.SetActionHints(HintFor("tab.new"), HintFor("tab.newWithProfile"));

        _sidebar.TabSelected += tab => ActiveTab = tab;
        _sidebar.TabMenuRequested += ShowTabMenu;
        _sidebar.SendRequested += () => ShowPromptBar(true);
        _sidebar.SetSendHint(HintFor("prompt.toggle"));

        Dashboard.Tabs = Tabs;
        Dashboard.PreviewSettings = _settings.Dashboard;
        InitializePreviewActions();
        Dashboard.OpenRequested += OpenPreviewedTerminal;

        ViewSwitch.ViewRequested += ApplyView;

        if (_settings.Git.Dirty)
        {
            _gitStatus = CreateGitStatus();
        }

        RegisterViewCommands();
        RegisterAppearanceCommands();

        // The caption's cut follows the active tab wherever layout moves it (UpdateCaptionCut).
        LayoutUpdated += (_, _) => UpdateCaptionCut();
    }

    private GitStatusService CreateGitStatus()
    {
        var service = new GitStatusService(Dispatcher, _settings.Git.StatusIntervalMs);
        service.Updated += root =>
        {
            var dirty = service.Query(root, DateTimeOffset.MinValue);
            foreach (var tab in Tabs)
            {
                if (string.Equals(tab.GitRoot, root, StringComparison.OrdinalIgnoreCase))
                {
                    tab.ApplyDirty(dirty);
                }
            }
        };
        return service;
    }

    private void RegisterViewCommands()
    {
        foreach (var id in AppSettings.ViewOrder)
        {
            var view = id;
            var home = id == "terminal";
            var zen = id == "zen";
            var definition = _settings.ViewFor(id);
            var title = definition.Title ?? char.ToUpperInvariant(id[0]) + id[1..];
            var description = id switch
            {
                "terminal" => $"The home view, layout '{definition.Layout}'",
                "zen" => $"Focus mode, layout '{definition.Layout}': the terminal alone; again returns to the view before it",
                _ => $"Layout '{definition.Layout}'; again returns to the view before it",
            };
            _commands.Register(new CommandDescriptor($"view.{id}", $"View: {title}", "View", () =>
            {
                // Views are toggles: asked for again, one returns to the view before it. Terminal is home.
                if (!home && string.Equals(_viewId, view, StringComparison.OrdinalIgnoreCase))
                {
                    LeaveView();
                }
                else
                {
                    ApplyView(view);
                }

                return true;
            }, Description: description)
            {
                // Typing a view's name lists the view before the layout of the same name.
                Keywords = zen ? [id, "focus", "focus mode", "zen mode"] : [id],
            });
        }

        _commands.Register("view.toggle", "View: toggle last two", "View", () => ApplyView(_previousViewId), description: "Switch between the current view and the one before it");
        _commands.Register("settings.reload", "Reload configuration", "Settings", () => ReloadConfiguration(all: true), description: "settings.jsonc, imported profiles, keybindings.jsonc, snippets.jsonc, agents\\, layouts\\, skins\\, palettes\\, workspaces\\");

        RegisterLayoutCommands();
    }

    /// <summary>
    /// Layouts at runtime: pick any preset (or user layout) for the current view. The choice
    /// lives for this session; settings.jsonc is where it becomes permanent. Re-run on reload,
    /// so a new <c>layouts\*.jsonc</c> is a command right away rather than at the next start.
    /// </summary>
    private void RegisterLayoutCommands()
    {
        foreach (var stale in _commands.All.Where(c => c.Id.StartsWith("layout.", StringComparison.Ordinal)).Select(c => c.Id).ToArray())
        {
            _commands.Remove(stale);
        }

        foreach (var layout in _layouts.All.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
        {
            var name = layout.Name;
            var detail = string.IsNullOrWhiteSpace(layout.Description) ? "For the current view" : $"{layout.Description}, for the current view";
            _commands.Register($"layout.{name}", $"Layout: {name}", "Layout", () => OverrideLayout(name), description: $"{detail}; again gives it back its own layout");
        }
    }

    private readonly Dictionary<string, string> _layoutOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Uses <paramref name="layoutName"/> for the current view until settings say otherwise.
    /// Asked for again it toggles back: the view gets its own layout from settings.jsonc.
    /// </summary>
    private void OverrideLayout(string layoutName)
    {
        if (string.Equals(CurrentLayout.Name, layoutName, StringComparison.OrdinalIgnoreCase))
        {
            if (_layoutOverrides.Remove(_viewId))
            {
                ApplyView(_viewId);
                ShowStatusMessage($"The {_viewId} view's own layout '{CurrentLayout.Name}' again");
            }
            else
            {
                ShowStatusMessage($"'{layoutName}' is already the {_viewId} view's own layout");
            }

            return;
        }

        _layoutOverrides[_viewId] = layoutName;
        ApplyView(_viewId);
        ShowStatusMessage($"Layout '{layoutName}' for the {_viewId} view (this session)");
    }

    /// <summary>For in-process diagnostics: applies a layout by name without touching the view.</summary>
    internal bool ApplyLayoutByName(string name)
    {
        if (_layouts.Find(name) is not { } layout)
        {
            return false;
        }

        ApplyLayout(layout);
        return true;
    }

    /// <summary>The tab's context menu (strip, list, rail, sidebar): the tab commands, aimed at this tab.</summary>
    private void ShowTabMenu(TerminalTab tab, FrameworkElement anchor)
    {
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("ShellContextMenu"),
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint,
        };

        var itemStyle = (Style)FindResource("ShellMenuItem");
        var accent = new MenuAccent(tab.StateBrush);

        void Add(string header, string? gesture, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, Style = itemStyle, DataContext = accent, InputGestureText = gesture ?? string.Empty, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Open app beside…", HintFor("block.beside"), () => ChooseApp(tab.Id, split: true));
        Add("Open companion…", HintFor("companion.choose"), () => ChooseApp(tab.Id, companion: true));
        Add("Split right", HintFor("block.split.right"), () => RunBlock(tab.Id, "split"));
        Add("Set alias…", HintFor("tab.alias"), () => ExecuteForTab("tab.alias", tab));
        if (tab.IsScratch || tab.Lifetime != Core.Tabs.TabLifetime.Standard)
            Add("Keep this tab", HintFor("tab.keep"), () => ExecuteForTab("tab.keep", tab));
        Add(tab.Floating ? "Hide floating terminal" : "Show floating", HintFor(tab.Floating ? "tab.float.hide" : "tab.float.show"),
            () => ShowPresentationResult(tab.Floating ? Presentations.HideFloating(tab.Id) : Presentations.ShowFloating(tab.Id)));
        if (tab.Floating) Add("Open in regular view", HintFor("tab.present.normal"), () => Presentations.ShowNormally(tab.Id));
        Add("Assign shortcut…", HintFor("tab.shortcut.assign"), () => ExecuteForTab("tab.shortcut.assign", tab));
        Add("Show tab number and ID", HintFor("tab.identify"), () => ExecuteForTab("tab.identify", tab));
        Add("Remove shortcuts", null, () => ExecuteForTab("tab.shortcut.remove", tab), RuntimeShortcuts.Any(i => i.TabId == tab.Id));
        Add("Rename…", HintFor("tab.rename"), () => ExecuteForTab("tab.rename", tab));
        Add("Duplicate tab", HintFor("tab.duplicate"), () => DuplicateTab(tab));
        Add(tab.IsAgent ? "Treat as a shell" : "Treat as an agent", null, () => { if (tab.IsAgent) tab.MarkAsShell(); else tab.MarkAsAgent(); });
        Add("Explain state", HintFor("tab.explain"), () => ExecuteForTab("tab.explain", tab));
        if (TabPage(tab.Id) is { IsTab: true } page)
        {
            Add("Move tab to position…", HintFor("tab.move"), () => PickMove(page), StripPages().Skip(1).Any());
            Add("Move to group…", HintFor("tab.moveToGroup"), () => ChoosePageGroup(page));
        }
        Add("Move to workspace…", HintFor("instance.moveTab"), () => ExecuteForTab("instance.moveTab", tab));
        Add("Save for later…", HintFor("shelf.save"), () => ExecuteForTab("shelf.save", tab));
        if (tab.Detached)
        {
            Add("Attach to the main window", HintFor("tab.attach"), () => Attach(tab));
        }
        else
        {
            Add("Detach into its own window", HintFor("tab.detach"), () => Detach(tab), enabled: Tabs.Count > 1);
        }

        menu.Items.Add(new Separator { Style = (Style)FindResource("MenuSeparator") });
        Add("Close tab", HintFor("tab.close"), () => CloseTab(tab));

        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ views

    private void ApplyView(string id)
    {
        var definition = _settings.ViewFor(id);
        var layout = _layouts.Resolve(_layoutOverrides.GetValueOrDefault(id) ?? definition.Layout);
        var changed = !string.Equals(id, _viewId, StringComparison.OrdinalIgnoreCase);
        using var timing = changed && IsLoaded ? Timings.Begin(Core.Extensibility.Interaction.ViewChange) : default;

        if (changed)
        {
            foreach (var entry in _floats.Where(e => e.Owner == this).ToArray()) ReleaseFloat(entry.Panel.Tab, returnFocus: false);
            _previousViewId = _viewId;
            _viewHistory.Remove(_viewId);
            _viewHistory.Insert(0, _viewId);
            _viewId = id.ToLowerInvariant();
            _viewHistory.Remove(_viewId);
        }

        ApplyLayout(layout);
        ShowContent(definition.Content);
        ViewSwitch.Current = _viewId;
        Raise(nameof(ViewId));
        _trace.Write($"view {_viewId}: layout={layout.Name} content={definition.Content}");

        if (definition.Content == ViewContent.Terminal)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (IsActive && FloatForOwner(this) is null && _settings.ViewFor(_viewId).Content == ViewContent.Terminal) ActiveTab?.Surface.Focus();
            }, DispatcherPriority.Input);
        }
    }

    /// <summary>
    /// A view's command run again: back to the view before it, home when there is none. The
    /// view left is forgotten, so a chain unwinds (Terminal, Herd, Zen; Zen again lands on
    /// Herd, Herd again on Terminal) instead of bouncing between the last two.
    /// </summary>
    private void LeaveView()
    {
        var leaving = _viewId;
        ApplyView(_viewHistory.FirstOrDefault() ?? "terminal");
        _viewHistory.Remove(leaving);
    }

    /// <summary>
    /// Places the tab strip and sidebar for a layout. Idempotent: applying the current
    /// layout again only re-asserts positions, which is what a reload wants.
    /// </summary>
    private void ApplyLayout(ChromeLayout layout)
    {
        CurrentLayout = layout;

        // Every host lets go of both movable pieces first; then each is placed once.
        Detach(_tabStrip);
        Detach(_sidebar);
        LeftPanel.Children.Clear();
        RightPanel.Children.Clear();

        // Tabs.
        _tabStrip.Mode = layout.Tabs.EffectiveStyle;
        _tabStrip.IsInCaption = layout.Tabs.Placement == TabsPlacement.Top;
        _tabStrip.Visibility = layout.Tabs.Placement == TabsPlacement.Hidden ? Visibility.Collapsed : Visibility.Visible;
        _tabStrip.Width = double.NaN;
        switch (layout.Tabs.Placement)
        {
            case TabsPlacement.Top:
                CaptionTabsHost.Content = _tabStrip;
                _tabStrip.EdgeFadeBrush = CaptionBrush;
                break;
            case TabsPlacement.Bottom:
                BottomTabsHost.Content = _tabStrip;
                _tabStrip.EdgeFadeBrush = BottomBar.Background;
                break;
            case TabsPlacement.Left:
            case TabsPlacement.Right:
                _tabStrip.Width = layout.Tabs.EffectiveStyle == TabsStyle.Rail ? 48 : Math.Max(120, layout.Tabs.Width);
                (layout.Tabs.Placement == TabsPlacement.Left ? LeftPanel : RightPanel).Children.Add(WithEdge(_tabStrip, layout.Tabs.Placement == TabsPlacement.Left));
                break;
        }

        BottomBar.Visibility = layout.Tabs.Placement == TabsPlacement.Bottom ? Visibility.Visible : Visibility.Collapsed;
        UpdateCaptionHeight();
        TxtCaptionTitle.Visibility = layout.TabsInCaption ? Visibility.Collapsed : Visibility.Visible;
        TxtCaptionTitle.Text = ActiveTab is { } active ? active.Title : "OverShell";

        // Sidebar.
        if (layout.Sidebar.Placement != SidePlacement.Hidden)
        {
            _sidebar.Width = Math.Max(200, layout.Sidebar.Width);
            (layout.Sidebar.Placement == SidePlacement.Left ? LeftPanel : RightPanel).Children.Add(WithEdge(_sidebar, layout.Sidebar.Placement == SidePlacement.Left));
            _sidebar.Refresh(Tabs);
        }

        LeftPanel.Visibility = LeftPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RightPanel.Visibility = RightPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Status bar.
        _statusVisible = layout.Status.Visible;
        StatusBarSurface.Visibility = _statusVisible ? Visibility.Visible : Visibility.Collapsed;

        // Tabs, sidebar and status bar sit as the layout says; the context bar follows them.
        ApplyContextBar();

        // The backdrop bands follow the caption and status heights.
        if (IsLoaded)
        {
            ApplyBackdrop();
        }
        Dashboard.InvalidatePreviews();
        if (ActiveTab is { } selected) _tabStrip.EnsureVisible(selected);
    }

    /// <summary>Wraps a side panel with a hairline towards the terminal.</summary>
    private static Border WithEdge(FrameworkElement panel, bool onLeft) => new()
    {
        Child = panel,
        BorderBrush = (System.Windows.Media.Brush)Application.Current.FindResource("Surface.Border"),
        BorderThickness = onLeft ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0),
    };

    private void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case ContentControl host:
                host.Content = null;
                break;
            case Border edge:
                edge.Child = null;
                if (edge.Parent is Panel edgeHost)
                {
                    edgeHost.Children.Remove(edge);
                }

                break;
            case Panel panel:
                panel.Children.Remove(element);
                break;
        }
    }

    private void ShowContent(ViewContent content)
    {
        var dashboard = content == ViewContent.Dashboard;
        if (!dashboard) CloseTerminalPreview();

        // Hidden retains full-sized layout for background terminals opened on the dashboard.
        // Their rendering and grid remain independent of card dimensions.
        TerminalHost.Visibility = dashboard ? Visibility.Hidden : Visibility.Visible;
        Dashboard.Visibility = dashboard ? Visibility.Visible : Visibility.Collapsed;
        RefreshContentCards();
        ApplyContextBar();

        foreach (var tab in Tabs)
        {
            tab.ScreenWatched = DashboardNeedsText(tab);
            if (dashboard && tab.ScreenWatched)
            {
                tab.RequestScreen();
            }
        }

        if (dashboard)
        {
            // Keyboard focus leaves the terminal; the window takes it so chords still route.
            Focus();
        }
    }

    private bool DashboardNeedsText(TerminalTab tab) => _settings.ViewFor(_viewId).Content == ViewContent.Dashboard &&
        (_settings.Dashboard.EffectiveMode == "text" || !tab.Surface.Capabilities.HasFlag(Terminal.SurfaceCapabilities.StyledPreview));

    /// <summary>Heartbeat step for the views: sidebar order, activity texts, git decoration.</summary>
    private void RefreshViews(DateTimeOffset now)
    {
        foreach (var tab in Tabs)
        {
            tab.RefreshGit(now, _settings.Git.Branch, _gitStatus);
        }

        if (CurrentLayout.Sidebar.Placement != SidePlacement.Hidden)
        {
            _sidebar.Refresh(Tabs);
        }

        var urgent = _counts.Blocked > 0 || _counts.Error > 0;
        ViewSwitch.SetAttention(_counts.Blocked + _counts.Error + _counts.Done, urgent);

        if (!CurrentLayout.TabsInCaption && ActiveTab is { } active && TxtCaptionTitle.Text != active.Title)
        {
            TxtCaptionTitle.Text = active.Title;
        }
    }

    // ------------------------------------------------------------- hot reload

    /// <summary>
    /// Watches the configuration root for <c>*.jsonc</c> changes and reloads what changed,
    /// debounced: editors write a file several times in a row.
    /// </summary>
    private void WatchConfiguration()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.ConfigRoot);
            _configWatcher = new FileSystemWatcher(AppPaths.ConfigRoot)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };

            FileSystemEventHandler onChange = (_, e) => Dispatcher.BeginInvoke(() => QueueReload(e.FullPath));
            _configWatcher.Changed += onChange;
            _configWatcher.Created += onChange;
            _configWatcher.Deleted += onChange;
            _configWatcher.Renamed += (_, e) => Dispatcher.BeginInvoke(() => { QueueReload(e.OldFullPath); QueueReload(e.FullPath); });
            _configWatcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _trace.Write($"config watcher failed: {e.Message}");
        }
    }

    private void QueueReload(string path)
    {
        var extension = Path.GetExtension(path);
        if (!extension.Equals(".jsonc", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".xaml", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".lua", StringComparison.OrdinalIgnoreCase) && !path.StartsWith(AppPaths.ModesDir, StringComparison.OrdinalIgnoreCase) && !PluginPath(path))
        {
            return;
        }

        _pendingReloads.Add(path);
        _reloadTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        _reloadTimer.Tick -= OnReloadTimer;
        _reloadTimer.Tick += OnReloadTimer;
        _reloadTimer.Stop();
        _reloadTimer.Start();
    }

    private void OnReloadTimer(object? sender, EventArgs e)
    {
        _reloadTimer?.Stop();
        var paths = _pendingReloads.ToArray();
        var modes = paths.Any(p => p.StartsWith(AppPaths.ModesDir, StringComparison.OrdinalIgnoreCase) || PluginPath(p));
        _pendingReloads.Clear();

        var settings = paths.Any(p => string.Equals(p, AppPaths.SettingsFile, StringComparison.OrdinalIgnoreCase));
        var keys = paths.Any(p => string.Equals(p, AppPaths.KeybindingsFile, StringComparison.OrdinalIgnoreCase));
        var agents = paths.Any(p => p.StartsWith(AppPaths.AgentsDir, StringComparison.OrdinalIgnoreCase));
        var layouts = paths.Any(p => p.StartsWith(AppPaths.LayoutsDir, StringComparison.OrdinalIgnoreCase));
        var skins = paths.Any(p => p.StartsWith(AppPaths.SkinsDir, StringComparison.OrdinalIgnoreCase));
        var palettes = paths.Any(p => p.StartsWith(AppPaths.PalettesDir, StringComparison.OrdinalIgnoreCase));
        var workspaces = paths.Any(p => p.StartsWith(AppPaths.WorkspacesDir, StringComparison.OrdinalIgnoreCase));
        var snippets = paths.Any(p => string.Equals(p, AppPaths.SnippetsFile, StringComparison.OrdinalIgnoreCase));

        var apps = paths.Any(p => p.StartsWith(AppPaths.AppsDir, StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith(AppPaths.IntentsDir, StringComparison.OrdinalIgnoreCase) || string.Equals(p, AppPaths.CompanionsFile, StringComparison.OrdinalIgnoreCase));
        if (modes || ModeProblem is not null && (apps || settings)) _modeLoad = ReloadModes(fromWatcher: true);
        else if (apps && !settings) ReloadBlockCatalog();
        ReloadConfiguration(all: false, settings, keys, agents, layouts, skins, snippets, workspaces, palettes);
    }

    /// <summary>Reloads configuration files and re-applies them to the running window.</summary>
    internal void ReloadConfiguration(bool all, bool settings = false, bool keybindings = false, bool agents = false, bool layouts = false, bool skins = false, bool snippets = false, bool workspaces = false, bool palettes = false)
    {
        var parts = new List<string>();
        if (all || settings) ReloadBlockCatalog();
        if (all) _modeLoad = ReloadModes();

        if (all || palettes)
        {
            ThemeManager.LoadCatalog(_plugins);
            RegisterPaletteCommands();
            parts.Add($"palettes ({ThemeManager.Catalog.All.Count}{(ThemeManager.Catalog.Problems.Count > 0 ? $", {ThemeManager.Catalog.Problems.Count} problem(s)" : string.Empty)})");
        }

        if (all || workspaces)
        {
            LoadWorkspaces();
            parts.Add($"workspaces ({_workspaces.All.Count})");
        }

        if (all || keybindings)
        {
            LoadKeybindings();
            parts.Add($"keybindings ({_keybindings.Bindings.Count} bindings{(_keybindings.Problems.Count > 0 ? $", {_keybindings.Problems.Count} problem(s)" : string.Empty)})");
        }

        if (all || agents)
        {
            _rules = AgentRules.Load(AppPaths.AgentsDir, _plugins);
            _agents.Rules = _rules;
            foreach (var tab in Tabs)
            {
                tab.RulesReloaded();
            }

            parts.Add($"agents ({_rules.All.Count} rule sets{(_rules.Problems.Count > 0 ? $", {_rules.Problems.Count} problem(s)" : string.Empty)})");
        }

        if (all || layouts)
        {
            _layouts = LayoutCatalog.Load(AppPaths.LayoutsDir, _plugins);
            RegisterLayoutCommands();
            parts.Add($"layouts ({_layouts.All.Count})");
        }

        if (all || snippets)
        {
            LoadSnippets();
            parts.Add($"snippets ({_snippets.Count})");
        }

        if (all || settings)
        {
            var previousSession = _settings.Session;
            _settings = _settings.Reload(File.Exists(AppPaths.SettingsFile) ? AppPaths.SettingsFile : null);
            if (!_settings.Terminal.CommandBlocks) ClearCommandBlocks();
            if (_settings.HasLoadError)
            {
                ShowStatusMessage($"Settings not reloaded; keeping previous values. {_settings.Problems.FirstOrDefault()}");
                return;
            }
            if (previousSession.RecoveryRows != _settings.Session.RecoveryRows || previousSession.ShowPreviousScreen != _settings.Session.ShowPreviousScreen)
            {
                _screens.Clear();
                _lastScreensSave = DateTimeOffset.MinValue;
            }
            Chrome.ChromeRendering.Configure(_settings.Window);
            Timings.Configure(_settings.Performance);
            ApplyEndpointControl();
            foreach (var floating in FloatingPanels)
            {
                floating.ApplySettings(_settings.Floating);
            }
            Dashboard.PreviewSettings = _settings.Dashboard;
            PreviewSettingsChanged();
            _agents.Detection = _settings.Detection;
            _agents.DetectVim = _settings.Keys.VimNavigation;
            ConfigureDelivery();
            _agents.Compatibility = _settings.Compatibility;
            TerminalTab.TabSettings = _settings.Tabs;
            foreach (var tab in Tabs)
            {
                tab.TabSettingsChanged();
                tab.SetAlias(tab.Alias);
            }
            RefreshTabLabels();

            WindowChromeInterop.ConfiguredBackdrop = _settings.Window.Backdrop;

            // The terminal body's opacity follows live; its rendering mode cannot (12.20): a
            // terminal's HWND is created once, in the mode chosen at start.
            var composition = TerminalFactory.Composition;
            var opacityWanted = double.IsFinite(_settings.Window.TerminalOpacity) ? Math.Clamp(_settings.Window.TerminalOpacity, 0.0, 1.0) : 1.0;
            var unfocusedWanted = TerminalFactory.UnfocusedFrom(_settings.Window.TerminalOpacityUnfocused);
            if (composition.Enabled)
            {
                var opacityChanged = opacityWanted != composition.Opacity || unfocusedWanted != TerminalFactory.UnfocusedOpacity;
                if (opacityChanged)
                {
                    if (opacityWanted != composition.Opacity)
                    {
                        parts.Add($"terminal opacity {opacityWanted:F2}");
                    }

                    if (unfocusedWanted != TerminalFactory.UnfocusedOpacity)
                    {
                        parts.Add(unfocusedWanted is { } u ? $"unfocused opacity {u:F2}" : "unfocused opacity: same as the body");
                    }

                    TerminalFactory.Composition = composition with { Opacity = opacityWanted };
                    TerminalFactory.UnfocusedOpacity = unfocusedWanted;
                    // Each window applies the value its own activation calls for (12.24).
                    ApplyBodyOpacity();
                    foreach (var tearOff in _tearOffs)
                    {
                        tearOff.ApplyBodyOpacity();
                    }
                }
            }
            else if (opacityWanted < 1.0)
            {
                // Opaque at start while the file now asks for less: a restart switches the mode -
                // unless nothing could show through anyway, which a restart does not change.
                var backdropAvailable = WindowChromeInterop.Resolve() != BackdropKind.None && WindowChromeInterop.TransparencyEffectsEnabled();
                parts.Add(backdropAvailable
                    ? "terminalOpacity: restart to make the terminal body translucent"
                    : "terminalOpacity below 1, but no backdrop shows through (window.backdrop none, or transparency effects off in Windows): the body stays opaque");
            }
            _notifications?.Dispose();
            _notifications = new NotificationPipeline(this, MainHost, FocusTabById, _settings.Notifications) { AnswerTab = AnswerTabById, FloatTab = FloatTabById, Filter = e => _shell?.NotificationFilter?.Invoke(e) ?? true };
            _counts = default;
            RefreshAttention();

            if (_settings.Git.Dirty && _gitStatus is null)
            {
                _gitStatus = CreateGitStatus();
            }
            else if (!_settings.Git.Dirty)
            {
                _gitStatus = null;
            }

            _trace.Write($"session: restart with Windows - {ApplyRestart()}");

            if (TakeSettingChangeNote() is { } changed)
            {
                // The palette wrote this value a moment ago: name it, so cause and effect read as one line.
                parts.Insert(0, changed);
            }

            parts.Add($"settings{(_settings.Problems.Count > 0 ? $" ({_settings.Problems.Count} problem(s))" : string.Empty)}");
        }

        if (all || settings || skins || palettes)
        {
            // Style, palette, accent, skin, terminal colours, context bar - one path for all of them.
            // A preview open in the picker stays previewed; the picker settles it when it closes.
            ApplyAppearance(_previewPalette);
            if (skins && !settings)
            {
                parts.Add($"skin{(_settings.Skin is null ? string.Empty : $" '{_settings.Skin}'")}");
            }
        }

        if (all || settings || layouts)
        {
            ApplyView(_viewId);
        }

        if (all || settings || keybindings || agents)
        {
            // The settings in the sequence dispatcher's timeout changed with them.
            if (settings || all)
            {
                LoadKeybindings();
            }

            _shell?.RaiseSettingsChanged();
        }

        foreach (var problem in _settings.Problems.Concat(_keybindings.Problems).Concat(_rules.Problems).Concat(_layouts.Problems).Concat(ThemeManager.Catalog.Problems))
        {
            _trace.Write($"reload: {problem}");
        }

        if (palettes && ThemeManager.Catalog.Problems.Count > 0)
        {
            // A palette file being edited is the likeliest place for a typo; say it where it is seen.
            parts.Add($"first problem: {ThemeManager.Catalog.Problems[0]}");
        }

        // A delayed watcher event from a different write must not obscure
        // the reason a preference could not be saved. Manual reload still reports.
        if (parts.Count > 0 && (all || !_keepStatusOnReload || _statusMessageTimer?.IsEnabled != true))
        {
            ShowStatusMessage($"Reloaded {string.Join(", ", parts)}");
        }
        if (all || settings) RequestProfileReload(force: all);
    }
}
