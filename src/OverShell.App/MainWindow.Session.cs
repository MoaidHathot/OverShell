using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Config;
using OverShell.Core;
using OverShell.Core.Integrations;
using OverShell.Core.Search;
using OverShell.Core.Settings;

namespace OverShell.App;

/// <summary>
/// What survives a restart and what arrives from outside (DESIGN.md §12.11, §12.13): the
/// session file written as the window closes and every couple of seconds while it runs —
/// so a crash or a power cut loses seconds, not the session — restored at the next start
/// with agents resumed; and the <c>overshell://</c> requests a second instance hands over
/// through a named pipe before exiting.
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// How often the live state is compared with the file. Two seconds is the window a
    /// crash can lose; the compare is a few microseconds and the write happens only on change.
    /// </summary>
    private static readonly TimeSpan SessionSaveInterval = TimeSpan.FromSeconds(2);

    private DateTimeOffset _lastSessionSave;
    private string _lastSessionJson = string.Empty;
    private bool _restoredSession;
    private bool _sessionClosed;
    private WindowState _lastVisibleState = WindowState.Normal;
    private SessionSnapshot? _previousSession;
    private readonly List<SavedTab> _recentlyClosed = [];
    private readonly List<(TerminalTab Tab, SavedWindow? Window)> _pendingDetach = [];
    private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;
    private bool _restoreHeld;
    private SessionScreens? _previousScreens;
    private readonly Dictionary<string, (long Version, SavedScreen Screen)> _screens = new(StringComparer.Ordinal);
    private DateTimeOffset _lastScreensSave;
    private bool _screensBusy;
    private static readonly TimeSpan ScreensSaveInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Each tab as the last save captured it while its program ran: what a tab Windows ended is
    /// saved as (<see cref="SessionSavePolicy"/>). After the exit the tab reads Exited, and saved
    /// like that its agent would not be resumed.
    /// </summary>
    private readonly Dictionary<string, SavedTab> _liveCaptures = new(StringComparer.Ordinal);

    /// <summary>The tabs whose exit the window has noticed, and whether Windows was signing out at the time.</summary>
    private readonly Dictionary<string, bool> _exitsNoticed = new(StringComparer.Ordinal);

    private DateTimeOffset _lastAutosave;
    private bool _autosaveBusy;

    /// <summary>Set by the command line (<c>--fresh</c>) before the window is built: skip the restore once.</summary>
    internal static bool StartFresh { get; set; }

    /// <summary>True when the last start reopened a saved session rather than the default profile.</summary>
    internal bool RestoredSession => _restoredSession;

    /// <summary>The file as it was when this run started, before this run overwrote it; null when there was none.</summary>
    internal SessionSnapshot? PreviousSession => _previousSession;

    /// <summary>Tabs closed by the user, oldest first, carried across restarts.</summary>
    internal IReadOnlyList<SavedTab> RecentlyClosed => _recentlyClosed;

    // ---------------------------------------------------------------- session

    private void InitializeSession(SessionSnapshot? upgrade = null)
    {
        // A minimized window reports RestoreBounds but forgets whether it was maximized
        // before; remembering the last visible state keeps the save honest.
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized)
            {
                _lastVisibleState = WindowState;
            }
        };

        // Back in the main window: the tear-off is no longer where the user looks.
        Activated += (_, _) =>
        {
            NoteActivated(null);
            _trace.Write("session: main window activated");
        };

        string? error = null;
        _previousSession = upgrade ?? (Reconnecting ? _live.Welcome.Layout : SessionSnapshot.Load(AppPaths.SessionFile, out error));
        if (upgrade == null && !Reconnecting && !_live.Launch.Temporary && _live.Launch.CloneLayout is null)
            _previousSession = HostCheckpoint.Latest(AppPaths.StateRoot, _previousSession);
        if (error is not null)
        {
            _trace.Write($"session: {error}");
        }

        string? screensError = null;
        _previousScreens = _settings.Session.ShowPreviousScreen == "never" ? null : SessionScreens.Load(AppPaths.SessionScreensFile, out screensError, new Hosting.WindowsShelf());
        if (screensError is not null)
        {
            _trace.Write($"session: screens: {screensError}");
        }

        if (_previousSession is not null)
        {
            _recentlyClosed.AddRange(_previousSession.RecentlyClosed.TakeLast(SessionSnapshot.RecentlyClosedLimit));

            // A session the last run never got to archive (it was killed) is archived now,
            // before this run's first save overwrites the only copy.
            if (_previousSession.Interrupted && !Reconnecting)
            {
                var archived = SessionHistory.Archive(AppPaths.StateRoot, _previousSession, out var archiveError);
                _trace.Write($"session: interrupted session {(archived is null ? $"not archived ({archiveError ?? "nothing new"})" : $"archived to {archived}")}");
            }
        }

        _commands.Register("tab.reopenClosed", "Reopen last closed tab or block", "Tabs", ReopenBlock, () => _recentlyClosed.Count > 0 || _closedContent.Count > 0, "Repeat to reopen earlier closures in order");
        _commands.Register(new Core.Commands.CommandDescriptor("session.history", "Session history…", "Workspaces", () => { OpenSessionHistory(); return true; },
            Description: "Search recently closed tabs, windows and autosaves. Restore one or several together.")
            { Keywords = ["recently closed", "recover tabs", "reopen windows", "restore workspace", "closed tabs", "history"] });
        _commands.Register("session.autosaves", "Session autosaves", "Settings", OpenAutosaves, description: "Copies of the session every few minutes - open one's tabs, or choose which");

        // The first autosave comes one interval after the start, not with it: the start's tabs
        // are the last run's, which its own autosaves and the session file already hold.
        _lastAutosave = _startedAt;

        if (_settings.Session.Restore && _settings.Session.RestoreWindows && !StartFresh)
        {
            ApplyPlacement(this, _previousSession?.Window, "main window");
        }

        _trace.Write($"session: restart with Windows - {ApplyRestart()}");

        Loaded += (_, _) =>
        {
            // The jump list needs the window's identity on the taskbar; the history and the
            // workspaces are known by now.
            UpdateJumpList();

            // After every Loaded handler: the notification pipeline (which carries the note
            // when the layout has no status bar) is created by one of the later ones.
            Dispatcher.BeginInvoke(AnnounceRestore, System.Windows.Threading.DispatcherPriority.Background);

            // The tear-offs wait for the first layout: a surface moves between windows only
            // once its HWND exists (§12.12), and that happens when the main host lays out.
            // ApplicationIdle, not Background: the view's own focus request is posted at
            // Input priority, and it would otherwise pull activation back to the main window
            // after a restored tear-off had been brought forward.
            if (_pendingDetach.Count > 0)
            {
                Dispatcher.BeginInvoke(RestoreTearOffs, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
        };
    }

    /// <summary>Puts a window where the session file says, clamped to the desktop that exists now (<see cref="WindowPlacement.Clamp"/>).</summary>
    private void ApplyPlacement(Window window, SavedWindow? saved, string what)
    {
        var desktop = new Bounds(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (WindowPlacement.Clamp(saved, desktop, window.MinWidth, window.MinHeight) is not { } bounds)
        {
            return;
        }

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = bounds.Left;
        window.Top = bounds.Top;
        window.Width = bounds.Width;
        window.Height = bounds.Height;
        if (saved!.Maximized)
        {
            window.WindowState = WindowState.Maximized;
        }

        // What Win32 was actually asked for, before anything else (a tiling window manager,
        // say) has had a chance to move the window: the evidence that the placement landed.
        window.SourceInitialized += (_, _) =>
        {
            if (GetWindowRect(new WindowInteropHelper(window).Handle, out var rect))
            {
                _trace.Write($"session: {what} created at physical {rect.Left},{rect.Top} {rect.Right - rect.Left}x{rect.Bottom - rect.Top}");
            }
        };

        _trace.Write($"session: {what} placed at {bounds.Left:F0},{bounds.Top:F0} {bounds.Width:F0}x{bounds.Height:F0}{(saved.Maximized ? " maximized" : string.Empty)}" +
                     (bounds.Left != saved.Left || bounds.Top != saved.Top || bounds.Width != saved.Width || bounds.Height != saved.Height ? $" (saved {saved.Left:F0},{saved.Top:F0} {saved.Width:F0}x{saved.Height:F0}, clamped to the desktop)" : string.Empty));
    }

    /// <summary>The status-bar note about how the previous run ended, when that is worth a word.</summary>
    private void AnnounceRestore()
    {
        if (Reconnecting) return;
        if (_restoreHeld)
        {
            ShowStatusMessage("OverShell closed unexpectedly twice right after starting; the session was not restored - Session history brings it back");
            return;
        }

        if (!_restoredSession && LostSessionAutosave() is { } lost)
        {
            var contents = lost.Blocks?.Blocks is { Length: > 0 } blocks ? $"{blocks.Length} blocks" : $"{lost.Tabs.Count} tab{(lost.Tabs.Count == 1 ? string.Empty : "s")}";
            ShowStatusMessage($"Nothing to restore from the last session; its autosave from {lost.SavedAt.ToLocalTime():HH:mm} has {contents} - Session autosaves opens it");
            return;
        }

        if (!_restoredSession || _previousSession is not { } saved)
        {
            return;
        }

        var count = _blocks.Count > Tabs.Count ? $"{_blocks.Count} block{(_blocks.Count == 1 ? string.Empty : "s")}" : $"{Tabs.Count} tab{(Tabs.Count == 1 ? string.Empty : "s")}";
        if (saved.Interrupted)
        {
            ShowStatusMessage($"Restored {count} from an interrupted session (saved {saved.SavedAt.ToLocalTime():HH:mm}) · new processes");
        }
        else if (saved.CloseReason == SessionCloseReason.SessionEnding)
        {
            ShowStatusMessage($"Restored {count} after Windows signed out or restarted");
        }
    }

    /// <summary>
    /// The last run's newest autosave with tabs, when this start had nothing of that run to
    /// restore although its user did not close it: the file came back empty, or unreadable, after
    /// a crash or a sign-out. Null after a clean close, a start with --fresh, or with restoring off.
    /// </summary>
    private ArchivedSession? LostSessionAutosave()
    {
        if (StartFresh || !_settings.Session.Restore || _previousSession is { Tabs.Count: > 0 } or { Blocks.Blocks.Length: > 0 } || _previousSession?.CloseReason == SessionCloseReason.Closed)
        {
            return null;
        }

        return SessionAutosaves.List(AppPaths.StateRoot).FirstOrDefault(a => a.HasContent &&
            (_previousSession?.StartedAt is not { } started || a.StartedAt == started));
    }

    private void RestoreTearOffs()
    {
        foreach (var (tab, placement) in _pendingDetach.ToArray())
        {
            if (Tabs.Contains(tab) && !tab.Detached)
            {
                Detach(tab, placement);
            }
        }

        _pendingDetach.Clear();

        // The saved active tab decides which window the user was in, not the order the
        // tear-offs were re-created in; a detached active tab brings its tear-off forward.
        if (_restoredSession && _previousSession is { } saved && saved.Tabs.ElementAtOrDefault(saved.ActiveIndex) is { Detached: true } && Tabs.ElementAtOrDefault(saved.ActiveIndex) is { Detached: true } activeDetached)
        {
            var window = _tearOffs.FirstOrDefault(w => ReferenceEquals(w.Tab, activeDetached));
            NoteActivated(window);
            if (window is not null)
            {
                BringTearOffForward(window, activeDetached, "restore");

                // The terminals reveal themselves a moment later (TerminalTab.MarkRevealed), and a
                // native child HWND becoming visible in the main window takes activation back.
                // One more time after that, then the user's clicks decide.
                var again = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
                again.Tick += (_, _) =>
                {
                    again.Stop();
                    if (_tearOffs.Contains(window))
                    {
                        BringTearOffForward(window, activeDetached, "restore, after reveal");
                    }
                };
                again.Start();
            }
        }
        else
        {
            NoteActivated(null);
        }
    }

    private void BringTearOffForward(TearOffWindow window, TerminalTab tab, string why)
    {
        // Activate() alone is refused here: the tear-off was just shown by a window that is
        // itself still completing activation. SetForegroundWindow from the foreground process
        // is allowed, and the tear-off focuses its terminal on Activated.
        var activated = window.Activate();
        var hwnd = new WindowInteropHelper(window).Handle;
        var foreground = hwnd != 0 && SetForegroundWindow(hwnd);
        NoteActivated(window);
        _trace.Write($"session: active tab [{tab.Id}] is detached; its tear-off brought forward ({why}: Activate={activated}, SetForegroundWindow={foreground})");
    }

    /// <summary>Reopens the saved tabs, or the default profile when there is nothing to reopen. Returns the view to show.</summary>
    private string RestoreOrOpenDefault(SessionSnapshot? requested = null)
    {
        var view = _settings.View;

        if (StartFresh)
        {
            _trace.Write("session: --fresh, the saved session is not restored (it stays in the history)");
        }
        else if (_settings.Session.Restore && _previousSession is { Tabs.Count: > 0 } or { Blocks.Blocks.Length: > 0 } && RestorePolicy.ShouldHold(_previousSession, SessionHistory.List(AppPaths.StateRoot)))
        {
            // Two runs in a row died within a minute of starting with this session: whatever
            // is in it may be what brings the program down. Start plain; the session is in
            // the history (the interrupted file was archived at InitializeSession).
            _restoreHeld = true;
            _trace.Write($"session: the last {RestorePolicy.Strikes} runs ended within {RestorePolicy.EarlyDeath.TotalSeconds:F0} s of starting, interrupted; not restoring (held, in the history)");
        }
        else if ((requested ?? (_settings.Session.Restore ? _previousSession : null)) is { } saved)
        {
            var plans = _live.Launch.RestoreUpgrade is { } recovery
                ? HostUpgrade.RestorePlans(saved, recovery.Stamp, _catalog, _agents.Rules, _settings)
                : SessionRestore.PlanAll(saved.Tabs, saved.ActiveIndex, t => RestoreCommandLine(ProfileFor(t)), _agents.Rules, _settings.Session);
            for (var i = 0; i < saved.Tabs.Count; i++)
            {
                var tab = OpenSavedTab(saved.Tabs[i], activate: false, plans[i], saved.SavedAt, cold: requested == null && !Reconnecting);
                if (tab is not null && saved.Tabs[i].Detached && _settings.Session.RestoreWindows)
                {
                    _pendingDetach.Add((tab, saved.Tabs[i].Window));
                }
            }

            if (Tabs.Count > 0) ActiveTab = Tabs[Math.Clamp(saved.ActiveIndex, 0, Tabs.Count - 1)];
            if (saved.Blocks is { } workspace) RestoreBlocks(workspace, live: false);
            if (_blocks.Count > 0)
            {
                foreach (var (viewId, layout) in saved.LayoutOverrides)
                {
                    _layoutOverrides[viewId] = layout;
                }

                if (AppSettings.ViewOrder.Contains(saved.View, StringComparer.OrdinalIgnoreCase))
                {
                    view = saved.View;
                }

                _restoredSession = true;
                _trace.Write($"session: restored {_blocks.Count} block(s) from {AppPaths.SessionFile} (saved {saved.SavedAt:HH:mm:ss}, {(saved.Interrupted ? "interrupted" : saved.CloseReason?.ToString().ToLowerInvariant() ?? "v1")})");
                return view;
            }
        }
        if (requested != null) throw new InvalidOperationException("No restorable terminals or apps remain in this snapshot");
        if (Tabs.Count == 0 && _live.Launch.Links is [var link] && ProtocolRequest.Parse(link) is { Action: ProtocolAction.New } open &&
            HereFolder(open) is { } folder && _catalog.DefaultProfile is { } initial)
        {
            AddTab(initial, activate: true, WelcomePreamble(), literalDirectory: folder);
            _initialFolder = folder;
            return "terminal";
        }
        if (Tabs.Count == 0 && !_restoreHeld && _apps.Settings.Startup is { } startup && !StartFresh && OpenConfiguredTab(startup)) return view;
        if (Tabs.Count == 0 && _catalog.DefaultProfile is { } defaultProfile)
        {
            AddTab(defaultProfile, activate: true, WelcomePreamble());
        }

        return view;
    }

    /// <summary>The saved tab's profile, else the default; null when nothing launchable exists.</summary>
    private TerminalProfile? ProfileFor(SavedTab savedTab)
    {
        return _catalog.ResolveRestoredProfile(savedTab.ProfileId, savedTab.ProfileName, out _);
    }

    /// <summary>The command line the planner judges: expanded, as the tab would launch it.</summary>
    private static string? RestoreCommandLine(TerminalProfile? profile) =>
        profile?.CommandLine is { } commandLine ? Environment.ExpandEnvironmentVariables(commandLine) : null;

    /// <summary>
    /// Reopens one remembered tab: its profile (the default when the profile is gone), its
    /// directory when it still exists, its label and group, and — when an agent was
    /// running — the agent, the way <see cref="SessionRestore.Plan"/> says is safe for the
    /// profile: relaunched with resume arguments when the program is the agent, typed into
    /// the shell otherwise. <paramref name="savedAt"/> is when the archive or autosave it comes
    /// from was written, for the restore note. Null when no launchable profile exists at all.
    /// </summary>
    internal TerminalTab? OpenSavedTab(SavedTab savedTab, bool activate, ResumePlan? plan = null, DateTimeOffset? savedAt = null, int? reopenIndex = null, bool cold = false)
    {
        var profile = _catalog.ResolveRestoredProfile(savedTab.ProfileId, savedTab.ProfileName, out var profileNote);
        if (profile is null)
        {
            return null;
        }

        plan ??= SessionRestore.Plan(savedTab, RestoreCommandLine(profile), _agents.Rules, _settings.Session);
        string? programNote = null;
        var reviewed = cold && profileNote == null && savedTab.ProgramTicket != null
            ? ReviewProgram(savedTab, out programNote) : null;

        var savedDirectory = savedTab.WorkingDirectory;
        if (!string.IsNullOrWhiteSpace(savedDirectory) && Directory.Exists(savedDirectory))
        {
            profile = profile with { StartingDirectory = savedDirectory };
        }
        else savedDirectory = null;

        if (plan.Mode == ResumeMode.Relaunch)
        {
            profile = profile with { CommandLine = plan.Command };
        }

        var naming = savedTab.NamingId ?? savedTab.Id;
        // An explicit second copy must not steal the first tab's persisted
        // identity. Otherwise both panes map to one terminal on the next restore.
        if (naming != null && Tabs.Any(t => t.NamingId.Equals(naming, StringComparison.OrdinalIgnoreCase))) naming = null;
        var at = Math.Clamp(reopenIndex ?? Tabs.Count, 0, Tabs.Count);
        var tab = AddTab(profile, activate, PreambleFor(savedTab), savedTab.Extra, naming, savedTab.Label, lifetime: savedTab.Lifetime,
            birth: new(at, savedTab.Group, Math.Min(at, _layout.Pages.Count), "restore"), reviewed: reviewed, literalDirectory: savedDirectory);
        Block(tab.Id).ControlDenied = savedTab.ControlDenied;
        if (savedTab.ProgramTicket == null)
        {
            tab.RecoveredAttention = savedTab.Pending;
            tab.SeedResume(savedTab.SessionId, savedTab.ResumeCommand ?? (plan.Mode == ResumeMode.Typed ? plan.Command : null), savedTab.SessionTitle);
        }

        if (plan.Mode == ResumeMode.Typed)
        {
            tab.ScheduleResume(plan.Command!);
        }

        var when = (savedTab.ClosedAt ?? savedAt ?? _previousSession?.SavedAt)?.ToLocalTime().ToString("HH:mm") ?? "earlier";
        var how = programNote ?? plan.Mode switch
        {
            ResumeMode.Relaunch => $"relaunched `{plan.Command}` ({plan.Reason})",
            ResumeMode.Typed => $"typed `{plan.Command}` ({plan.Reason})",
            _ when savedTab.AgentRunning => $"agent not resumed ({plan.Reason})",
            _ => "directory only",
        };
        tab.RestoreNote = $"restored from {when} · {how}" + (profileNote is null ? string.Empty : " · " + profileNote);
        if (profileNote is not null) _trace.Write($"[{tab.Id}] restore: {profileNote}");
        if (savedTab.AgentRunning)
        {
            _trace.Write($"[{tab.Id}] restore: {savedTab.Harness ?? "agent"} {plan.Mode.ToString().ToLowerInvariant()} - {plan.Reason}{(plan.Command is null ? string.Empty : $": {plan.Command}")}");
        }

        return tab;
    }

    /// <summary>One tab as the session file remembers it.</summary>
    private SavedTab CaptureTab(TerminalTab t, DateTimeOffset? closedAt = null) => new()
    {
        Id = t.Id,
        ControlDenied = _blocks.TryGetValue(t.Id, out var block) && !Controllable(block),
        NamingId = t.NamingId,
        ProfileId = t.Profile.Id,
        ProfileName = t.Profile.Name,
        WorkingDirectory = t.WorkingDirectory,
        Label = t.UserLabel,
        SessionTitle = t.IsAgent ? t.SessionTitle : null,
        Pending = t.OpenRequest is { } request ? new(request.Title, request.At) : t.RecoveredAttention,
        TerminalTitle = t.Title,
        Project = t.Project,
        Group = t.Group,
        Harness = t.Harness,
        AgentRunning = !t.IsOneShot && t.IsAgent && t.State is not (Core.Agents.AgentState.Exited or Core.Agents.AgentState.Unknown),
        SessionId = t.Agent.SessionId,
        ResumeCommand = t.ResumeCommand,
        ProgramTicket = closedAt == null && CanResumePrograms && t.Session is RemoteSession remote ? remote.ProgramTicket : null,
        Detached = t.Detached,
        Window = t.Detached ? CaptureWindow(_tearOffs.FirstOrDefault(w => ReferenceEquals(w.Tab, t)), WindowState.Normal) : null,
        ClosedAt = closedAt,
        Extra = t.Properties.Count > 0 ? new Dictionary<string, string>(t.Properties, StringComparer.OrdinalIgnoreCase) : null,
        Lifetime = t.Lifetime == Core.Tabs.TabLifetime.Standard ? null : t.Lifetime,
    };

    /// <summary>A window's placement in DIPs, or null before it has been laid out.</summary>
    private static SavedWindow? CaptureWindow(Window? window, WindowState lastVisible)
    {
        if (window is null)
        {
            return null;
        }

        var maximized = (window.WindowState == WindowState.Minimized ? lastVisible : window.WindowState) == WindowState.Maximized;
        var bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight)
            : window.RestoreBounds;
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0 || double.IsNaN(bounds.X) || double.IsNaN(bounds.Y))
        {
            return null;
        }

        return new SavedWindow { Left = bounds.X, Top = bounds.Y, Width = bounds.Width, Height = bounds.Height, Maximized = maximized };
    }

    /// <summary>
    /// The session as it stands. Which tabs it keeps, and as what, is <see cref="SessionSavePolicy"/>'s
    /// call: a tab whose program Windows ended - a sign-out or a restart ends every shell before
    /// the window hears of it - is saved as its last capture from while it ran.
    /// </summary>
    private SessionSnapshot BuildSessionSnapshot(SessionCloseReason? reason, bool live = false)
    {
        var windowsEnding = WindowsEnding;
        var retained = new List<TerminalTab>();
        var saved = new List<SavedTab>();
        foreach (var t in Tabs)
        {
            var noticed = _exitsNoticed.TryGetValue(t.Id, out var whileEnding) ? (bool?)whileEnding : null;
            switch (SessionSavePolicy.For(new TabSaveFacts(t.Lifetime.Restore, t.HasStarted, t.IsRunning, t.IsOneShot, t.ExitCode, noticed), windowsEnding))
            {
                case TabSave.Now:
                    var capture = CaptureTab(t);
                    _liveCaptures[t.Id] = capture;
                    retained.Add(t);
                    saved.Add(capture);
                    break;

                case TabSave.AsBeforeExit:
                    retained.Add(t);
                    saved.Add(_liveCaptures.GetValueOrDefault(t.Id) ?? CaptureTab(t));
                    break;
            }
        }

        // A closed tab takes what was known about it along.
        foreach (var id in _liveCaptures.Keys.Where(id => !_tabsById.ContainsKey(id)).ToList()) _liveCaptures.Remove(id);
        foreach (var id in _exitsNoticed.Keys.Where(id => !_tabsById.ContainsKey(id)).ToList()) _exitsNoticed.Remove(id);

        var selected = FocusedTab() ?? ActiveTab;
        var index = selected is null ? -1 : retained.IndexOf(selected);
        if (index < 0)
        {
            var fallback = _navigationHistory.Last(null, id => retained.Any(t => t.Id == id));
            index = retained.FindIndex(t => t.Id == fallback);
        }
        return new SessionSnapshot
        {
            SavedAt = DateTimeOffset.Now,
            StartedAt = _startedAt,
            CloseReason = reason,
            View = _viewId,
            ActiveIndex = Math.Max(0, index),
            Window = CaptureWindow(this, _lastVisibleState),
            Tabs = saved,
            Blocks = CaptureBlocks(live ? Tabs : retained, live),
            LayoutOverrides = new Dictionary<string, string>(_layoutOverrides, StringComparer.OrdinalIgnoreCase),
            RecentlyClosed = _recentlyClosed.TakeLast(SessionSnapshot.RecentlyClosedLimit).ToList(),
        };
    }

    /// <summary>
    /// A tab's program ended (once per tab, on the dispatcher): whether Windows was signing out
    /// at that moment decides, with the exit code, whether the session keeps the tab as it was.
    /// </summary>
    private void NoteExited(TerminalTab tab)
    {
        var windowsEnding = WindowsEnding;
        _exitsNoticed[tab.Id] = windowsEnding;
        if (tab.Lifetime.Restore && !tab.IsOneShot && SessionSavePolicy.EndedByWindows(tab.ExitCode, windowsEnding))
        {
            _trace.Write($"[{tab.Id}] session: ended by Windows (exit code {(tab.ExitCode is { } code ? $"0x{code:X8}" : "-")}{(windowsEnding ? ", signing out" : string.Empty)}); kept in the session as it was{(_liveCaptures.ContainsKey(tab.Id) ? string.Empty : " - no capture of it running, saved as it is")}");
        }
    }

    /// <summary>
    /// Windows is signing the user out, alone or as part of a restart or shutdown: SM_SHUTTINGDOWN,
    /// which despite its name reports the sign-out (devblogs.microsoft.com/oldnewthing/20180705-00),
    /// or a WM_QUERYENDSESSION already received.
    /// </summary>
    private bool WindowsEnding => _sessionEnding || WindowsSigningOut();

    /// <summary>Whether Windows is signing out right now; replaceable so a self-test can say yes without signing anyone out.</summary>
    internal static Func<bool> WindowsSigningOut { get; set; } = () => GetSystemMetrics(SmShuttingDown) != 0;

    /// <summary>
    /// The tab the user was last looking at: the tear-off's tab when a tear-off was the
    /// OverShell window activated most recently, else the main window's active tab.
    /// Detaching the active tab moves <see cref="ActiveTab"/> to its neighbour, so the main
    /// window alone would forget that the torn-off tab was the one in use.
    /// </summary>
    private TerminalTab? FocusedTab() => _lastActivatedTearOff is { } w && _tearOffs.Contains(w) ? w.Tab : ActiveTab;

    private TearOffWindow? _lastActivatedTearOff;

    /// <summary>Called by the windows as they activate: the main window clears the tear-off memory, a tear-off sets it.</summary>
    internal void NoteActivated(TearOffWindow? tearOff)
    {
        _lastActivatedTearOff = tearOff;
        VisitTab(tearOff?.Tab ?? ActiveTab);
    }

    /// <summary>A tab's extension state changed: write the session if it differs (it carries the properties).</summary>
    internal void SaveSessionSoon() => SaveSession();

    /// <summary>
    /// Writes the session file when something changed; with a <paramref name="reason"/>,
    /// unconditionally — that is the window closing, and nothing is written after it, so
    /// a late heartbeat cannot turn "closed" back into "running".
    /// </summary>
    internal bool SaveSession(bool force = false, SessionCloseReason? reason = null)
    {
        if (_sessionClosed || _handoff is not null || _superseded || _staged.Count > 0)
        {
            return false;
        }

        var snapshot = BuildSessionSnapshot(reason);
        var json = snapshot.ComparableJson();
        if (!force && reason is null && json == _lastSessionJson)
        {
            return true;
        }

        if (snapshot.Save(AppPaths.SessionFile, out var error))
        {
            _lastSessionJson = json;
            _sessionClosed = reason is not null;
            if (reason is not null)
            {
                var archived = SessionHistory.Archive(AppPaths.StateRoot, snapshot, out var archiveError);
                _trace.Write($"session: {reason.ToString()!.ToLowerInvariant()}, {(archived is null ? $"not archived ({archiveError ?? "nothing new"})" : $"archived to {archived}")}");
            }
            return true;
        }
        else
        {
            _trace.Write($"session: could not save: {error}");
            return false;
        }
    }

    /// <summary>Heartbeat step: the periodic save.</summary>
    private void TickSession(DateTimeOffset now)
    {
        if (_handoff is not null || _superseded || _staged.Count > 0) return;
        if (now - _lastSessionSave >= SessionSaveInterval)
        {
            _lastSessionSave = now;
            SaveSession();
        }

        TickAutosave(now);

        if (_settings.Session.ShowPreviousScreen != "never" && !_screensBusy && now - _lastScreensSave >= ScreensSaveInterval)
        {
            _lastScreensSave = now;
            _ = SaveScreensAsync();
        }
    }

    /// <summary>
    /// Heartbeat step: every <c>session.autosaveMinutes</c>, a copy of the session among the
    /// autosaves when its tabs changed (§12.31) - taken here, written off the dispatcher.
    /// </summary>
    private void TickAutosave(DateTimeOffset now)
    {
        var minutes = _settings.Session.AutosaveMinutes;
        if (minutes <= 0 || _autosaveBusy || _sessionClosed || now - _lastAutosave < TimeSpan.FromMinutes(minutes))
        {
            return;
        }

        _lastAutosave = now;
        var snapshot = BuildSessionSnapshot(null);
        if (snapshot.Tabs.Count == 0 && snapshot.Blocks?.Blocks is not { Length: > 0 })
        {
            return;
        }

        _autosaveBusy = true;
        var days = _settings.Session.AutosaveDays;
        _ = Task.Run(() =>
        {
            string? path = null, error = null;
            try
            {
                path = SessionAutosaves.Write(AppPaths.StateRoot, snapshot, days, out error);
            }
            catch (Exception e)
            {
                // Whatever went wrong, the next autosave must still come.
                error = e.Message;
            }

            Dispatcher.BeginInvoke(() =>
            {
                _autosaveBusy = false;
                TraceAutosave(snapshot, path, error);
            });
        });
    }

    /// <summary>An autosave now, on this thread (the self-tests): the file written, or null when the tabs are the newest autosave's.</summary>
    internal string? AutosaveNow()
    {
        var snapshot = BuildSessionSnapshot(null);
        var path = SessionAutosaves.Write(AppPaths.StateRoot, snapshot, _settings.Session.AutosaveDays, out var error);
        TraceAutosave(snapshot, path, error);
        return path;
    }

    /// <summary>Makes the next heartbeat take its autosave without waiting out the interval (the self-tests).</summary>
    internal void AutosaveSoon() => _lastAutosave = DateTimeOffset.MinValue;

    private void TraceAutosave(SessionSnapshot snapshot, string? path, string? error)
    {
        if (path is not null)
        {
            _trace.Write($"session: autosaved {snapshot.Tabs.Count} tab(s) to {path}");
        }
        else if (error is not null)
        {
            _trace.Write($"session: autosave failed: {error}");
        }
    }

    /// <summary>
    /// The last rows of every tab whose screen changed since last time, to the screens file
    /// (§12.14). One UIA read per changed tab, a few milliseconds each; hidden tabs read fine.
    /// </summary>
    private async Task SaveScreensAsync()
    {
        _screensBusy = true;
        try
        {
            var changed = false;
            foreach (var tab in Tabs.ToArray())
            {
                var version = tab.OutputVersion;
                if (!tab.Lifetime.Restore || (!tab.IsRunning && !tab.IsOneShot) || (_screens.TryGetValue(tab.Id, out var known) && known.Version == version))
                {
                    continue;
                }

                var limit = Math.Clamp(_settings.Session.RecoveryRows, 1, 2000);
                IReadOnlyList<string>? rows;
                try
                {
                    var tail = await _agents.Screen.ReadBufferAsync(tab.TerminalHwnd, 65536);
                    rows = tail.Text.ReplaceLineEndings("\n").Split('\n');
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    rows = await _agents.Screen.ReadRowsAsync(tab.TerminalHwnd);
                }
                if (_sessionClosed)
                {
                    return;
                }

                if (rows is null)
                {
                    continue;
                }

                _screens[tab.Id] = (version, new SavedScreen { Rows = SessionScreens.Trim(rows, limit), At = DateTimeOffset.Now });
                changed = true;
            }

            foreach (var gone in _screens.Keys.Where(id => !_tabsById.TryGetValue(id, out var tab) || !tab.Lifetime.Restore).ToArray())
            {
                _screens.Remove(gone);
                changed = true;
            }

            if (changed && !_sessionClosed && !_superseded && _settings.Session.ShowPreviousScreen != "never")
            {
                var file = new SessionScreens { Tabs = _screens.ToDictionary(kv => kv.Key, kv => kv.Value.Screen, StringComparer.Ordinal) };
                var error = await Task.Run(() => file.Save(AppPaths.SessionScreensFile, out var problem, new Hosting.WindowsShelf()) ? null : problem);
                if (error != null)
                {
                    _trace.Write($"session: screens: could not save: {error}");
                }
            }
        }
        finally
        {
            _screensBusy = false;
        }
    }

    /// <summary>
    /// The ghost for a restored tab: its previous rows dimmed, with a rule saying when they
    /// were last seen - when the setting and the way the last run ended call for it.
    /// </summary>
    private string? PreambleFor(SavedTab savedTab)
    {
        var mode = _settings.Session.ShowPreviousScreen;
        if (mode == "never" || savedTab.Id is null || _previousScreens is null || !_previousScreens.Tabs.TryGetValue(savedTab.Id, out var screen) || screen.Rows.Count == 0)
        {
            return null;
        }

        var interrupted = _previousSession?.Interrupted == true || _previousSession?.CloseReason == SessionCloseReason.SessionEnding;
        if (mode != "always" && !interrupted)
        {
            return null;
        }

        var caption = $"{(_previousSession?.Interrupted == true ? "interrupted" : "previous session")} {screen.At.ToLocalTime():HH:mm}, the screen before";
        return SessionScreens.Preamble(screen, caption);
    }

    // ---------------------------------------------------------------- closing

    private bool _closeConfirmed;
    private bool _askingToClose;
    private bool _sessionEnding;

    /// <summary>Self-tests close the window programmatically with agents mid-report; they opt out of the question except where they test it.</summary>
    internal static bool AutoConfirmClose { get; set; }

    /// <summary>Windows is signing out or restarting: no question, the save already happened (App.SessionEnding).</summary>
    internal void NoteSessionEnding() => _sessionEnding = true;

    /// <summary>Closes without the question - the answer "close anyway", or a caller that has asked already.</summary>
    internal void CloseWithoutAsking()
    {
        _closeConfirmed = true;
        Close();
    }

    private string WorkspaceKey => $"{_live.Launch.Pool ?? "default"}/{_live.Name}";
    private string? WorkspaceClosePolicy => _settings.Instances.Badge(_live.Launch.Pool, _live.Name).OnWindowClose;
    private static bool BusyAgent(TerminalTab t) => t.State is Core.Agents.AgentState.Working or Core.Agents.AgentState.Blocked;

    private bool _reviewingClose;

    private static string CloseDetail(TerminalTab tab) => tab switch
    {
        { State: Core.Agents.AgentState.Blocked } => tab.StateText,
        { PendingInput: true } => "input pending",
        { IsAgent: false, Agent.CommandStarted: { } since } => $"command running for {Math.Max(0, (int)(DateTimeOffset.Now - since).TotalSeconds)} s",
        { State: Core.Agents.AgentState.Working } => "working",
        { Unread: true } => $"{tab.StateText} · unseen",
        { IsOneShot: true } => "process running",
        _ => tab.LastProcessImages.FirstOrDefault() ?? "program running"
    };

    private bool NeedsCloseReview(TerminalTab tab) => _settings.Session.ConfirmCloseBusyTabs &&
        (Ongoing(tab) || tab.Unread && tab.NeedsAttention || tab.PendingInput || Tabs.Count == 1 && HasComposerDraft);

    private bool ReviewTabClose(TerminalTab tab)
    {
        if (AutoConfirmClose || WindowsEnding) return true;
        if (_reviewingClose || _askingToClose || _handoff != null || _superseded || !Tabs.Contains(tab)) return false;
        if (!NeedsCloseReview(tab)) return true;
        var owner = OwnerForTab(tab);
        var session = tab.SessionId;
        var job = tab.Agent.CommandStarted;
        _reviewingClose = true;
        try
        {
            var prompt = new SessionPrompt(owner, "Close this terminal?",
                "Closing ends the process. Reopening a tab can restore its folder, but not a running job.",
                $"{tab.DisplayLabel}  ·  {CloseDetail(tab)}\n{tab.WorkingDirectory}\nPID {tab.Session.ProcessId}",
                "End terminal", destructive: true);
            prompt.Cancel.Content = "Keep open";
            if (prompt.Ask() != SessionChoice.Proceed) return false;
            // ShowDialog pumps the dispatcher. Don't apply the prior answer
            // to another command, conversation or owner of this terminal.
            if (IsVisible && HostConnected && !_superseded && _handoff == null && Tabs.Contains(tab) &&
                session == tab.SessionId && (tab.Agent.CommandStarted == null || job == tab.Agent.CommandStarted)) return true;
            ShowStatusMessage("The terminal changed. Close cancelled.");
            return false;
        }
        finally { _reviewingClose = false; RefocusOwner(owner); }
    }

    // Cancel the first WM_CLOSE, then ask on a fresh dispatcher turn. No
    // nested closing event can bypass a pending confirmation or settings save.
    internal bool ConfirmClose()
    {
        if (_closeConfirmed || WindowsEnding || AutoConfirmClose || Tabs.Count == 0)
        {
            return true;
        }

        if (_askingToClose || _reviewingClose) return false;
        var action = _settings.Session.CloseAction(_live.Launch.Temporary, Tabs.Any(Ongoing), WorkspaceClosePolicy);
        if (action != WindowCloseAction.Ask)
        {
            _preserveHost = action == WindowCloseAction.Disconnect;
            return true;
        }

        _askingToClose = true;
        Dispatcher.BeginInvoke(AskToClose);
        return false;
    }

    private async void AskToClose()
    {
        try
        {
            if (!IsVisible || !HostConnected || _handoff is not null || WindowsEnding) return;
            _palette?.Close();
            var name = WorkspaceKey;
            var ids = Tabs.Select(t => t.Id).ToHashSet();
            bool StillCurrent() => IsVisible && HostConnected && _handoff is null && !WindowsEnding &&
                name == WorkspaceKey && ids.SetEquals(Tabs.Select(t => t.Id));
            var waiting = Tabs.Count(t => t.State == Core.Agents.AgentState.Blocked);
            var prompt = new CloseWorkspaceWindow(this, WorkspaceTitle, ids.Count, Tabs.Count(Ongoing) - waiting, waiting, _live.Launch.Temporary);
            prompt.ShowDialog();
            if (prompt.Choice is not { } choice) return;
            if (!StillCurrent()) { ShowStatusMessage("The workspace changed. Close cancelled."); return; }
            var reviewed = Tabs.Where(Ongoing).ToArray();
            if (choice == WindowCloseAction.Terminate && _settings.Session.ConfirmCloseWithAgents && reviewed.Length > 0)
            {
                var active = reviewed.Select(t => $"{t.Label} · {CloseDetail(t)}");
                var warning = new SessionPrompt(this, "End running work?", $"Ending {WorkspaceTitle} closes all {ids.Count} terminals and may interrupt these tasks.",
                    string.Join('\n', active), "Close all terminals", destructive: true);
                if (warning.Ask() != SessionChoice.Proceed || !StillCurrent()) return;
            }
            if (!_live.Launch.Temporary && prompt.Remember.IsChecked == true &&
                !await SetWorkspaceCloseAsync(name, choice == WindowCloseAction.Disconnect ? "disconnect" : "terminate")) return;
            // Rendering the confirmation and waiting for the file lock both
            // pump the dispatcher. A different agent may now be at work.
            if (!StillCurrent() || choice == WindowCloseAction.Terminate && _settings.Session.ConfirmCloseWithAgents &&
                Tabs.Any(t => Ongoing(t) && !reviewed.Contains(t)))
            {
                ShowStatusMessage("The workspace changed. Close cancelled.");
                return;
            }
            if (choice == WindowCloseAction.Disconnect) Disconnect();
            else CloseWithoutAsking();
        }
        finally
        {
            _askingToClose = false;
            if (IsVisible && HostConnected) RefocusOwner(this);
        }
    }

    private async Task<bool> SetWorkspaceCloseAsync(string key, string? policy)
    {
        if (!IsVisible || key != WorkspaceKey) return false;
        var error = await SettingsFiles.SetAsync(["instances", "profiles", key, "onWindowClose"], Jsonc.Serialize(policy), "OverShell");
        if (!IsVisible) return false;
        if (error is not null) { ShowStatusMessage($"Could not save close behavior: {error}", keepOnReload: true); return false; }
        ReloadConfiguration(all: false, settings: true);
        ShowStatusMessage($"{WorkspaceTitle} · close behavior: {policy ?? "use default"}");
        return true;
    }

    private async void PickWorkspaceClose()
    {
        var key = WorkspaceKey;
        var current = WorkspaceClosePolicy;
        (string Policy, string Label)[] choices =
        [
            ("ask", "Ask every time"), ("disconnect", "Hide and keep running"),
            ("terminate", "End workspace"), ("", $"Use default ({_settings.Session.OnWindowClose})"),
        ];
        var rows = choices.Select(c => new Core.Extensibility.PickItem(c.Label, WorkspaceTitle,
            Hint: (current ?? "").Equals(c.Policy, StringComparison.OrdinalIgnoreCase) ? "current" : null, Tag: c.Policy)).ToList();
        if ((await _shell.Ui.PickAsync("\uE713", "No matching close behavior", rows))?.Tag is string choice)
            await SetWorkspaceCloseAsync(key, choice.Length == 0 ? null : choice);
    }

    private async void ResetWorkspaceClose() => await SetWorkspaceCloseAsync(WorkspaceKey, null);

    // ---------------------------------------------------------------- history
    /// <summary>A tab the user is closing: remembered for <c>tab.reopenClosed</c> and History. Called before the tab is disposed.</summary>
    private void RememberClosed(TerminalTab tab)
    {
        // A shell that already exited has nothing to bring back but its directory - still
        // worth a line; a tab that never started (bad command line) has not even that.
        if (!tab.HasStarted || !tab.Lifetime.History)
        {
            return;
        }

        if (ComplexLayout) _closedLocations[tab.Id] = _layout.Capture(tab.Id);
        _recentlyClosed.Add(CaptureTab(tab, NextCloseTime()) with { ClosedIndex = Tabs.IndexOf(tab) });
        if (_recentlyClosed.Count > SessionSnapshot.RecentlyClosedLimit)
        {
            if (_recentlyClosed[0].Id is { } id) _closedLocations.Remove(id);
            _recentlyClosed.RemoveRange(0, _recentlyClosed.Count - SessionSnapshot.RecentlyClosedLimit);
        }
        HistoryChanged?.Invoke();
    }

    /// <summary>Reopens the newest closed tab (or <paramref name="entry"/>), activated, resuming its agent the way a restore would.</summary>
    internal TerminalTab? ReopenClosedTab(SavedTab? entry = null, ResumePlan? plan = null)
    {
        entry ??= _recentlyClosed.LastOrDefault();
        if (entry is null)
        {
            return null;
        }

        var tab = OpenSavedTab(entry, activate: true, plan, reopenIndex: entry.ClosedIndex is >= 0 ? entry.ClosedIndex : null);
        if (tab is null)
        {
            ShowStatusMessage("No launchable profile to reopen the tab with");
            return null;
        }

        _recentlyClosed.RemoveAll(t => ReferenceEquals(t, entry));
        HistoryChanged?.Invoke();
        if (entry.Id is { } old && _closedLocations.Remove(old, out var checkpoint)) RestoreGeometry(checkpoint, old, tab.Id);
        _trace.Write($"[{tab.Id}] reopened closed tab ({entry.Label ?? entry.Harness ?? entry.WorkingDirectory ?? "tab"}, closed {entry.ClosedAt:HH:mm:ss})");
        return tab;
    }

    /// <summary>
    /// Adds the tabs of a saved session - an archive or an autosave; all of them, or only
    /// <paramref name="only"/> - next to the current ones, agents resumed the way a restore would.
    /// </summary>
    internal int ReopenSession(ArchivedSession session, IReadOnlyList<SavedTab>? only = null)
    {
        var tabs = only ?? session.Tabs;
        var restored = new Dictionary<string, TerminalTab>();
        var plans = SessionRestore.PlanAll(tabs, -1, t => RestoreCommandLine(ProfileFor(t)), _agents.Rules, _settings.Session);
        TerminalTab? first = null;
        var opened = 0;
        for (var i = 0; i < tabs.Count; i++)
        {
            var tab = OpenSavedTab(tabs[i], activate: false, plans[i], session.SavedAt);
            if (tab is not null)
            {
                if (tabs[i].NamingId is { } naming) restored.TryAdd(naming, tab);
                first ??= tab;
                opened++;
            }
        }

        if (first is not null)
        {
            ActiveTab = first;
        }

        if (only == null && session.Blocks != null)
        {
            var before = _blocks.Count;
            RestoreBlocks(session.Blocks, false, restored);
            opened += _blocks.Count - before;
        }
        _trace.Write($"session: reopened {opened} tab(s) from {session.Path}");
        ShowStatusMessage($"Reopened {opened} tab{(opened == 1 ? string.Empty : "s")} from the {(IsAutosave(session) ? "autosave" : "session")} saved {session.SavedAt.ToLocalTime():HH:mm}");
        return opened;
    }

    private static bool IsAutosave(ArchivedSession session) =>
        string.Equals(Path.GetDirectoryName(session.Path), SessionAutosaves.Directory(AppPaths.StateRoot), StringComparison.OrdinalIgnoreCase);

    /// <summary>The key of a picker row's alternate action (<c>palette.openFloating</c>, Shift+Enter by default).</summary>
    private string AlternateKey => HintFor("palette.openFloating") ?? "Shift+Enter";

    private void OpenSessionHistory() => ShowHub(HubSection.History);

    /// <summary>History uses the same primary-label preference as live tabs.</summary>
    internal string NameOf(SavedTab tab)
    {
        if (!string.IsNullOrWhiteSpace(tab.Label)) return tab.Label;
        var harness = (tab.Harness is { } h ? _agents.Rules.Find(h)?.DisplayName ?? h : null) ?? string.Empty;
        var profile = _catalog.FindById(tab.ProfileId)?.Name ?? tab.ProfileName ?? "tab";
        // History includes old and potentially disconnected network paths.
        // Never walk those directories on the input thread just to name a row.
        var project = tab.Project ?? (tab.WorkingDirectory is { } cwd ? Path.GetFileName(Path.TrimEndingDirectorySeparator(cwd)) : string.Empty);
        var terminal = tab.Harness is null ? tab.TerminalTitle : Core.Tabs.TabLabels.FromTerminal(tab.TerminalTitle, tab.Harness, harness, profile, project);
        return Core.Tabs.TabLabels.Primary(_settings.Tabs.EffectiveLabelMode, tab.Harness is not null, tab.SessionTitle, terminal, project, harness, profile);
    }

    /// <summary>The autosave picker (§12.31): newest first, each with its tabs in the preview.</summary>
    private void OpenAutosaves()
    {
        if (_palette is { IsVisible: true })
        {
            _palette.Close();
            return;
        }

        var minutes = _settings.Session.AutosaveMinutes;
        var empty = minutes > 0
            ? $"No autosaves yet - the first is written {minutes} minute{(minutes == 1 ? string.Empty : "s")} after the start"
            : "No autosaves - session.autosaveMinutes is 0";
        _palette = PaletteWindow.Picker(this, "\uE74E", empty, BuildAutosaveItems, // save glyph
            context: $"Enter: open its tabs next to yours · {AlternateKey}: choose which");
        _palette.Closed += (_, _) =>
        {
            _palette = null;
            ActiveTab?.Surface.Focus();
        };
    }

    internal IReadOnlyList<PaletteItem> BuildAutosaveItems(PaletteQuery query)
    {
        var items = new List<(int Score, int Order, PaletteItem Item)>();
        var order = 0;
        foreach (var autosave in SessionAutosaves.List(AppPaths.StateRoot).Where(a => a.HasContent))
        {
            var title = $"Autosave {autosave.SavedAt.ToLocalTime():ddd HH:mm}{(autosave.StartedAt == _startedAt ? " · this run" : string.Empty)}";
            var score = FuzzyMatcher.Score(query.Text, title, SessionSnapshot.Describe(autosave.Tabs, NameOf),
                string.Join(" ", autosave.Tabs.Select(t => t.SessionTitle)), string.Join(" ", autosave.Tabs.Select(t => t.WorkingDirectory)));
            if (score is not null)
            {
                items.Add((score.Value, order++, SessionItem(autosave, title, "\uE74E")));
            }
        }

        return items.OrderByDescending(i => i.Score).ThenBy(i => i.Order).Select(i => i.Item).ToList();
    }

    /// <summary>
    /// A saved session - an archive, an autosave - as a picker row: Enter adds all its tabs next to
    /// the open ones, the alternate action chooses which, the preview lists them.
    /// </summary>
    private PaletteItem SessionItem(ArchivedSession session, string title, string glyph) => new()
    {
        Title = title,
        Detail = session.Blocks?.Blocks is { Length: > 0 } blocks ? $"{blocks.Length} blocks · {string.Join(", ", blocks.Select(b => b?.Title ?? b?.App).Distinct().Take(5))}" : SessionSnapshot.Describe(session.Tabs, NameOf),
        Glyph = glyph,
        Preview = () => DescribeSavedTabs(session.Tabs, session.SavedAt),
        Invoke = () => ReopenSession(session),
        AlternateInvoke = session.Tabs.Count > 0 ? () => OpenSessionTabs(session, title) : null,
    };

    /// <summary>A saved session's tabs, to open all of them, the ones not open now, or one.</summary>
    private void OpenSessionTabs(ArchivedSession session, string title)
    {
        _palette?.Close();
        _palette = PaletteWindow.Picker(this, "\uE8A7", "No tabs in it", query => BuildSessionTabItems(session, query),
            context: $"{title} - each opens next to your tabs, its agent resumed");
        _palette.Closed += (_, _) =>
        {
            _palette = null;
            ActiveTab?.Surface.Focus();
        };
    }

    internal IReadOnlyList<PaletteItem> BuildSessionTabItems(ArchivedSession session, PaletteQuery query)
    {
        var items = new List<(int Score, int Order, PaletteItem Item)>();
        var order = 0;
        var notOpen = session.Tabs.Where(t => !IsOpenNow(t)).ToList();
        if (notOpen.Count > 0 && notOpen.Count < session.Tabs.Count)
        {
            var title = $"Open the {notOpen.Count} tab{(notOpen.Count == 1 ? string.Empty : "s")} not open now";
            if (FuzzyMatcher.Score(query.Text, title) is { } score)
            {
                items.Add((score, order++, new PaletteItem
                {
                    Title = title,
                    Detail = SessionSnapshot.Describe(notOpen, NameOf),
                    Glyph = "\uE8A7",
                    Preview = () => DescribeSavedTabs(notOpen, session.SavedAt),
                    Invoke = () => ReopenSession(session, notOpen),
                }));
            }
        }

        var all = $"Open all {session.Tabs.Count} tab{(session.Tabs.Count == 1 ? string.Empty : "s")}";
        if (FuzzyMatcher.Score(query.Text, all) is { } allScore)
        {
            items.Add((allScore, order++, new PaletteItem
            {
                Title = all,
                Detail = SessionSnapshot.Describe(session.Tabs, NameOf),
                Glyph = "\uE8A7",
                Preview = () => DescribeSavedTabs(session.Tabs, session.SavedAt),
                Invoke = () => ReopenSession(session),
            }));
        }

        foreach (var tab in session.Tabs)
        {
            var name = NameOf(tab);
            var score = FuzzyMatcher.Score(query.Text, name, tab.SessionTitle, tab.TerminalTitle, tab.Project, tab.WorkingDirectory, tab.Harness);
            if (score is null)
            {
                continue;
            }

            var captured = tab;
            items.Add((score.Value, order++, new PaletteItem
            {
                Title = name,
                Detail = string.Join("  ·  ", new[] { AgentNote(tab), tab.WorkingDirectory, IsOpenNow(tab) ? "open now" : null }.Where(s => !string.IsNullOrEmpty(s))),
                Glyph = "\uE8A7",
                Preview = () => DescribeSavedTab(captured, $"saved {session.SavedAt.ToLocalTime():ddd HH:mm}"),
                Invoke = () => ReopenSession(session, [captured]),
            }));
        }

        return items.OrderByDescending(i => i.Score).ThenBy(i => i.Order).Select(i => i.Item).ToList();
    }

    /// <summary>
    /// A saved tab that an open tab continues: restored or reopened from it - the same naming
    /// identity, which a save without one gives from its run-time id - or on the same agent session.
    /// </summary>
    internal bool IsOpenNow(SavedTab saved) => Tabs.Any(t =>
        (saved.NamingId ?? saved.Id) is { } naming && string.Equals(t.NamingId, naming, StringComparison.OrdinalIgnoreCase) ||
        saved.SessionId is { Length: > 0 } session && string.Equals(t.Harness, saved.Harness, StringComparison.OrdinalIgnoreCase) && string.Equals(t.SessionId, session, StringComparison.Ordinal));

    /// <summary>The harness of a saved agent tab, and whether it was running then; null for a shell.</summary>
    private string? AgentNote(SavedTab tab)
    {
        if (tab.Harness is not { } harness)
        {
            return null;
        }

        var name = _agents.Rules.Find(harness)?.DisplayName ?? harness;
        return tab.AgentRunning ? $"{name} was running" : name;
    }

    /// <summary>
    /// A saved session's preview: when, then a line per tab - ● where an agent was running, "open
    /// now" where one of the open tabs already continues it. The text sits at the bottom of a pane
    /// about fourteen lines high at its smallest, so it stops at eleven tabs.
    /// </summary>
    private string DescribeSavedTabs(IReadOnlyList<SavedTab> tabs, DateTimeOffset savedAt)
    {
        const int Room = 11;
        var shown = tabs.Count > Room ? Room - 1 : tabs.Count;
        var text = new StringBuilder($"{tabs.Count} tab{(tabs.Count == 1 ? string.Empty : "s")} · {savedAt.ToLocalTime():ddd d MMM HH:mm}");
        if (tabs.Any(t => t.AgentRunning))
        {
            text.Append(" · ● agent");
        }

        text.AppendLine().AppendLine();
        foreach (var tab in tabs.Take(shown))
        {
            var name = NameOf(tab);
            var project = tab.Project ?? (tab.WorkingDirectory is { } cwd ? TerminalTab.FindProjectName(cwd) : null);
            var where = project is { Length: > 0 } && !name.Contains(project, StringComparison.OrdinalIgnoreCase) ? $" · {project}" : string.Empty;
            text.AppendLine($"{(tab.AgentRunning ? '●' : ' ')} {name}{where}{(IsOpenNow(tab) ? " · open now" : string.Empty)}");
        }

        if (shown < tabs.Count)
        {
            text.Append($"  … and {tabs.Count - shown} more");
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>A saved tab's preview: its name, directory, agent and resume command, group, and <paramref name="when"/>.</summary>
    private string DescribeSavedTab(SavedTab tab, string when)
    {
        var text = new StringBuilder().AppendLine(NameOf(tab)).AppendLine();
        foreach (var line in new[] { tab.WorkingDirectory, AgentNote(tab), tab.ResumeCommand, tab.Group is { } group ? $"group {group}" : null })
        {
            if (!string.IsNullOrEmpty(line))
            {
                text.AppendLine(line);
            }
        }

        return text.Append(when).ToString();
    }

    // ----------------------------------------------------------- protocol

    private string? _initialFolder;
    private static string? HereFolder(ProtocolRequest request) => request.Query.GetValueOrDefault("here") == "1" &&
        request.Query.GetValueOrDefault("cwd") is { } folder && Path.IsPathFullyQualified(folder) && Directory.Exists(folder) ? folder : null;

    /// <summary>Handles one command line's worth of arguments — ours at start, or a second instance's, handed over.</summary>
    internal void HandleArguments(IReadOnlyList<string> args)
    {
        foreach (var arg in args)
        {
            if (ProtocolRequest.Parse(arg) is { } request)
            {
                HandleProtocol(request);
            }
        }
    }

    private void HandleProtocol(ProtocolRequest request)
    {
        _trace.Write($"protocol: {request.Action} {request.Target ?? string.Empty}");

        switch (request.Action)
        {
            case ProtocolAction.Focus when request.Target is { } tabId:
                FocusTabById(tabId);
                return;

            case ProtocolAction.Float when request.Target is { } floatTab:
                BringToFront();
                FloatTabById(floatTab);
                return;

            case ProtocolAction.Reply when request.Target is { } replyTab:
                // A native toast's Allow / Deny. The nonce is this run's; a URL without it (another
                // run's toast, a stray link) only focuses the tab - typing into an agent deserves more
                // than a URL's trust (12.17).
                if (request.Query.GetValueOrDefault("nonce") == OverShell.App.Notifications.NotificationPipeline.ReplyNonce && request.Query.GetValueOrDefault("answer") is "approve" or "deny")
                {
                    AnswerTabById(replyTab, request.Query["answer"] == "approve");
                }
                else
                {
                    _trace.Write("protocol: reply without this run's nonce - focusing only");
                    FocusTabById(replyTab);
                }

                break;
            case ProtocolAction.View when request.Target is { } view && AppSettings.ViewOrder.Contains(view, StringComparer.OrdinalIgnoreCase):
                ApplyView(view);
                break;

            case ProtocolAction.Workspace when request.Target is { } name:
                if (_workspaces.Find(name) is { } workspace)
                {
                    OpenWorkspace(workspace);
                }
                else
                {
                    ShowStatusMessage($"No workspace '{name}' (workspaces\\<name>.jsonc)");
                }

                break;

            case ProtocolAction.Reopen:
                ReopenBlock();
                break;

            case ProtocolAction.History when request.Target is { } stem:
                {
                    var archive = SessionHistory.List(AppPaths.StateRoot).FirstOrDefault(a => string.Equals(Path.GetFileNameWithoutExtension(a.Path), stem, StringComparison.OrdinalIgnoreCase));
                    if (archive is not null)
                    {
                        ReopenSession(archive);
                    }
                    else
                    {
                        ShowStatusMessage($"No archived session '{stem}'");
                    }

                    break;
                }

            case ProtocolAction.History:
                BringToFront();
                Dispatcher.BeginInvoke(OpenSessionHistory, System.Windows.Threading.DispatcherPriority.Background);
                return;

            case ProtocolAction.Autosaves when request.Target is { } autosaveStem:
                {
                    var autosave = SessionAutosaves.List(AppPaths.StateRoot).FirstOrDefault(a => string.Equals(Path.GetFileNameWithoutExtension(a.Path), autosaveStem, StringComparison.OrdinalIgnoreCase));
                    if (autosave is not null)
                    {
                        ReopenSession(autosave);
                    }
                    else
                    {
                        ShowStatusMessage($"No autosave '{autosaveStem}'");
                    }

                    break;
                }

            case ProtocolAction.Autosaves:
                BringToFront();
                Dispatcher.BeginInvoke(OpenAutosaves, System.Windows.Threading.DispatcherPriority.Background);
                return;

            case ProtocolAction.New:
                {
                    if (request.Query.GetValueOrDefault("here") == "1")
                    {
                        var initial = _initialFolder;
                        _initialFolder = null;
                        if (HereFolder(request) is not { } folder || _catalog.DefaultProfile is not { } profile)
                            ShowStatusMessage("The folder or default profile is unavailable");
                        else if (initial != folder)
                            PresentNewTab(AddTab(profile, activate: true, birth: PlanBirth(profile, new(), "new"), literalDirectory: folder));
                        break;
                    }
                    request.Query.TryGetValue("profile", out var id);
                    request.Query.TryGetValue("cwd", out var cwd);
                    OpenTabFor(new Core.Extensibility.TabRequest(Profile: id, WorkingDirectory: cwd, Activate: true));

                    break;
                }
        }

        BringToFront();
    }

    /// <summary>
    /// Brings the window up. Windows only lets us take the foreground because the second
    /// instance — started by the user's click — granted it with <c>AllowSetForegroundWindow</c>.
    /// </summary>
    internal void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != 0)
        {
            _ = SetForegroundWindow(hwnd);
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (IsActive && FloatForOwner(this) is null && _settings.ViewFor(_viewId).Content == ViewContent.Terminal) ActiveTab?.Surface.Focus();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out Win32Rect rect);

    /// <summary>GetSystemMetrics index: nonzero while the user is being signed out (§12.31).</summary>
    private const int SmShuttingDown = 0x2000;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Rect
    {
        public int Left, Top, Right, Bottom;
    }
}

/// <summary>
/// Detect a pre-host release so a side-by-side start doesn't restore or write its main session.
/// </summary>
internal static class SingleInstance
{
    internal const string LegacyMainNotice = "Main is open in an older OverShell window without a session host. " +
        "Live upgrades require a workspace started in 0.9.0 or later. Keep the old window open and use --new-instance for a separate workspace.";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WaitNamedPipe(string name, uint timeout);

    // Probe only. A pre-host build can still be writing main's session.json for days.
    internal static bool LegacyRunning
    {
        get
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var name = PipeNameFor($"{Environment.UserDomainName}\\{Environment.UserName}", process.SessionId,
                Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE"));
            return WaitNamedPipe(@"\\.\pipe\" + name, 1) || Marshal.GetLastWin32Error() is 121 or 231;
        }
    }

    internal static string PipeNameFor(string user, int session, string? testInstance)
    {
        static string Hash(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16].ToLowerInvariant();
        var name = $"overshell-{Hash(user.ToLowerInvariant())}-{session}";
        // A private desktop does not isolate named pipes. The self-test launcher supplies
        // a per-run identity; children inherit it so tests of handoff still exercise IPC.
        return string.IsNullOrEmpty(testInstance) ? name : name + "-test-" + Hash(testInstance);
    }

}

/// <summary>
/// The <c>overshell://</c> URL protocol under <c>HKCU\Software\Classes</c> — per user, no
/// elevation. Written only when absent or pointing at another executable.
/// </summary>
internal static class ProtocolRegistration
{
    private const string KeyPath = @"Software\Classes\overshell";

    public static string? RegisteredCommand()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(KeyPath + @"\shell\open\command");
        return key?.GetValue(null) as string;
    }

    public static string ExpectedCommand(string exePath) => $"\"{exePath}\" \"%1\"";

    public static bool IsRegistered(string exePath) =>
        string.Equals(RegisteredCommand(), ExpectedCommand(exePath), StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns true when the registry was changed.</summary>
    public static bool Register(string exePath)
    {
        if (IsRegistered(exePath))
        {
            return false;
        }

        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(KeyPath);
        key.SetValue(null, "URL:OverShell Protocol");
        key.SetValue("URL Protocol", string.Empty);
        using (var icon = key.CreateSubKey("DefaultIcon"))
        {
            icon.SetValue(null, $"\"{exePath}\",0");
        }

        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue(null, ExpectedCommand(exePath));
        return true;
    }

    public static bool Unregister()
    {
        using var classes = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
        if (classes?.OpenSubKey("overshell") is null)
        {
            return false;
        }

        classes.DeleteSubKeyTree("overshell", throwOnMissingSubKey: false);
        return true;
    }
}
