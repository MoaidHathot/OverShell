using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Agents;
using OverShell.App.Terminal;
using OverShell.App.Terminal.Hyperlinks;
using OverShell.Config;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Integrations;

namespace OverShell.App;

/// <summary>
/// One terminal tab: a profile, its live session, and the surface that shows it.
/// <para>
/// Each tab keeps its own surface rather than sharing one and swapping sessions. The
/// scrollback buffer lives in the surface, not the session, so sharing a surface would
/// discard history every time you switched tabs.
/// </para>
/// <para>
/// This is the only type that touches <see cref="ITerminalSession"/> and
/// <see cref="ITerminalSurface"/>; the chrome sees a <see cref="View"/> and a handful of
/// properties. Keep it that way — it is what makes a second surface a local change.
/// </para>
/// </summary>
public sealed partial class TerminalTab : INotifyPropertyChanged, IDisposable, Core.Extensibility.ITab
{
    private readonly TerminalStreamState _stream = new();
    private bool _redrawOnAttach;
    private readonly Dispatcher _dispatcher;

    private string? _shellTitle;
    private readonly Core.Tabs.TabDirectory _directory;
    private long _outputVersion;
    private bool _isActive;
    private bool _detached;
    private bool _revealed;
    private bool _exitNotified;
    private bool _disposed;
    private DispatcherTimer? _revealTimeout;

    internal TerminalTab(TerminalProfile profile, ColorScheme scheme, Dispatcher dispatcher, AgentServices agents, string? userLabel = null, string? preamble = null, string? namingId = null, Core.Tabs.TabLifetime? lifetime = null, bool oneShot = false, string? processCommandLine = null, Hosting.LiveTab? live = null,
        bool allowProgramResume = false, Hosting.ReviewedLaunch? reviewed = null, string? literalDirectory = null)
    {
        if (live is not null) Id = live.Id;
        Lifetime = lifetime ?? Core.Tabs.TabLifetime.Standard;
        IsOneShot = oneShot;
        Profile = profile;
        Scheme = scheme;
        _dispatcher = dispatcher;
        _userLabel = Core.Tabs.TabLabels.Clean(userLabel) is { Length: > 0 } label ? label : null;
        NamingId = Core.Tabs.TabLabels.IsNamingId(namingId) ? namingId!.ToLowerInvariant() : Guid.NewGuid().ToString("N");

        Accent = TabAccent.For(profile.Id);
        EffectiveScheme = PaletteScheme ?? scheme;
        Background = TerminalThemeMapper.ToBrush(EffectiveScheme.Background);
        Foreground = TerminalThemeMapper.ToBrush(EffectiveScheme.Foreground);

        var startingDirectory = reviewed?.Program.Directory ?? live?.Saved.WorkingDirectory ?? literalDirectory ?? ResolveStartingDirectory(profile);

        // Seed the directory so the status bar is useful before the shell emits OSC 7/9;9.
        _directory = new Core.Tabs.TabDirectory(startingDirectory);

        var commandLine = reviewed?.Executable ?? processCommandLine ?? Expand(profile.CommandLine) ?? "powershell.exe";
        _vimRoot = Core.Input.KeyProfile.IsVim(ShellLaunch.ProgramFromCommandLine(commandLine));

        // A plain PowerShell launch takes the shell integration along (12.15); the detector
        // keeps looking at the profile's own command line, not at what was added to it.
        ShellIntegration = live is not null ? new ShellLaunchPlan(commandLine, false, "reconnected to a running terminal")
            : reviewed != null ? new ShellLaunchPlan(commandLine, false, "reviewed program launch")
            : oneShot ? new ShellLaunchPlan(commandLine, false, "explicit process launch") : agents.Detection.InjectShellIntegration
            ? InjectedScript.Value is { } script
                ? ShellLaunch.Inject(commandLine, script)
                : new ShellLaunchPlan(commandLine, false, "the integration script could not be written")
            : new ShellLaunchPlan(commandLine, false, "off (detection.injectShellIntegration)");

        var descriptor = new SessionDescriptor
        {
            CommandLine = ShellIntegration.CommandLine,
            AllowProgramResume = allowProgramResume && Lifetime.Restore && !Lifetime.Scratch && !oneShot &&
                ShellLaunch.ProgramFromCommandLine(commandLine) is not ("ssh" or "wsl"),
            ReviewedProgram = reviewed?.Program,
            WorkingDirectory = startingDirectory,
            ProfileId = profile.Id,
            ReloadEnvironment = agents.Compatibility.ReloadEnvironmentVariables,
            InheritedEnvironment = !agents.Compatibility.ReloadEnvironmentVariables && live is null
                ? Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                    .ToDictionary(e => (string)e.Key, e => e.Value?.ToString() ?? "", StringComparer.OrdinalIgnoreCase)
                : null,
            Preamble = preamble,
        };

        // Before the session exists: the stream's signals must have a listener from the first byte.
        InitializeAgent(agents, commandLine);

        (Session, Surface) = TerminalFactory.Create(agents.Client, Id, descriptor, live is not null);
        _redrawOnAttach = live is not null;

        Surface.ApplyTheme(EffectiveScheme, profile);
        if (live?.FontSize is { } size) Surface.SetFontSize(size);
        Surface.View.Visibility = Visibility.Hidden;

        // Breathing room so glyphs never touch the window chrome. The host grid paints
        // the same background, so this reads as terminal padding (a composed body paints
        // only this ring, see MainWindow.ApplyBackdrop).
        Surface.View.Margin = ViewMargin;

        Session.Started += (_, _) => _dispatcher.BeginInvoke(SessionStarted);
        Session.Exited += (_, _) => _dispatcher.BeginInvoke(NotifyExited);
        Surface.Ready += (_, _) => MarkRevealed();
        Surface.DropHandler = data =>
        {
            if (_disposed || !AcceptsInput) return false;
            var content = Input.TerminalClipboard.Read(data, new Input.TransferFileStore(Core.AppPaths.ClipboardDir), materializeImage: true);
            if (content.IsEmpty) return false;
            if (TransferRequested is { } deliver) deliver(this, content);
            else return false;
            Surface.Focus();
            return true;
        };
        Surface.TransferFailed += (_, error) => InputFailed?.Invoke(this, error.Message);

        Surface.Attach(Session);
        // Attach registers the renderer before the observer. A D mark can
        // complete an MCP request as soon as we publish it, so its final
        // cells must already be in the native buffer at that point.
        Session.OutputReceived += OnOutput;

        // Safety net: if the session never signals ready — a bad commandline, a shell
        // that dies instantly — reveal anyway rather than leaving a blank pane.
        _revealTimeout = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        _revealTimeout.Tick += (_, _) => MarkRevealed();
        _revealTimeout.Start();

        // Note: no KeyboardNavigation overrides here. Every mode either cycles focus
        // among the control's children or skips past the container — all of them mark
        // the key handled, so the shell never sees Tab. ShortcutRouter claims Tab and
        // the arrow keys and delivers them to the terminal directly instead.
    }

    public TerminalProfile Profile { get; }

    /// <summary>The profile's own colour scheme - what a duplicate or a restored tab starts from, whatever the palette.</summary>
    public ColorScheme Scheme { get; }

    /// <summary>
    /// The scheme every terminal takes while <c>terminalColors</c> is <c>palette</c>: the palette's own
    /// (12.32); null keeps each profile's. Set by the window; new tabs read it as they open.
    /// </summary>
    public static ColorScheme? PaletteScheme { get; set; }

    /// <summary>The scheme the terminal shows: <see cref="PaletteScheme"/> when set, else <see cref="Scheme"/>.</summary>
    public ColorScheme EffectiveScheme { get; private set; }

    /// <summary>
    /// Re-applies <see cref="PaletteScheme"/> (or the profile's scheme when it is cleared) to the live
    /// terminal and the chrome that wears its colours - the active tab, the margin ring - without
    /// restarting anything: the native control takes a new theme at any time.
    /// </summary>
    internal void ApplyPaletteScheme()
    {
        var wanted = PaletteScheme ?? Scheme;
        if (_disposed || ReferenceEquals(wanted, EffectiveScheme) || wanted == EffectiveScheme)
        {
            return;
        }

        EffectiveScheme = wanted;
        Surface.ApplyTheme(wanted, Profile);
        Background = TerminalThemeMapper.ToBrush(wanted.Background);
        Foreground = TerminalThemeMapper.ToBrush(wanted.Foreground);
        Raise(nameof(Background));
        Raise(nameof(Foreground));
        Raise(nameof(EffectiveScheme));
    }

    public ITerminalSession Session { get; }

    /// <summary>The margin every terminal view gets inside its host: padding between the glyphs and the chrome.</summary>
    public static readonly Thickness ViewMargin = new(10, 6, 2, 6);

    /// <summary>
    /// The ring a composed body's host paints around the view (12.20): the view margin, plus the
    /// control's scrollbar column on the right - a WPF element with a transparent track inside the
    /// view, beside the terminal's HWND, under which nothing else paints in composed mode. Without
    /// it that column is a strip of bare backdrop next to the body (12.25).
    /// </summary>
    public static Thickness BodyRing(double scrollBarWidth) => new(ViewMargin.Left, ViewMargin.Top, ViewMargin.Right + scrollBarWidth, ViewMargin.Bottom);

    public ITerminalSurface Surface { get; }

    /// <summary>The element the chrome hosts. Shorthand for <c>Surface.View</c>.</summary>
    public FrameworkElement View => Surface.View;

    public Brush Accent { get; }

    /// <summary>The terminal's background - the scheme in force (<see cref="EffectiveScheme"/>); notifies when the palette's scheme comes or goes.</summary>
    public Brush Background { get; private set; }

    /// <summary>The scheme's default foreground — what a hovered link is underlined with.</summary>
    public Brush Foreground { get; private set; }

    /// <summary>
    /// The application's emitted title when it is meaningful, else the profile
    /// name — without the state icon an agent puts in front (<see cref="TitleText.ForDisplay"/>);
    /// the state dot carries that. Detection reads the raw title.
    /// </summary>
    public string Title =>
        IsMeaningfulTitle(_shellTitle) ? TitleText.ForDisplay(_shellTitle) : Profile.Name;

    public string? WorkingDirectory => _directory.Current;

    /// <summary>
    /// Secondary line for the status bar. Prefers a real working directory, and only
    /// falls back to the shell's own title when that title is actually informative
    /// (shells love setting it to their own exe path).
    /// </summary>
    public string StatusDetail
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(WorkingDirectory))
            {
                return WorkingDirectory;
            }

            return IsMeaningfulTitle(_shellTitle) ? TitleText.ForDisplay(_shellTitle) : string.Empty;
        }
    }

    /// <summary>True once the session's process actually exists.</summary>
    public bool HasStarted => Session.HasStarted;

    /// <summary>
    /// True while the shell process is alive. Deliberately false before
    /// <see cref="HasStarted"/> — the session starts on a background thread, so callers
    /// must check <see cref="HasStarted"/> before treating this as "the shell died".
    /// </summary>
    public bool IsRunning => Session.IsRunning;
    public bool IsConnected => Session is not Hosting.RemoteSession { IsConnected: false };
    public bool AcceptsInput => Session is Hosting.RemoteSession remote ? remote.AcceptsInput : IsRunning;
    public bool PromptReady => AcceptsInput && !IsAgent && !IsOneShot && !PendingInput && !_stream.Alternate &&
        Agent.Program?.State is not (AgentState.Working or AgentState.Blocked) && ShellCommands.Ready;

    internal void InputAvailabilityChanged()
    {
        if (!AcceptsInput) ShellCommands.TakeBack();
        Raise(nameof(AcceptsInput));
        Raise(nameof(ReplyChannel));
        // A staged view must stay read-only until commit. Ordinary reconnects
        // already own input when Started arrives. Let the surface size itself first.
        if (!_redrawOnAttach || !AcceptsInput) return;
        _redrawOnAttach = false;
        if (Session is not Hosting.RemoteSession { ReplayTrimmed: true }) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed && (AlternateScreen || MouseTracking)) RequestRedraw();
        }, DispatcherPriority.Loaded);
    }

    internal bool RequestRedraw()
    {
        if (_disposed || Session is not Hosting.RemoteSession remote) return false;
        var (columns, rows) = Grid;
        if (!remote.RequestRedraw(columns, rows)) return false;
        _agents.Trace.Write($"[{Id}] requested full-screen redraw at {columns}x{rows} (alternate={AlternateScreen}, mouse={MouseTracking})");
        return true;
    }

    internal void HostDisconnected()
    {
        SuppressInput();
        OpenRequest = null;
        Raise(nameof(IsConnected));
        Raise(nameof(IsRunning));
        InputAvailabilityChanged();
        RaiseAgentProperties();
    }

    public int? ExitCode => Session.ExitCode;
    public bool IsOneShot { get; }
    public Core.Tabs.TabLifetime Lifetime { get; private set; }
    public bool IsScratch => Lifetime.Scratch;

    internal void SetLifetime(Core.Tabs.TabLifetime lifetime)
    {
        Lifetime = lifetime;
        Raise(nameof(Lifetime));
        Raise(nameof(IsScratch));
        Raise(nameof(DisplayLabel));
        Raise(nameof(Tooltip));
    }

    private bool _isCursor;

    /// <summary>The keyboard cursor of the sidebar or the dashboard rests on this tab (§12.16); the row or card outlines itself.</summary>
    public bool IsCursor
    {
        get => _isCursor;
        set
        {
            if (_isCursor != value)
            {
                _isCursor = value;
                Raise();
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;        set
        {
            if (_isActive == value)
            {
                return;
            }

            _isActive = value;
            UpdateVisibility();
            Raise();

            if (value)
            {
                _dispatcher.BeginInvoke(() =>
                {
                    // A picker, another tab or another application may have taken focus
                    // since this was queued. A delayed activation must respect that choice.
                    if (!_disposed && IsActive && !PresentationParked && !SuppressPaneFocus && Window.GetWindow(View)?.IsActive == true) Surface.Focus();
                }, DispatcherPriority.Input);
            }
        }
    }

    /// <summary>
    /// Shows the surface only once it has something to draw.
    /// <para>
    /// A freshly created native terminal owns a child HWND whose swapchain has not
    /// presented a frame yet. That surface composites as fully transparent, so revealing
    /// it immediately flashes the desktop through the window before the first paint
    /// lands. While the view stays hidden the host grid — painted with the profile's
    /// background — shows instead, so the transition is a solid colour throughout.
    /// </para>
    /// <para>A detached tab has a window of its own and is always shown there.</para>
    /// </summary>
    private void UpdateVisibility() =>
        View.Visibility = (_isActive || _detached || Floating || InPane) && _revealed ? Visibility.Visible : Visibility.Hidden;

    internal bool InPane { get; private set; }
    internal bool SuppressPaneFocus { get; set; }
    internal void ShowInPane(bool value)
    {
        InPane = value;
        UpdateVisibility();
    }

    public bool Floating { get; private set; }
    internal bool PresentationParked { get; set; }
    internal bool FloatingFocusRequested { get; set; }

    internal void SetFloating(bool floating)
    {
        Floating = floating;
        UpdateVisibility();
        Raise(nameof(Floating));
        Raise(nameof(DisplayLabel));
        Raise(nameof(Tooltip));
    }

    /// <summary>True while the tab's surface lives in a tear-off window (§12.12) rather than the main host.</summary>
    public bool Detached
    {
        get => _detached;
        internal set
        {
            if (_detached == value)
            {
                return;
            }

            _detached = value;
            _hwnd = 0; // re-found on demand; the HWND is the same, but cheap to be sure
            UpdateVisibility();
            Raise();
            Raise(nameof(Detail));
            Raise(nameof(SidebarDetail));
            Raise(nameof(Tooltip));
        }
    }

    private void MarkRevealed()
    {
        if (_revealed)
        {
            return;
        }

        _revealed = true;
        _revealTimeout?.Stop();

        // One turn at Render priority so the engine's first Present completes before the
        // window is unhidden.
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            UpdateVisibility();
            // Earlier activation callbacks may have run while the native surface was
            // still hidden. Complete that focus handoff once it can receive input, unless
            // a picker, another window/tab, or an editing field now owns the keyboard.
            if (!PresentationParked && !SuppressPaneFocus && (Floating ? FloatingFocusRequested : IsActive || Detached) && Window.GetWindow(View)?.IsActive == true &&
                System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase)
                Surface.Focus();
        }, DispatcherPriority.Render);
    }

    public event EventHandler? Exited;

    internal event Action<TerminalTab, string>? InputFailed;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>True while the application in the shell has asked for mouse clicks itself (DECSET 1000/1002/1003).</summary>
    public bool MouseTracking => _stream.MouseTracking;
    internal bool AlternateScreen => _stream.Alternate;

    /// <summary>
    /// Increments with every chunk the session produces. Lets the chrome tell whether what
    /// is on screen may have changed since it last looked — without knowing what changed.
    /// </summary>
    public long OutputVersion => Volatile.Read(ref _outputVersion);

    /// <summary>Writes text to the shell as if typed, verbatim.</summary>
    public void SendText(string text)
    {
        if (_disposed)
        {
            return;
        }

        ShellCommands.Input();
        Session.WriteInput(text);
    }

    /// <summary>
    /// Pastes the way Windows Terminal does: line endings become CR, other C0 controls
    /// are dropped, and the whole thing is bracketed when the application asked for it
    /// (DECSET 2004) — so a multi-line paste lands as one unit in shells that support it.
    /// </summary>
    public void Paste(string text)
    {
        if (_disposed || string.IsNullOrEmpty(text))
        {
            return;
        }

        ShellCommands.TakeBack();
        Session.WriteInput(Core.Input.TerminalPaste.Encode(text, _stream.BracketedPaste));
    }

    internal bool SupportsMultilineDraft => _stream.BracketedPaste;
    internal Action<TerminalTab, Input.TransferContent>? TransferRequested { get; set; }

    internal bool WriteComposerInput(string payload, bool submit, bool fromController = false)
    {
        if (_disposed || !AcceptsInput) return false;
        var bracketed = _stream.BracketedPaste;
        if (!submit && !bracketed && payload.IndexOfAny(['\r', '\n']) >= 0) return false;
        if (fromController) ShellCommands.Input(); else ShellCommands.TakeBack();
        var input = Core.Input.TerminalPaste.Encode(payload, bracketed) + (submit ? "\r" : "");
        if (Session is Hosting.RemoteSession remote) return remote.TryWritePrompt(input);
        Session.WriteInput(input);
        return true;
    }

    internal string FormatFiles(IEnumerable<string> paths) => Core.Input.FilePaste.Format(paths,
        Core.Input.FilePaste.StyleFor(Profile.CommandLine, IsAgent, LastProcessImages));

    internal void PasteFiles(IReadOnlyList<string> paths) => Paste(FormatFiles(paths));

    /// <summary>
    /// The link at an offset in a logical line, if any: a URL printed as text, else an OSC 8
    /// hyperlink whose visible text sits there. Pure text logic; safe on any thread.
    /// </summary>
    internal LinkMatch? ResolveLink(string line, int offset)
    {
        if ((HyperlinkDetector.MatchUrl(line, offset) ?? _stream.FindOsc8Link(line, offset)) is { } link) return link;
        foreach (System.Text.RegularExpressions.Match path in Core.Blocks.SmartOpen.Paths().Matches(line))
        {
            var token = path.Value.TrimEnd('.', ',', ';', ')', ']', ':');
            if (offset >= path.Index && offset < path.Index + token.Length) return new(token, path.Index, token.Length);
        }
        return null;
    }

    public string SelectedText() => Surface.GetSelectedText();

    public (int Columns, int Rows) Grid => Surface.Grid;

    public double? FontSize => Surface.FontSize;
    public double? DefaultFontSize => Surface.DefaultFontSize;

    public Core.Tabs.TabActionResult SetFontSize(double? points)
    {
        if (_disposed) return Core.Tabs.TabActionResult.Fail("The tab has closed");
        if (points is { } size && !Core.Tabs.TerminalFontSize.IsValid(size))
            return Core.Tabs.TabActionResult.Fail($"Font size must be {Core.Tabs.TerminalFontSize.Minimum}–{Core.Tabs.TerminalFontSize.Maximum} points");
        if (!Surface.SetFontSize(points)) return Core.Tabs.TabActionResult.Fail("This terminal does not support font-size changes");
        Raise(nameof(FontSize));
        return Core.Tabs.TabActionResult.Ok;
    }

    /// <summary>Whether the shell integration rode along on the command line, and if not, why (§12.15).</summary>
    public ShellLaunchPlan ShellIntegration { get; }
    private readonly bool _vimRoot;
    private bool _vimChild;
    internal bool IsVim => _vimRoot || _vimChild;

    /// <summary>Stops the surface from writing any further input into the session.</summary>
    public void SuppressInput() => Session.CloseInput();

    public void Dispose()
    {
        ShellCommands.TakeBack();
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _revealTimeout?.Stop();
        _revealTimeout = null;

        Session.OutputReceived -= OnOutput;
        _stream.Signal -= OnSignal;
        if (_hwnd != 0)
        {
            _agents.Screen.Forget(_hwnd);
        }

        // Input first, then the process, then the view: the surface keeps generating
        // focus traffic while it unloads, and that must land on a closed input path.
        Session.Dispose();
        Surface.Dispose();
    }

    // ------------------------------------------------------------ internals

    /// <summary>The script a PowerShell launch dot-sources for its shell integration; written once per process.</summary>
    private static readonly Lazy<string?> InjectedScript = new(() => IntegrationInstaller.EnsureInjectedScript(AppPaths.ShellIntegrationScript));

    private string? _localServer;
    private string _pendingAddress = "";
    internal string? TakeLocalServer() => Interlocked.Exchange(ref _localServer, null);

    /// <summary>Runs on the session's I/O thread — keep it cheap and marshal anything UI-facing.</summary>
    private void OnOutput(object? sender, string chunk)
    {
        if (Session is not Hosting.RemoteSession { Replaying: true } && (_pendingAddress.Length > 0 || chunk.Contains('h', StringComparison.OrdinalIgnoreCase)))
        {
            // ConPTY can split even the scheme across two reads. Only retain a bounded
            // unfinished candidate, never the terminal's whole stream.
            var text = _pendingAddress.Length == 0 ? chunk : _pendingAddress + chunk;
            if (Core.Blocks.SmartOpen.Server(text) is { } local) Volatile.Write(ref _localServer, local);
            var start = text.LastIndexOf("http", StringComparison.OrdinalIgnoreCase);
            if (start < 0) start = text.LastIndexOfAny(['h', 'H']);
            _pendingAddress = start >= 0 && text.Length - start <= 512 && !text.AsSpan(start).ContainsAny('\r', '\n', ' ') &&
                (text.Length - start <= 3 || text.AsSpan(start).StartsWith("http", StringComparison.OrdinalIgnoreCase)) ? text[start..] : "";
        }
        Interlocked.Increment(ref _outputVersion);
        var (title, cwd) = _stream.Observe(chunk);
        if (Session is not Hosting.RemoteSession { Replaying: true }) NoteOutput();

        if (title is null && cwd is null) return;

        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            // Mutate the model on the same thread that receives reports and finishes
            // probes. Posting only the notifications lets an older callback expose a
            // newer I/O-thread value under the wrong session's metadata.
            if (cwd is not null)
            {
                var previous = WorkingDirectory;
                _directory.Announce(cwd);
                DirectoryObservationCompleted(previous, "OSC");
            }

            // Even repeated title text is fresh evidence after an integration unloads.
            if (title is not null)
            {
                _shellTitle = title;
                Raise(nameof(Title));
                OnTitleChanged(title);
            }

            Raise(nameof(StatusDetail));
        });
    }

    /// <summary>Everything that shows the directory re-reads it. UI thread.</summary>
    private void RaiseWorkingDirectoryChanged()
    {
        InvalidateGit();
        Raise(nameof(WorkingDirectory));
        Raise(nameof(Project));
        Raise(nameof(ProjectAndBranch));
        RefreshLabelInputs();
        Raise(nameof(Detail));
        Raise(nameof(SidebarDetail));
        Raise(nameof(Tooltip));
        Raise(nameof(StatusDetail));
    }

    /// <summary>True once the shell has announced its directory itself (OSC 7 / 9;9); the probe then defers to it for the shell's own process.</summary>
    internal bool AnnouncesDirectory => _directory.AnnouncesDirectory;

    private void DirectoryObservationCompleted(string? previous, string via)
    {
        if (string.Equals(previous, WorkingDirectory, StringComparison.OrdinalIgnoreCase)) return;
        _agents.Trace.Write($"[{Id}] cwd: {WorkingDirectory} via {via}");
        RaiseWorkingDirectoryChanged();
    }

    private void ReleaseDirectory(string? source = null)
    {
        var previous = WorkingDirectory;
        _directory.Release(source);
        DirectoryObservationCompleted(previous, "integration released; shell location");
    }

    /// <summary>
    /// The process probe found the tab's shell somewhere else (§12.14). UI thread. Accepted
    /// unless the root shell announces its directory itself (exact and immediate) and the
    /// reading is about that same shell; a nested shell that does not announce
    /// (<c>cmd</c> inside an announcing <c>pwsh</c>) is still followed by the probe.
    /// </summary>
    internal void ApplyProbedWorkingDirectory(string cwd, string via, bool aboutRootShell, long? revision = null)
    {
        if (_disposed) return;
        var previous = WorkingDirectory;
        if (_directory.Probe(cwd, aboutRootShell, revision ?? _directory.Revision)) DirectoryObservationCompleted(previous, via);
    }

    /// <summary>
    /// Shells habitually set the title to their own executable path, which makes a
    /// useless tab label. Prefer the profile name in that case.
    /// </summary>
    private bool IsMeaningfulTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        if (title.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && (Path.IsPathRooted(title) || !title.Contains(' ')))
        {
            return false;
        }

        return !string.Equals(title, Profile.CommandLine?.Trim('"'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Raised once, the first time the shell process is observed to have exited.</summary>
    internal void NotifyExited()
    {
        // A tab the user closed is not news; the exit arrives on the dispatcher after Dispose.
        if (_exitNotified || _disposed)
        {
            return;
        }

        _exitNotified = true;
        // The exit callback has higher dispatcher priority than a pending
        // signal drain. Preserve a program's final report before marking exit.
        Drain();

        // The shell is gone; further keystrokes would hit a dead pseudoconsole.
        SuppressInput();

        Agent.OnExit(Session.ExitCode, DateTimeOffset.Now);

        Raise(nameof(IsRunning));
        InputAvailabilityChanged();
        Raise(nameof(ExitCode));
        Raise(nameof(Title));
        RaiseAgentProperties();
        Exited?.Invoke(this, EventArgs.Empty);
    }

    private void Raise([CallerMemberName] string? property = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property ?? string.Empty));

        // The context line is made of these; one place keeps it current wherever they change.
        if (property is nameof(ProjectAndBranch) or nameof(Harness) or nameof(ActivityText) or nameof(IsAgent))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ContextDetail)));
            if (property is nameof(Harness) or nameof(IsAgent))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HarnessName)));
            }
        }
    }

    /// <summary>The harness's display name (OpenCode, Copilot, ...) on an agent tab; null for a shell.</summary>
    public string? HarnessName => IsAgent ? Agent.Rules.DisplayName : null;

    /// <summary>
    /// The context bar's line after the label (12.32): "project · branch · harness · activity" - what
    /// a glance needs to know which work this is, without the tab's own second line.
    /// </summary>
    public string ContextDetail =>
        string.Join(" · ", new[] { ProjectAndBranch, HarnessName, IsAgent ? ActivityText : null }.Where(part => !string.IsNullOrWhiteSpace(part)));

    private static string? Expand(string? value) =>
        value is null ? null : Environment.ExpandEnvironmentVariables(value);

    internal static string ResolveStartingDirectory(TerminalProfile profile)
    {
        var candidate = Expand(profile.StartingDirectory);

        return !string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate)
            ? candidate
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }
}
