using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Hosting;
using OverShell.App.Overlay;
using OverShell.App.Terminal;
using OverShell.App.Terminal.Hyperlinks;
using OverShell.App.Terminal.WindowsTerminal;
using OverShell.Config;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private ProfileCatalog _catalog;
    private readonly DispatcherTimer _statusTimer;
    internal Diagnostics.InteractionProbe Timings { get; } = new();
    private readonly ShortcutRouter _shortcuts;
    private readonly TerminalTextProbe _textProbe = new();
    private TerminalTab? _activeTab;
    private OverlayHost? _overlay;
    private readonly Input.ClipboardWorkQueue _clipboardWork = new();
    private readonly Input.TransferFileStore _transferFiles = new(Core.AppPaths.ClipboardDir);
    internal Func<bool, Input.TransferContent> ClipboardReader { get; set; }
    internal Task ClipboardIdle => _clipboardWork.Completion;

    // Link hover: any pointer movement over the terminal looks up the text underneath —
    // the same as Windows Terminal, which underlines on plain hover and needs Ctrl only to
    // follow. Probes are serialised and coalesced, and skipped while the pointer stays in
    // the cell (or on the link) it last asked about and nothing has been printed since, so
    // a resting or slowly moving mouse costs nothing. The last *resolved* result also lets
    // a click be decided without another probe.
    private TerminalMouseEvent? _hoverPending;
    private TerminalMouseEvent? _lastPointer;
    private (Point Point, LinkHit? Link, long Timestamp, long OutputVersion)? _lastResolved;
    private (Point Origin, Size Cell)? _cellGrid;
    private bool _hoverBusy;
    private bool _controlDown;
    private TerminalTab? _hoverTab;
    private string? _hoverLink;
    private IReadOnlyList<Rect> _hoverRects = [];

    // Ctrl+click whose target is not yet known: the button messages are held back while
    // the text under the pointer is read, then either dropped (a link opened) or handed to
    // the terminal after all, in order (a selection starts a few milliseconds late).
    private readonly List<TerminalMouseEvent> _heldMouse = [];
    private DispatcherTimer? _heldMouseTimeout;
    private bool _clickPending;
    private bool _swallowNextLeftUp;

    // The native window has no CS_DBLCLKS: the second press of a double-click arrives as an
    // ordinary button-down, so repeats of the same link within the double-click interval
    // are one gesture.
    private (string Url, long Timestamp)? _lastOpened;

    /// <summary>A hover result older than this is re-checked at click time rather than trusted.</summary>
    private static readonly TimeSpan HoverFreshness = TimeSpan.FromMilliseconds(300);

    /// <summary>A pointer that stays put is looked at again no more often than this.</summary>
    private static readonly TimeSpan HoverRefresh = TimeSpan.FromMilliseconds(150);

    internal MainWindow(LiveClient client, Core.Modes.WorkspacePackages packages, Core.Shelf.SavedWork[]? savedWork = null, Core.Settings.SessionSnapshot? historyWindow = null)
    {
        _live = client;
        _handoff = client.Welcome.Ticket;
        _incoming = client.Launch.MoveTicket is not null;
        _plugins = packages.Modes.Plugins;
        ClipboardReader = asFiles => Clipboard.GetDataObject() is { } data
            ? Input.TerminalClipboard.Read(data, _transferFiles, asFiles)
            : Input.TransferContent.Empty;
        // Settings, rules, persisted labels and the integration endpoint come first: the
        // first tab's child process needs the endpoint's variables in its environment.
        InitializeHerd();
        Timings.Configure(_settings.Performance);
        _catalog = ProfileCatalog.Load(_settings.Profiles, Core.AppPaths.ConfigRoot);
        _trace.Write($"profiles: {_catalog.Location.Source} via {_catalog.Location.Origin} · {_catalog.SettingsPath ?? "generated profiles"} · default {_catalog.DefaultProfile?.Name}");
        foreach (var problem in _catalog.Diagnostics) _trace.Write($"profiles: {problem}");

        // Before the first tab, so a restored terminal opens in the palette's colours rather than flashing its own.
        TerminalTab.PaletteScheme = _settings.PaletteTerminalColors ? PaletteSchemeFor(Chrome.ThemeManager.Palette) : null;

        InitializeComponent();
        DataContext = this;

        _shortcuts = new ShortcutRouter(this);
        RegisterCommands();
        LoadKeybindings();
        WireRouter();
        InitializeViews();
        InitializeDepth();
        InitializeFind();
        InitializeFontZoom();
        InitializeTearOff();
        InitializeNavigation();
        InitializeQuickAccess();
        InitializeFloating();
        InitializeTabCreation();
        InitializeBlocks(packages.Apps);
        InitializeSmartOpen();
        InitializeProjects();
        InitializeWorkspaces();
        InitializeSession(client.Launch.RestoreUpgrade != null ? historyWindow : null);
        InitializeExtensions();
        InitializeModes(packages);
        InitializePlugins();
        InitializeInstances();

        // The saved session, else a single terminal — panes and extra tabs are opt-in.
        var initialView = RestoreLive() ?? (savedWork is { Length: > 0 } ? OpenSavedGroup(savedWork) : RestoreOrOpenDefault(historyWindow));
        ApplyView(initialView);
        WatchConfiguration();
        InitializeProfiles();

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Tick += (_, _) => TickLive();
        _statusTimer.Start();

        StateChanged += (_, _) => SyncMaximizeState();
        SourceInitialized += (_, _) =>
        {
            ApplyBackdrop();
            WindowChromeInterop.HookNcActivate(this);
            HookSettingChange();
            _shell?.RaiseReady();
        };

        // The frame-extension margins are physical pixels, so they have to be
        // recomputed whenever the window lands on a monitor with a different scale;
        // the caption icon picks its frame by device pixels too.
        DpiChanged += (_, _) => { ApplyBackdrop(); Chrome.AppIcon.Apply(CaptionIcon, CaptionIconDip); };
        SourceInitialized += (_, _) => Chrome.AppIcon.Apply(CaptionIcon, CaptionIconDip);

        // Anything drawn over the terminal is positioned in screen pixels and goes stale
        // the moment the window moves; the hover it belongs to is cheap to re-establish.
        LocationChanged += (_, _) => ClearLinkHover();
        SizeChanged += (_, _) => ClearLinkHover();
        Deactivated += (_, _) => ClearLinkHover();

        // "Viewed" means the active tab in a foreground window; Done clears only then. The body's
        // opacity follows the activation too (12.24): translucent in the active window, the theme's
        // own background in an inactive one.
        Activated += (_, _) => { UpdateViewed(); ApplyBodyOpacity(); };
        Deactivated += (_, _) => { UpdateViewed(); ApplyBodyOpacity(); };

        Loaded += (_, _) =>
        {
            SyncMaximizeState();
            InitializeNotifications();
            UpdateViewed();
            ActiveTab?.Surface.Focus();
            if (_catalog.ElevationNotice is { } notice) ShowStatusMessage(notice);
        };
    }

    public ObservableCollection<TerminalTab> Tabs { get; } = [];

    public ProfileCatalog Catalog => _catalog;

    public TerminalTab? ActiveTab
    {
        get => _activeTab;
        internal set
        {
            if (!_renderingBlocks && !_closingBlocks && value is { Detached: false } && _layout.Find(value.Id) is { } page)
            {
                if (ComplexLayout)
                {
                    ShowBlock(value.Id, true);
                    return;
                }
                _page = page;
                _focusedBlock = value.Id;
            }
            if (!_movingPresentation && value is not null)
            {
                if (value.Floating) ReleaseFloat(value, returnFocus: false);
                if (!value.Detached)
                    foreach (var entry in _floats.Where(e => ReferenceEquals(e.Owner, this)).ToArray()) ReleaseFloat(entry.Panel.Tab, returnFocus: false);
            }
            if (ReferenceEquals(_activeTab, value))
            {
                if (value is not null && IsActive) value.Surface.Focus();
                return;
            }

            using var timing = IsLoaded && value is not null ? Timings.Begin(Core.Extensibility.Interaction.TabSwitch) : default;

            // A detached tab is looked at in its own window; the main host keeps what it has.
            if (value is { Detached: true } detached)
            {
                VisitTab(detached);
                if (_tearOffs.FirstOrDefault(w => ReferenceEquals(w.Tab, detached)) is { } host)
                {
                    if (host.WindowState == WindowState.Minimized) host.WindowState = WindowState.Normal;
                    host.Activate();
                }
                return;
            }

            ClearLinkHover();

            if (_activeTab is not null)
            {
                _activeTab.IsActive = false;
            }

            _activeTab = value;
            VisitTab(value);

            if (_activeTab is not null)
            {
                _activeTab.IsActive = true;
                Title = WindowTitle(_activeTab);
                _tabStrip.EnsureVisible(_activeTab);
            }

            // An open find bar searches whatever the window shows.
            _findBar?.Retarget(_activeTab);
            _shell?.RaiseActiveTabChanged(_activeTab);
            if (!_renderingBlocks) NoteTabFocus(_activeTab?.Id);

            Raise();
            UpdateViewed();
            UpdateStatus();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // ------------------------------------------------------------ tab model

    internal TerminalTab AddTab(TerminalProfile profile, bool activate, string? preamble = null, IReadOnlyDictionary<string, string>? extra = null, string? namingId = null, string? userLabel = null, ColorScheme? scheme = null,
        Core.Tabs.TabLifetime? lifetime = null, bool oneShot = false, Action<TerminalTab>? initialize = null, string? processCommandLine = null, LiveTab? live = null,
        TabBirth? birth = null, ReviewedLaunch? reviewed = null, string? literalDirectory = null)
    {
        if (Tabs.Any(t => string.Equals(t.NamingId, namingId, StringComparison.OrdinalIgnoreCase))) namingId = null;
        var tab = new TerminalTab(profile, scheme ?? _catalog.SchemeFor(profile), Dispatcher, _agents, userLabel, preamble, namingId, lifetime, oneShot,
            processCommandLine, live, CanResumePrograms && birth?.Controlled != true, reviewed, literalDirectory);
        tab.Group = birth?.Group ?? live?.Saved.Group;
        if (tab.Session is RemoteSession session) session.Describe = () => DescribeLive(tab);
        tab.Exited += (_, _) =>
        {
            NoteExited(tab);
            if (Tabs.Contains(tab) && tab.Lifetime.ShouldClose(tab.ExitCode)) CloseTab(tab, transferred: false);
        };
        tab.LabelInputsChanged += _ => RefreshTabLabels();

        // Extension state restored with the tab, before any extension hears of it.
        if (extra is not null)
        {
            foreach (var (key, value) in extra)
            {
                tab.Properties[key] = value;
            }
        }

        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TerminalTab.Label) or nameof(TerminalTab.Group) or nameof(TerminalTab.SessionId) or
                nameof(TerminalTab.WorkingDirectory) or nameof(TerminalTab.Alias) or nameof(TerminalTab.State) or nameof(TerminalTab.IsFocused) or
                nameof(TerminalTab.Detached) or nameof(TerminalTab.FontSize) or nameof(TerminalTab.Lifetime) or nameof(TerminalTab.Unread)) _liveDirty = true;
            if (e.PropertyName == nameof(TerminalTab.Group) && !_editingOrder) _shell?.RaiseTabOrderChanged();
            if (!_editingOrder && e.PropertyName is nameof(TerminalTab.Group) or nameof(TerminalTab.UserLabel) &&
                _layout.Find(tab.Id) is { } changedPage)
                TabEvent(changedPage, e.PropertyName == nameof(TerminalTab.Group) ? "grouped" : "renamed", "edit");
            if (e.PropertyName == nameof(TerminalTab.SessionId))
            {
                _serverUrls.Remove(tab.Id);
                tab.TakeLocalServer();
                Dispatcher.BeginInvoke(() => SyncBlockSession(tab), DispatcherPriority.Background);
            }
            if (e.PropertyName is nameof(TerminalTab.Group) or nameof(TerminalTab.Label) or nameof(TerminalTab.State) or nameof(TerminalTab.Unread) &&
                !_buildingBlocks && !_renderingBlocks && _blocks.ContainsKey(tab.Id) && ComplexLayout) QueueBlockHeaders();
            if (e.PropertyName == nameof(TerminalTab.Label) && ReferenceEquals(tab, ActiveTab))
            {
                Title = WindowTitle(tab);
            }
        };
        tab.AttentionRequested += OnAttention;
        tab.FirstPromptAbandoned += t => ShowStatusMessage($"{t.Label}: the first prompt was not delivered - the agent never became idle");
        tab.DeliveryReceipt += (bridge, receipt) => MessageQueue.Receipt(tab.Id, receipt.SessionId, bridge, receipt.Id, receipt.Status, DateTimeOffset.Now);
        tab.InputFailed += (t, error) => ShowStatusMessage($"{t.Label}: {error}");
        tab.AttentionRequested += (t, a) => _shell?.RaiseAttention(t, a);
        tab.StateChanged += (t, transition) =>
        {
            RecordEvent(t, "state");
            RefreshAttention();
            _shell?.RaiseStateChanged(t, transition);
        };

        // Faithful previews acquire their own demand; only the legacy dashboard
        // needs plain-text snapshots for every tab from the start.
        tab.ScreenWatched = DashboardNeedsText(tab);

        Tabs.Insert(birth?.Index ?? Tabs.Count, tab);
        RefreshTabLabels();
        _tabsById[tab.Id] = tab;
        RegisterTerminalBlock(tab, birth);
        initialize?.Invoke(tab);
        TerminalHost.Children.Add(tab.View);
        if (!_buildingBlocks && birth is { Reason: not ("restore" or "workspace") })
            TabEvent(_layout.Page(tab.Id), "opened", birth.Reason, birth.Controlled);
        // The surface was created at the configured opacity; the window it lands in may be inactive.
        tab.Surface.BackgroundOpacity = TerminalFactory.BodyOpacityFor(IsActive);

        if (activate)
        {
            if (_batchDepth != 0) ShowBlock(tab.Id, true);
            else ActiveTab = tab;
        }

        // A tab opened in the background is not being looked at; say so now rather than at the next activation.
        UpdateViewed();
        _shell?.RaiseTabOpened(tab);
        RecordEvent(tab, live == null ? "opened" : "attached");

        if (Tabs.Count == 1)
        {
            ScheduleLinkSelfProbe(tab);
            Diagnostics.Spikes.Schedule(this, tab);
            Diagnostics.HerdSelfTest.Schedule(this, tab);
        }

        return tab;
    }

    internal void CloseTab(TerminalTab tab)
    {
        if (ReviewTabClose(tab)) CloseTab(tab, transferred: false);
    }

    private void CloseTab(TerminalTab tab, bool transferred)
    {
        var wasComplex = ComplexLayout;
        ReleaseFloatsUsing(tab);
        var releasedFloat = ReleaseFloat(tab, returnFocus: false);
        var floatingReturn = releasedFloat?.HadFocus == true ? releasedFloat.Origin : null;
        if (ReferenceEquals(_terminalPreview?.Tab, tab) || ReferenceEquals(_hoverPreviewTab, tab)) CloseTerminalPreview();
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        // A detached tab comes home first, so one path tears the view down.
        if (tab.Detached)
        {
            Attach(tab);
        }

        if (!transferred && _layout.Find(tab.Id) is { Root.Stack.Length: 1 } closingPage)
            TabEvent(closingPage, "closed", "close");
        // Remembered while its directory and session id are still readable.
        if (!transferred)
        {
            RememberClosed(tab);
            if (tab.Session is RemoteSession { Requested: true }) _live.Send(new("close", tab.Id));
        }
        _findBar.Forget(tab);
        _terminalSearch.Forget(tab.TerminalHwnd);
        RecordEvent(tab, transferred ? "moved" : "closed");
        _endpoint?.Control?.Runs.Forget(tab.Id);
        RecentCommands.Forget(tab.Id);
        CommandBlocks?.Refresh();
        _endpoint?.Commands.Forget(tab.Id);
        _shell?.RaiseTabClosed(tab);
        _navigationHistory.Forget(tab.Id);
        ForgetQuickAccess(tab);

        // Dispose first: it suppresses further input, so the focus and key messages
        // generated while the HwndHost is unloaded can't reach a closed pseudoconsole.
        tab.Dispose();

        Tabs.RemoveAt(index);
        RefreshTabLabels();
        _tabsById.Remove(tab.Id);
        if (MessageQueue.PendingCount != 0) MessageQueue.Pump(DateTimeOffset.Now);
        _notifications?.Viewed(tab.Id);
        if (tab.View.Parent is Panel panel) panel.Children.Remove(tab.View);
        ForgetBlock(tab.Id);

        if (_buildingBlocks) return;
        if (wasComplex && _blocks.Count > 0)
        {
            RenderBlocks(_focusedBlock);
            RefreshAttention();
            return;
        }

        if (Tabs.Count == 0)
        {
            Close();
            return;
        }

        if (ReferenceEquals(tab, ActiveTab))
        {
            // The nearest tab that still lives in this window; detached ones have their own.
            var next = Tabs.Where(t => !t.Detached).OrderBy(t => Math.Abs(Tabs.IndexOf(t) - index)).FirstOrDefault() ?? Tabs[Math.Min(index, Tabs.Count - 1)];
            var previousNavigation = _attentionNavigation;
            _attentionNavigation = true;
            try { if (next.Detached) Attach(next); else ActiveTab = next; }
            finally { _attentionNavigation = previousNavigation; }
        }

        RefreshAttention();
        if (floatingReturn is not null && Tabs.Count > 0) Navigation.Restore(floatingReturn);
    }

    private void ActivateRelative(int delta)
    {
        if (ComplexLayout) { SelectStripPage(delta, relative: true); return; }
        if (TargetTab is not { } current || Tabs.Count < 2)
        {
            return;
        }

        // The order the strip shows, so "next" is the tab to the right of this one.
        var order = DisplayOrder;
        var index = (order.IndexOf(current) + delta + order.Count) % order.Count;
        ActiveTab = order[index];
    }

    /// <summary>
    /// The tabs in the order the strip and the list draw them: grouped, groups in the order their
    /// first tab appears, tabs within a group in the collection's order - what the strip's
    /// <c>ListCollectionView</c> with a <c>Group</c> description produces. <c>tab.next</c>,
    /// <c>tab.previous</c> and <c>Alt+N</c> count along this, not along the raw collection, so a
    /// grouped strip is walked as the eye reads it.
    /// </summary>
    internal List<TerminalTab> DisplayOrder => Core.Tabs.TabPlacement.Display(Tabs, t => t.Group).ToList();

    // ------------------------------------------------------------- commands

    private void WireRouter()
    {
        var router = _shortcuts;

        // Hand-delivering Tab and the arrow keys is only necessary — and only correct —
        // when the focused element is a native child HWND (DESIGN.md §7.2c).
        router.ForwardNavigationKeys = () =>
            FocusedTerminalTab?.Surface.Capabilities.HasFlag(SurfaceCapabilities.NativeHwnd) == true;

        // Hovering previews the link under the pointer; Ctrl turns the pointer into a hand
        // and Ctrl+click opens it.
        router.TerminalMouse = OnTerminalMouse;
        router.PointerLeftTerminal = OnPointerLeftTerminal;
        router.ControlPressed = OnControlPressed;
        router.ControlReleased = OnControlReleased;

        // Every chord goes through keybindings.jsonc → command; nothing is hard-coded here.
        router.Chord = OnChord;
        router.TerminalKey = hwnd => TabForTerminalHwnd(hwnd)?.ShellCommands.TakeBack();
        router.InputInterrupted = () => { CancelKeyMode(); CancelSequence(); };

        // Classic console behaviour: right-click copies a selection, else pastes — in the
        // main window's terminal or in a tear-off's.
        router.ApplicationOwnsMouse = hwnd => TabForTerminalHwnd(hwnd)?.MouseTracking == true;
        router.RightClick = hwnd =>
        {
            var tab = TabForTerminalHwnd(hwnd);
            if (tab is null)
            {
                return false;
            }

            if (!Copy(tab))
            {
                Paste(tab);
            }

            return true;
        };
    }

    internal bool RouteRightButtonForDiagnostics(nint hwnd, bool pressed, bool shift = false) =>
        _shortcuts.RouteForDiagnostics(new MSG { hwnd = hwnd, message = pressed ? 0x0204 : 0x0205, wParam = shift ? 4 : 0 });

    internal bool RouteHintKeyForDiagnostics(nint hwnd, Key key, bool repeat = false, bool released = false) =>
        _shortcuts.RouteForDiagnostics(new MSG { hwnd = hwnd, message = released ? 0x0101 : 0x0100,
            wParam = KeyInterop.VirtualKeyFromKey(key), lParam = repeat ? 0x40000000 : 0 });

    /// <returns>True when a selection existed and was copied.</returns>
    private bool Copy() => Copy(TargetTab);

    private bool Copy(TerminalTab? tab)
    {
        var selection = tab?.SelectedText();
        if (string.IsNullOrEmpty(selection))
        {
            return false;
        }

        QueueClipboard(async () =>
        {
            await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(selection); return true; });
        });
        return true;
    }

    private void Paste() => Paste(TargetTab);

    private void Paste(TerminalTab? tab, bool asFiles = false)
    {
        if (tab is null)
        {
            return;
        }

        QueueClipboard(async () =>
        {
            var content = await Input.ClipboardAccess.RetryAsync(() => ClipboardReader(asFiles));
            if (Tabs.Contains(tab))
            {
                DeliverTransfer(tab, content);
            }
        });
    }

    internal void DeliverTransfer(TerminalTab tab, Input.TransferContent content)
    {
        if (!tab.AcceptsInput || content.IsEmpty) return;
        tab.ShellCommands.TakeBack();
        if (content.Text.Length > 0 && Core.Input.TerminalPaste.Warning(content.Text, tab.SupportsMultilineDraft) is { } reason)
        {
            var revision = tab.ShellCommands.Revision;
            var session = tab.SessionId;
            var brackets = tab.SupportsMultilineDraft;
            var review = new Chrome.InputReviewWindow(Window.GetWindow(tab.View) ?? this, tab, Core.Input.TerminalPaste.Encode(content.Text, false).ReplaceLineEndings("\n"), reason, paste: true);
            if (!review.ConfirmPaste()) return;
            if (!Tabs.Contains(tab) || !tab.AcceptsInput || revision != tab.ShellCommands.Revision || session != tab.SessionId || brackets != tab.SupportsMultilineDraft)
            {
                ShowStatusMessage("The destination changed. Paste again when ready.");
                return;
            }
        }
        content.Deliver(tab.Paste, tab.SendText, tab.PasteFiles);
    }

    private void QueueClipboard(Func<Task> action) => _clipboardWork.Enqueue(action, e =>
    {
        ShowStatusMessage($"Clipboard: {e.Message}");
        _trace.Write($"clipboard: {e.GetType().Name}: {e.Message}");
    });

    // ------------------------------------------------------------ hyperlinks

    /// <summary>
    /// Hovering over the terminal underlines the link under the pointer and shows its
    /// target in the status bar; holding Ctrl turns the pointer into a hand; Ctrl+click
    /// opens it instead of starting a selection — unless the application has claimed the
    /// mouse (vim, tmux…), in which case every click is its business and no hints are
    /// shown. A plain click on a link starts a selection, as it always has.
    /// <para>
    /// The text is read back through UI Automation on a worker thread, so a click cannot
    /// be decided synchronously unless a fresh hover probe already answered for this
    /// pointer — the common case, since the pointer got there by moving. Otherwise the
    /// button messages are held back while a probe runs, and either dropped (link opened)
    /// or redelivered to the terminal in order (selection starts a few milliseconds late).
    /// Nothing is ever guessed.
    /// </para>
    /// </summary>
    private bool OnTerminalMouse(TerminalMouseEvent e)
    {
        // MK_CONTROL on the message is the truth for that instant — including a Ctrl that
        // went down while the pointer was over some other window, which no key message told
        // us about.
        _controlDown = e.Control;

        if (_clickPending)
        {
            // Keep the sequence intact until the decision is made.
            _heldMouse.Add(e);
            return true;
        }

        switch (e.Kind)
        {
            case TerminalMouseKind.LeftDown or TerminalMouseKind.LeftDoubleClick:
                if (_stages.Count > 0 && TabForTerminalHwnd(e.Hwnd) is { InPane: true } pane) PaneInput(pane.Id, true);
                if (!e.Control || TabForTerminalHwnd(e.Hwnd) is not { MouseTracking: false } tab)
                {
                    return false;
                }

                if (_lastResolved is { } resolved && Stopwatch.GetElapsedTime(resolved.Timestamp) < HoverFreshness)
                {
                    // The terminal's own rectangles for the link hover found: a press inside
                    // them is a press on that link, wherever the pointer drifted since.
                    if (resolved.Link is { } known && known.Rects.Any(r => r.Contains(e.ScreenPoint)))
                    {
                        _swallowNextLeftUp = true;
                        LinkTrace($"click {e.ScreenPoint} -> on hovered link {known.Match.Url}");
                        OpenLinkOnce(known.Match.Url, tab, e.Shift);
                        return true;
                    }

                    // Hover looked at exactly this point and found nothing: an ordinary click.
                    if (resolved.Link is null && resolved.Point == e.ScreenPoint)
                    {
                        LinkTrace($"click {e.ScreenPoint} -> pass-through (hover found no link here)");
                        return false;
                    }
                }

                BeginHeldClick(tab, e);
                return true;

            case TerminalMouseKind.LeftUp:
                if (!_swallowNextLeftUp)
                {
                    return false;
                }

                _swallowNextLeftUp = false;
                return true;

            default:
                // A drag that began with a swallowed press stays swallowed: the terminal never
                // learned of the press, so it must not see the drag either.
                if (_swallowNextLeftUp && e.LeftButtonDown)
                {
                    return true;
                }

                _lastPointer = e;

                if (e.LeftButtonDown || TabForTerminalHwnd(e.Hwnd) is not { MouseTracking: false })
                {
                    // A selection is being dragged, or the application owns the mouse.
                    ClearLinkHover();
                }
                else
                {
                    QueueHoverProbe(e);
                }

                if (_hoverTab is { } hovered)
                {
                    UpdatePointer(hovered);
                }

                return false;
        }
    }

    /// <summary>
    /// Ctrl went down: the pointer becomes a hand if it is on a link, and a pointer that has
    /// been resting on the terminal is looked at again in case output moved underneath it.
    /// </summary>
    private void OnControlPressed()
    {
        _controlDown = true;

        if (_hoverTab is { } hovered)
        {
            UpdatePointer(hovered);
        }

        if (_shortcuts.PointerOverTerminal && _lastPointer is { LeftButtonDown: false } pointer && TabForTerminalHwnd(pointer.Hwnd) is { MouseTracking: false })
        {
            QueueHoverProbe(pointer with { Control = true });
        }
    }

    /// <summary>Ctrl went up: the hand goes; the underline stays for as long as the pointer does.</summary>
    private void OnControlReleased()
    {
        _controlDown = false;
        _shell?.RaiseControlReleased();

        if (_hoverTab is { } hovered)
        {
            UpdatePointer(hovered);
        }
    }

    private void OnPointerLeftTerminal()
    {
        _lastPointer = null;
        ClearLinkHover();
    }

    private void QueueHoverProbe(TerminalMouseEvent e)
    {
        _hoverPending = e;
        if (!_hoverBusy)
        {
            _ = RunHoverProbeAsync();
        }
    }

    private async Task RunHoverProbeAsync()
    {
        _hoverBusy = true;
        try
        {
            while (_hoverPending is { } e && TabForTerminalHwnd(e.Hwnd) is { } tab)
            {
                _hoverPending = null;

                if (!ShouldProbe(tab, e.ScreenPoint))
                {
                    continue;
                }

                var version = tab.OutputVersion;
                var started = Stopwatch.GetTimestamp();
                var result = await _textProbe.ProbeAsync(e.Hwnd, e.ScreenPoint, tab.Grid.Columns, tab.ResolveLink);
                LinkTrace($"hover {e.ScreenPoint} -> {Describe(result)} in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");

                // The tab may have gone, or its window, while the probe was running.
                if (!Tabs.Contains(tab) || (!tab.Detached && !tab.Floating && !tab.InPane && !ReferenceEquals(tab, ActiveTab)))
                {
                    break;
                }

                if (result?.CellGrid is { } grid)
                {
                    _cellGrid = grid;
                }

                _lastResolved = (e.ScreenPoint, result?.Link, Stopwatch.GetTimestamp(), version);
                SetLinkHover(tab, result?.Link);
            }
        }
        finally
        {
            _hoverBusy = false;
        }
    }

    /// <summary>
    /// Whether the text under <paramref name="point"/> could differ from the last answer:
    /// something was printed since, the answer is old, or the pointer crossed into another
    /// cell that is not part of the link it was on.
    /// </summary>
    private bool ShouldProbe(TerminalTab tab, Point point)
    {
        if (_lastResolved is not { } last)
        {
            return true;
        }

        if (last.OutputVersion != tab.OutputVersion || Stopwatch.GetElapsedTime(last.Timestamp) > HoverRefresh)
        {
            return true;
        }

        if (last.Link is { } link && link.Rects.Any(r => r.Contains(point)))
        {
            return false;
        }

        return _cellGrid is not { } grid || CellAt(grid, point) != CellAt(grid, last.Point);
    }

    private static (int Column, int Row) CellAt((Point Origin, Size Cell) grid, Point point) =>
        ((int)Math.Floor((point.X - grid.Origin.X) / grid.Cell.Width),
         (int)Math.Floor((point.Y - grid.Origin.Y) / grid.Cell.Height));

    /// <summary>
    /// Output arrived while the pointer rests on the terminal: what is underneath it may have
    /// scrolled. Called from the status timer, so at most twice a second, and only while the
    /// pointer really is still where we last saw it — a pointer that left the window without
    /// telling us (it happens) must not grow a phantom underline.
    /// </summary>
    private void RefreshRestingHover(TerminalTab tab)
    {
        if (!IsActive || _hoverBusy || tab.MouseTracking ||
            _lastPointer is not { LeftButtonDown: false } pointer ||
            _lastResolved is not { } last || last.OutputVersion == tab.OutputVersion ||
            ShortcutRouter.CursorPosition() != pointer.ScreenPoint)
        {
            return;
        }

        QueueHoverProbe(pointer);
    }

    // ------------------------------------------------------ held Ctrl+click

    private void BeginHeldClick(TerminalTab tab, TerminalMouseEvent down)
    {
        _clickPending = true;
        _heldMouse.Clear();
        _heldMouse.Add(down);

        // Fail open: if the probe never answers, the terminal gets its click after all.
        _heldMouseTimeout ??= new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(300) };
        _heldMouseTimeout.Tick -= OnHeldClickTimeout;
        _heldMouseTimeout.Tick += OnHeldClickTimeout;
        _heldMouseTimeout.Stop();
        _heldMouseTimeout.Start();

        LinkTrace($"click {down.ScreenPoint} -> no fresh hover answer here; holding");
        _ = ResolveHeldClickAsync(tab, down);
    }

    private async Task ResolveHeldClickAsync(TerminalTab tab, TerminalMouseEvent down)
    {
        ProbeResult? result = null;
        var started = Stopwatch.GetTimestamp();
        try
        {
            result = await _textProbe.ProbeAsync(down.Hwnd, down.ScreenPoint, tab.Grid.Columns, tab.ResolveLink);
        }
        finally
        {
            LinkTrace($"click {down.ScreenPoint} -> {Describe(result)} in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
            FinishHeldClick(tab, result?.Link);
        }
    }

    private void OnHeldClickTimeout(object? sender, EventArgs e)
    {
        LinkTrace("click -> probe timed out");
        FinishHeldClick(null, null);
    }

    private void FinishHeldClick(TerminalTab? tab, LinkHit? link)
    {
        if (!_clickPending)
        {
            return;
        }

        _clickPending = false;
        _heldMouseTimeout?.Stop();

        var held = _heldMouse.ToArray();
        _heldMouse.Clear();

        if (link is not null && tab is not null)
        {
            // Dropped on purpose: the terminal never learns a click happened. If the
            // release has not arrived yet it must be swallowed when it does.
            _swallowNextLeftUp = !held.Any(m => m.Kind == TerminalMouseKind.LeftUp);
            _lastResolved = (held[0].ScreenPoint, link, Stopwatch.GetTimestamp(), tab.OutputVersion);
            SetLinkHover(tab, link);
            LinkTrace($"click -> opened {link.Match.Url}; {held.Length} held message(s) dropped");
            OpenLinkOnce(link.Match.Url, tab, held[0].Shift);
            return;
        }

        LinkTrace($"click -> no link; {held.Length} held message(s) redelivered to the terminal");
        foreach (var message in held)
        {
            ShortcutRouter.Redeliver(message);
        }
    }

    /// <summary>Opens a link unless the same one was opened within the double-click interval.</summary>
    private void OpenLinkOnce(string url, TerminalTab tab, bool beside)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastOpened is { } last &&
            string.Equals(last.Url, url, StringComparison.Ordinal) &&
            Stopwatch.GetElapsedTime(last.Timestamp, now) < ShortcutRouter.DoubleClickTime)
        {
            LinkTrace("click -> repeat within double-click time; not opened again");
            return;
        }

        _lastOpened = (url, now);
        if (Uri.TryCreate(url, UriKind.Absolute, out var link) && link.Scheme is "ftp" or "mailto") OpenLink(url);
        else
        {
            var args = new System.Text.Json.Nodes.JsonObject { ["source"] = tab.Id, ["target"] = url };
            if (beside) args["presentation"] = new System.Text.Json.Nodes.JsonObject { ["mode"] = "split" };
            Dispatcher.BeginInvoke(() => NotifyBlockResult(BlockRequest("smart", args)));
        }
    }

    // -------------------------------------------------------------- hover UI

    private void SetLinkHover(TerminalTab tab, LinkHit? link)
    {
        var url = link?.Match.Url;
        var rects = link?.Rects ?? [];

        if (_hoverTab is not null && !ReferenceEquals(_hoverTab, tab))
        {
            _hoverTab.Surface.Pointer = TerminalPointer.Default;
        }

        _hoverTab = tab;

        if (!string.Equals(_hoverLink, url, StringComparison.Ordinal))
        {
            _hoverLink = url;
            TxtLinkHint.Text = url ?? string.Empty;
            UpdateDetailSlot();
        }

        UpdatePointer(tab);

        if (_hoverRects.SequenceEqual(rects))
        {
            return;
        }

        _hoverRects = rects;

        if (rects.Count == 0 || link is null)
        {
            _overlay?.HideOverlay();
            return;
        }

        // The terminal's own colour for that text when it is uniform, else the scheme's.
        var brush = link.Foreground is { } color ? new SolidColorBrush(color) : tab.Foreground;
        if (brush.CanFreeze)
        {
            brush.Freeze();
        }

        // Every rect is one row of cells, so its height is the cell height; the row's width
        // over the grid's column count is the cell width (never the text length — a row
        // with wide glyphs has fewer characters than cells).
        var cell = CellSize(tab, link);
        var underline = tab.Surface.GetUnderline(cell, link.FontFamily);

        var owner = Window.GetWindow(tab.View) ?? this;
        if (_overlay is null || !ReferenceEquals(_overlay.Owner, owner))
        {
            _overlay?.Close();
            var overlay = new OverlayHost(owner);
            overlay.Closed += (_, _) => { if (ReferenceEquals(_overlay, overlay)) _overlay = null; };
            _overlay = overlay;
        }
        _overlay.ShowUnderline(rects, brush, underline);
    }

    private static Size CellSize(TerminalTab tab, LinkHit link)
    {
        var columns = tab.Grid.Columns > 0 ? tab.Grid.Columns : link.Text.Rows[link.Text.HitRow].Length;
        return new Size(
            columns > 0 ? link.Text.HitRowBounds.Width / columns : 0,
            link.Rects.Count > 0 ? link.Rects[0].Height : link.Text.HitRowBounds.Height);
    }

    /// <summary>A hand only when there is a link under the pointer *and* Ctrl would follow it.</summary>
    private void UpdatePointer(TerminalTab tab) =>
        tab.Surface.Pointer = _hoverLink is not null && _controlDown ? TerminalPointer.Hand : TerminalPointer.Default;

    private void ClearLinkHover()
    {
        _hoverPending = null;
        _lastResolved = null;
        _cellGrid = null;

        if (_hoverTab is { } tab)
        {
            SetLinkHover(tab, null);
            _hoverTab = null;
        }
    }

    /// <summary>Hands a URL to the shell's default handler. Only schemes that name something openable.</summary>
    private static void OpenLink(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri))
        {
            return;
        }

        if (uri.Scheme is not ("http" or "https" or "ftp" or "file" or "mailto"))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or System.IO.FileNotFoundException)
        {
            // No handler registered, or the target is gone. Not worth a dialog.
        }
    }

    private static string Describe(ProbeResult? result)
    {
        if (result?.Text is not { } t)
        {
            return result is null ? "hit=none" : "hit=none (below last row)";
        }

        var text = $"hit=row {t.HitRow}/{t.Rows.Count} offset {t.Offset} row-len {t.Rows[t.HitRow].Length} " +
                   $"row-rect=[{t.HitRowBounds.X},{t.HitRowBounds.Y} {t.HitRowBounds.Width}x{t.HitRowBounds.Height}]" +
                   (t.TruncatedAbove || t.TruncatedBelow ? " truncated" : string.Empty);

        if (result.Link is not { } link)
        {
            return text + " link=none";
        }

        var rects = string.Join(" ", link.Rects.Select(r => $"[{r.X},{r.Y} {r.Width}x{r.Height}]"));
        var color = link.Foreground is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "mixed";
        return $"{text} link={link.Match.Url} span={link.Match.Start}+{link.Match.Length} rects={rects} fg={color} font='{link.FontFamily}'";
    }

    /// <summary>
    /// Set <c>OVERSHELL_TRACE_LINKS=1</c> to log every hover and click resolution to
    /// <c>%TEMP%\overshell-links.log</c>, and to run a self-test against the first tab a
    /// moment after it is ready: a full probe of the banner row as if its first word were
    /// a link, which exercises the text walk, the terminal-side search and geometry, the
    /// colour and font attributes, the renderer-metric reconstruction, and the overlay —
    /// all without anyone touching the mouse.
    /// </summary>
    private static readonly bool LinkTraceEnabled =
        Environment.GetEnvironmentVariable("OVERSHELL_TRACE_LINKS") == "1";

    private static void LinkTrace(string message)
    {
        if (!LinkTraceEnabled)
        {
            return;
        }

        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "overshell-links.log"),
                $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}");
        }
        catch
        {
            // Tracing must never break input handling.
        }
    }

    private void ScheduleLinkSelfProbe(TerminalTab tab)
    {
        if (!LinkTraceEnabled)
        {
            return;
        }

        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1500) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();

            if (!ReferenceEquals(tab, ActiveTab) || !tab.View.IsVisible)
            {
                LinkTrace("self-probe skipped: tab not visible");
                return;
            }

            // The first text row, a few cells in — where the shell's banner sits.
            var origin = tab.View.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(tab.View);
            var point = new Point(origin.X + (60 * dpi.DpiScaleX), origin.Y + (10 * dpi.DpiScaleY));
            var hwnd = FindTerminalHwnd(tab.View);

            // Treat the first word of the line as a link, so every downstream step runs.
            static LinkMatch? FirstWordAsLink(string line, int offset)
            {
                var length = line.TrimEnd().IndexOf(' ');
                length = length < 0 ? line.TrimEnd().Length : length;
                return length > 0 && offset < length ? new LinkMatch("https://overshell.invalid/self-test", 0, length) : null;
            }

            var started = Stopwatch.GetTimestamp();
            var result = hwnd == 0 ? null : await _textProbe.ProbeAsync(hwnd, point, tab.Grid.Columns, FirstWordAsLink);
            var elapsed = Stopwatch.GetElapsedTime(started);

            LinkTrace($"self-probe: hwnd=0x{hwnd:X} {Describe(result)} grid={tab.Grid.Columns}x{tab.Grid.Rows} in {elapsed.TotalMilliseconds:F1} ms" +
                      (result?.Text is null ? string.Empty : $"; line='{result.Text.Line.TrimEnd()}'") +
                      (result?.CellGrid is { } g ? $"; cell-grid origin=({g.Origin.X},{g.Origin.Y}) cell={g.Cell.Width:F2}x{g.Cell.Height:F2}" : string.Empty));

            // The empty area below the last row: no text, but the lattice must still come back,
            // or the hover throttle has nothing to work with on a fresh shell.
            var below = hwnd == 0 ? null : await _textProbe.ProbeAsync(hwnd, new Point(point.X, origin.Y + (400 * dpi.DpiScaleY)), tab.Grid.Columns, FirstWordAsLink);
            LinkTrace($"self-probe below last row: {Describe(below)}" +
                      (below?.CellGrid is { } bg ? $"; cell-grid cell={bg.Cell.Width:F2}x{bg.Cell.Height:F2}" : "; NO cell grid"));

            if (result?.Link is not { } link)
            {
                return;
            }

            if (tab.Surface is WindowsTerminalSurface wt)
            {
                var metrics = wt.DescribeFontMetrics(link.FontFamily);
                var cell = CellSize(tab, link);
                var underline = tab.Surface.GetUnderline(cell, link.FontFamily);
                LinkTrace(metrics is null
                    ? "self-test metrics: font not resolved"
                    : $"self-test metrics: family='{metrics.Family}' predicted cell {metrics.CellWidth}x{metrics.CellHeight} observed {cell.Width:F2}x{cell.Height:F2} " +
                      $"baseline {metrics.Baseline} underline top {metrics.UnderlineTop} thickness {metrics.UnderlineThickness} -> {(underline is null ? "REJECTED (fallback bar)" : "accepted")}");
            }

            var focusBefore = ShortcutRouter.FocusedWindow();
            SetLinkHover(tab, link);
            var focusAfter = ShortcutRouter.FocusedWindow();

            LinkTrace($"self-test overlay: {_overlay?.Describe() ?? "no overlay"}; " +
                      $"focus before=0x{focusBefore:X} after=0x{focusAfter:X} terminal=0x{hwnd:X} " +
                      $"{(focusBefore == focusAfter ? "unchanged" : "CHANGED")}");

            await Task.Delay(1500);
            ClearLinkHover();
            LinkTrace($"self-test overlay hidden: {_overlay?.Describe() ?? "no overlay"}");
        };
        timer.Start();
    }

    internal static nint FindTerminalHwnd(DependencyObject root)
    {
        if (root is HwndHost host)
        {
            return host.Handle;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindTerminalHwnd(VisualTreeHelper.GetChild(root, i));
            if (found != 0)
            {
                return found;
            }
        }

        return 0;
    }

    private void NewTab(TerminalProfile? profile, Core.Tabs.TabPosition? position = null)
    {
        if (profile is not null)
        {
            var tab = AddTab(profile, activate: true, birth: PlanBirth(profile, new() { Position = position }, "new"));
            PresentNewTab(tab);
        }
    }

    private void PresentNewTab(TerminalTab tab)
    {
        if (_settings.ViewFor(_viewId).Content != ViewContent.Terminal) ApplyView("terminal");
        var fromSecondary = _tearOffs.Any(w => w.IsActive) || _blockWindows.Values.Any(w => w.IsActive);
        BringToFront();
        if (fromSecondary) WindowChromeInterop.ActivateLocal(this);
        Dispatcher.BeginInvoke(() => { if (IsActive && ReferenceEquals(ActiveTab, tab)) tab.Surface.Focus(); }, DispatcherPriority.ApplicationIdle);
    }
    /// <summary>
    /// A new tab of the same profile in the same directory and group, placed right after
    /// <paramref name="source"/> - the shell's current directory as OverShell knows it
    /// (OSC 7 / 9;9, or the process probe), not the profile's starting directory.
    /// </summary>
    internal TerminalTab DuplicateTab(TerminalTab source, Core.Tabs.TabPosition? position = null, bool activate = true, string? label = null, string? group = null)
    {
        var profile = source.Profile;
        if (!string.IsNullOrWhiteSpace(source.WorkingDirectory) && Directory.Exists(source.WorkingDirectory))
        {
            profile = profile with { StartingDirectory = source.WorkingDirectory };
        }

        var adjacent = TabPage(source.Id) is { IsTab: true } page && (group == null || group.Trim() == (PageGroup(page) ?? ""));
        var request = new Core.Extensibility.TabRequest(Label: label, Activate: activate, Group: group)
            { Position = position ?? (adjacent ? new(After: source.Id) : new("end")) };
        var birth = PlanBirth(profile, request, "duplicate", source.Id);
        return AddTab(profile, activate, userLabel: label, scheme: source.Scheme, birth: birth);
    }

    // -------------------------------------------------------- event handlers

    private void ShowTabOverflowMenu(Button button)
    {
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("ShellContextMenu"),
            PlacementTarget = button,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        foreach (var id in new[] { "palette.tabs", "tab.new", "tab.newWithProfile", "tab.reopenClosed", "session.history" })
        {
            if (_commands.Find(id) is not { } command) continue;
            var item = new MenuItem
            {
                Header = command.Title,
                Tag = command.Id,
                InputGestureText = HintFor(command.Id) ?? string.Empty,
                Style = (Style)FindResource("ShellMenuItem"),
                IsEnabled = command.IsEnabled,
            };
            item.Click += (_, _) =>
            {
                // Close the menu before a palette or a new native terminal takes focus.
                menu.IsOpen = false;
                Dispatcher.BeginInvoke(() => _commands.TryExecute(command.Id), DispatcherPriority.Input);
            };
            menu.Items.Add(item);
        }
        OpenButtonMenu(button, menu);
    }

    private void ShowProfilesMenu(Button button)
    {
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("ShellContextMenu"),
            PlacementTarget = button,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };

        var itemStyle = (Style)FindResource("ShellMenuItem");

        foreach (var profile in _catalog.Profiles)
        {
            var item = new MenuItem
            {
                Header = ProfileTitle(profile),
                Style = itemStyle,
                DataContext = new MenuAccent(TabAccent.For(profile.Id)),
                InputGestureText = profile.Id == _catalog.DefaultProfile?.Id ? "default" : HintFor(ProfileCommandId(profile)) ?? string.Empty,
                ToolTip = $"{profile.CommandLine}\n{profile.Id}",
            };

            var id = profile.Id;
            item.Click += (_, _) =>
            {
                menu.IsOpen = false;
                Dispatcher.BeginInvoke(() => OpenProfileTab(id), DispatcherPriority.Input);
            };
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator { Style = (Style)FindResource("MenuSeparator") });
        var search = new MenuItem { Header = "Search profiles…", Style = itemStyle, InputGestureText = HintFor("tab.newWithProfile") ?? string.Empty };
        search.Click += (_, _) =>
        {
            menu.IsOpen = false;
            Dispatcher.BeginInvoke(OpenProfilePicker, DispatcherPriority.Input);
        };
        menu.Items.Add(search);
        menu.Items.Add(new Separator { Style = (Style)FindResource("MenuSeparator") });
        foreach (var id in new[] { "app.choose", "modes.choose", "app.manage", "smart.open", "block.beside", "companion.choose", "block.choose", "block.split.right", "block.split.below", "app.saveLayout", "block.help" })
        {
            if (_commands.Find(id) is not { } cmd) continue;
            var item = new MenuItem { Header = cmd.Title, InputGestureText = HintFor(id) ?? string.Empty, Style = itemStyle };
            item.Click += (_, _) => { menu.IsOpen = false; Dispatcher.BeginInvoke(() => _commands.TryExecute(id), DispatcherPriority.Input); };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator { Style = (Style)FindResource("MenuSeparator") });
        var source = new MenuItem { Header = $"Source: {_catalog.Location.Source}" + (_catalog.Diagnostics.Count > 0 ? $" ({_catalog.Diagnostics.Count} diagnostics)" : string.Empty), Style = itemStyle, ToolTip = ProfileSourceDescription };
        source.Click += (_, _) => ShowStatusMessage(ProfileSourceDescription);
        menu.Items.Add(source);

        OpenButtonMenu(button, menu);
    }

    internal static void OpenButtonMenu(Button button, ContextMenu menu)
    {
        button.ContextMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(button.ContextMenu, menu)) button.ClearValue(ContextMenuProperty);
        };
        menu.IsOpen = true;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        if (WindowState == WindowState.Maximized)
        {
            // Restore under the cursor, the way every native title bar behaves.
            var cursor = e.GetPosition(this);
            var ratio = ActualWidth > 0 ? cursor.X / ActualWidth : 0.5;

            WindowState = WindowState.Normal;

            var screen = PointToScreen(cursor);
            Left = screen.X - (RestoreBounds.Width * ratio);
            Top = screen.Y - (e.GetPosition(this).Y / 2);
        }

        DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        // Defer the actual close before Closing handlers return borrowed
        // surfaces. Cancelling the question must leave the workspace intact.
        if (!_preserveHost && _handoff is null && !ConfirmClose()) { e.Cancel = true; return; }
        // Closing handlers return borrowed surfaces before OnClosed publishes
        // the final live snapshot. Remember the presentation that preceded them.
        foreach (var entry in _floats) _pendingLiveFloats[entry.Panel.Tab.Id] = entry.Capture();
        base.OnClosing(e);
        if (e.Cancel && _pendingLiveFloats.Count > 0)
        {
            if (_palette is { IsVisible: true } prompt) prompt.Closed += (_, _) => RestoreLiveFloats();
            else RestoreLiveFloats();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closingBlocks = true;
        _workspaceLifetime.Cancel();
        _modeKeys?.Dispose();
        _appKeys?.Dispose();
        CloseTerminalPreview();
        _statusTimer.Stop();
        _recoveryAttempt?.Cancel();
        Timings.Dispose();
        _reloadTimer?.Stop();
        _configWatcher?.Dispose();
        StopProfiles();

        // The session is written while the tabs are still alive, so their directories and
        // session ids are the real ones; "closed" tells the next start this was a clean end.
        if (_preserveHost && !_superseded) PublishLive();
        if (!_superseded && _handoff is null) SaveSession(force: true, reason: _preserveHost ? null : SessionCloseReason.Closed);

        CloseFloats(returnFocus: false);
        DisposeBlocks();
        CloseTearOffs();
        _shortcuts.Dispose();
        _palette?.Close();
        _explain?.Close();
        _about?.Close();
        _notifications?.Dispose();
        _endpoint?.Dispose();
        if (!_superseded) ForgetEndpointFile();

        // Two passes on purpose: WPF unloads every HwndHost during shutdown and each one
        // generates focus traffic, so all tabs must stop accepting input before any of
        // them starts closing pipes.
        foreach (var tab in Tabs)
        {
            tab.SuppressInput();
        }

        foreach (var tab in Tabs)
        {
            tab.Dispose();
        }

        // Closed releases extension-owned files (notably the herd log) before the
        // host removes a temporary instance's state directory.
        base.OnClosed(e);
        _live.Finish(_preserveHost || _handoff is not null);
    }

    // --------------------------------------------------------------- chrome

    /// <summary>
    /// Applies the system backdrop and swaps the chrome brushes to match. If the
    /// backdrop is unavailable — old build, transparency effects switched off, DWM
    /// refusing — we fall back to the fully opaque chrome rather than rendering a
    /// washed-out translucent tint over nothing.
    /// </summary>
    private void ApplyBackdrop()
    {
        // The bands follow the layout: a slim caption without tabs, no status band in Zen.
        var top = CaptionHeight;
        var bottom = _statusVisible ? (double)FindResource("Metrics.StatusBarHeight") : 0;

        var composed = Terminal.TerminalFactory.Composition.Enabled;
        var active = WindowChromeInterop.Apply(this, WindowChromeInterop.Resolve(), top, bottom, wholeClient: composed);

        // A composed terminal body (12.20) is translucent over whatever WPF leaves unpainted
        // beneath it, so the host paints nothing under the terminal: WPF cannot repaint under a
        // child HWND, and anything painted there before the child covered it would stay as a
        // ghost. The views' margin ring carries the tab's background at the body's opacity.
        if (composed && active)
        {
            TerminalHost.Background = Brushes.Transparent;
            TerminalBodyTint.BorderThickness = TerminalTab.BodyRing((double)FindResource("Metrics.TerminalScrollBarWidth"));
            TerminalBodyTint.Visibility = Visibility.Visible;
            ApplyBodyOpacity();
        }
        else
        {
            TerminalBodyTint.Visibility = Visibility.Collapsed;
            if (TerminalHost.ReadLocalValue(Panel.BackgroundProperty) is Brush)
            {
                TerminalHost.SetBinding(Panel.BackgroundProperty, new Binding("ActiveTab.Background") { FallbackValue = FindResource("Surface.Base") });
            }
        }

        // With no backdrop the composition target is opaque, so the root has to paint
        // the base surface itself — otherwise the window renders flat black.
        WindowRoot.Background = active ? Brushes.Transparent : (Brush)FindResource("Surface.Base");

        // The caption's chrome: its own background, or - while a translucent body shows through the
        // modern active tab - a shape with that tab cut out (UpdateCaptionCut). The strip's edge
        // fades are the chrome either way.
        _captionChrome = (Brush)FindResource(active ? "Surface.ChromeTranslucent" : "Surface.Chrome");
        TitleBarSurface.Background = _captionChrome;
        _tabStrip.EdgeFadeBrush = CaptionBrush;
        _captionCut = null;
        UpdateCaptionCut();
        StatusBarSurface.Background = (Brush)FindResource(
            active ? "Surface.StatusTranslucent" : "Surface.Chrome");

        // Side panels go glass where the style asks for it - only over a composed body, the one case
        // in which the backdrop is extended under the whole client area; anywhere else a translucent
        // brush would show whatever WPF left there.
        var glassSides = composed && active && TryFindResource("Chrome.GlassSidePanels") is true;
        LeftPanel.SetResourceReference(Panel.BackgroundProperty, glassSides ? "Surface.ChromeTranslucent" : "Surface.Chrome");
        RightPanel.SetResourceReference(Panel.BackgroundProperty, glassSides ? "Surface.ChromeTranslucent" : "Surface.Chrome");

        // The sidebar paints the panel's opaque chrome itself, as it always has, and nothing over glass.
        _sidebar.SetResourceReference(BackgroundProperty, glassSides ? "Transparent" : "Surface.Chrome");

        // ClearType cannot be applied over a transparent surface; asking for it anyway
        // produces colour fringing. Be explicit rather than relying on WPF's fallback.
        TextOptions.SetTextRenderingMode(
            this,
            active ? TextRenderingMode.Grayscale : TextRenderingMode.ClearType);
    }

    /// <summary>
    /// Puts every terminal this window hosts, and the margin ring, at the opacity the window's
    /// activation calls for (§12.24): the configured one while the window is active, the unfocused
    /// one otherwise. Windows paints acrylic for the active window only; behind an inactive window
    /// it paints a flat grey, and a translucent body over that read as a grey terminal. Called on
    /// Activated/Deactivated, when a tab arrives (opened or re-attached), and when the settings
    /// change. Tear-offs do the same for their own window.
    /// </summary>
    internal void ApplyBodyOpacity()
    {
        if (!TerminalFactory.Composition.Enabled)
        {
            return;
        }

        var opacity = TerminalFactory.BodyOpacityFor(IsActive);
        TerminalBodyTint.Opacity = opacity;
        BodyOpacity = opacity;

        // An opacity change is no layout pass: the caption's cut is re-judged here (opaque, no cut).
        UpdateCaptionCut();

        // The context bar is the top of the terminal: it is as translucent as the body below it.
        ContextTopBackground.Opacity = opacity;
        foreach (var tab in Tabs)
        {
            if (!tab.Detached && !tab.Floating)
            {
                tab.Surface.BackgroundOpacity = opacity;
            }
        }
    }

    /// <summary>
    /// Toggling "Transparency effects" in Settings broadcasts WM_SETTINGCHANGE.
    /// Re-applying keeps the chrome correct without needing a restart.
    /// </summary>
    private void HookSettingChange()
    {
        const int WmSettingChange = 0x001A;
        const int WmDwmCompositionChanged = 0x031E;
        const int WmDwmColorizationColorChanged = 0x0320;
        const int WmSysColorChange = 0x0015;

        if (PresentationSource.FromVisual(this) is not HwndSource source)
        {
            return;
        }

        source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg is WmSettingChange or WmDwmCompositionChanged)
            {
                Dispatcher.BeginInvoke(ApplyBackdrop, DispatcherPriority.Background);
            }

            // Dark/light flipped ("ImmersiveColorSet"), or the accent changed: the theme
            // follows Windows live when settings.theme/accent say "system".
            if (msg is WmDwmColorizationColorChanged or WmSysColorChange || (msg == WmSettingChange && lParam != IntPtr.Zero && Marshal.PtrToStringUni(lParam) is "ImmersiveColorSet"))
            {
                Dispatcher.BeginInvoke(() =>
                {
                    // The pair's other side, or the new Windows accent; a preview in the picker stays a preview.
                    _trace.Write("theme: Windows changed");
                    ApplyAppearance(_previewPalette);
                }, DispatcherPriority.Background);
            }

            return IntPtr.Zero;
        });
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void SyncMaximizeState()
    {
        var maximized = WindowState == WindowState.Maximized;

        BtnMaximize.Content = maximized ? "\uE923" : "\uE922";
        BtnMaximize.ToolTip = maximized ? "Restore" : "Maximize";

        // A maximized WindowChrome window overhangs the work area by its resize border.
        // Derive the compensation from the system metric rather than hard-coding it, so
        // it stays correct across DPI and theme changes.
        var resize = SystemParameters.WindowResizeBorderThickness;
        WindowRoot.Margin = maximized
            ? new Thickness(resize.Left, resize.Top, resize.Right, resize.Bottom)
            : default;

        WindowRoot.BorderThickness = maximized ? default : new Thickness(1);
    }

    /// <summary>The window's one heartbeat, twice a second: status text, exit detection, agent timers, hover refresh.</summary>
    private void UpdateStatus()
    {
        TrackPaneFocus();
        DetectServers();
        if (!ReferenceEquals(FocusedTerminalTab, _reportedFocusedTab)) UpdateViewed();
        var now = DateTimeOffset.Now;
        if (_sequences is not null)
        {
            ExpireSequences(now);
            _shell.RaiseHeartbeat(now);
        }

        // Only a tab that actually started can have died. The PTY starts on a background
        // thread, so a plain !IsRunning check would fire on every healthy new tab.
        foreach (var tab in Tabs.ToArray())
        {
            if (!tab.IsConnected) continue;
            if (tab.HasStarted && !tab.IsRunning)
            {
                tab.NotifyExited();
            }

            tab.Heartbeat(now);
        }

        TickComposer(now);
        RefreshAttention();
        RefreshViews(now);
        TickSession(now);

        if (ActiveTab is not { } active)
        {
            TxtGrid.Text = _focusedBlock is { } id && _blocks.TryGetValue(id, out var block) ? block.Title : string.Empty;
            return;
        }

        var (columns, rows) = active.Grid;
        var tabCount = ComplexLayout ? $"   ·   {_blocks.Count} blocks" : Tabs.Count == 1 ? string.Empty : $"   ·   {Tabs.Count} tabs";
        TxtGrid.Text = $"{columns}\u00d7{rows}{tabCount}";

        RefreshRestingHover(active);
    }

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property ?? string.Empty));

    /// <summary>Binding shim so the menu item template can show a profile's accent dot.</summary>
    private sealed record MenuAccent(System.Windows.Media.Brush Accent);
}
