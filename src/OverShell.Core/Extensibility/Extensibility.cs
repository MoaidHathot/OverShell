using System.ComponentModel;
using OverShell.Core.Agents;
using OverShell.Core.Commands;
using OverShell.Core.Input;
using OverShell.Core.Notifications;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.Core.Extensibility;

/// <summary>
/// A feature built on top of the shell rather than into it (DESIGN.md §12.16). The shell
/// is the engine - tabs, agents, commands, keys, settings, notifications; an extension
/// uses it through <see cref="IShell"/> and adds commands, keys and behaviour. The
/// built-in features of §12.16 onwards are extensions; a script host can load more.
/// </summary>
public interface IExtension : IDisposable
{
    /// <summary>Stable id, lower-case dotted (<c>herd.mode</c>): the trace prefix and the key under <c>settings.extensions</c>.</summary>
    string Id { get; }

    /// <summary>Called once, on the UI thread, after the window and its commands exist and before the session is restored.</summary>
    void Initialize(IShell shell);
}

/// <summary>What an extension sees of the running shell. Everything here is UI-thread unless noted.</summary>
public interface IShell
{
    /// <summary>False after loss of the live session host. Cached tab metadata can still be displayed.</summary>
    bool IsConnected => true;

    /// <summary>All content, including panes without a terminal. Existing tab APIs retain terminal semantics.</summary>
    Blocks.IBlocks? Blocks => null;

    IReadOnlyList<ITab> Tabs { get; }

    /// <summary>Grouped tab-strip order, including detached and floating tabs. UI-thread snapshot.</summary>
    IReadOnlyList<ITab> DisplayOrder { get; }

    /// <summary>The display order changed (open, close, move or group edit), after the collection update.</summary>
    event Action? TabOrderChanged;

    ITabBadges Badges { get; }

    ITab? ActiveTab { get; }

    /// <summary>The explicit command target, otherwise the focused floating, detached or main terminal.</summary>
    ITab? TargetTab { get; }

    INavigationService Navigation { get; }

    ITabAddressing Addresses { get; }

    ITabPresentations Presentations { get; }
    IInstanceDirectory? Instances => null;
    /// <summary>Local saved-work operations for trusted extensions on the UI thread.</summary>
    ISavedWorkLibrary? SavedWork => null;
    IInteractionMetrics? Performance => null;

    ITab? FocusedTab { get; }
    event Action<ITab?>? FocusedTabChanged;

    ITab? Find(string tabId);

    event Action<ITab>? TabOpened;

    event Action<ITab>? TabClosed;

    event Action<ITab?>? ActiveTabChanged;

    event Action<ITab, AgentTransition>? TabStateChanged;

    event Action<ITab, AgentAttention>? TabAttention;

    /// <summary>Every 500 ms on the UI thread - the shell's own heartbeat, so extensions need no timers.</summary>
    event Action<DateTimeOffset>? Heartbeat;

    /// <summary>The main window is on screen with its handle - when a global hotkey can be registered. Already true when subscribed late: check IsReady first.</summary>
    event Action? Ready;

    bool IsReady { get; }

    /// <summary>settings.jsonc, agent rules or keybindings reloaded; <see cref="Settings"/> is the new object.</summary>
    event Action? SettingsChanged;

    CommandRegistry Commands { get; }

    IKeyBindings Keys { get; }

    AppSettings Settings { get; }

    /// <summary>The agent rule sets in force (bundled plus the user's), for a harness picker.</summary>
    IReadOnlyCollection<AgentRuleSet> AgentRules { get; }

    /// <summary>
    /// This extension's section of settings.jsonc - <c>"extensions": { "&lt;id&gt;": { ... } }</c> -
    /// bound to <typeparamref name="T"/>; a fresh <typeparamref name="T"/> when absent or broken.
    /// </summary>
    T ExtensionSettings<T>(string extensionId) where T : class, new();

    IHostUi Ui { get; }

    /// <summary>The current view's id (<c>terminal</c>, <c>herd</c>, <c>dashboard</c>, <c>zen</c>) and whether its sidebar is showing.</summary>
    string ViewId { get; }

    bool SidebarVisible { get; }

    bool DashboardVisible { get; }

    /// <summary>The tabs in the order the sidebar lists them (groups by attention, rows by attention then recency); empty when the sidebar is hidden.</summary>
    IReadOnlyList<ITab> SidebarOrder { get; }

    /// <summary>Puts the keyboard cursor of the sidebar / dashboard on a tab (its row or card outlines itself), or nowhere with null.</summary>
    void SetCursor(ITab? tab);

    ITab? Cursor { get; }

    /// <summary>Switches to a view by id.</summary>
    void ShowView(string viewId);

    ITab? OpenTab(TabRequest request);

    /// <summary>Reorder by live identity within this workspace. The terminal is never relaunched.</summary>
    TabActionResult MoveTab(string tabId, TabPosition position) => TabActionResult.Fail("Tab moves unavailable");

    /// <summary>Opens a tab with a diagnostic when its requested profile cannot be resolved.</summary>
    ITab? OpenTab(TabRequest request, out string? error)
    {
        var tab = OpenTab(request);
        error = tab is null ? "No launchable profile" : null;
        return tab;
    }
    void Activate(ITab tab);

    void Close(ITab tab);

    TabActionResult SetLifetime(string tabId, TabLifetime lifetime);

    /// <summary>The agents trace (<c>OVERSHELL_TRACE_AGENTS=1</c>).</summary>
    void Trace(string message);

    /// <summary>
    /// A gate on notifications: return false to drop an event before any sink sees it (a
    /// muted tab). One extension may set it; null lets everything through.
    /// </summary>
    Func<NotificationEvent, bool>? NotificationFilter { get; set; }

    /// <summary>An extension changed a tab's <see cref="ITab.Properties"/>: the tab item re-reads them and the session is saved.</summary>
    void TabPropertiesChanged(ITab tab);
    /// <summary>Runs on the UI thread, later.</summary>
    void Post(Action action);
}

/// <summary>One tab, as an extension sees it. Properties change on the UI thread with <see cref="INotifyPropertyChanged"/>.</summary>
public interface ITab : INotifyPropertyChanged
{
    string Id { get; }

    /// <summary>The user's name or the configured automatic label, with optional duplicate context.</summary>
    string Label { get; }

    string? Alias => null;
    string ShortcutHint => string.Empty;

    TabBadge? Badge => null;

    string Title { get; }

    /// <summary>Rule-set id of the harness (<c>opencode</c>), or null for a plain shell.</summary>
    string? Harness { get; }

    bool IsAgent { get; }

    AgentRuleSet Rules { get; }

    AgentState State { get; }

    bool Unread { get; }

    bool NeedsAttention { get; }

    /// <summary>When the current attention-worthy state began; null when none.</summary>
    DateTimeOffset? AttentionSince { get; }

    DateTimeOffset? LastActivity { get; }

    string? WorkingDirectory { get; }

    /// <summary>Repository or directory name.</summary>
    string Project { get; }

    string? Group { get; }

    bool Detached { get; }

    bool Floating => false;

    /// <summary>Loss of transport is not a process exit.</summary>
    bool IsConnected => true;
    bool IsRunning { get; }
    /// <summary>A live terminal being staged in another UI is read-only until ownership commits.</summary>
    bool AcceptsInput => IsConnected && IsRunning;
    /// <summary>A fresh integrated shell prompt without pending input. Independent of agent state.</summary>
    bool PromptReady => false;

    /// <summary>Effective terminal font size in points; null for an unsupported surface.</summary>
    double? FontSize => null;
    double? DefaultFontSize => null;
    /// <summary>A runtime override, or null to reset to the profile's font size.</summary>
    TabActionResult SetFontSize(double? points) => TabActionResult.Fail("This terminal does not support font-size changes");

    TabLifetime Lifetime => TabLifetime.Standard;
    bool IsOneShot => false;
    int? ExitCode => null;

    bool IsActive { get; }

    bool IsFocused => false;

    /// <summary>The evidence behind the state, one line.</summary>
    string Explain { get; }

    string? Summary { get; }

    string? SessionId { get; }

    /// <summary>The task/session name when known, separate from transient activity.</summary>
    string? SessionTitle => null;

    string? ResumeCommand { get; }

    /// <summary>The viewport as last read; <see cref="RequestScreen"/> refreshes it.</summary>
    IReadOnlyList<string> ScreenRows { get; }

    void RequestScreen();

    /// <summary>Types text into the tab as if from the keyboard.</summary>
    void SendText(string text);

    /// <summary>Pastes text (bracketed when the application asked for it) without a trailing Enter.</summary>
    void Paste(string text);

    /// <summary>The permission or question the harness has open, as its integration reported it; null when none or unknown.</summary>
    OpenRequest? OpenRequest { get; }

    /// <summary>The best channel a reply to this tab has right now.</summary>
    ReplyChannel ReplyChannel { get; }

    /// <summary>
    /// Approves or denies the open permission (<paramref name="approve"/>), through the integration
    /// when it listens, else the rule file's keystrokes. False when neither exists.
    /// </summary>
    bool Answer(bool approve);

    /// <summary>
    /// Sends free text as the reply: to an open question through the integration, as a prompt
    /// through the integration when it listens, else typed with Enter. Always possible.
    /// </summary>
    void Reply(string text);

    /// <summary>A prompt delivered once the agent in this tab is detected and idle (§12.18); through the integration when it listens, else pasted.</summary>
    void ScheduleFirstPrompt(string text);    /// <summary>
    /// Per-tab extension state, saved with the session and restored with the tab - a mute
    /// flag, a watch pattern. Keys are the extension's own; keep them prefixed by its id.
    /// </summary>
    IDictionary<string, string> Properties { get; }
}

/// <summary>Key bindings as an extension sees them.</summary>
public interface IKeyBindings
{
    IReadOnlyList<RuntimeBinding> Runtime { get; }
    RuntimeBindingResult Assign(string tabId, Keybinding binding, bool global = false);
    bool Remove(Guid registrationId);

    /// <summary>The keys shown next to a command (menus, palette, hint bars); null when none are bound.</summary>
    string? HintFor(string commandId);

    /// <summary>
    /// Default bindings this extension brings - applied beneath the user's keybindings.jsonc,
    /// so a user entry for the same keys wins and <c>unbound</c> removes them. Call during
    /// <see cref="IExtension.Initialize"/>; the map is rebuilt when initialization ends.
    /// </summary>
    void AddDefaults(IEnumerable<Keybinding> bindings);

    /// <summary>Live defaults owned by an extension; replaceable and removed on disposal, beneath user settings.</summary>
    IKeyBindingLayer CreateDefaultLayer(string owner);

    /// <summary>
    /// Capture a one-shot map ahead of ordinary shortcuts/interceptors. All keys are
    /// consumed until selection, rejection, Escape, timeout or disposal. Focus loss,
    /// mouse interaction and configuration reload cancel it. A new mode closes the old one.
    /// The closed callback runs before the selected command is dispatched.
    /// </summary>
    KeyMode EnterMode(IEnumerable<Keybinding> bindings, Action? closed = null, TimeSpan? timeout = null);
    /// <summary>A scoped mode is starting; non-modal cursors/switchers should relinquish their keys.</summary>
    event Action? ModeEntered;

    KeybindingMap Map { get; }
    /// <summary>The effective map was rebuilt, including runtime assignments and extension defaults.</summary>
    event Action? MapChanged;

    /// <summary>The chords of a key sequence pressed so far; empty when none is pending.</summary>
    IReadOnlyList<KeyChord> Pending { get; }

    /// <summary>The pending sequence changed: a leader chord went down, a sequence completed, was rejected, cancelled or timed out.</summary>
    event Action<IReadOnlyList<KeyChord>>? PendingChanged;

    /// <summary>The Ctrl key went up anywhere in our windows - what a hold-and-release switcher commits on.</summary>
    event Action? ControlReleased;

    /// <summary>
    /// A chord the extension wants to see before the key map does, while <paramref name="active"/>
    /// says so: return true to take it. For a switcher that owns Tab while it is open.
    /// </summary>
    void Intercept(Func<bool> active, Func<KeyChord, bool> handler);
}

/// <summary>The permission or question a harness has open, as its integration reported it (§12.17).</summary>
/// <param name="Id">The harness's id for the request; what a reply names.</param>
/// <param name="Kind"><c>permission</c> or <c>question</c>.</param>
/// <param name="Title">What the harness said it is asking, if anything.</param>
public sealed record OpenRequest(string Id, string Kind, string? Title, DateTimeOffset At);

/// <summary>How a reply reaches an agent (§12.17).</summary>
public enum ReplyChannel
{
    /// <summary>Nothing is open, or the tab is not an agent.</summary>
    None,

    /// <summary>The harness's integration is listening: the reply goes through its own API, exact.</summary>
    Integration,

    /// <summary>The rule file knows the keystrokes for approve / deny; free text is typed.</summary>
    Keys,

    /// <summary>Only free text, typed, is possible.</summary>
    TypedText,
}

/// <summary>A new tab.</summary>
/// <param name="Profile">Profile id or unique name; null uses the default. Unknown or ambiguous requests are rejected.</param>
/// <param name="WorkingDirectory">Starting directory; the profile's own when null.</param>
/// <param name="Label">A label to set.</param>
/// <param name="Group">A group to join.</param>
/// <param name="Command">A command typed once the shell shows its prompt.</param>
/// <param name="Activate">Whether the new tab becomes active.</param>
/// <param name="Prompt">A first prompt for the agent the command starts, delivered once it is idle (§12.18).</param>
public sealed record TabRequest(
    string? Profile = null,
    string? WorkingDirectory = null,
    string? Label = null,
    string? Group = null,
    string? Command = null,
    bool Activate = true,
    string? Prompt = null,
    string? Alias = null,
    bool Floating = false,
    bool Scratch = false,
    ProcessLaunch? Process = null,
    TabExitBehavior? OnExit = null,
    bool? Restore = null,
    bool? History = null)
{
    /// <summary>Optional one-shot placement. Omit to consult the window's policy.</summary>
    public TabPosition? Position { get; init; }
    // The control transport must not expose local-only placement anchors.
    public bool Controlled { get; init; }
}

/// <summary>A row in a picker.</summary>
public sealed record PickItem(
    string Title,
    string? Detail = null,
    string? Hint = null,
    string? Glyph = null,
    string? Keywords = null,
    Func<string?>? Preview = null,
    object? Tag = null);

/// <summary>
/// The host's user interface, as far as an extension may drive it: the status line,
/// notifications, the three kinds of owned prompt windows, and a slot for a bar of its
/// own under the terminal. Anything beyond that an extension builds itself against
/// <see cref="Host"/>.
/// </summary>
public interface IHostUi
{
    /// <summary>The host's main window object - a WPF <c>Window</c> in the WPF host - for owning windows. Null in a headless host.</summary>
    object? Host { get; }

    /// <summary>The element the terminal body fills (a WPF element in the WPF host) - what an overlay centres on. Null in a headless host.</summary>
    object? TerminalArea { get; }

    /// <summary>A line in the status bar for a few seconds; a toast when the layout has no status bar.</summary>
    void Status(string message);

    /// <summary>A notification through the configured sinks, attributed to a tab when given.</summary>
    void Notify(NotificationKind kind, string title, string message, string? tabId = null);

    /// <summary>One-line text entry; null when dismissed.</summary>
    Task<string?> PromptAsync(string caption, string initial = "");

    /// <summary>A fuzzy-searchable list; the chosen item, or null when dismissed.</summary>
    Task<PickItem?> PickAsync(string glyph, string emptyText, IReadOnlyList<PickItem> items);

    /// <summary>A question with fixed answers; the index chosen, or -1 when dismissed.</summary>
    Task<int> AskAsync(string question, IReadOnlyList<string> answers);

    /// <summary>Shows a bar of the host's element type under the terminal (a WPF element in the WPF host); the same object again replaces nothing.</summary>
    void ShowBar(object bar);

    void HideBar(object bar);

    /// <summary>
    /// A system-wide hotkey (RegisterHotKey): <paramref name="onPressed"/> runs on the UI thread
    /// whenever it is pressed, in any application. Returns a handle to unregister with, or null
    /// and a reason (the chord is taken, the window has no handle yet).
    /// </summary>
    (int? Handle, string? Error) RegisterGlobalHotKey(KeyChord chord, Action onPressed);

    void UnregisterGlobalHotKey(int handle);

    /// <summary>Brings the main window to the front, restoring it if minimized, and focuses the active tab.</summary>
    void BringToFront();

    /// <summary>Minimizes the main window.</summary>
    void Minimize();

    /// <summary>Whether the main window is the foreground window.</summary>
    bool IsForeground { get; }
}
