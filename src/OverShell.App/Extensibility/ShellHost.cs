using System.Windows;
using System.Windows.Threading;
using OverShell.Core.Agents;
using OverShell.Core.Commands;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;
using OverShell.Core.Notifications;
using OverShell.Core.Settings;
using OverShell.App.Chrome;
using OverShell.Core.Search;

namespace OverShell.App.Extensibility;

/// <summary>
/// The window as extensions see it (DESIGN.md §12.16): <see cref="IShell"/> over
/// <see cref="MainWindow"/>. Everything an extension may do goes through here, so what the
/// window exposes to features is one deliberate surface rather than its internals - and
/// so a script host can offer the same surface later.
/// </summary>
internal sealed class ShellHost : IShell, IKeyBindings, IHostUi
{
    private readonly MainWindow _window;
    private readonly List<Keybinding> _extensionDefaults = [];
    private readonly KeyBindingLayers _defaultLayers = new();
    private readonly Core.Tabs.TabBadges _badges;

    public ShellHost(MainWindow window)
    {
        _window = window;
        _badges = new Core.Tabs.TabBadges(id => Find(id) is not null);
        _badges.Changed += (id, badge) => { if (Find(id) is TerminalTab tab) tab.SetBadge(badge); };
        _defaultLayers.Changed += () => _window.RefreshExtensionKeys();
        _window.Tabs.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is not null && e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Move)
                foreach (TerminalTab tab in e.OldItems) _badges.Forget(tab.Id);
            if (!_window.EditingOrder) RaiseTabOrderChanged();
        };
    }

    // ----------------------------------------------------------------- IShell

    public IReadOnlyList<ITab> Tabs => _window.Tabs;
    public bool IsConnected => _window.HostConnected;

    public IReadOnlyList<ITab> DisplayOrder => _window.DisplayOrder;
    public event Action? TabOrderChanged;
    internal void RaiseTabOrderChanged()
    {
        _window.Strip.SynchronizeOrder(_window.DisplayOrder);
        TabOrderChanged?.Invoke();
    }
    public Core.Tabs.ITabBadges Badges => _badges;

    public ITab? ActiveTab => _window.ActiveTab;

    public ITab? TargetTab => _window.TargetTab;

    public Core.Tabs.INavigationService Navigation => _window.Navigation;
    public Core.Tabs.ITabAddressing Addresses => _window.Addresses;
    public Core.Tabs.ITabPresentations Presentations => _window.Presentations;
    public IInstanceDirectory Instances => _window;
    public ISavedWorkLibrary SavedWork => _window;
    public IInteractionMetrics Performance => _window.Timings.Metrics;
    public Core.Tabs.TabActionResult SetLifetime(string tabId, Core.Tabs.TabLifetime lifetime) => _window.SetTabLifetime(tabId, lifetime);
    public ITab? FocusedTab => _window.FocusedTerminalTab;
    public event Action<ITab?>? FocusedTabChanged;
    internal void RaiseFocusedTabChanged(ITab? tab) => FocusedTabChanged?.Invoke(tab);

    public ITab? Find(string tabId) => _window.Tabs.FirstOrDefault(t => string.Equals(t.Id, tabId, StringComparison.OrdinalIgnoreCase));

    public event Action<ITab>? TabOpened;

    public event Action<ITab>? TabClosed;

    public event Action<ITab?>? ActiveTabChanged;

    public event Action<ITab, AgentTransition>? TabStateChanged;

    public event Action<ITab, AgentAttention>? TabAttention;

    public event Action<DateTimeOffset>? Heartbeat;

    public event Action? SettingsChanged;

    public event Action? Ready;

    public bool IsReady { get; private set; }

    internal void RaiseReady()
    {
        IsReady = true;
        Ready?.Invoke();
    }

    public CommandRegistry Commands => _window.Commands;

    public IKeyBindings Keys => this;

    public AppSettings Settings => _window.CurrentSettings;

    public IReadOnlyCollection<AgentRuleSet> AgentRules => _window.Rules.All;

    public T ExtensionSettings<T>(string extensionId) where T : class, new()
    {
        var bound = Settings.ExtensionSettings<T>(extensionId, out var problem);
        if (problem is not null)
        {
            Trace($"settings: extensions.{extensionId}: {problem}; using defaults");
        }

        return bound;
    }

    public IHostUi Ui => this;

    public string ViewId => _window.ViewId;

    public bool SidebarVisible => _window.SidebarVisible;

    public bool DashboardVisible => _window.DashboardVisible;

    public IReadOnlyList<ITab> SidebarOrder => _window.SidebarOrder;

    private TerminalTab? _cursor;

    public ITab? Cursor => _cursor;

    public void SetCursor(ITab? tab)
    {
        if (ReferenceEquals(_cursor, tab))
        {
            return;
        }

        using var timing = _window.DashboardVisible && tab is not null && _cursor is not null
            ? _window.Timings.Begin(Interaction.DashboardNavigation) : default;
        if (_cursor is not null)
        {
            _cursor.IsCursor = false;
        }

        _cursor = tab as TerminalTab;
        if (_cursor is not null)
        {
            _cursor.IsCursor = true;
            if (_window.DashboardVisible) _window.DashboardView.EnsureVisible(_cursor);
        }
    }

    public void ShowView(string viewId) => _window.ShowViewById(viewId);
    public Core.Blocks.IBlocks Blocks => _window;

    public ITab? OpenTab(TabRequest request) => _window.OpenTabFor(request);
    public Core.Tabs.TabActionResult MoveTab(string tabId, Core.Tabs.TabPosition position) => _window.RepositionTab(tabId, position);
    public ITab? OpenTab(TabRequest request, out string? error) => _window.OpenTabFor(request, out error);

    public void Activate(ITab tab)
    {
        if (tab is TerminalTab t)
        {
            _window.ActiveTab = t;
        }
    }

    public void Close(ITab tab)
    {
        if (tab is TerminalTab t)
        {
            _window.CloseTab(t);
        }
    }

    public void Trace(string message) => _window.Trace.Write(message);

    public Func<NotificationEvent, bool>? NotificationFilter { get; set; }

    public void TabPropertiesChanged(ITab tab)
    {
        if (tab is TerminalTab t)
        {
            t.PropertiesChanged();
            _window.SaveSessionSoon();
        }
    }
    public void Post(Action action) => _window.Dispatcher.BeginInvoke(action, DispatcherPriority.Normal);

    // ------------------------------------------------------- IKeyBindings

    public string? HintFor(string commandId) => _window.HintFor(commandId);

    public IReadOnlyList<RuntimeBinding> Runtime => _window.RuntimeShortcuts;
    public RuntimeBindingResult Assign(string tabId, Keybinding binding, bool global = false) => _window.AssignRuntimeShortcut(tabId, binding, global);
    public bool Remove(Guid registrationId) => _window.RemoveRuntimeShortcut(registrationId);

    public void AddDefaults(IEnumerable<Keybinding> bindings) => _extensionDefaults.AddRange(bindings);

    public IKeyBindingLayer CreateDefaultLayer(string owner) => _defaultLayers.Create(owner);
    public KeyMode EnterMode(IEnumerable<Keybinding> bindings, Action? closed = null, TimeSpan? timeout = null) => _window.EnterKeyMode(bindings, closed, timeout);
    public event Action? ModeEntered;
    internal void RaiseModeEntered() => ModeEntered?.Invoke();

    public KeybindingMap Map => _window.Keybindings;
    public event Action? MapChanged;
    internal void RaiseKeyMapChanged() => MapChanged?.Invoke();

    public IReadOnlyList<KeyChord> Pending => _window.PendingChords;

    public event Action<IReadOnlyList<KeyChord>>? PendingChanged;

    internal void RaisePendingChanged(IReadOnlyList<KeyChord> pending) => PendingChanged?.Invoke(pending);

    public event Action? ControlReleased;

    internal void RaiseControlReleased() => ControlReleased?.Invoke();

    private readonly List<(Func<bool> Active, Func<KeyChord, bool> Handler)> _interceptors = [];

    public void Intercept(Func<bool> active, Func<KeyChord, bool> handler) => _interceptors.Add((active, handler));

    /// <summary>Offers a chord to the active interceptors; true when one took it.</summary>
    internal bool TryIntercept(KeyChord chord)
    {
        foreach (var (active, handler) in _interceptors)
        {
            if (active() && handler(chord))
            {
                return true;
            }
        }

        return false;
    }
    /// <summary>What extensions declared, for the map to layer beneath the user's file.</summary>
    internal IEnumerable<Keybinding> ExtensionDefaults => _extensionDefaults.Concat(_defaultLayers.Bindings);

    // ------------------------------------------------------------ IHostUi

    public object? Host => _window;

    public object? TerminalArea => _window.TerminalArea;

    public void Status(string message) => _window.ShowStatusMessage(message);

    public void Notify(NotificationKind kind, string title, string message, string? tabId = null)
    {
        var tab = tabId is null ? null : _window.Tabs.FirstOrDefault(t => t.Id == tabId);
        _window.Notifications?.Publish(new NotificationEvent(
            kind,
            tab?.Id ?? string.Empty,
            tab?.Label ?? title,
            tab?.Harness,
            tab?.IsAgent == true ? tab.Rules.DisplayName : null,
            tab?.Project,
            tab?.WorkingDirectory,
            message,
            title,
            DateTimeOffset.Now,
            tab?.IsActive ?? false,
            _window.IsActive));
    }

    public Task<string?> PromptAsync(string caption, string initial = "")
    {
        var owner = _window.CommandOwner();
        var focus = System.Windows.Input.Keyboard.FocusedElement;
        var completion = new TaskCompletionSource<string?>();
        var palette = PaletteWindow.Prompt(owner, caption, initial, text =>
        {
            completion.TrySetResult(text);
        });
        _window.TrackInputWindow(palette);
        palette.Closed += (_, _) =>
        {
            if (!palette.Accepted)
            {
                completion.TrySetResult(null);
            }

            _window.RefocusOwner(owner, focus);
        };
        return completion.Task;
    }

    public Task<PickItem?> PickAsync(string glyph, string emptyText, IReadOnlyList<PickItem> items)
    {
        var owner = _window.CommandOwner();
        var focus = System.Windows.Input.Keyboard.FocusedElement;
        var completion = new TaskCompletionSource<PickItem?>();
        var rows = items.Select(item => new PaletteItem
        {
            Title = item.Title,
            Detail = item.Detail,
            Hint = item.Hint,
            Glyph = item.Glyph,
            Keywords = item.Keywords,
            Preview = item.Preview,
            Invoke = () => completion.TrySetResult(item),
        }).ToList();

        var palette = PaletteWindow.Picker(owner, glyph, emptyText, query => Filter(rows, query));
        _window.TrackInputWindow(palette);
        palette.Closed += (_, _) =>
        {
            if (!palette.Accepted) completion.TrySetResult(null);
            _window.RefocusOwner(owner, focus);
        };
        return completion.Task;
    }

    public Task<int> AskAsync(string question, IReadOnlyList<string> answers)
    {
        var owner = _window.CommandOwner();
        var focus = System.Windows.Input.Keyboard.FocusedElement;
        var completion = new TaskCompletionSource<int>();
        var rows = answers.Select((answer, index) => new PaletteItem { Title = answer, Invoke = () => completion.TrySetResult(index) }).ToList();
        var palette = PaletteWindow.Ask(owner, "\uE9CE", question, rows);
        _window.TrackInputWindow(palette);
        palette.Closed += (_, _) =>
        {
            if (!palette.Accepted) completion.TrySetResult(-1);
            _window.RefocusOwner(owner, focus);
        };
        return completion.Task;
    }

    public void ShowBar(object bar)
    {
        var host = _window.CommandOwner() is TearOffWindow tear ? tear.Bars : _window.Bars;
        if (bar is FrameworkElement element && !host.Children.Contains(element))
        {
            if (element.Parent is System.Windows.Controls.Panel previous) previous.Children.Remove(element);
            host.Children.Add(element);
        }
    }

    public void HideBar(object bar)
    {
        if (bar is FrameworkElement { Parent: System.Windows.Controls.Panel host } element)
        {
            host.Children.Remove(element);
        }
    }

    private GlobalHotKeys? _hotKeys;

    internal GlobalHotKeys HotKeys => _hotKeys ??= new GlobalHotKeys(_window);

    public (int? Handle, string? Error) RegisterGlobalHotKey(KeyChord chord, Action onPressed) => _window.OwnsDesktop
        ? HotKeys.Register(chord, onPressed) : (null, "The main instance owns global shortcuts");

    public void UnregisterGlobalHotKey(int handle) => _hotKeys?.Unregister(handle);

    public void BringToFront() => _window.BringToFront();

    public void Minimize() => _window.WindowState = WindowState.Minimized;

    /// <summary>
    /// In front means visible, not minimized, and the foreground window as Windows sees it.
    /// <c>Window.IsActive</c> alone stays true for a minimized window that was active -
    /// found when a summon of a minimized window minimized it "again" (§12.16).
    /// </summary>
    public bool IsForeground =>
        _window.IsVisible
        && _window.WindowState != WindowState.Minimized
        && GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(_window).Handle;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    internal void DisposeHotKeys()
    {
        _hotKeys?.Dispose();
        _hotKeys = null;
    }
    private static IReadOnlyList<PaletteItem> Filter(IReadOnlyList<PaletteItem> rows, PaletteQuery query)
    {
        var text = query.Text.Trim();
        if (text.Length == 0)
        {
            return rows;
        }

        return rows
            .Select(row => (Row: row, Score: Core.Search.FuzzyMatcher.Score(text, row.Title, row.Detail, row.Keywords)))
            .Where(r => r.Score is not null)
            .OrderByDescending(r => r.Score!.Value)
            .Select(r => r.Row)
            .ToList();
    }

    // ------------------------------------------------------------- raising

    internal void RaiseTabOpened(TerminalTab tab) => TabOpened?.Invoke(tab);

    internal void RaiseTabClosed(TerminalTab tab) => TabClosed?.Invoke(tab);

    internal void RaiseActiveTabChanged(TerminalTab? tab) => ActiveTabChanged?.Invoke(tab);

    internal void RaiseStateChanged(TerminalTab tab, AgentTransition transition) => TabStateChanged?.Invoke(tab, transition);

    internal void RaiseAttention(TerminalTab tab, AgentAttention attention) => TabAttention?.Invoke(tab, attention);

    internal void RaiseHeartbeat(DateTimeOffset now) => Heartbeat?.Invoke(now);

    internal void RaiseSettingsChanged() => SettingsChanged?.Invoke();
}
