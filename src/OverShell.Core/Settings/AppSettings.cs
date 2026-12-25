using OverShell.Core.Notifications;

namespace OverShell.Core.Settings;

/// <summary>Detector tuning.</summary>
public sealed class DetectionSettings
{
    /// <summary>Wait this long after output stops before reading the screen. Coalesces bursts.</summary>
    public int SnapshotDebounceMs { get; init; } = 300;

    /// <summary>Never read one tab's screen more often than this.</summary>
    public int SnapshotMinIntervalMs { get; init; } = 300;

    /// <summary>How often the foreground-process probe runs per tab with recent output.</summary>
    public int ProcessProbeIntervalMs { get; init; } = 2500;

    /// <summary>Treat every tab as an agent tab, even with no harness detected. Off: shells stay shells.</summary>
    public bool TreatUnknownAsAgent { get; init; }

    /// <summary>
    /// Learn a tab's working directory from the shell process itself (its PEB) when the shell
    /// does not announce it with OSC 7 / 9;9 - every couple of seconds after output, every
    /// ten seconds otherwise. A shell that does announce it is believed instead.
    /// </summary>
    public bool CwdFromProcess { get; init; } = true;

    /// <summary>
    /// Put the shell integration into a plain PowerShell launch (`-NoExit -Command`, the way
    /// VS Code does) so the shell announces its directory exactly, with no profile edit. A
    /// profile that runs a command or a file of its own is left alone (§12.15).
    /// </summary>
    public bool InjectShellIntegration { get; init; } = true;
}

public sealed class NotificationSettings
{
    public bool BackgroundToast { get; init; }
    public bool TrayIcon { get; init; } = true;
    public string OpenMode { get; init; } = "tab";
    /// <summary>Named sinks, so a user file can flip one setting on one sink and the merge keeps the rest.</summary>
    public Dictionary<string, NotificationSinkConfig> Sinks { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class TabSettings
{
    public string NewTabPosition { get; init; } = OverShell.Core.Tabs.TabPlacement.Default;
    [System.Text.Json.Serialization.JsonIgnore]
    public string EffectiveNewTabPosition => OverShell.Core.Tabs.TabPlacement.Named(NewTabPosition) ?? OverShell.Core.Tabs.TabPlacement.Default;

    public bool ShowDuplicateIds { get; init; }
    public bool ShowPickerNumbers { get; init; } = true;
    public string AliasDisplay { get; init; } = "badge";
    /// <summary>Automatic primary labels: session (default), project, or harness.</summary>
    public string LabelMode { get; init; } = "session";

    [System.Text.Json.Serialization.JsonIgnore]
    public OverShell.Core.Tabs.TabLabelMode EffectiveLabelMode
    {
        get { OverShell.Core.Tabs.TabLabels.TryMode(LabelMode, out var mode); return mode; }
    }

    /// <summary>Two-line tab items (label + state/cwd) instead of one.</summary>
    public bool TwoLine { get; init; } = true;

    /// <summary>Show the harness glyph on agent tabs.</summary>
    public bool ShowHarnessGlyph { get; init; } = true;
}

/// <summary>What fills the middle of the window.</summary>
public enum ViewContent
{
    /// <summary>The active tab's live terminal.</summary>
    Terminal,

    /// <summary>One card per tab, bodies from screen text.</summary>
    Dashboard,
}

/// <summary>A view is a layout plus what the middle shows (DESIGN.md §12.5). Four ship; users may retune them.</summary>
public sealed class ViewDefinition
{
    /// <summary>A layout preset name or a file under <c>layouts\</c>.</summary>
    public string Layout { get; init; } = "top";

    public ViewContent Content { get; init; } = ViewContent.Terminal;

    public string? Title { get; init; }
}

/// <summary>Git decoration per tab.</summary>
public sealed class GitSettings
{
    /// <summary>Read <c>.git/HEAD</c> for the branch name. Cheap; on by default.</summary>
    public bool Branch { get; init; } = true;

    /// <summary>Run <c>git status --porcelain</c> per repository for the dirty marker. Off by default: it spawns a process.</summary>
    public bool Dirty { get; init; }

    /// <summary>How often one repository is asked for its status, when <see cref="Dirty"/> is on.</summary>
    public int StatusIntervalMs { get; init; } = 10_000;
}

public sealed record InstanceBadge(bool Pinned = false, string? Icon = null, string? Color = null)
{
    public string? DisplayName { get; init; }
    public string? Environment { get; init; }
    public string? OnWindowClose { get; init; }
    public bool Automatic(string name) => string.IsNullOrWhiteSpace(DisplayName) && (name == "main" || WorkspaceIdentity.Generated(name));

    public string Title(string name) => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName.Trim()
        : name == "main" ? "Main" : WorkspaceIdentity.Temporary(name) ? "Temporary" : WorkspaceIdentity.Parked(name) ? $"Saved tabs · {name[^4..]}"
        : WorkspaceIdentity.Number(name) is { } number ? $"Window {number}" : name;

    public string ListTitle(string name) => string.IsNullOrWhiteSpace(DisplayName) && WorkspaceIdentity.Temporary(name)
        ? $"Temporary · {name[^4..]}" : Title(name);

    public string Mark(string name) => !string.IsNullOrWhiteSpace(Icon) ? Icon.Trim() :
        string.IsNullOrWhiteSpace(DisplayName) && WorkspaceIdentity.Number(name) is { } number ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) :
        System.Globalization.StringInfo.GetNextTextElement(Title(name)).ToUpperInvariant();
}

public sealed class InstanceSettings
{
    public string? DefaultInstance { get; init; }
    public string OnLaunch { get; init; } = "smart";
    public bool ShowIdentity { get; init; } = true;
    public string IdentityStyle { get; init; } = "auto";
    public Dictionary<string, InstanceBadge> Profiles { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public InstanceBadge Badge(string? pool, string name) => Profiles.GetValueOrDefault($"{pool ?? "default"}/{name}") ?? new();
    public bool AllPools { get; init; } = true;
    public bool GlobalAddresses { get; init; } = true;
    public int RefreshMs { get; init; } = 2000;
    public string DevelopmentHost { get; init; } = "development";
    public string DevelopmentName { get; init; } = "dev";
}

public sealed class ShelfSettings
{
    public string AfterSave { get; init; } = "close";
    public bool ConfirmPartial { get; init; } = true;
    public string Output { get; init; } = "screen";
    public int OutputChars { get; init; } = 131072;
    public string Mcp { get; init; } = "off";
    public bool McpOutput { get; init; }
    public bool McpDestructive { get; init; }
}

public enum WindowCloseAction { Disconnect, Ask, Terminate }

/// <summary>What comes back after a restart.</summary>
public sealed class SessionSettings
{
    public string OnWindowClose { get; init; } = "ask";
    public bool ConfirmTerminate { get; init; } = true;

    public WindowCloseAction CloseAction(bool temporary, bool busy, bool explicitEnd = false) => explicitEnd
        ? ConfirmTerminate ? WindowCloseAction.Ask : WindowCloseAction.Terminate
        : CloseAction(temporary, busy, workspacePolicy: null);

    public WindowCloseAction CloseAction(bool temporary, bool busy, string? workspacePolicy)
    {
        var policy = (workspacePolicy ?? OnWindowClose)?.ToLowerInvariant();
        if (!temporary && policy == "disconnect") return WindowCloseAction.Disconnect;
        if ((!temporary && policy != "terminate") || (busy && ConfirmCloseWithAgents)) return WindowCloseAction.Ask;
        return WindowCloseAction.Terminate;
    }

    /// <summary>Reopen the tabs (profile, directory, label, group) and the view that were open when the window closed.</summary>
    public bool Restore { get; init; } = true;

    /// <summary>For a restored tab whose agent was running, bring the agent back: its session by id when one is known.</summary>
    public bool ResumeAgents { get; init; } = true;
    /// <summary>Accept local program restore proposals in new terminals. Each launch is reviewed.</summary>
    public bool ProgramResume { get; init; } = true;

    /// <summary>
    /// When no session id is known (no integration installed), resume the harness's most
    /// recent session instead (<c>opencode --continue</c>). The tool decides what "most
    /// recent" means, usually per directory.
    /// </summary>
    public bool ResumeWithoutId { get; init; } = true;

    /// <summary>Put the main window and the tear-off windows back where they were.</summary>
    public bool RestoreWindows { get; init; } = true;

    /// <summary>
    /// Paint what each tab showed when the previous run ended, dimmed, above the new shell's
    /// prompt: <c>interrupted</c> (default - after a crash or sign-out, when you did not choose
    /// to close), <c>always</c>, or <c>never</c>.
    /// </summary>
    public string ShowPreviousScreen { get; init; } = "interrupted";
    public int RecoveryRows { get; init; } = 200;
    /// <summary>
    /// Closing the window while agents are working or waiting asks first (they resume at the
    /// next start, but a mid-turn kill is rarely what Alt+F4 meant). Never on sign-out.
    /// </summary>
    public bool ConfirmCloseWithAgents { get; init; } = true;
    /// <summary>Review an individual close that would interrupt work or discard an unseen result.</summary>
    public bool ConfirmCloseBusyTabs { get; init; } = true;
    /// <summary>
    /// Ask Windows to start OverShell again after a restart or sign-out, when the Windows
    /// setting "Automatically save my restartable apps and restart them when I sign back in"
    /// is on. Never after a crash. Off by default: starting by itself is a choice.
    /// </summary>
    public bool RestartWithWindows { get; init; }

    /// <summary>
    /// Minutes between autosaves (§12.31): a copy of the session, written only when its tabs
    /// changed, that <c>session.autosaves</c> opens again. 0 turns autosaves off.
    /// </summary>
    public int AutosaveMinutes { get; init; } = 10;

    /// <summary>Days of autosaves kept: every one of the last hour, one an hour for a day, one a day after that.</summary>
    public int AutosaveDays { get; init; } = 7;
}

/// <summary>How the tabs that need you are walked (§12.16).</summary>
public sealed class AttentionSettings
{
    public string Presentation { get; init; } = "tab";
    /// <summary><c>age</c>: the tab that has waited longest first (default); <c>strip</c>: the next one in tab order.</summary>
    public string Order { get; init; } = "age";

    public bool ByAge => !string.Equals(Order, "strip", StringComparison.OrdinalIgnoreCase);
}

public sealed class PromptSettings
{
    public string Delivery { get; init; } = "whenReady";
    public int WaitMinutes { get; init; } = 30;

    [System.Text.Json.Serialization.JsonIgnore]
    public Input.DeliveryMode Mode => Delivery?.ToLowerInvariant() switch
    {
        "sendnow" => Input.DeliveryMode.SendNow, "queuenext" => Input.DeliveryMode.QueueNext,
        "draft" => Input.DeliveryMode.Draft, _ => Input.DeliveryMode.WhenReady
    };
}

/// <summary>Key handling (§12.16).</summary>
public sealed class KeySettings
{
    public string Leader { get; init; } = Input.KeyProfile.DefaultLeader;
    public bool AltFree { get; init; }
    public bool VimNavigation { get; init; }

    /// <summary>How long a key sequence waits for its next chord before it is dropped.</summary>
    public int SequenceTimeoutMs { get; init; } = 3000;

    /// <summary>Show the hint bar listing what the next chord of a pending sequence can be.</summary>
    public bool Hints { get; init; } = true;
}

/// <summary>Behaviours matched to Windows Terminal's, under its names (§12.15).</summary>
public sealed class CompatibilitySettings{
    /// <summary>
    /// Build every tab's environment from the registry, as a fresh logon would, instead of
    /// inheriting OverShell's own - so a tool installed after OverShell (or after whatever
    /// launched it) is on PATH in the next tab. Off: tabs inherit the process environment,
    /// which is what you want when you start OverShell from a shell with variables of its own.
    /// </summary>
    public bool ReloadEnvironmentVariables { get; init; } = true;
}

/// <summary>The <c>overshell://</c> URL protocol.</summary>
public sealed class ProtocolSettings
{
    /// <summary>Register <c>overshell://</c> for this user at start (HKCU, no elevation), so toast clicks find their tab.</summary>
    public bool Register { get; init; } = true;
}

/// <summary>The window's look where it is not a theme colour: the system backdrop and the terminal body's opacity (12.20).</summary>
public sealed class WindowSettings
{
    /// <summary>
    /// The Windows 11 backdrop behind the chrome - and behind the terminal when it is translucent:
    /// <c>acrylic</c> (the default), <c>mica</c>, <c>micaalt</c>, <c>none</c>. <c>OVERSHELL_BACKDROP</c>
    /// in the environment overrides it for one run.
    /// </summary>
    public string Backdrop { get; init; } = "acrylic";
    public string WpfRendering { get; init; } = "adaptive";
    [System.Text.Json.Serialization.JsonIgnore]
    public ChromeRenderMode ChromeMode => WpfRendering?.ToLowerInvariant() switch
    {
        "software" => ChromeRenderMode.Software,
        "system" => ChromeRenderMode.System,
        _ => ChromeRenderMode.Adaptive,
    };

    /// <summary>
    /// Opacity (0..1) of the terminal body's default background; 0.85 by default, so the backdrop
    /// shows through the terminal the way Windows Terminal's own <c>opacity</c> does, text and
    /// coloured cells staying opaque; 1 is an opaque body. Below 1 the terminal renders through a
    /// composition visual, which needs the fork's control (OverShell.Terminal.Wpf) and a backdrop;
    /// without one (window.backdrop none, transparency effects off, Windows 10) the body stays
    /// opaque. A tab opened before the setting changed keeps its mode until it is reopened, its
    /// opacity follows live.
    /// </summary>
    public double TerminalOpacity { get; init; } = DefaultTerminalOpacity;

    /// <summary>The shipped default; the embedded settings.jsonc carries the same number.</summary>
    public const double DefaultTerminalOpacity = 0.85;

    /// <summary>
    /// The body's opacity while its window is not the active one, or null (the default) for the
    /// same as <see cref="TerminalOpacity"/>: an inactive window looks exactly like an active one,
    /// the way Windows Terminal's does (12.25; the window keeps its frame "active" for DWM, so the
    /// acrylic stays). 1 makes the inactive body the theme's own background, opaque, for whoever
    /// wants the inactive window to show as such; anything between is its own translucency.
    /// </summary>
    public double? TerminalOpacityUnfocused { get; init; }
}

/// <summary>The loopback endpoint integrations and the control API come through (12.18).</summary>
public sealed class EndpointSettings
{
    /// <summary>
    /// Serve the control routes (read a screen, send text, reply, open a tab, wait) and write
    /// <c>endpoint.json</c> for <c>OverShell mcp</c>. Off, the endpoint only takes the
    /// integrations' reports and the plugins' command polls.
    /// </summary>
    public bool Control { get; init; } = true;
    /// <summary>Require a local decision for external input into user-owned tabs.</summary>
    public bool ConfirmInput { get; init; } = true;
    public bool RecordActivity { get; init; } = true;
}

/// <summary>
/// The active tab's context line - task, project, branch, agent, time (§12.32): in the status
/// bar where there is room (<c>bottom</c>, the default), or as a slim bar above the terminal (<c>top</c>).
/// </summary>
public sealed class ContextBarSettings
{
    public bool Visible { get; init; } = true;

    public string Placement { get; init; } = "bottom";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool OnTop => Visible && string.Equals(Placement, "top", StringComparison.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool InStatusBar => Visible && !OnTop;
}

/// <summary>
/// <c>settings.jsonc</c>. The embedded defaults are merged with the user's file, so the
/// user names only what changes; a broken user file falls back to defaults with the
/// problem recorded in <see cref="Problems"/> rather than an exception.
/// </summary>
public sealed class AppSettings
{
    public static readonly string[] ViewOrder = ["terminal", "herd", "dashboard", "zen"];

    /// <summary>The view shown at start: <c>terminal</c>, <c>herd</c>, <c>dashboard</c>, <c>zen</c>.</summary>
    public string View { get; init; } = "terminal";

    /// <summary>The four views and their layouts; a user file may retune any of them.</summary>
    public Dictionary<string, ViewDefinition> Views { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A skin under <c>skins\&lt;name&gt;.xaml</c>: a ResourceDictionary overriding theme keys. Null for none.</summary>
    public string? Skin { get; init; }

    /// <summary>Which side of a dark/light palette pair shows: <c>system</c> (follow the Windows app theme, the default), <c>dark</c> or <c>light</c>.</summary>
    public string Theme { get; init; } = "system";

    /// <summary><c>palette</c> (the palette's own accent, the default), <c>system</c> (the Windows accent colour) or a <c>#RRGGBB</c> colour.</summary>
    public string? Accent { get; init; } = "palette";

    /// <summary>The chrome's shapes and sizes (§12.32): <c>modern</c> (the default) or <c>classic</c>, the look before palettes.</summary>
    public string Style { get; init; } = "modern";

    /// <summary>The chrome's colours: a palette name for both modes, or <c>{ "dark": ..., "light": ... }</c>. See <see cref="PaletteChoice"/>.</summary>
    public System.Text.Json.Nodes.JsonNode? Palette { get; init; }

    /// <summary>
    /// <c>profile</c> (the default) keeps each profile's Windows Terminal colour scheme in the terminal;
    /// <c>palette</c> paints every terminal with the palette's own scheme, so the window is one colour system.
    /// </summary>
    public string TerminalColors { get; init; } = "profile";

    /// <summary><c>comfortable</c> (the default) or <c>compact</c>: tab, caption and status bar heights and row padding.</summary>
    public string Density { get; init; } = "comfortable";

    public ContextBarSettings ContextBar { get; init; } = new();

    /// <summary>The palette for each mode, <see cref="Palette"/> read as a name or a pair.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public OverShell.Core.Appearance.PaletteSelection PaletteChoice => OverShell.Core.Appearance.PaletteSelection.From(Palette, out _);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool ClassicStyle => string.Equals(Style, "classic", StringComparison.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CompactDensity => string.Equals(Density, "compact", StringComparison.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool AdaptiveDensity => string.Equals(Density, "adaptive", StringComparison.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool PaletteTerminalColors => string.Equals(TerminalColors, "palette", StringComparison.OrdinalIgnoreCase);
    public DetectionSettings Detection { get; init; } = new();

    public NotificationSettings Notifications { get; init; } = new();

    public TabSettings Tabs { get; init; } = new();

    public DashboardSettings Dashboard { get; init; } = new();

    public FloatingSettings Floating { get; init; } = new();
    public TerminalSettings Terminal { get; init; } = new();

    public ScratchSettings Scratch { get; init; } = new();

    public OverShell.Config.ProfileSettings Profiles { get; init; } = new();

    public GitSettings Git { get; init; } = new();

    public SessionSettings Session { get; init; } = new();
    public ShelfSettings Shelf { get; init; } = new();
    public SessionHostSettings SessionHost { get; init; } = new();
    public PerformanceSettings Performance { get; init; } = new();
    public InstanceSettings Instances { get; init; } = new();
    public UpdateSettings Updates { get; init; } = new();

    public ProtocolSettings Protocol { get; init; } = new();

    public EndpointSettings Endpoint { get; init; } = new();

    public WindowSettings Window { get; init; } = new();

    public CompatibilitySettings Compatibility { get; init; } = new();

    public KeySettings Keys { get; init; } = new();

    public PromptSettings Prompts { get; init; } = new();

    public AttentionSettings Attention { get; init; } = new();

    /// <summary>
    /// Per-extension settings (§12.16): <c>"extensions": { "&lt;id&gt;": { "enabled": true, ... } }</c>.
    /// Kept as JSON so an extension binds its own shape with <see cref="ExtensionSettings{T}"/>.
    /// </summary>
    public Dictionary<string, System.Text.Json.Nodes.JsonNode?> Extensions { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Problems { get; private set; } = [];

    /// <summary>A read/JSON/schema failure, as opposed to a recoverable individual setting warning.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasLoadError { get; private set; }

    /// <summary>Whether an extension is turned on: <c>extensions.&lt;id&gt;.enabled</c>, default true.</summary>
    public bool ExtensionEnabled(string id) =>
        !(Extensions.GetValueOrDefault(id) is System.Text.Json.Nodes.JsonObject o
          && o["enabled"] is System.Text.Json.Nodes.JsonValue v
          && v.TryGetValue<bool>(out var enabled)
          && !enabled);

    /// <summary>An extension's section bound to <typeparamref name="T"/>; a fresh instance when absent or malformed.</summary>
    public T ExtensionSettings<T>(string id, out string? problem) where T : class, new()
    {
        problem = null;
        var node = Extensions.GetValueOrDefault(id);
        if (node is null)
        {
            return new T();
        }

        var bound = Jsonc.To<T>(node, out var error);
        if (bound is null)
        {
            problem = error;
            return new T();
        }

        return bound;
    }
    /// <summary>The view's definition, else a terminal view on the default layout.</summary>
    public ViewDefinition ViewFor(string id) => Views.GetValueOrDefault(id) ?? new ViewDefinition();

    public static AppSettings LoadDefaults() => Load(null);

    /// <summary>Keep the last effective preferences during a failed live edit,
    /// but expose the new diagnostic so consumers can suspend dependent reloads.</summary>
    public AppSettings Reload(string? userFilePath)
    {
        var next = Load(userFilePath);
        if (!next.HasLoadError) return next;
        var retained = (AppSettings)MemberwiseClone();
        retained.HasLoadError = true;
        retained.Problems = next.Problems;
        return retained;
    }

    public static AppSettings Load(string? userFilePath)
    {
        var problems = new List<string>();
        var hasLoadError = false;

        var defaults = Jsonc.Parse(EmbeddedResources.Read("settings.jsonc"), out var defaultsError);
        if (defaultsError is not null)
        {
            problems.Add($"defaults: {defaultsError}");
        }

        var merged = defaults;
        if (userFilePath is not null)
        {
            var user = Jsonc.ReadFile(userFilePath, out var userError);
            if (userError is not null)
            {
                hasLoadError = true;
                problems.Add($"{userFilePath}: {userError}");
            }
            else if (user is not null)
            {
                merged = Jsonc.Merge(defaults, user);
            }
        }

        var settings = Jsonc.To<AppSettings>(merged, out var shapeError);
        if (settings is null)
        {
            hasLoadError = true;
            problems.Add($"settings: {shapeError ?? "empty"}");
            settings = Jsonc.To<AppSettings>(defaults, out _) ?? new AppSettings();
        }

        settings.Problems.AddRange(problems);
        settings.HasLoadError = hasLoadError;
        settings.SessionHost.Validate(settings.Problems);
        if (settings.Prompts.Delivery?.ToLowerInvariant() is not ("whenready" or "sendnow" or "queuenext" or "draft"))
            settings.Problems.Add("prompts.delivery: expected whenReady, sendNow, queueNext or draft; using whenReady");
        if (settings.Prompts.WaitMinutes is < 1 or > 1440) settings.Problems.Add("prompts.waitMinutes: use 1 to 1440 minutes");
        if (settings.Shelf.AfterSave?.ToLowerInvariant() is not ("close" or "background" or "open"))
            settings.Problems.Add("shelf.afterSave: expected close, background or open; using open");
        if (settings.Shelf.Output?.ToLowerInvariant() is not ("none" or "screen" or "scrollback" or "selection"))
            settings.Problems.Add("shelf.output: expected none, screen, scrollback or selection; using none");
        if (settings.Shelf.Mcp?.ToLowerInvariant() is not ("off" or "read" or "write" or "manage"))
            settings.Problems.Add("shelf.mcp: expected off, read, write or manage; using off");
        if (settings.Window.WpfRendering?.ToLowerInvariant() is not ("adaptive" or "system" or "software"))
            settings.Problems.Add("window.wpfRendering: expected adaptive, system or software; using adaptive");
        if (settings.Updates.PreferredVersion is { } pin && !UpdateCatalog.Valid(pin))
            settings.Problems.Add("updates.preferredVersion: expected a package version or null");
        if (settings.Updates.OnNewerLaunch?.ToLowerInvariant() is not ("ask" or "upgrade" or "keep" or "separate"))
            settings.Problems.Add("updates.onNewerLaunch: expected ask, upgrade, keep or separate; using ask");
        if (OverShell.Core.Tabs.TabPlacement.Named(settings.Tabs.NewTabPosition) == null)
            settings.Problems.Add($"tabs.newTabPosition: unknown value '{settings.Tabs.NewTabPosition}'; using end");
        if (!OverShell.Core.Tabs.TabLabels.TryMode(settings.Tabs.LabelMode, out _))
            settings.Problems.Add($"tabs.labelMode: unknown value '{settings.Tabs.LabelMode}'; using session");
        if (settings.Tabs.AliasDisplay?.ToLowerInvariant() is not ("badge" or "primary" or "hidden"))
            settings.Problems.Add("tabs.aliasDisplay: expected badge, primary or hidden; using badge");
        if (settings.Attention.Presentation?.ToLowerInvariant() is not ("tab" or "floating"))
            settings.Problems.Add("attention.presentation: expected tab or floating; using tab");
        if (settings.Notifications.OpenMode?.ToLowerInvariant() is not ("tab" or "floating" or "preview"))
            settings.Problems.Add("notifications.openMode: expected tab, floating or preview; using tab");
        if (settings.Floating.Position is not ("center" or "topRight" or "bottomRight"))
            settings.Problems.Add("floating.position: expected center, topRight or bottomRight; using center");
        if (!Enum.TryParse<OverShell.Core.Tabs.TabExitBehavior>(settings.Scratch.OnExit, true, out var exitBehavior) || !Enum.IsDefined(exitBehavior))
            settings.Problems.Add("scratch.onExit: expected keep, closeOnSuccess or closeAlways; using keep");
        if (settings.Dashboard.PreviewMode?.ToLowerInvariant() is not ("auto" or "styled" or "text"))
            settings.Problems.Add($"dashboard.previewMode: unknown value '{settings.Dashboard.PreviewMode}'; using auto");
        if (settings.Dashboard.PreviewFraming?.ToLowerInvariant() is not ("smart" or "fit" or "readable"))
            settings.Problems.Add($"dashboard.previewFraming: unknown value '{settings.Dashboard.PreviewFraming}'; using smart");
        if (settings.Instances.OnLaunch?.ToLowerInvariant() is not ("smart" or "main" or "reuse" or "new" or "ask"))
            settings.Problems.Add("instances.onLaunch: expected smart, main, reuse, new or ask; using smart");
        if (settings.Instances.IdentityStyle?.ToLowerInvariant() is not ("auto" or "integrated" or "minimal" or "separate" or "icon" or "name" or "full" or "hidden"))
            settings.Problems.Add("instances.identityStyle: expected auto, integrated, minimal, separate, name, full or hidden; using auto");
        if (settings.Session.OnWindowClose?.ToLowerInvariant() is not ("disconnect" or "ask" or "terminate"))
            settings.Problems.Add("session.onWindowClose: expected disconnect, ask or terminate; using ask");
        foreach (var (key, profile) in settings.Instances.Profiles)
            if (profile?.OnWindowClose?.ToLowerInvariant() is not (null or "disconnect" or "ask" or "terminate"))
                settings.Problems.Add($"instances.profiles[{key}].onWindowClose: expected disconnect, ask or terminate; using ask");
        if (settings.Session.AutosaveMinutes < 0)
            settings.Problems.Add("session.autosaveMinutes: expected 0 (off) or more minutes; autosaves are off");
        if (settings.Session.AutosaveDays < 1)
            settings.Problems.Add("session.autosaveDays: expected 1 or more days; keeping one day");
        if (settings.Style?.ToLowerInvariant() is not ("modern" or "classic"))
            settings.Problems.Add($"style: unknown value '{settings.Style}'; expected modern or classic; using modern");
        if (settings.TerminalColors?.ToLowerInvariant() is not ("profile" or "palette"))
            settings.Problems.Add($"terminalColors: unknown value '{settings.TerminalColors}'; expected profile or palette; using profile");
        if (settings.Density?.ToLowerInvariant() is not ("comfortable" or "compact" or "adaptive"))
            settings.Problems.Add($"density: unknown value '{settings.Density}'; expected comfortable, compact or adaptive; using comfortable");
        if (settings.ContextBar.Placement?.ToLowerInvariant() is not ("bottom" or "top"))
            settings.Problems.Add($"contextBar.placement: unknown value '{settings.ContextBar.Placement}'; expected bottom or top; using bottom");
        if (settings.Theme?.ToLowerInvariant() is not ("system" or "dark" or "light"))
            settings.Problems.Add($"theme: unknown value '{settings.Theme}'; expected system, dark or light; using system");
        _ = OverShell.Core.Appearance.PaletteSelection.From(settings.Palette, out var paletteProblem);
        if (paletteProblem is not null)
            settings.Problems.Add(paletteProblem);
        return settings;
    }
}
