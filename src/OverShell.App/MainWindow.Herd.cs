using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Agents;
using OverShell.App.Chrome;
using OverShell.App.Diagnostics;
using OverShell.App.Notifications;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Herd;
using OverShell.Core.Commands;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;
using OverShell.Core.Integrations;
using OverShell.Core.Notifications;
using OverShell.Core.Search;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.App;

/// <summary>
/// The herd-overseer side of the window (DESIGN.md §12): commands and keybindings, the
/// palette, the integration endpoint, agent detection plumbing and notifications.
/// </summary>
public partial class MainWindow
{
    private readonly CommandRegistry _commands = new();
    private readonly Dictionary<string, TerminalTab> _tabsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly TraceLog _trace = TraceLog.Agents;
    private AppSettings _settings = null!;
    private AgentRules _rules = null!;
    private KeybindingMap _keybindings = null!;
    private AgentServices _agents = null!;
    private IntegrationEndpoint? _endpoint;
    private NotificationPipeline? _notifications;
    private PaletteWindow? _palette;
    private (int Working, int Blocked, int Done, int Error) _counts;

    /// <summary>For in-process diagnostics (<see cref="Diagnostics.HerdSelfTest"/>): the live pipeline, or null before Loaded.</summary>
    internal NotificationPipeline? Notifications => _notifications;

    internal CommandRegistry Commands => _commands;

    internal IntegrationEndpoint? Endpoint => _endpoint;

    /// <summary>Loads configuration and starts the endpoint. Runs before any tab exists.</summary>
    private void InitializeHerd()
    {
        AppPaths.EnsureCreated();

        _settings = AppSettings.Load(System.IO.File.Exists(AppPaths.SettingsFile) ? AppPaths.SettingsFile : null);
        TerminalTab.TabSettings = _settings.Tabs;

        // The terminal body's rendering mode is decided once, before the first tab (12.20): a
        // translucent body needs the composition path and a backdrop to show through. With
        // transparency effects off in Windows, or no backdrop asked for, it stays opaque.
        WindowChromeInterop.ConfiguredBackdrop = _settings.Window.Backdrop;
        var backdropWanted = WindowChromeInterop.Resolve() != BackdropKind.None && WindowChromeInterop.TransparencyEffectsEnabled();
        Terminal.TerminalFactory.Composition = Terminal.TerminalComposition.From(_settings.Window.TerminalOpacity, backdropWanted);
        Terminal.TerminalFactory.UnfocusedOpacity = Terminal.TerminalFactory.UnfocusedFrom(_settings.Window.TerminalOpacityUnfocused);
        if (_settings.Window.TerminalOpacity < 1.0)
        {
            _trace.Write(Terminal.TerminalFactory.Composition.Enabled
                ? $"window: terminal body composed at opacity {Terminal.TerminalFactory.Composition.Opacity:F2}"
                : "window: terminalOpacity below 1 but no backdrop (window.backdrop none, or transparency effects off) - the terminal body stays opaque");
        }
        foreach (var problem in _settings.Problems)
        {
            _trace.Write($"settings: {problem}");
        }

        _rules = AgentRules.Load(AppPaths.AgentsDir, _plugins);
        foreach (var problem in _rules.Problems)
        {
            _trace.Write($"agent rules: {problem}");
        }

        try
        {
            var endpoint = new IntegrationEndpoint();
            endpoint.Start();
            endpoint.Trace += line => _trace.Write($"endpoint {line}");
            endpoint.ReportReceived += report => Dispatcher.BeginInvoke(() => OnReport(report), DispatcherPriority.Normal);
            endpoint.TabsProvider = () =>
            {
                try
                {
                    return Dispatcher.Invoke<IReadOnlyList<TabSummary>>(
                        () => Tabs.Where(t => _blocks.TryGetValue(t.Id, out var block) && Controllable(block)).Select(t => t.Summarize()).ToList(),
                        DispatcherPriority.Normal,
                        CancellationToken.None,
                        TimeSpan.FromSeconds(2));
                }
                catch (TimeoutException)
                {
                    return [];
                }
            };
            _endpoint = endpoint;
            _trace.Write($"endpoint listening at {endpoint.BaseUrl}");
        }
        catch (Exception e) when (e is InvalidOperationException or System.Net.HttpListenerException)
        {
            // No endpoint means no integrations this run; the detector still works.
            _trace.Write($"endpoint failed to start: {e.Message}");
        }

        _agents = new AgentServices
        {
            Client = _live,
            Rules = _rules,
            Detection = _settings.Detection,
            DetectVim = _settings.Keys.VimNavigation,
            Compatibility = _settings.Compatibility,
            Commands = _endpoint?.Commands,
        };

        // overshell:// for this user, so a toast click finds its tab. HKCU only, rewritten only
        // when it points elsewhere (a moved build).
        if (OwnsDesktop && _settings.Protocol.Register && Environment.ProcessPath is { } exe)
        {
            try
            {
                if (ProtocolRegistration.Register(exe))
                {
                    _trace.Write($"protocol: registered overshell:// -> {exe}");
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                _trace.Write($"protocol: registration failed: {e.Message}");
            }
        }
    }

    /// <summary>Needs the visual tree: the toast layer anchors to the middle of the window.</summary>
    private void InitializeNotifications()
    {
        _notifications = new NotificationPipeline(this, MainHost, FocusTabById, _settings.Notifications) { AnswerTab = AnswerTabById, FloatTab = FloatTabById, Filter = e => _shell?.NotificationFilter?.Invoke(e) ?? true };
        _trace.Write($"notification sinks: {string.Join(", ", _notifications.ActiveSinks)}");
    }

    // ------------------------------------------------------------- commands

    private void RegisterCommands()
    {
        var c = _commands;

        c.Register("tab.new", "New tab", "Tabs", invocation =>
        {
            try { NewDefaultTab(invocation.Arguments["position"] is { } node ? Core.Tabs.TabPosition.Parse(node) : null); }
            catch (ArgumentException ex) { ShowStatusMessage(ex.Message); }
            return true;
        }, description: "Open the default profile or app");
        c.Register("tab.newWithProfile", "New tab with profile…", "Tabs", OpenProfilePicker, description: "Search profiles, then press Enter to open one");
        c.Register("tab.preview", "Preview terminal…", "Tabs",
            () => OpenTerminalPreview(DashboardVisible && _shell?.Cursor is TerminalTab cursor ? cursor : TargetTab, keyboard: true),
            () => TargetTab is not null, "Read-only enlarged preview; arrows change tab, Enter opens it, Esc returns");
        c.Register("profiles.status", "Profiles: show source and diagnostics", "Profiles", () => ShowStatusMessage(ProfileSourceDescription), description: "Selected Windows Terminal settings file, default profile and import diagnostics");
        RegisterProfileCommands();
        c.Register("tab.duplicate", "Duplicate tab", "Tabs", () => { if (TargetTab is { } t) DuplicateTab(t); }, () => TargetTab is not null, "Same profile, same directory, same group - next to this tab");
        c.Register("tab.close", "Close tab", "Tabs", () => { if (CurrentBlock is { } id) CloseBlock(id); }, () => CurrentBlock is not null);
        c.Register("tab.next", "Next tab", "Tabs", () => ActivateRelative(1), () => _layout.Pages.Count > 1);
        c.Register("tab.previous", "Previous tab", "Tabs", () => ActivateRelative(-1), () => _layout.Pages.Count > 1);
        c.Register("tab.jumpToAttention", "Jump to the tab that needs you", "Tabs", JumpToAttention, description: "Blocked first, then finished-unseen; the one waiting longest (attention.order)");
        c.Register("tab.nextBlocked", "Next tab waiting for you", "Tabs", () => JumpWaiting(1, blockedOnly: true, doneOnly: false, "No tab is waiting for you"), () => Tabs.Any(t => t.State is AgentState.Blocked or AgentState.Error), "Blocked or errored; the one waiting longest first");
        c.Register("tab.previousBlocked", "Previous tab waiting for you", "Tabs", () => JumpWaiting(-1, blockedOnly: true, doneOnly: false, "No tab is waiting for you"), () => Tabs.Any(t => t.State is AgentState.Blocked or AgentState.Error));
        c.Register("tab.nextDone", "Next tab that finished unseen", "Tabs", () => JumpWaiting(1, blockedOnly: false, doneOnly: true, "Nothing finished unseen"), () => Tabs.Any(t => t.State == AgentState.Done && t.Unread));
        c.Register("tab.rename", "Rename tab", "Tabs", RenameActiveTab, () => TargetTab is not null);
        c.Register("tab.markAgent", "Treat this tab as an agent", "Agents", () => TargetTab?.MarkAsAgent(), () => TargetTab is { IsAgent: false });
        c.Register("tab.markShell", "Treat this tab as a shell", "Agents", () => TargetTab?.MarkAsShell(), () => TargetTab is { IsAgent: true });
        c.Register("tab.explain", "Explain this tab's state", "Agents", OpenExplain, () => TargetTab is not null, "Evidence trail: harness, authority, session, processes, transitions");

        for (var i = 1; i <= 9; i++)
        {
            var index = i - 1;
            c.Register($"tab.switchTo.{i}", $"Switch to tab {i}", "Tabs", () => { if (ComplexLayout) SelectStripPage(index); else { var order = DisplayOrder; if (index < order.Count) ActiveTab = order[index]; } }, () => index < _layout.Pages.Count, "The Nth tab as the strip shows them, groups included");
        }

        c.Register("palette.commands", "Command palette", "Palette", () => OpenPalette(">"));
        c.Register("performance.export", "Performance: Export interaction timings", "Diagnostics", ExportTimings,
            () => Timings.Metrics.Enabled, "Rolling numeric measurements in the instance state directory");
        c.Register("performance.reset", "Performance: Reset interaction timings", "Diagnostics", Timings.Reset, () => Timings.Metrics.Enabled);
        c.Register("palette.tabs", "Switch tab…", "Palette", () => OpenPalette(string.Empty));
        c.Register("palette.floatingTabs", "Show a tab floating…", "Palette", () => OpenPalette(string.Empty, floating: true));
        c.Register("palette.openFloating", "Show selected tab floating", "Palette", () => _palette?.InvokeAlternate() == true,
            () => _palette?.CanInvokeAlternate == true, "Alternate action in the tab picker (Shift+Enter by default)");

        c.Register("clipboard.copy", "Copy selection", "Clipboard", () => Copy());
        c.Register("clipboard.copyIfSelection", "Copy selection, else send to shell", "Clipboard", Copy);
        c.Register("clipboard.paste", "Paste", "Clipboard", Paste);
        c.Register("clipboard.pasteFiles", "Paste clipboard as file paths", "Clipboard", () => Paste(TargetTab, asFiles: true),
            description: "Files of any type; save clipboard-only images, audio, rich text or binary data as files");
        c.Register("clipboard.openFiles", "Open clipboard files folder", "Clipboard", () => OpenFolder(Core.AppPaths.ClipboardDir),
            description: "Files saved from the clipboard, retained for pasted paths and prompt history");

        c.Register("integrations.connect", "Connect your AI…", "Integrations", ConnectAi,
            description: "Set up OverShell MCP tools in OpenCode, Claude Code, GitHub Copilot CLI or Codex CLI");
        foreach (var id in IntegrationInstaller.Ids)
        {
            var integration = id;
            c.Register($"integrations.install.{id}", $"Integrations: install {id}", "Integrations", () => RunIntegration(integration, install: true),
                description: id switch
                {
                    "shell" => "Report the current directory from PowerShell",
                    "opencode" => "Report activity and questions via the OpenCode plugin",
                    "codex" => "Report completed turns via the Codex notify command",
                    _ => $"Report activity via {id} hooks"
                });
            c.Register($"integrations.uninstall.{id}", $"Integrations: uninstall {id}", "Integrations", () => RunIntegration(integration, install: false));
        }

        c.Register("integrations.status", "Integrations: status", "Integrations", ShowIntegrationStatus, description: "Which harness integrations are installed, and the endpoint address");
        c.Register("settings.open", "Open settings folder", "Settings", () => OpenFolder(AppPaths.ConfigRoot), description: $"{AppPaths.ConfigRoot} (from {AppPaths.Config.Variable})");
        RegisterSettingsAndHelpCommands(c);
        c.Register("settings.init", "Create settings.jsonc and keybindings.jsonc from the defaults", "Settings", InitSettingsFiles, () => !System.IO.File.Exists(AppPaths.SettingsFile) || !System.IO.File.Exists(AppPaths.KeybindingsFile), "Fully commented starter files; existing files are kept");

        c.Register("tab.resume", "Resume this tab's agent session", "Agents", () =>
        {
            if (TargetTab is { } t && !t.Resume())
            {
                ShowStatusMessage("No session to resume in this tab");
            }
        }, () => TargetTab is { ResumeCommand: not null }, "Types the harness's resume command (e.g. opencode --session <id>)");
        c.Register("session.save", "Save session now", "Settings", () => ShowStatusMessage(SaveSession(force: true)
            ? $"Session saved to {AppPaths.SessionFile}" : $"Could not save {AppPaths.SessionFile}"), description: "Tabs, labels, groups and view; restored at the next start");
        c.Register("protocol.register", "Register overshell:// for this user", "Settings", () =>
        {
            var exe = Environment.ProcessPath ?? string.Empty;
            var changed = ProtocolRegistration.Register(exe);
            ShowStatusMessage(changed ? $"overshell:// now opens {exe}" : "overshell:// was already registered for this executable");
        }, description: "HKCU only; toast clicks then focus their tab");
    }

    internal PaletteWindow? Palette => _palette;

    /// <summary>The chord shown next to a command (menus, palette hints); null when none is bound.</summary>
    internal string? HintFor(string commandId) => _keybindings.FirstChordFor(commandId);

    // -------------------------------------------------------------- palette

    private async void ExportTimings()
    {
        var path = System.IO.Path.Combine(AppPaths.StateRoot, "interaction-timings.json");
        try
        {
            await System.IO.File.WriteAllTextAsync(path, Jsonc.Serialize(Timings.Metrics.Snapshot()) + "\n");
            ShowStatusMessage($"Interaction timings: {path}");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { ShowStatusMessage(ex.Message); }
    }

    private void OpenPalette(string initial, bool floating = false)
    {
        if (_palette is { IsVisible: true })
        {
            _palette.Close();
            return;
        }

        using var timing = initial == ">" ? Timings.Begin(Interaction.PaletteOpen) : default;
        var owner = CommandOwner();
        var target = TargetTab;
        var origin = Navigation.Capture();
        // Hold the same grouped order for hint and @number lookups until this palette closes.
        var selectionOrder = DisplayOrder;
        var hints = TabHints.Assign(selectionOrder.Select(t => t.Id).ToArray());
        IReadOnlyList<DirectoryHost>? directory = null;
        Core.Shelf.WorkRow[]? saved = null;
        var loadingSaved = false;
        var closing = new CancellationTokenSource();
        IReadOnlyList<PaletteItem> Items(PaletteQuery query)
        {
            if (query.CommandsMode && query.Text.StartsWith("saved ", StringComparison.OrdinalIgnoreCase) &&
                !query.Text.StartsWith("saved for", StringComparison.OrdinalIgnoreCase))
                return saved is null ? [] : SavedPalette(saved, query.Text[6..].Trim());
            if (query.CommandsMode && _settings.Instances.GlobalAddresses && FleetSearch.IsAddress(query.Text))
            {
                if (directory is null) return [];
                var global = FleetSearch.Find(directory, query.Text, _live.Launch.Pool).Select(t => new PaletteItem
                {
                    Title = $"Switch to {t.Address.Instance}:{t.Hint} — {t.Label}",
                    Detail = $"{t.Address.Pool ?? "default"} · {t.State} · {t.Directory}",
                    Glyph = "\u203A", Hint = t.Harness,
                    Invoke = () => Present(t.Address), AlternateInvoke = () => Present(t.Address, true),
                }).ToList();
                if (global.Count != 0 || query.Text.StartsWith("*:", StringComparison.Ordinal) ||
                    directory.Any(h => h.Instances.Any(i => query.Text.StartsWith(i.Name + ":", StringComparison.OrdinalIgnoreCase)))) return global;
            }
            return BuildPaletteItems(query, target, floating, origin, selectionOrder, hints);
        }
        _palette = PaletteWindow.Show(owner, initial, Items, _settings.Dashboard);
        var palette = _palette;
        if (initial == ">") palette.Timings = Timings;
        var requested = false;
        string? pendingEnter = null;
        palette.EmptyEnter = () =>
        {
            if (loadingSaved && saved is null || requested && directory is null && PaletteQuery.Parse(palette.Input.Text) is { CommandsMode: true } q && FleetSearch.IsAddress(q.Text))
                pendingEnter = palette.Input.Text;
        };
        void SearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            pendingEnter = null;
            if (palette.Input.Text.TrimStart().TrimStart('>').TrimStart().StartsWith("saved ", StringComparison.OrdinalIgnoreCase))
            {
                if (!loadingSaved) LoadSaved();
                return;
            }
            if (requested || !_settings.Instances.GlobalAddresses || !palette.Input.Text.Contains(':')) return;
            requested = true;
            LoadDirectory();
        }
        palette.Input.TextChanged += SearchChanged;
        async void LoadSaved()
        {
            loadingSaved = true;
            try { saved = (await SavedRowsAsync()).Rows; }
            catch (Exception e) when (e is not OutOfMemoryException) { saved = []; if (palette.IsVisible) palette.SetContext(e.Message); }
            if (!palette.IsVisible || closing.IsCancellationRequested) return;
            palette.RefreshItems();
            if (pendingEnter == palette.Input.Text && PaletteQuery.Parse(palette.Input.Text).Text.StartsWith("saved ", StringComparison.OrdinalIgnoreCase)) palette.InvokeSelected();
        }
        async void LoadDirectory()
        {
            try
            {
                if (_liveDirty) PublishLive();
                directory = await InspectAsync(_settings.Instances.AllPools, closing.Token);
                if (!closing.IsCancellationRequested && PaletteQuery.Parse(palette.Input.Text) is { CommandsMode: true } q && FleetSearch.IsAddress(q.Text))
                {
                    palette.RefreshItems();
                    if (pendingEnter == palette.Input.Text && FleetSearch.Find(directory, q.Text, _live.Launch.Pool).Any()) palette.InvokeSelected();
                }
            }
            catch (OperationCanceledException) { }
        }
        void TabsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => palette.RefreshItems();
        Tabs.CollectionChanged += TabsChanged;
        TrackInputWindow(_palette);
        if (initial.Length == 0) _palette.SetContext((floating ? "Enter: show floating" : $"Enter: switch tab · {HintFor("palette.openFloating")}: show floating")
            + (_settings.Tabs.ShowPickerNumbers ? " · @number: select a tab" : string.Empty));
        _palette.Closed += (_, _) =>
        {
            Tabs.CollectionChanged -= TabsChanged;
            palette.Input.TextChanged -= SearchChanged;
            closing.Cancel();
            closing.Dispose();
            if (ReferenceEquals(_palette, palette)) _palette = null;
            var dashboard = _settings.ViewFor(_viewId).Content == ViewContent.Dashboard;

            if (!dashboard)
            {
                RefocusOwner(owner);
            }
        };
    }

    private IReadOnlyList<PaletteItem> BuildPaletteItems(PaletteQuery query, TerminalTab? target, bool floating, NavigationPoint origin,
        IReadOnlyList<TerminalTab> selectionOrder, IReadOnlyList<TabHint> hints)
    {
        var scored = new List<(int Score, int Order, PaletteItem Item)>();
        var order = 0;

        if (query.CommandsMode)
        {
            // Only a complete hint gets a row. Keep the registered 1–9 commands for normal
            // searches, but never let one retarget a captured hint whose tab has closed.
            var hint = _commands.Find(TabHints.ActivateCommand)?.IsEnabled == true ? TabHints.Match(hints, query.Text) : null;
            var positional = hint?.PositionalCommand;
            if (hint is not null && Tabs.FirstOrDefault(t => t.Id == hint.TabId) is { } tab)
            {
                var direct = _keybindings.Bindings.Values.FirstOrDefault(b => hint.Text.Equals(TabHints.BoundHint(b), StringComparison.OrdinalIgnoreCase));
                scored.Add((int.MaxValue, order++, new PaletteItem
                {
                    Title = $"Switch to tab {hint.Text} — {tab.DisplayLabel}",
                    Detail = tab.Detail,
                    Hint = direct?.Keys.ToString() ?? (positional is null ? null : HintFor(positional)),
                    Glyph = "\u203A",
                    Invoke = () => ShowPresentationResult(Presentations.ShowNormally(hint.TabId)),
                }));
            }

            foreach (var command in _commands.All.OrderBy(c => c.Category).ThenBy(c => c.Title))
            {
                if (command.Id == positional || !ForCommandTarget(target, () => command.IsEnabled))
                {
                    continue;
                }

                var score = CommandSearch.Score(query.Text, command);
                if (score is null)
                {
                    continue;
                }

                var captured = command;
                scored.Add((score.Value, order++, new PaletteItem
                {
                    Title = command.Title,
                    Detail = command.Description ?? command.Category,
                    Hint = HintFor(command.Id == TabHints.ActivateCommand ? "tab.hints.pick" : command.Id),
                    Glyph = "\u203A",
                    Invoke = () => ForCommandTarget(target, () => _commands.TryExecute(captured.Id)),
                }));
            }
        }
        else
        {
            var aliasQuery = query.StateFilter?.StartsWith("alias:", StringComparison.OrdinalIgnoreCase) == true
                ? query.StateFilter[6..] : query.StateFilter;
            var aliasTarget = aliasQuery is null ? null : _addresses.Resolve(new TabSelector(Alias: aliasQuery)).TabId;
            var numbered = int.TryParse(query.StateFilter, out var number) && number > 0;
            if (query.StateFilter is null && query.ProjectFilter is null)
                foreach (var block in _blocks.Values.Where(b => b.Terminal is null))
                {
                    if (FuzzyMatcher.Score(query.Text, block.Title, block.AppId, block.Host, block.Directory) is not { } score) continue;
                    var source = _layout.Links.GetValueOrDefault(block.Id)?.Source;
                    var hint = source is not null ? $"Companion · {Block(source).Title}" : block.Host;
                    scored.Add((score + (block.Unread ? 75 : 0), order++, new PaletteItem
                    {
                        Title = block.Title, Detail = hint, Glyph = "◇", Hint = _layout.Page(block.Id).Hidden ? "Hidden" : null,
                        Invoke = () => RunBlock(block.Id, floating ? "float" : "focus"),
                        AlternateInvoke = () => RunBlock(block.Id, "float")
                    }));
                }
            for (var i = 0; i < selectionOrder.Count; i++)
            {
                var tab = selectionOrder[i];
                if (!Tabs.Contains(tab)) continue;
                if (numbered ? i + 1 != number : aliasTarget is not null ? tab.Id != aliasTarget : query.StateFilter is { } state && !tab.StateText.StartsWith(state, StringComparison.OrdinalIgnoreCase) && !tab.State.ToString().StartsWith(state, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (query.ProjectFilter is { } project && !tab.Project.Contains(project, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var score = FuzzyMatcher.Score(query.Text, tab.Alias, tab.Label, tab.Title, tab.SessionTitle, tab.Project, tab.WorkingDirectory, tab.Harness, tab.StateText);
                if (score is null)
                {
                    continue;
                }

                // Attention first when the query is empty; otherwise the match decides.
                var boost = query.Text.Length == 0 ? (tab.State is AgentState.Blocked or AgentState.Error ? 200 : tab.State == AgentState.Done && tab.Unread ? 100 : 0) : 0;
                if (tab.Alias is not null && query.Text.Equals(tab.Alias, StringComparison.OrdinalIgnoreCase)) boost += 1000;
                var captured = tab;
                scored.Add((score.Value + boost, order++, new PaletteItem
                {
                    Title = tab.DisplayLabel,
                    Number = _settings.Tabs.ShowPickerNumbers ? i + 1 : null,
                    Detail = string.IsNullOrEmpty(tab.Detail) ? tab.WorkingDirectory : $"{tab.Detail}  ·  {tab.WorkingDirectory}",
                    Hint = tab.ShortcutHint.Length > 0 ? tab.ShortcutHint : i < 9 ? HintFor($"tab.switchTo.{i + 1}") : null,
                    Dot = tab.StateBrush,
                    PreviewTab = tab,
                    Invoke = () => { if (floating) ShowPresentationResult(Presentations.ShowFloating(captured.Id, returnTo: origin)); else Presentations.ShowNormally(captured.Id); },
                    AlternateInvoke = () => ShowPresentationResult(Presentations.ShowFloating(captured.Id, returnTo: origin)),
                }));
            }
        }

        return scored.OrderByDescending(s => s.Score).ThenBy(s => s.Order).Select(s => s.Item).ToList();
    }

    private bool ForCommandTarget(TerminalTab? target, Func<bool> action)
    {
        var previous = _commandTarget;
        _commandTarget = target;
        try { return action(); }
        finally { _commandTarget = previous; }
    }

    private void RenameActiveTab()
    {
        if (TargetTab is not { } tab)
        {
            return;
        }

        _palette?.Close();
        var owner = CommandOwner();
        _palette = PaletteWindow.Prompt(owner, "Tab name — empty restores the automatic label", tab.UserLabel ?? string.Empty, text =>
        {
            RenameTab(tab, text);
        });
        _palette.Closed += (_, _) =>
        {
            _palette = null;
            RefocusOwner(owner);
        };
    }

    // --------------------------------------------------------- integrations

    private string AgentPath() => Terminal.ConPty.UserEnvironment.ToolPath(_settings.Compatibility.ReloadEnvironmentVariables);

    private void ConnectAi()
    {
        var owner = CommandOwner();
        var focus = Keyboard.FocusedElement;
        var dialog = new ConnectAiWindow(owner, AgentPath(), () => BlockControlEnabled && _endpoint?.Control != null);
        dialog.ShowDialog();
        RefocusOwner(owner, focus);
    }

    private void RunIntegration(string id, bool install)
    {
        try
        {
            var status = install ? IntegrationInstaller.Install(id) : IntegrationInstaller.Uninstall(id);
            if (status.Note is { } note && install && !status.Installed)
            {
                ShowStatusMessage($"{id}: not installed — {note}");
                return;
            }

            ShowStatusMessage(install
                ? $"{id}: installed {status.Path}{(status.FoundOn(AgentPath()) ? string.Empty : " (harness not found on PATH)")}"
                : $"{id}: removed from {status.Path}");
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowStatusMessage($"{id}: {e.Message}");
        }
    }

    private void ShowIntegrationStatus()
    {
        var path = AgentPath();
        var parts = IntegrationInstaller.Ids.Select(id =>
        {
            var s = IntegrationInstaller.Status(id);
            var state = s.Installed ? s.Current ? "installed" : "installed (outdated)" : "not installed";
            return $"{id}: {state}{(s.FoundOn(path) ? string.Empty : ", harness not on PATH")}{(s.Note is null ? string.Empty : $" ({s.Note})")}";
        });
        ShowStatusMessage($"{string.Join("  ·  ", parts)}  ·  endpoint {(_endpoint is { } ep ? ep.BaseUrl : "off")}");
    }

    private static void OpenFolder(string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException)
        {
            // Explorer refused; nothing to add.
        }
    }

    // ---------------------------------------------------------------- agents

    private void OnReport(IntegrationReport report)
    {
        if (_tabsById.TryGetValue(report.TabId, out var tab))
        {
            if (tab.Session is Hosting.RemoteSession) _live.Send(new("report", report.TabId, Report: report));
            else tab.ApplyReport(report);
        }
        else
        {
            _trace.Write($"report for unknown tab '{report.TabId}' from {report.Source} dropped");
        }
    }

    private void OnAttention(TerminalTab tab, AgentAttention attention)
    {
        if (_notifications is null || _replayingReport || _staged.Contains(tab) || _superseded)
        {
            return;
        }

        var kind = NotificationEvent.KindFor(attention.State);
        var message = attention.Message ?? kind switch
        {
            NotificationKind.Blocked => "Needs your input",
            NotificationKind.Error => "Reported an error",
            NotificationKind.Exited => "Process exited",
            _ => "Finished",
        };

        var e = new NotificationEvent(
            kind,
            tab.Id,
            tab.Label,
            tab.Harness,
            tab.IsAgent ? tab.Agent.Rules.DisplayName : null,
            tab.Project,
            tab.WorkingDirectory,
            message,
            attention.Message is null ? null : attention.Reason,
            attention.At,
            TabIsActive: ReferenceEquals(tab, FocusedTerminalTab),
            WindowIsFocused: ActiveTerminalWindow() is not null,
            CanAnswer: kind == NotificationKind.Blocked && tab.ReplyChannel is Core.Extensibility.ReplyChannel.Integration or Core.Extensibility.ReplyChannel.Keys);

        _notifications.Publish(e);
        RefreshAttention();
    }

    /// <summary>Recomputes the status-bar counts and the taskbar badge. Cheap; called from the heartbeat.</summary>
    private void RefreshAttention()
    {
        var counts = (Working: 0, Blocked: 0, Done: 0, Error: 0);
        foreach (var tab in Tabs)
        {
            switch (tab.State)
            {
                case AgentState.Working: counts.Working++; break;
                case AgentState.Blocked: counts.Blocked++; break;
                case AgentState.Error: counts.Error++; break;
                case AgentState.Done when tab.Unread: counts.Done++; break;
            }
        }

        if (counts == _counts)
        {
            return;
        }

        _counts = counts;

        var parts = new List<string>(3);
        if (counts.Working > 0) parts.Add($"\u25CF {counts.Working} working");
        if (counts.Blocked > 0) parts.Add($"\u25B2 {counts.Blocked} need{(counts.Blocked == 1 ? "s" : string.Empty)} you");
        if (counts.Error > 0) parts.Add($"\u2716 {counts.Error} error{(counts.Error == 1 ? string.Empty : "s")}");
        if (counts.Done > 0) parts.Add($"\u2713 {counts.Done} done");
        TxtAttention.Text = string.Join("   ", parts);
        TxtAttention.ToolTip = $"{TxtAttention.Text}\nJump to attention  {HintFor("tab.jumpToAttention")}";
        TxtAttention.Foreground = (Brush)FindResource(counts.Error > 0 ? "State.Disconnected" : counts.Blocked > 0 ? "State.Warning" : counts.Done > 0 ? "State.Success" : "Text.Support");

        _notifications?.UpdateBadge(counts.Blocked + counts.Error + counts.Done, counts.Blocked > 0, counts.Error > 0);
    }

    /// <summary>Blocked or errored first (after the current tab, wrapping), then finished-unseen.</summary>
    private void JumpToAttention() => JumpWaiting(direction: 1, blockedOnly: false, doneOnly: false, "Nothing needs you");

    /// <summary>
    /// Goes to a tab that waits for the user (§12.16): by default the one that has waited
    /// longest (<c>attention.order: age</c>), else the next in strip order. Blocked and error
    /// tabs come before unseen-done ones. Returns false when nothing waits.
    /// </summary>
    internal bool JumpWaiting(int direction, bool blockedOnly, bool doneOnly, string? nothingMessage = null, bool? floating = null)
    {
        var waiting = Tabs.Select((t, i) => new HerdOrdering.Waiting(t.Id, t.State, t.Unread, t.Agent.AttentionSince, i)).ToList();
        var currentIndex = TargetTab is { } active ? Tabs.IndexOf(active) : -1;
        var target = HerdOrdering.NextWaiting(waiting, currentIndex, _settings.Attention.ByAge, direction, blockedOnly, doneOnly);
        if (target is null)
        {
            if (nothingMessage is not null)
            {
                ShowStatusMessage(nothingMessage);
            }

            return false;
        }

        if (floating ?? _settings.Attention.Presentation.Equals("floating", StringComparison.OrdinalIgnoreCase))
        {
            ShowPresentationResult(Presentations.ShowFloating(Tabs[target.Index].Id));
            return true;
        }
        Navigation.BeginAttention();
        _attentionNavigation = true;
        try { ActiveTab = Tabs[target.Index]; }
        finally { _attentionNavigation = false; }
        return true;
    }
    /// <summary>A toast's Allow / Deny (12.17): answers the tab through its reply channel; false when it has none.</summary>
    private bool AnswerTabById(string tabId, bool approve)
    {
        if (!_tabsById.TryGetValue(tabId, out var tab))
        {
            return false;
        }

        var taken = tab.Answer(approve);
        ShowStatusMessage(taken ? $"{(approve ? "Approved" : "Denied")} in {tab.Label}" : $"{tab.Label}: no one-key answer for this harness");
        return taken;
    }

    private void FocusTabById(string tabId)
    {
        if (_tabsById.TryGetValue(tabId, out var tab))
        {
            if (_settings.Notifications.OpenMode.Equals("floating", StringComparison.OrdinalIgnoreCase))
            {
                ShowPresentationResult(Presentations.ShowFloating(tab.Id));
                return;
            }
            if (_settings.Notifications.OpenMode.Equals("preview", StringComparison.OrdinalIgnoreCase))
            {
                OpenTerminalPreview(tab, keyboard: true);
                return;
            }
            Navigation.BeginAttention();
            _attentionNavigation = true;
            try { Presentations.ShowNormally(tab.Id); }
            finally { _attentionNavigation = false; }
        }
    }

    private void FloatTabById(string tabId) => ShowPresentationResult(Presentations.ShowFloating(tabId));

    /// <summary>Whether the user can see the active tab: it is showing and the window has the foreground.</summary>
    private void UpdateViewed()
    {
        ScheduleFloatFocusCheck();
        var focused = FocusedTerminalTab;
        if (FloatForOwner(ActiveTerminalWindow()) is { } presentation)
        {
            presentation.Active = ReferenceEquals(presentation.Panel.Tab, focused);
            presentation.WasFocused |= presentation.Active;
        }
        foreach (var tab in Tabs)
        {
            var viewed = ReferenceEquals(tab, focused);
            tab.SetViewed(viewed);
            if (viewed)
            {
                _notifications?.Viewed(tab.Id);
            }
        }

        if (!ReferenceEquals(focused, _reportedFocusedTab))
        {
            _reportedFocusedTab = focused;
            _shell?.RaiseFocusedTabChanged(focused);
        }

        RefreshAttention();
    }

    // ---------------------------------------------------------------- status

    private DispatcherTimer? _statusMessageTimer;
    private bool _keepStatusOnReload;

    /// <summary>
    /// Shows a line in the status bar's detail slot for a few seconds, then restores the
    /// working directory. When the layout has no status bar (Zen), the line goes to an
    /// in-window toast instead — a message nobody can see is not a message.
    /// </summary>
    internal void ShowStatusMessage(string message) => ShowStatusMessage(message, keepOnReload: false);

    private void ShowStatusMessage(string message, bool keepOnReload)
    {
        _keepStatusOnReload = keepOnReload;
        if (!_statusVisible)
        {
            _notifications?.Announce(message);
        }

        TxtMessage.Text = message;
        RollbackAction.Visibility = Visibility.Collapsed;

        _statusMessageTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(8) };
        _statusMessageTimer.Stop();
        _statusMessageTimer.Tick -= OnStatusMessageExpired;
        _statusMessageTimer.Tick += OnStatusMessageExpired;
        _statusMessageTimer.Start();
        UpdateDetailSlot();
        _trace.Write($"status: {message}");
    }

    private void OnStatusMessageExpired(object? sender, EventArgs e)
    {
        _statusMessageTimer?.Stop();
        UpdateDetailSlot();
    }

    /// <summary>The status bar's middle slot shows one thing: a hovered link, else a message, else the working directory.</summary>
    private void UpdateDetailSlot()
    {
        var link = _hoverLink is not null;
        var message = _statusMessageTimer?.IsEnabled == true;
        LinkHintPanel.Visibility = link ? Visibility.Visible : Visibility.Collapsed;
        MessageSlot.Visibility = !link && message ? Visibility.Visible : Visibility.Collapsed;
        TxtDetail.Visibility = !link && !message ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Attention_Click(object sender, MouseButtonEventArgs e)
    {
        JumpToAttention();
        e.Handled = true;
    }
}
