using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Git;
using OverShell.Core.Herd;
using OverShell.Core.Input;
using OverShell.Core.Integrations;
using OverShell.Core.Search;
using OverShell.Core.Settings;
using OverShell.App.Terminal;
using OverShell.App.Terminal.WindowsTerminal;

namespace OverShell.App.Diagnostics;

/// <summary>
/// End-to-end check of the P0 herd plumbing, run inside the real application with
/// <c>OVERSHELL_SELFTEST=1</c> and written to <c>%TEMP%\overshell-selftest.log</c>. It
/// injects no input (DESIGN.md §7.8): the commands it runs go through the tab's own
/// <see cref="TerminalTab.SendText"/> into the pseudoconsole, so every OSC sequence,
/// environment variable and loopback request takes the path a real harness would take —
/// including whatever ConPTY forwards or drops.
/// </summary>
internal static partial class HerdSelfTest
{
    private static readonly string? Mode = Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST");

    private static readonly bool Enabled = Mode is "1" or "opencode" or "opencode-resume" or "session1" or "session2" or "sessionend" or "signout1" or "signout2" or "autosaves" or "history" or "icons" or "polish" or "cwd" or "resilience" or "ghost" or "workspaces" or "overflow" or "jumplist" or "theme" or "tearoff" or "find" or "inject" or "env" or "herdmode" or "mru" or "summon" or "address" or "keynav" or "inbox" or "opencode-reply" or "triage" or "spawn" or "spawn-opencode" or "mcp" or "herdlog" or "changes" or "transparency" or "settings" or "unfocused" or "transfers" or "promptattachments" or "labels" or "labels1" or "labels2" or "opencode-labels" or "profiles" or "previewbench" or "previewnative" or "previews" or "switcherpreviews" or "sixel" or "appearance";

    private static readonly string LogPath =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "overshell-selftest.log");

    public static void Schedule(MainWindow window, TerminalTab firstTab)
    {
        if (!Enabled && !QuickAccessMode && !TabNavigationMode && Mode is not ("interactions" or "workspacechrome" or "workspacemoves" or "rememberhide" or "rememberend" or "shelf"
            or "blocks" or "blockrestore1" or "blockrestore2" or "modes" or "providers" or "panes" or "herdorder" or "keymap" or "historyhub" or "composer"
            or "fontloss" or "renderloop" or "tabplacement" or "luasdk" or "luaexamples" or "brewday" or "brewday-prompt" or "connectai" or "plugins" or "startup" or "programs" or "output" or "openhere"))
        {
            return;
        }

        // The runs end by closing the window from outside with agents mid-report; the close
        // question (§12.14) is for people, and has its own mode below.
        MainWindow.AutoConfirmClose = true;
        if (Mode is "startup" or "inject") ObserveStartup(window, firstTab);

        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(Mode == "startup" ? 50 : 3000) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                switch (Mode)
                {
                    case "tabplacement":
                        await RunTabPlacementAsync(window, firstTab);
                        break;
                    case "luasdk":
                        await RunLuaSdkAsync(window, firstTab);
                        break;
                    case "brewday" or "brewday-prompt":
                        await RunBrewdayAsync(window, firstTab);
                        break;
                    case "connectai":
                        await RunConnectAiAsync(window, firstTab);
                        break;
                    case "plugins":
                        await RunPluginsAsync(window, firstTab);
                        break;
                    case "luaexamples":
                        await RunLuaExamplesAsync(window, firstTab);
                        break;
                    case "fontloss" or "renderloop":
                        await RunFontLossAsync(window, firstTab, Mode == "renderloop");
                        break;
                    case "rememberhide" or "rememberend":
                        await RememberCloseAsync(window, Mode == "rememberend");
                        break;
                    case "workspacechrome":
                        await RunWorkspaceChromeAsync(window, firstTab);
                        break;
                    case "shelf":
                        await RunShelfAsync(window, firstTab);
                        break;
                    case "workspacemoves":
                        await RunWorkspaceMovesAsync(window, firstTab);
                        break;
                    case "interactions":
                        await RunInteractionsAsync(window, firstTab);
                        break;
                    case "blocks":
                        await RunBlocksAsync(window, firstTab);
                        break;
                    case "modes":
                        await RunModesAsync(window, firstTab);
                        break;
                    case "providers":
                        await RunProvidersAsync(window, firstTab);
                        break;
                    case "panes":
                        await RunPanesAsync(window, firstTab);
                        break;
                    case "blockrestore1": case "blockrestore2":
                        await RunBlocksRestoreAsync(window, firstTab);
                        break;
                    case "details":
                        await RunDetailsAsync(window, firstTab);
                        break;
                    case "hints":
                        await RunHintsAsync(window, firstTab);
                        break;
                    case "details1":
                    case "details2":
                        await RunDetailsRestartAsync(window, firstTab);
                        break;
                    case "quicknav":
                        await RunQuickNavigationAsync(window, firstTab);
                        break;
                    case "aliases":
                        await RunAliasesAsync(window, firstTab);
                        break;
                    case "floats":
                        await RunFloatingAsync(window, firstTab);
                        break;
                    case "embeddedpixels":
                        await RunEmbeddedPixelsAsync(window, firstTab);
                        break;
                    case "zoom":
                        await RunFontZoomAsync(window, firstTab);
                        break;
                    case "floatstyle":
                        await RunFloatingStyleAsync(window, firstTab);
                        break;
                    case "scratch":
                        await RunScratchAsync(window, firstTab);
                        break;
                    case "quickrestore1":
                    case "quickrestore2":
                        await RunQuickRestoreAsync(window, firstTab);
                        break;
                    case "previewbench":
                        await RunPreviewBenchmarkAsync(window, firstTab);
                        break;
                    case "previewnative":
                        await RunNativePreviewAsync(window, firstTab);
                        break;
                    case "previews":
                        await RunPreviewsAsync(window, firstTab);
                        break;
                    case "switcherpreviews":
                        await RunSwitcherPreviewsAsync(window, firstTab);
                        break;
                    case "sixel":
                        await RunSixelAsync(window, firstTab);
                        break;
                    case "opencode":
                        await RunOpenCodeAsync(window, firstTab);
                        break;
                    case "opencode-resume":
                        await RunOpenCodeResumeAsync(window, firstTab);
                        break;
                    case "session1":
                        await RunSessionSaveAsync(window, firstTab);
                        break;
                    case "session2":
                        await RunSessionRestoreAsync(window, firstTab);
                        break;
                    case "sessionend":
                        await RunSessionEndingAsync(window, firstTab);
                        break;
                    case "signout1":
                    case "signout2":
                        await RunSignOutAsync(window, firstTab);
                        break;
                    case "autosaves":
                        await RunAutosavesAsync(window, firstTab);
                        break;
                    case "history":
                        await RunHistoryAsync(window, firstTab);
                        break;
                    case "historyhub":
                        await RunHistoryHubAsync(window, firstTab);
                        break;
                    case "icons":
                        await RunIconsAsync(window, firstTab);
                        break;
                    case "polish":
                        await RunPolishAsync(window, firstTab);
                        break;
                    case "cwd":
                        await RunCwdAsync(window, firstTab);
                        break;
                    case "resilience":
                        await RunResilienceAsync(window, firstTab);
                        break;
                    case "ghost":
                        await RunGhostAsync(window, firstTab);
                        break;
                    case "workspaces":
                        await RunWorkspacesAsync(window, firstTab);
                        break;
                    case "overflow":
                        await RunOverflowAsync(window, firstTab);
                        break;
                    case "jumplist":
                        await RunJumpListAsync(window, firstTab);
                        break;
                    case "theme":
                        await RunThemeAsync(window, firstTab);
                        break;
                    case "tearoff":
                        await RunTearOffChromeAsync(window, firstTab);
                        break;
                    case "find":
                        await RunFindAsync(window, firstTab);
                        break;
                    case "openhere":
                        await CheckDirectoryLaunchAsync(window, firstTab);
                        break;
                    case "output":
                        await RunOutputAsync(window, firstTab);
                        break;
                    case "programs":
                        await RunProgramsAsync(window, firstTab);
                        break;
                    case "startup":
                        await RunStartupAsync(firstTab);
                        break;
                    case "inject":
                        await RunInjectAsync(window, firstTab);
                        break;
                    case "env":
                        await RunEnvAsync(window, firstTab);
                        break;
                    case "keymap":
                        await RunShortcutMapAsync(window, firstTab);
                        break;
                    case "herdorder":
                        await RunHerdOrderAsync(window, firstTab);
                        break;
                    case "herdmode":
                        await RunHerdModeAsync(window, firstTab);
                        break;
                    case "mru":
                        await RunMruAsync(window, firstTab);
                        break;
                    case "summon":
                        await RunSummonAsync(window, firstTab);
                        break;
                    case "composer":
                        await RunComposerAsync(window, firstTab);
                        break;
                    case "address":
                        await RunAddressAsync(window, firstTab);
                        break;
                    case "keynav":
                        await RunKeyNavAsync(window, firstTab);
                        break;
                    case "inbox":
                        await RunInboxAsync(window, firstTab);
                        break;
                    case "opencode-reply":
                        await RunOpenCodeReplyAsync(window, firstTab);
                        break;
                    case "triage":
                        await RunTriageAsync(window, firstTab);
                        break;
                    case "spawn":
                        await RunSpawnAsync(window, firstTab);
                        break;
                    case "spawn-opencode":
                        await RunSpawnOpenCodeAsync(window, firstTab);
                        break;
                    case "mcp":
                        await RunMcpAsync(window, firstTab);
                        break;
                    case "herdlog":
                        await RunHerdLogAsync(window, firstTab);
                        break;
                    case "changes":
                        await RunChangesAsync(window, firstTab);
                        break;
                    case "transparency":
                        await RunTransparencyAsync(window, firstTab);
                        break;
                    case "settings":
                        await RunSettingsAsync(window, firstTab);
                        break;
                    case "unfocused":
                        await RunUnfocusedAsync(window, firstTab);
                        break;
                    case "transfers":
                        await RunTransfersAsync(window, firstTab);
                        break;
                    case "promptattachments":
                        await RunPromptAttachmentsAsync(window, firstTab);
                        break;
                    case "labels":
                        await RunLabelsAsync(window, firstTab);
                        break;
                    case "labels1":
                        await RunLabelsSaveAsync(window, firstTab);
                        break;
                    case "labels2":
                        await RunLabelsRestoreAsync(window, firstTab);
                        break;
                    case "opencode-labels":
                        await RunOpenCodeLabelsAsync(window, firstTab);
                        break;
                    case "profiles":
                        await RunProfilesAsync(window, firstTab);
                        break;
                    case "appearance":
                        await RunAppearanceAsync(window, firstTab);
                        break;
                    default:
                        await RunAsync(window, firstTab);
                        break;
                }
            }
            catch (Exception e)
            {
                Log($"SELFTEST FAILED: {e}");
            }
            finally
            {
                Log($"=== selftest tally: pass={_passed} fail={_failed} skip={_skipped} desktop={(OnInputDesktop ? "input" : "private")} ===");
                Log("=== selftest end ===");
            }
        };
        timer.Start();
    }

    /// <summary>
    /// Before the window reads its state: the modes that start from a prepared history, a
    /// workspace or a crash-looking session write it here, so a run needs nothing but the mode
    /// name (tools/Invoke-SelfTest.ps1) and the seeds live next to the checks that read them.
    /// </summary>
    public static void SeedState()
    {
        if (Mode == "luasdk") { SeedLuaSdk(); return; }
        if (!Enabled && !QuickAccessMode && !TabNavigationMode)
        {
            return;
        }

        try
        {
            var now = DateTimeOffset.Now;
            switch (Mode)
            {
                case "details2":
                    Environment.SetEnvironmentVariable("OVERSHELL_WT_SETTINGS", System.IO.Path.Combine(AppPaths.StateRoot, "details-profiles.json"));
                    break;
                case "quickrestore1":
                case "quickrestore2":
                    SeedQuickRestore();
                    break;
                case "quicknav":
                case "aliases":
                case "floats":
                case "embeddedpixels":
                case "zoom":
                case "floatstyle":
                case "scratch":
                case "previewbench":
                case "previewnative":
                case "previews":
                case "switcherpreviews":
                case "sixel":
                    SeedPreviewBenchmark();
                    break;
                case "profiles":
                    SeedProfiles();
                    break;
                case "history":
                    Seed(now.AddMinutes(-30), SessionCloseReason.Closed, Shell("archived one", @"C:\"), Shell("archived two", @"C:\Windows"));
                    break;
                case "autosaves":
                    SeedAutosaves(now);
                    break;
                case "jumplist":
                    Seed(now.AddMinutes(-30), SessionCloseReason.Closed, Shell("archived one", @"C:\"), Shell("archived two", @"C:\Windows"));
                    _seededWorkspace = WorkspaceCatalog.Save(AppPaths.WorkspacesDir, new Workspace { Name = "Jump WS", Description = "seeded by the self-test", Tabs = [new WorkspaceTab { Cwd = @"C:\" }] });
                    break;
                case "resilience":
                    // Two runs that died within a minute of starting, the live file being the newer
                    // one (RestorePolicy.ShouldHold): the start must hold the restore.
                    Seed(now.AddMinutes(-5), closeReason: null, Shell("first strike", @"C:\"));
                    var agent = new SavedTab { Label = "agent", WorkingDirectory = @"C:\", Harness = "selftest", AgentRunning = true, ResumeCommand = "Write-Host resilience-resumed" };
                    new SessionSnapshot { StartedAt = now.AddMinutes(-2), SavedAt = now.AddMinutes(-2).AddSeconds(20), CloseReason = null, ActiveIndex = 1, Tabs = [Shell("plain", @"C:\"), agent, Shell("third", @"C:\Windows")] }
                        .Save(AppPaths.SessionFile, out _);
                    break;
                case "ghost":
                    // An interrupted run (one that lived long, so nothing holds the restore) whose
                    // only tab left a screen behind: the restored tab shows those rows dimmed.
                    new SessionSnapshot { StartedAt = now.AddMinutes(-30), SavedAt = now.AddMinutes(-1), CloseReason = null, Tabs = [new SavedTab { Id = "ghost001", WorkingDirectory = @"C:\" }] }
                        .Save(AppPaths.SessionFile, out _);
                    var screens = new SessionScreens();
                    screens.Tabs["ghost001"] = new SavedScreen { At = now.AddMinutes(-1), Rows = [@"PS C:\> Write-Host GHOST-MARKER-LINE", "GHOST-MARKER-LINE", @"PS C:\> "] };
                    screens.Save(AppPaths.SessionScreensFile, out _);
                    break;
                case "mru":
                    // The MRU switcher is the opt-in mode (12.25); this mode tests it, so it asks for it.
                    _settingsBeforeSeed = System.IO.File.Exists(AppPaths.SettingsFile) ? System.IO.File.ReadAllText(AppPaths.SettingsFile) : null;
                    System.IO.Directory.CreateDirectory(AppPaths.ConfigRoot);
                    System.IO.File.WriteAllText(AppPaths.SettingsFile, Jsonc.Serialize(Jsonc.Merge(
                        Jsonc.Parse(_settingsBeforeSeed ?? "{}", out _), Jsonc.Parse("""{ "extensions": { "tabs.mru": { "switcherMode": "mru" } } }""", out _))));
                    break;
                case "transparency":
                    // The composed body is decided before the first tab, from the settings as
                    // loaded at start; the mode puts the original file back when it ends.
                    _settingsBeforeSeed = System.IO.File.Exists(AppPaths.SettingsFile) ? System.IO.File.ReadAllText(AppPaths.SettingsFile) : null;
                    System.IO.Directory.CreateDirectory(AppPaths.ConfigRoot);
                    System.IO.File.WriteAllText(AppPaths.SettingsFile, Jsonc.Serialize(Jsonc.Merge(
                        Jsonc.Parse(_settingsBeforeSeed ?? "{}", out _), Jsonc.Parse("""{ "window": { "backdrop": "acrylic", "terminalOpacity": 0.5 } }""", out _))));
                    break;
            }
        }
        catch (Exception e)
        {
            Log($"  seed: {e.Message}");
        }

        static SavedTab Shell(string label, string directory) => new() { Label = label, WorkingDirectory = directory };

        // An archive of a run that started twenty seconds before it was saved: with a close
        // reason a plain archived session, without one an early death.
        static void Seed(DateTimeOffset savedAt, SessionCloseReason? closeReason, params SavedTab[] tabs)
        {
            var snapshot = new SessionSnapshot { StartedAt = savedAt.AddSeconds(-20), SavedAt = savedAt, CloseReason = closeReason, Tabs = [.. tabs] };
            if (SessionHistory.Archive(AppPaths.StateRoot, snapshot, out var error) is null)
            {
                Log($"  seed: archive not written ({error ?? "same tabs as the newest archive"})");
            }
        }
    }

    /// <summary>The workspace file the jump-list seed wrote into the config root; removed when that mode ends.</summary>
    private static string? _seededWorkspace;

    /// <summary>What settings.jsonc held before the transparency seed replaced it (null: no file); put back when that mode ends.</summary>
    private static string? _settingsBeforeSeed;
    /// with a harmless resume command, the main window moved, the second tab torn off and
    /// moved; the window then closes itself, which writes the session file the second half
    /// reads.
    /// </summary>
    private static async Task RunSessionSaveAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (session1) start ===");
        var second = window.AddTab(tab.Profile, activate: false);
        await Task.Delay(1500);

        tab.UserLabel = "session label";
        window.SetGroup(second, "restored group");

        // A report from a make-believe integration: the tab becomes an agent with a session
        // whose resume command merely prints a marker — that is what the restore must type.
        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 1, AgentState.Working, "selftest", "working", null, "ses-restore", "Write-Host selftest-resumed", Release: false));
        window.ActiveTab = second;
        await Task.Delay(300);

        // Placement (12.13): a distinctive main-window rectangle and a torn-off second tab in
        // a window of its own, also moved - the second half checks both came back.
        window.WindowState = System.Windows.WindowState.Normal;
        window.Left = 220;
        window.Top = 140;
        window.Width = 980;
        window.Height = 640;
        var tearOff = window.Detach(second);
        if (tearOff is not null)
        {
            tearOff.Left = 1300;
            tearOff.Top = 260;
            tearOff.Width = 720;
            tearOff.Height = 480;
        }

        await Task.Delay(500);
        // The user is in the tear-off when the window closes: the saved active tab follows the
        // window activated last, and right after a detach the two windows trade activation for
        // a few milliseconds, so the scenario says which one it means.
        tearOff?.Activate();
        await Task.Delay(300);
        Log($"  windows: tearoff.IsActive={tearOff?.IsActive} main.IsActive={window.IsActive}");
        Log($"  before close: tabs={window.Tabs.Count} active={window.Tabs.IndexOf(window.ActiveTab!)} label='{tab.UserLabel}' group='{second.Group}' resume='{tab.ResumeCommand}' agent={tab.IsAgent} state={tab.State} main={window.Left:F0},{window.Top:F0} {window.Width:F0}x{window.Height:F0} detached={second.Detached} tearoff={(tearOff is null ? "-" : $"{tearOff.Left:F0},{tearOff.Top:F0} {tearOff.Width:F0}x{tearOff.Height:F0}")}");
        Log($"  {(tab.ResumeCommand == "Write-Host selftest-resumed" ? "PASS" : "FAIL")}  the integration's resume command is kept on the tab");
        Log($"  {(second.Detached ? "PASS" : "FAIL")}  the second tab is detached before the close");
        Log("=== selftest (session1) result: closing ===");

        // Closing the window is what saves the session; the run script sees a clean exit.
        window.Close();
    }

    /// <summary>Second half: what came back, and whether the resume command was typed into the restored agent tab.</summary>
    private static async Task RunSessionRestoreAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (session2) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        Log($"  restored={window.RestoredSession} tabs={window.Tabs.Count} labels=[{string.Join(", ", window.Tabs.Select(t => t.UserLabel ?? "-"))}] groups=[{string.Join(", ", window.Tabs.Select(t => t.Group ?? "-"))}] active={window.Tabs.IndexOf(window.ActiveTab!)}");
        Check(window.RestoredSession, "the session file was restored instead of the default profile");
        Check(window.Tabs.Count == 2, "both tabs came back");
        Check(window.Tabs.Count > 0 && window.Tabs[0].UserLabel == "session label", "the user's label came back");
        Check(window.Tabs.Count > 1 && window.Tabs[1].Group == "restored group", "the group came back");
        // The tab in use was the detached one: the main window shows its neighbour (by design,
        // a detached tab is looked at in its own window) and the tear-off is what comes forward.
        Check(window.PreviousSession?.ActiveIndex == 1, "the active tab (the detached one) was recorded as active");

        // What the previous run said about itself, and where things were put.
        var previous = window.PreviousSession;
        Log($"  previous: version={previous?.Version} closeReason={previous?.CloseReason} interrupted={previous?.Interrupted} window={(previous?.Window is { } w ? $"{w.Left:F0},{w.Top:F0} {w.Width:F0}x{w.Height:F0}" : "-")} detached=[{string.Join(",", previous?.Tabs.Select(t => t.Detached) ?? [])}]");
        Check(previous is { Version: 2, CloseReason: SessionCloseReason.Closed, Interrupted: false }, "the previous run recorded a clean close");
        // The saved rectangles are whatever the windows really had before the close - a tiling
        // window manager may have moved them from where session1 put them - and the restore
        // must have asked for exactly those (the trace records the request at SourceInitialized).
        Check(previous?.Window is { Width: >= 520, Height: >= 320 }, "the main window's placement was saved");
        Check(previous?.Tabs.Count == 2 && previous.Tabs[1].Detached && previous.Tabs[1].Window is { Width: >= 400, Height: >= 240 }, "the tear-off's placement was saved on its tab");
        var trace = System.IO.File.Exists(TraceLog.Agents.Path) ? System.IO.File.ReadAllText(TraceLog.Agents.Path) : string.Empty;
        Check(previous?.Window is { } mw && trace.Contains($"main window placed at {mw.Left:F0},{mw.Top:F0} {mw.Width:F0}x{mw.Height:F0}", StringComparison.Ordinal), "the restore applied the saved main-window placement");
        Check(previous?.Tabs.ElementAtOrDefault(1)?.Window is { } tw && trace.Contains($"placed at {tw.Left:F0},{tw.Top:F0} {tw.Width:F0}x{tw.Height:F0}", StringComparison.Ordinal), "the restore applied the saved tear-off placement");

        // The tear-off is re-created after the first layout.
        await Task.Delay(800);
        var tearOff = window.TearOffs.FirstOrDefault();
        Log($"  now: main={window.Left:F0},{window.Top:F0} {window.Width:F0}x{window.Height:F0} tearoffs={window.TearOffs.Count} second.Detached={window.Tabs.ElementAtOrDefault(1)?.Detached} tearoff={(tearOff is null ? "-" : $"{tearOff.Left:F0},{tearOff.Top:F0} {tearOff.Width:F0}x{tearOff.Height:F0}")}");
        Check(window.Tabs.Count > 1 && window.Tabs[1].Detached && tearOff is not null && ReferenceEquals(tearOff.Tab, window.Tabs[1]), "the second tab came back detached, in a tear-off of its own");
        var fg = ShortcutRouter.ForegroundWindow();
        var tearOffHwnd = tearOff is null ? 0 : new System.Windows.Interop.WindowInteropHelper(tearOff).Handle;
        var mainHwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        Log($"  foreground=0x{fg:X} tearoff=0x{tearOffHwnd:X} (IsActive={tearOff?.IsActive}) main=0x{mainHwnd:X} (IsActive={window.IsActive}) focus=0x{ShortcutRouter.FocusedWindow():X} ours={ShortcutRouter.ForegroundIsOurs()} judge={CanJudgeActivation()}");
        if (CanJudgeActivation())
        {
            // IsActive is the thread's own view of which window is in use: right on a private
            // desktop, where SetForegroundWindow is refused yet the activation goes through.
            Check(tearOff is { IsActive: true } || (tearOff is not null && fg == tearOffHwnd), "the restored tear-off was brought forward as the window in use");
        }
        else
        {
            Log("  SKIP  the restored tear-off was brought forward: another window holds the foreground");
        }

        // The resume command is typed once the shell is quiet; the marker must show on screen.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        var typed = false;
        while (DateTime.UtcNow < deadline && !typed)
        {
            await Task.Delay(500);
            window.Tabs[0].RequestScreen();
            await Task.Delay(300);
            typed = window.Tabs[0].ScreenRows.Any(r => r.Contains("selftest-resumed", StringComparison.Ordinal) && !r.Contains("Write-Host", StringComparison.Ordinal));
        }

        Log($"  screen tail: {string.Join(" ⏎ ", window.Tabs[0].ScreenRows.TakeLast(4))}");
        Check(typed, "the resume command was typed into the restored agent tab and ran");
        Check(window.Tabs[0].ResumeCommand == "Write-Host selftest-resumed" && window.Tabs[0].Agent.SessionId == "ses-restore", "the restored tab was seeded with the saved session id and resume command");

        var archives = SessionHistory.List(AppPaths.StateRoot);
        Log($"  archives: {archives.Count} ({string.Join("; ", archives.Select(a => $"{System.IO.Path.GetFileName(a.Path)}: {a.Tabs.Count} tab(s), {(a.Interrupted ? "interrupted" : a.CloseReason?.ToString())}"))})");
        Check(archives.Count >= 1 && archives[0].Tabs.Count == 2 && archives[0].CloseReason == SessionCloseReason.Closed, "the clean close archived the session");

        Log($"=== selftest (session2) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Sign-out and restart (12.13): Windows asks with WM_QUERYENDSESSION, WPF raises
    /// SessionEnding and <em>schedules</em> Shutdown; the handler saves synchronously so the
    /// file says "sessionEnding" even if the process is ended before that Shutdown runs.
    /// The message is sent to our own window with ENDSESSION_LOGOFF in lParam, and the
    /// handler cancels the shutdown it would otherwise cause, so the window stays up for the
    /// checks; the file is read back and the next start would show the sign-out note.
    /// </summary>
    private static async Task RunSessionEndingAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (sessionend) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        tab.UserLabel = "signed out";
        await Task.Delay(2600); // one periodic save with the label
        var before = SessionSnapshot.Load(AppPaths.SessionFile, out _);
        Check(before is { CloseReason: null } && before.Tabs.Count == 1 && before.Tabs[0].Label == "signed out", "while running, the file has the label and no close reason");

        var cancelled = false;
        System.Windows.Application.Current.SessionEnding += (_, e) => { e.Cancel = true; cancelled = true; };

        var sent = SendQueryEndSession(window);
        await Task.Delay(300);
        Log($"  WM_QUERYENDSESSION sent to hidden thread windows [{string.Join(", ", sent)}]; our test handler cancelled the shutdown={cancelled}; window alive={window.IsLoaded}");
        Check(cancelled, "SessionEnding was raised for WM_QUERYENDSESSION");

        var after = SessionSnapshot.Load(AppPaths.SessionFile, out _);
        Log($"  file now: closeReason={after?.CloseReason} savedAt={after?.SavedAt:HH:mm:ss.fff} tabs={after?.Tabs.Count}");
        Check(after is { CloseReason: SessionCloseReason.SessionEnding }, "the file was written synchronously with closeReason=sessionEnding");
        Check(after?.Tabs.Count == 1 && after.Tabs[0].Label == "signed out", "it still carries the tabs");

        // Nothing is written after the closing save: a heartbeat must not turn it back into "running".
        tab.UserLabel = "after sign-out";
        await Task.Delay(2600);
        var later = SessionSnapshot.Load(AppPaths.SessionFile, out _);
        Check(later is { CloseReason: SessionCloseReason.SessionEnding } && later.Tabs[0].Label == "signed out", "later heartbeats did not overwrite the sign-out save");

        Log($"=== selftest (sessionend) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// What a sign-out asks first. WPF listens for WM_QUERYENDSESSION on the Application's hidden
    /// "parking" window (Application.EnsureHwndSource in dotnet/wpf), not on MainWindow; the system
    /// broadcasts to every top-level window, so a real sign-out reaches it. This sends the message
    /// to every hidden, title-less top-level window of this thread, which is that one (and nothing
    /// else that minds). Returns "hwnd->answer" per window asked.
    /// </summary>
    private static List<string> SendQueryEndSession(MainWindow window)
    {
        const uint WmQueryEndSession = 0x0011;
        var endSessionLogoff = unchecked((nint)0x80000000u);
        var mainHwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var sent = new List<string>();
        EnumThreadWindows(GetCurrentThreadId(), (hwnd, _) =>
        {
            if (hwnd != mainHwnd && !IsWindowVisible(hwnd) && GetWindowTextLength(hwnd) == 0)
            {
                var answer = SendMessage(hwnd, WmQueryEndSession, 0, endSessionLogoff);
                sent.Add($"0x{hwnd:X}->{answer}");
            }

            return true;
        }, 0);
        return sent;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    private delegate bool EnumThreadWindowsProc(nint hwnd, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool EnumThreadWindows(uint threadId, EnumThreadWindowsProc callback, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowTextLength(nint hwnd);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>
    /// The resume path end to end (§12.13): a first <c>opencode run</c> creates a session the
    /// plugin reports through <c>session.created</c>; a second <c>opencode run --session
    /// &lt;that id&gt;</c> is a new OpenCode process that never sees that event, so its plugin
    /// must adopt the id from the turn's own events — otherwise a restored tab could never be
    /// resumed by id again.
    /// </summary>
    /// <summary>
    /// Spawning (§12.18): a tab opened through the API with a command and a first prompt - the
    /// command typed at the shell's prompt, the prompt held until the agent is idle and then
    /// delivered (pasted here, since the fake agent has no integration); a worktree made on a
    /// new branch beside a temporary repository with the plan's path and branch; a prompt
    /// abandoned when no agent ever appears, with a status note.
    /// </summary>
    private static async Task RunSpawnAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (spawn) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var spawn = window.Extensions.Loaded.OfType<Extensions.SpawnExtension>().FirstOrDefault();
        Check(spawn is not null && window.Commands.Find("agent.new") is not null && window.Commands.Find("agent.newWorktree") is not null, "the spawn extension loaded with agent.new / agent.newWorktree");

        // ---- a tab with a command and a first prompt ----
        var tab = (TerminalTab?)window.Shell.OpenTab(new TabRequest(Label: "spawned", Command: "Write-Host spawn-launch-ran", Prompt: "the first prompt", Activate: false));
        Check(tab is not null && tab.UserLabel == "spawned" && tab.PendingPrompt == "the first prompt", "OpenTab with Command and Prompt opens a labelled tab holding the prompt");
        if (tab is null)
        {
            Log("=== selftest (spawn) result: FAILED ===");
            return;
        }

        await WaitForPromptAsync(tab);
        var ran = false;
        for (var i = 0; i < 20 && !ran; i++)
        {
            await Task.Delay(400);
            tab.RequestScreen();
            await Task.Delay(100);
            ran = tab.ScreenRows.Any(r => r.Trim() == "spawn-launch-ran");
        }

        Check(ran, "the launch command was typed once the shell was at its prompt");
        Check(tab.PendingPrompt is not null, "...the first prompt waits: the shell's prompt is not the agent's idle");

        // The agent appears and goes idle: the prompt is delivered (pasted, no integration here).
        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 1, AgentState.Working, "selftest", "starting", null, null, null, Release: false));
        await Task.Delay(1500);
        Check(tab.PendingPrompt is not null, "...not while the agent is working");
        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 2, AgentState.Idle, "selftest", "ready", null, null, null, Release: false));
        var delivered = false;
        for (var i = 0; i < 20 && !delivered; i++)
        {
            await Task.Delay(400);
            delivered = tab.FirstPromptDelivered;
        }

        Check(delivered, "once the agent is idle the prompt is delivered");
        await Task.Delay(1200);
        tab.RequestScreen();
        await Task.Delay(300);
        Check(tab.ScreenRows.Any(r => r.Contains("the first prompt", StringComparison.Ordinal)), "...pasted into the tab (read back from the screen)");

        // ---- a worktree beside a temporary repository ----
        var repo = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"overshell-spawn-{Guid.NewGuid():N}", "repo");
        System.IO.Directory.CreateDirectory(repo);
        var (initOk, initOut) = await Extensions.SpawnExtension.RunGitAsync(repo, ["init", "-q", "-b", "main"]);
        if (initOk)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(repo, "README.md"), "spawn test\n");
            await Extensions.SpawnExtension.RunGitAsync(repo, ["-c", "user.email=t@t", "-c", "user.name=t", "add", "."]);
            var (commitOk, commitOut) = await Extensions.SpawnExtension.RunGitAsync(repo, ["-c", "user.email=t@t", "-c", "user.name=t", "commit", "-q", "-m", "init"]);
            Check(commitOk, $"a temporary repository exists ({commitOut.Trim()})");

            var (path, branch) = WorktreePlan.For(repo, "agent/one", System.IO.Directory.Exists);
            var (addOk, addOut) = await Extensions.SpawnExtension.RunGitAsync(repo, WorktreePlan.AddArguments(path, branch));
            Log($"  worktree: {path} branch={branch} ok={addOk} {addOut.Trim().Replace("\n", " | ")}");
            Check(addOk && System.IO.Directory.Exists(path) && path.EndsWith("repo-agent-one", StringComparison.Ordinal), "git worktree add puts the worktree beside the repository on the planned branch");
            var (branchOk, branchOut) = await Extensions.SpawnExtension.RunGitAsync(path, ["rev-parse", "--abbrev-ref", "HEAD"]);
            Check(branchOk && branchOut.Trim() == "agent/one", $"...checked out on '{branchOut.Trim()}'");
            var (second, _) = WorktreePlan.For(repo, "agent/one", System.IO.Directory.Exists);
            Check(second.EndsWith("repo-agent-one-2", StringComparison.Ordinal), "a second worktree for the same branch name gets a numbered folder");

            await Extensions.SpawnExtension.RunGitAsync(repo, ["worktree", "remove", "--force", path]);
        }
        else
        {
            Log($"  SKIP  worktree checks: git init failed ({initOut.Trim()})");
        }

        try
        {
            // git's object files are read-only; clear that before deleting.
            foreach (var file in System.IO.Directory.EnumerateFiles(System.IO.Path.GetDirectoryName(repo)!, "*", System.IO.SearchOption.AllDirectories))
            {
                System.IO.File.SetAttributes(file, System.IO.FileAttributes.Normal);
            }

            System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(repo)!, recursive: true);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            Log($"  (temp repo not fully removed: {e.Message})");
        }

        // ---- a prompt with no agent is given up on ----
        var lonely = (TerminalTab?)window.Shell.OpenTab(new TabRequest(Label: "lonely", Prompt: "nobody home", Activate: false));
        Check(lonely is not null && lonely.PendingPrompt == "nobody home", "a prompt for a tab that starts no agent waits");
        window.CloseTab(tab);
        if (lonely is not null)
        {
            window.CloseTab(lonely);
        }

        Log($"=== selftest (spawn) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Spawning against the real OpenCode (§12.18): a tab with `opencode` as the command and a
    /// first prompt; the prompt is delivered once the TUI's composer is on screen (the rule
    /// file's idle marker - not quiet output, which its boot has too) through the integration's
    /// queue, since the plugin long-polls; the plugin reports the session and the turn finishes.
    /// </summary>
    private static async Task RunSpawnOpenCodeAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (spawn-opencode) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var started = Stopwatch.GetTimestamp();
        var tab = (TerminalTab?)window.Shell.OpenTab(new TabRequest(Label: "oc", Command: "opencode", Prompt: "Reply with exactly the word spawned and nothing else.", Activate: false));
        Check(tab is not null, "a tab with opencode as the command and a first prompt");
        if (tab is null)
        {
            Log("=== selftest (spawn-opencode) result: FAILED ===");
            return;
        }

        var transitions = new List<string>();
        tab.StateChanged += (_, t) => transitions.Add($"+{Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s {t.From}->{t.To} ({t.Reason})");
        var deadline = DateTime.UtcNow.AddSeconds(75);
        string? deliveredAt = null;
        var explicitAtDelivery = false;
        var sawWorkingAfterPrompt = false;
        var finished = false;
        var screenLogged = false;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(500);
            if (!screenLogged && Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(15))
            {
                screenLogged = true;
                tab.RequestScreen();
                await Task.Delay(400);
                Log($"  screen 15s after start ({tab.ScreenRows.Count} rows, state {tab.State}, {tab.Agent.Explain}): {string.Join(" ? ", tab.ScreenRows.Where(r => r.Trim().Length > 0).TakeLast(8).Select(r => r.Trim()))}");
            }

            if (deliveredAt is null && tab.FirstPromptDelivered)
            {
                deliveredAt = $"+{Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s";
                // Read right after delivery: the state the heartbeat acted on (the plugin's own
                // report follows within a second or two and would mask a quiet-based idle).
                explicitAtDelivery = tab.Agent.ExplicitIdle || tab.State == AgentState.Working || tab.Agent.Rules.Screen.MatchingLine(tab.ScreenRows, AgentState.Idle) is not null;
            }

            if (tab.PendingPrompt is null && !tab.FirstPromptDelivered)
            {
                Log("  the prompt was abandoned");
                break;
            }

            if (deliveredAt is not null && tab.State == AgentState.Working)
            {
                sawWorkingAfterPrompt = true;
            }

            if (sawWorkingAfterPrompt && tab.State is AgentState.Done or AgentState.Idle)
            {
                finished = true;
                break;
            }
        }

        Log($"  delivered at {deliveredAt ?? "never"}; listening={tab.IntegrationListening}; transitions: {string.Join(" | ", transitions)}");
        Check(deliveredAt is not null && explicitAtDelivery, "the first prompt was delivered once the OpenCode TUI showed its composer (the rule file's idle marker, not quiet output)");
        Check(!transitions.Any(t => t.Contains("->Done (opencode reported Idle: session started)", StringComparison.Ordinal)), "...with no Done flash when the plugin's first report ended a guessed Working");
        Check(sawWorkingAfterPrompt, "...OpenCode went to work on it");
        Check(finished, "...and the turn finished");
        tab.RequestScreen();
        await Task.Delay(400);
        Log($"  screen tail: {string.Join(" ? ", tab.ScreenRows.TakeLast(6))}");

        tab.SendText("\u0003");
        await Task.Delay(500);
        tab.SendText("/exit\r");
        await Task.Delay(1500);
        window.CloseTab(tab);
        Log($"=== selftest (spawn-opencode) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// The control API and <c>OverShell mcp</c> (§12.18). The routes over real HTTP against
    /// this window's endpoint: describe by id and by label, list, type and read back, a reply
    /// refused for a shell, open with a command and a first prompt, a bad harness, wait
    /// (timing out, then satisfied by a report), close, and the last-tab guard. Then the verb
    /// itself as a child process on pipes: initialize, tools/list, tools/call against this
    /// window, found through endpoint.json.
    /// </summary>
    private static async Task RunMcpAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (mcp) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var endpoint = window.Endpoint;
        if (endpoint is null)
        {
            Check(false, "the endpoint is running");
            Log("=== selftest (mcp) result: FAILED ===");
            return;
        }

        Check(endpoint.Control is not null, "the control API is on by default (endpoint.control)");
        var info = EndpointInfo.Read(AppPaths.EndpointFile);
        var thisWindow = info is not null && info.Url == endpoint.BaseUrl && info.Token == endpoint.Token && info.Pid == Environment.ProcessId && info.IsAlive;
        Check(thisWindow, $"endpoint.json names this window: url, token, pid ({AppPaths.EndpointFile})");
        if (!thisWindow) { Log("=== selftest (mcp) result: FAILED ==="); return; }

        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", endpoint.Token);
        async Task<(int Status, System.Text.Json.Nodes.JsonNode? Body)> CallAsync(string method, string path, System.Text.Json.Nodes.JsonObject? body = null)
        {
            using var request = new System.Net.Http.HttpRequestMessage(new System.Net.Http.HttpMethod(method), endpoint.BaseUrl + path);
            if (body is not null)
            {
                request.Content = new System.Net.Http.StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
            }

            using var response = await http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            System.Text.Json.Nodes.JsonNode? parsed = null;
            try
            {
                parsed = text.Length > 0 ? System.Text.Json.Nodes.JsonNode.Parse(text) : null;
            }
            catch (System.Text.Json.JsonException)
            {
            }

            return ((int)response.StatusCode, parsed);
        }

        await WaitForPromptAsync(first);
        first.UserLabel = "shell";

        // ---- describe, by id and by label ----
        var (status, body) = await CallAsync("GET", $"/v1/tabs/{first.Id}");
        Check(status == 200 && body?["id"]?.GetValue<string>() == first.Id && body["label"]?.GetValue<string>() == "shell" && body["isAgent"]?.GetValue<bool>() == false && body["replyChannel"] is not null, $"GET /v1/tabs/{{id}} describes the tab ({status})");
        (status, body) = await CallAsync("GET", "/v1/tabs/shell");
        Check(status == 200 && body?["id"]?.GetValue<string>() == first.Id, "...and a unique label works as the key");
        (status, _) = await CallAsync("GET", "/v1/tabs/no-such-tab");
        Check(status == 404, "an unknown tab is 404");
        (status, body) = await CallAsync("GET", "/v1/tabs");
        var listed = (body?["tabs"] as System.Text.Json.Nodes.JsonArray)?.OfType<System.Text.Json.Nodes.JsonObject>().FirstOrDefault(t => t["id"]?.GetValue<string>() == first.Id);
        Check(status == 200 && listed is not null && listed["cwd"] is not null, "GET /v1/tabs lists the tabs in the control's fuller form");

        // ---- type, then read the screen back ----
        var posting = CallAsync("POST", "/v1/tabs/shell/input", new System.Text.Json.Nodes.JsonObject { ["text"] = "Write-Host ('mcp-' + 'typed')", ["enter"] = true });
        await DecideInputAsync(window, true);
        (status, _) = await posting;
        Check(status == 200, "POST .../input types into the tab");
        var seen = false;
        for (var i = 0; i < 20 && !seen; i++)
        {
            await Task.Delay(400);
            (status, body) = await CallAsync("GET", "/v1/tabs/shell/screen");
            seen = status == 200 && (body?["rows"] as System.Text.Json.Nodes.JsonArray)?.Any(r => r?.GetValue<string>().Trim() == "mcp-typed") == true;
        }

        Check(seen, "GET .../screen reads the rows back, the typed command's output among them");
        if (!seen) Log($"  screen evidence: grid={first.Grid} body={body?.ToJsonString()} command={first.Session.Descriptor.CommandLine}");

        // ---- replies need an agent ----
        (status, body) = await CallAsync("POST", "/v1/tabs/shell/reply", new System.Text.Json.Nodes.JsonObject { ["answer"] = "approve" });
        Check(status == 409 && body?["error"] is not null, $"a reply to a shell tab is refused with 409 ({body?["error"]})");

        // ---- open a tab with a command and a first prompt ----
        (status, body) = await CallAsync("POST", "/v1/tabs", new System.Text.Json.Nodes.JsonObject { ["label"] = "spawned-api", ["command"] = "Write-Host api-launch", ["prompt"] = "hello from the api", ["activate"] = false });
        var openedId = body?["id"]?.GetValue<string>();
        var opened = openedId is null ? null : window.Shell.Find(openedId) as TerminalTab;
        Check(status == 201 && opened is not null && opened.UserLabel == "spawned-api" && opened.PendingPrompt == "hello from the api", $"POST /v1/tabs opens a labelled tab holding the first prompt ({status})");
        (status, body) = await CallAsync("POST", "/v1/tabs", new System.Text.Json.Nodes.JsonObject { ["harness"] = "no-such-harness" });
        Check(status == 400 && (body?["error"]?.GetValue<string>() ?? string.Empty).Contains("opencode", StringComparison.Ordinal), "an unknown harness is 400 and the error names the known ones");

        // ---- wait: times out, then is satisfied by a state change ----
        var startedWait = DateTime.UtcNow;
        (status, body) = await CallAsync("GET", "/v1/tabs/spawned-api/wait?states=Working&timeout=1");
        Check(status == 200 && body?["timedOut"]?.GetValue<bool>() == true && DateTime.UtcNow - startedWait >= TimeSpan.FromSeconds(0.9), "GET .../wait returns timedOut when the state does not come");
        if (opened is not null)
        {
            var waiting = CallAsync("GET", "/v1/tabs/spawned-api/wait?states=idle,done&timeout=20");
            await Task.Delay(800);
            opened.ApplyReport(new IntegrationReport(opened.Id, "selftest", 1, AgentState.Working, "selftest", "starting", null, null, null, Release: false));
            await Task.Delay(300);
            opened.ApplyReport(new IntegrationReport(opened.Id, "selftest", 2, AgentState.Idle, "selftest", "ready", null, null, null, Release: false));
            (status, body) = await waiting;
            // A background tab's finished turn is Done (unseen), which is one of the two asked for.
            Check(status == 200 && body?["timedOut"]?.GetValue<bool>() == false && body["state"]?.GetValue<string>() is "Idle" or "Done" && body["waitedMs"]?.GetValue<long>() >= 700, $"...and returns the state once it arrives ({body?["state"]} after {body?["waitedMs"]} ms)");
        }

        // ---- the MCP verb, as a child process on pipes ----
        var exe = Environment.ProcessPath;
        if (exe is null)
        {
            Check(false, "the executable path is known");
        }
        else
        {
            var start = new System.Diagnostics.ProcessStartInfo(exe, "mcp")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = new System.Text.UTF8Encoding(false),
                StandardInputEncoding = new System.Text.UTF8Encoding(false),
            };
            // Exercise discovery of this fixture's endpoint, even if the test
            // itself was launched inside a different OverShell terminal.
            start.Environment.Remove("OVERSHELL_TAB_ID");
            start.Environment.Remove("OVERSHELL_BLOCK_ID");
            start.Environment.Remove("OVERSHELL_ENDPOINT");
            start.Environment.Remove("OVERSHELL_TOKEN");
            start.Environment["OVERSHELL_STATE_DIR"] = AppPaths.StateRoot;
            using var child = System.Diagnostics.Process.Start(start);
            if (child is null)
            {
                Check(false, "OverShell mcp starts");
            }
            else
            {
                var errors = new System.Text.StringBuilder();
                child.ErrorDataReceived += (_, e) => { if (e.Data is not null) errors.AppendLine(e.Data); };
                child.BeginErrorReadLine();
                async Task<System.Text.Json.Nodes.JsonNode?> AskAsync(string request)
                {
                    await child.StandardInput.WriteLineAsync(request);
                    await child.StandardInput.FlushAsync();
                    var read = child.StandardOutput.ReadLineAsync();
                    var done = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(20)));
                    if (done != read)
                    {
                        return null;
                    }

                    var line = await read;
                    return line is null ? null : System.Text.Json.Nodes.JsonNode.Parse(line);
                }

                var init = await AskAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"selftest\",\"version\":\"0\"}}}");
                Check(init?["result"]?["serverInfo"]?["name"]?.GetValue<string>() == "overshell" && init["result"]?["protocolVersion"]?.GetValue<string>() == "2025-06-18", "OverShell mcp answers initialize as 'overshell'");
                await child.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
                var tools = await AskAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}");
                Check((tools?["result"]?["tools"] as System.Text.Json.Nodes.JsonArray)?.Count == McpServer.Tools().Count, "tools/list names terminal, block and programmable workspace tools");
                var list = await AskAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"overshell_list_tabs\",\"arguments\":{}}}");
                var listText = list?["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? string.Empty;
                var found = list?["result"]?["isError"] is null && listText.Contains($"\"id\": \"{first.Id}\"", StringComparison.Ordinal) &&
                    listText.Contains("\"label\": \"shell\"", StringComparison.Ordinal);
                Check(found, "tools/call overshell_list_tabs reaches this window through endpoint.json and sees the fixture ID");
                if (!OnInputDesktop && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) &&
                    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR")) && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_STATE_DIR")))
                {
                    Task<JsonNode?> Tool(int id, string name, object arguments) => AskAsync(System.Text.Json.JsonSerializer.Serialize(
                        new { jsonrpc = "2.0", id, method = "tools/call", @params = new { name = "overshell_" + name, arguments } }));
                    static string? Summary(JsonNode? value) => value?["result"]?["content"]?[0]?["text"]?.GetValue<string>();
                    await CheckCommandsAsync(window, first, Tool, Check);
                    Check((await Tool(6, "list_saved", new { }))?["result"]?["isError"]?.GetValue<bool>() == true, "saved tool calls are refused before opt-in even when invoked by name");
                    var original = System.IO.File.ReadAllText(AppPaths.SettingsFile);
                    try
                    {
                        var error = await SettingsFiles.SetAsync(["shelf", "mcp"], "\"manage\"", "fixture");
                        window.ReloadConfiguration(false, settings: true);
                        var enabled = await AskAsync("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/list\"}");
                        Check(error is null && enabled!.ToJsonString().Contains("overshell_save_for_later", StringComparison.Ordinal) &&
                            !enabled.ToJsonString().Contains("overshell_read_saved_output", StringComparison.Ordinal), "live discovery offers the opted-in tools but withholds transcript access");
                        var saved = await Tool(8, "save_for_later", new { tab = first.Id, title = "MCP handoff", tags = "mcp, release", collections = "Test run",
                            handoff = new { summary = "Working build", completed = "Tests", next = "Review the results" } });
                        var record = (await window.Shelf.ReadAsync()).Items.Single();
                        Check(first.AcceptsInput && record.Handoff?.Next == "Review the results" && window.SavedNotice.IsVisible && Summary(saved)?.Contains("kept open", StringComparison.Ordinal) == true,
                            "a real MCP handoff reaches the library and leaves its calling shell open");
                        var get = Summary(await Tool(9, "get_saved", new { id = record.Id }));
                        Check(get?.Contains("Review the results", StringComparison.Ordinal) == true && get.Contains(first.Id, StringComparison.Ordinal), "the same session and structured context are readable by ID");
                        Check(Summary(await Tool(10, "resume_saved", new { id = record.Id }))?.Contains(first.Id, StringComparison.Ordinal) == true, "MCP resume reuses a live ID");
                        Check(Summary(await Tool(11, "get_resource_usage", new { }))?.Contains("workingSetBytes", StringComparison.Ordinal) == true, "MCP reports host resource use");
                        Check((await Tool(12, "remove_saved", new { id = record.Id }))?["result"]?["isError"]?.GetValue<bool>() == true,
                            "manage access alone cannot permanently delete saved work");
                        Environment.SetEnvironmentVariable("OVERSHELL_SELFTEST", null);
                        try
                        {
                            var movable = window.AddTab(first.Profile, false, userLabel: "MCP move fixture");
                            Check(await TransferUntilAsync(() => movable.AcceptsInput), "the MCP move fixture is ready");
                            var create = await Tool(13, "open_workspace", new { name = "mcp-review" });
                            Check(Summary(create)?.Contains("mcp-review", StringComparison.Ordinal) == true, "workspace creation returns after the new UI loads");
                            var workspace = JsonNode.Parse(Summary(await Tool(14, "get_workspace", new { name = "mcp-review" }))!)!;
                            var moved = await Tool(15, "move_tabs", new { name = "mcp-review", generation = workspace["generation"]!.ToString(), tabs = new[] { movable.Id } });
                            var transferred = (await window.InspectAsync()).Single().Instances.Single(i => i.Name == "mcp-review");
                            Check(Summary(moved)?.Contains(movable.Id, StringComparison.Ordinal) == true && !window.Tabs.Contains(movable) &&
                                transferred.Tabs.Any(t => t.Address.Id == movable.Id && t.ProcessId == movable.Session.ProcessId), "MCP acknowledges only after live ownership changes");
                        }
                        finally
                        {
                            foreach (var other in (await window.InspectAsync()).SelectMany(h => h.Instances).Where(i => i.Name == "mcp-review"))
                                await window.ManageAsync(InstanceRequest.ForWorkspace(null, other, InstanceOperation.Terminate));
                        }
                    }
                    finally { System.IO.File.WriteAllText(AppPaths.SettingsFile, original); window.ReloadConfiguration(false, settings: true); }
                }
                if (found)
                {
                    var screen = await AskAsync(System.Text.Json.JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 4, method = "tools/call",
                        @params = new { name = "overshell_read_screen", arguments = new { tab = first.Id, rows = 30 } } }));
                    var screenText = screen?["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? string.Empty;
                    Check(screenText.Contains("mcp-typed", StringComparison.Ordinal), "tools/call overshell_read_screen shows what the tab printed");
                    var bad = await AskAsync(System.Text.Json.JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 5, method = "tools/call",
                        @params = new { name = "overshell_reply", arguments = new { tab = first.Id, text = "fixture-only" } } }));
                    Check(bad?["result"]?["isError"]?.GetValue<bool>() == true, "a refused control call is a tool error, not a protocol error");
                    var panel = await AskAsync("""{"jsonrpc":"2.0","id":16,"method":"tools/call","params":{"name":"overshell_show_ui","arguments":{"title":"MCP results","companion":{"key":"report"},"content":{"type":"text","text":"Completed"}}}}""");
                    var reported = window.Blocks.Values.FirstOrDefault(b => b.Title == "MCP results");
                    Check(reported is not null && panel?["result"]?["isError"] is null && window.WorkspaceLayout.Links.ContainsKey(reported.Id), "stdio MCP publishes a real panel as a companion");
                    if (reported is not null) window.BlockRequest("manage", new() { ["action"] = "close", ["block"] = reported.Id });
                    var discovered = await AskAsync("""{"jsonrpc":"2.0","id":17,"method":"tools/call","params":{"name":"overshell_list_modes","arguments":{}}}""");
                    var modes = JsonNode.Parse(discovered!["result"]!["content"]![0]!["text"]!.ToString())!["modes"]!.AsArray();
                    var inspect = modes.Single(m => m?["id"]?.ToString() == "inspect")!;
                    Check(modes.Any(m => m?["id"]?.ToString() == "review" && m["inputs"]?["tests"]?["type"]?.ToString() == "path"), "stdio MCP discovers the installed review mode's input contract");
                    var modeReply = await AskAsync(System.Text.Json.JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 18, method = "tools/call",
                        @params = new { name = "overshell_mode", arguments = new { id = inspect["id"]!.ToString(), source = first.Id } } }));
                    var tree = JsonNode.Parse(modeReply!["result"]!["content"]![0]!["text"]!.ToString())!["blocks"]![0]!.ToString();
                    Check(window.Blocks[tree].Host == "files" && window.WorkspaceLayout.Links[tree].Source == first.Id && window.CurrentBlock == first.Id,
                        "stdio MCP runs a mode by its discovered ID alongside the selected source without taking focus");
                    window.BlockRequest("manage", new() { ["action"] = "close", ["block"] = tree });
                }

                child.StandardInput.Close();
                var exited = child.WaitForExit(10000);
                Check(exited && child.ExitCode == 0, $"OverShell mcp leaves at end of input with exit code {(exited ? child.ExitCode : -1)}{(errors.Length > 0 ? $"; stderr: {errors.ToString().Trim()}" : string.Empty)}");
                if (!exited)
                {
                    child.Kill();
                }
            }
        }

        // ---- close, and the last-tab guard ----
        if (opened is not null)
        {
            if (window.CurrentSettings.Session.ConfirmCloseBusyTabs)
            {
                // Closing another tab can legitimately select its neighbour.
                // Give this fixture a fresh unseen turn after the CLI exercises.
                window.ActiveTab = first;
                opened.ApplyReport(new IntegrationReport(opened.Id, "selftest", 3, AgentState.Working, "selftest", "checking", null, null, null, false));
                opened.ApplyReport(new IntegrationReport(opened.Id, "selftest", 4, AgentState.Done, "selftest", "finished", null, null, null, false));
                Check(opened.Unread && opened.NeedsAttention, "new result arrived off screen");
                (status, _) = await CallAsync("DELETE", "/v1/tabs/spawned-api");
                Check(status == 409 && opened.IsRunning, "control cannot discard an unseen result");
                window.ActiveTab = opened;
                window.Activate();
                Check(await TransferUntilAsync(() => opened.IsFocused && !opened.Unread && !opened.PendingInput), "the finished turn has been reviewed");
            }
            (status, _) = await CallAsync("DELETE", "/v1/tabs/spawned-api");
            await Task.Delay(300);
            Check(status == 200 && window.Shell.Find(opened.Id) is null, "DELETE /v1/tabs/{id} closes the tab");
        }

        if (window.Tabs.Count == 1)
        {
            (status, body) = await CallAsync("DELETE", "/v1/tabs/shell");
            Check(status == 409 && window.Tabs.Count == 1, $"...but never the last one ({body?["error"]})");
        }
        else
        {
            Log($"  SKIP  last-tab guard: {window.Tabs.Count} tabs open");
        }

        Log($"=== selftest (mcp) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// The herd log (§12.19): a tab opened, reports moving it Working -> Blocked -> Idle (Done,
    /// unseen), a tab closed - each an entry in memory and in this run's file under logs\, read
    /// back the same; the `herd.log` picker opens on them (rendered) and Enter on an entry goes
    /// to its tab.
    /// </summary>
    private static async Task RunHerdLogAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (herdlog) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var log = window.Extensions.Loaded.OfType<Extensions.HerdLogExtension>().FirstOrDefault();
        Check(log is not null && window.Commands.Find("herd.log") is not null, "the herd log extension loaded with herd.log");
        if (log is null)
        {
            Log("=== selftest (herdlog) result: FAILED ===");
            return;
        }

        Check(log.Path is not null && log.Path.StartsWith(AppPaths.LogsDir, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(log.Path), $"this run writes {log.Path}");
        Check(log.Entries.Any(e => e.Kind == "run"), "the run itself is the first entry once the window is ready");

        await WaitForPromptAsync(first);
        var agent = window.AddTab(first.Profile, activate: false);
        await WaitForPromptAsync(agent);
        agent.UserLabel = "logged";
        window.ActiveTab = first;
        var before = log.Entries.Count;
        agent.ApplyReport(new IntegrationReport(agent.Id, "selftest", 1, AgentState.Working, "selftest", "starting", null, null, null, Release: false));
        await Task.Delay(200);
        agent.ApplyReport(new IntegrationReport(agent.Id, "selftest", 2, AgentState.Blocked, "selftest", "May I?", null, null, null, Release: false, RequestId: "q1", RequestKind: "permission"));
        await Task.Delay(200);
        agent.ApplyReport(new IntegrationReport(agent.Id, "selftest", 3, AgentState.Idle, "selftest", "turn finished", null, null, null, Release: false));
        await Task.Delay(400);

        var mine = log.Entries.Skip(before).Where(e => e.Tab == agent.Id).ToList();
        Log($"  entries for the tab: {string.Join(" | ", mine.Select(e => $"{e.Kind}:{e.From}->{e.To}"))}");
        Check(log.Entries.Any(e => e.Kind == "opened" && e.Tab == agent.Id), "opening a tab is logged");
        Check(mine.Any(e => e.Kind == "state" && e.From == "Unknown" && e.To == "Working") && mine.Any(e => e.Kind == "state" && e.From == "Working" && e.To == "Blocked" && e.Detail!.Contains("May I?", StringComparison.Ordinal)), "state changes are logged with their reason");
        Check(mine.Any(e => e.Kind == "attention" && e.To == "Blocked"), "a call for attention is logged");
        Check(mine.Any(e => e.Kind == "state" && e.To == "Done"), "the unseen finish is logged as Done");

        var fromFile = HerdLog.Read(log.Path!);
        Check(fromFile.Count == log.Entries.Count && fromFile.Select(e => e.Kind).SequenceEqual(log.Entries.Select(e => e.Kind)), $"the file reads back the same {fromFile.Count} entries in order");
        Check(fromFile.All(e => e.Label is not null || e.Kind == "run"), "every tab entry carries the tab's label");

        // ---- the picker ----
        Check(window.Commands.TryExecute("herd.log"), "herd.log opens the picker");
        await Task.Delay(700);
        var picker = window.OwnedWindows.OfType<Chrome.PaletteWindow>().FirstOrDefault(w => w.IsVisible);
        Check(picker is not null, "...an owned palette window over this run's entries, newest first");
        if (picker is not null)
        {
            SaveVisual((System.Windows.FrameworkElement)picker.Content, "overshell-selftest-herdlog.png");
            picker.Close();
            await Task.Delay(200);
        }

        window.CloseTab(agent);
        await Task.Delay(300);
        Check(log.Entries.Any(e => e.Kind == "closed" && e.Tab == agent.Id && e.Label == "logged"), "closing a tab is logged with its label");
        Log($"=== selftest (herdlog) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Changes while away (§12.19): a tab in a temporary repository, out of view, an agent's
    /// turn ends after a file was edited and another added - the item counts two files, the
    /// list names them with their status; looking at the tab clears the mark and a second
    /// turn with nothing changed adds nothing; a tab outside a repository stays unmarked.
    /// </summary>
    private static async Task RunChangesAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (changes) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var changes = window.Extensions.Loaded.OfType<Extensions.ChangesExtension>().FirstOrDefault();
        Check(changes is not null && window.Commands.Find("tab.changes") is not null, "the changes extension loaded with tab.changes");
        if (changes is null)
        {
            Log("=== selftest (changes) result: FAILED ===");
            return;
        }

        var repo = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"overshell-changes-{Guid.NewGuid():N}", "repo");
        System.IO.Directory.CreateDirectory(repo);
        var (initOk, initOut) = await Extensions.SpawnExtension.RunGitAsync(repo, ["init", "-q", "-b", "main"]);
        if (!initOk)
        {
            Log($"  SKIP  git init failed ({initOut.Trim()})");
            Log("=== selftest (changes) result: ALL PASS ===");
            return;
        }

        System.IO.File.WriteAllText(System.IO.Path.Combine(repo, "README.md"), "changes test\n");
        System.IO.File.WriteAllText(System.IO.Path.Combine(repo, "keep.cs"), "// keep\n");
        await Extensions.SpawnExtension.RunGitAsync(repo, ["-c", "user.email=t@t", "-c", "user.name=t", "add", "."]);
        await Extensions.SpawnExtension.RunGitAsync(repo, ["-c", "user.email=t@t", "-c", "user.name=t", "commit", "-q", "-m", "init"]);

        await WaitForPromptAsync(first);
        var tab = (TerminalTab?)window.Shell.OpenTab(new TabRequest(WorkingDirectory: repo, Label: "worker", Activate: false));
        Check(tab is not null, "a tab opens in the temporary repository, in the background");
        if (tab is null)
        {
            Log("=== selftest (changes) result: FAILED ===");
            return;
        }

        await WaitForPromptAsync(tab);
        // The baseline is taken at open; git may still be running - give it a moment.
        await Task.Delay(1500);
        Check(tab.WorkingDirectory is not null && GitRepository.FindRoot(tab.WorkingDirectory) is not null, $"the tab's directory is inside the repository ({tab.WorkingDirectory})");

        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 1, AgentState.Working, "selftest", "editing", null, null, null, Release: false));
        await Task.Delay(300);
        System.IO.File.AppendAllText(System.IO.Path.Combine(repo, "README.md"), "edited by the agent\n");
        System.IO.File.WriteAllText(System.IO.Path.Combine(repo, "new-file.txt"), "new\n");
        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 2, AgentState.Idle, "selftest", "turn finished", null, null, null, Release: false));
        var counted = false;
        for (var i = 0; i < 30 && !counted; i++)
        {
            await Task.Delay(300);
            counted = tab.ChangesWhileAway == 2;
        }

        var list = changes.ChangesFor(tab);
        Log($"  changes: {string.Join(", ", list.Select(c => $"{c.Describe()} {c.Path}"))}");
        Check(counted && tab.HasChangesWhileAway && tab.Properties.TryGetValue(Extensions.ChangesExtension.CountKey, out var countText) && countText == "2", "a turn ending out of view counts the two files changed since the baseline (the tab property)");
        Check(list.Any(c => c.Path == "README.md" && c.Describe() == "modified") && list.Any(c => c.Path == "new-file.txt" && c.Describe() == "untracked"), "...the list names them with their status");
        Check(tab.Tooltip.Contains("2 file(s) changed", StringComparison.Ordinal), "...and the tooltip says so");
        Check(tab.Properties.TryGetValue(Extensions.ChangesExtension.FilesKey, out var filesText) && filesText.Split('\n').Length == 2 && filesText.Contains("README.md", StringComparison.Ordinal), "...and the list rides in the tab's properties, for the session file");
        SaveVisual(window.Strip, "overshell-selftest-changes-strip.png");

        // A second turn with nothing changed adds nothing; the count stays.
        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 3, AgentState.Working, "selftest", "thinking", null, null, null, Release: false));
        await Task.Delay(300);
        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 4, AgentState.Idle, "selftest", "turn finished", null, null, null, Release: false));
        await Task.Delay(1500);
        Check(tab.ChangesWhileAway == 2, "a turn that changed nothing adds nothing");

        // Looking at the tab clears the mark.
        window.ActiveTab = tab;
        await Task.Delay(400);
        Check(tab.ChangesWhileAway == 0 && !tab.Properties.ContainsKey(Extensions.ChangesExtension.CountKey) && changes.ChangesFor(tab).Count == 2, "looking at the tab clears the mark; the list stays readable on arrival");

        // The picker, from the tab itself (the command's target is the active tab).
        Check(window.Commands.TryExecute("tab.changes"), "tab.changes runs on the tab you arrived at");
        await Task.Delay(700);
        var picker = window.OwnedWindows.OfType<Chrome.PaletteWindow>().FirstOrDefault(w => w.IsVisible);
        Check(picker is not null, "...and opens a picker over the two files");
        if (picker is not null)
        {
            SaveVisual((System.Windows.FrameworkElement)picker.Content, "overshell-selftest-changes-picker.png");
            picker.Close();
            await Task.Delay(200);
        }

        window.ActiveTab = first;

        // A third turn after looking reports only what changed since then.
        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 5, AgentState.Working, "selftest", "editing", null, null, null, Release: false));
        await Task.Delay(1500);
        System.IO.File.AppendAllText(System.IO.Path.Combine(repo, "keep.cs"), "// touched\n");
        tab.ApplyReport(new IntegrationReport(tab.Id, "selftest", 6, AgentState.Idle, "selftest", "turn finished", null, null, null, Release: false));
        counted = false;
        for (var i = 0; i < 30 && !counted; i++)
        {
            await Task.Delay(300);
            counted = tab.ChangesWhileAway == 1;
        }

        Check(counted && changes.ChangesFor(tab).Single().Path == "keep.cs", "after looking, the next turn starts a fresh list with only its own change");

        // tab.changes on a tab with nothing to show says so in the status bar, no picker.
        window.Commands.TryExecute("tab.changes");
        await Task.Delay(500);
        Check(!window.OwnedWindows.OfType<Chrome.PaletteWindow>().Any(w => w.IsVisible), "tab.changes on a tab with no changes opens nothing (a status line instead)");

        // A tab outside any repository is never marked.
        var outside = (TerminalTab?)window.Shell.OpenTab(new TabRequest(WorkingDirectory: System.IO.Path.GetTempPath(), Label: "outside", Activate: false));
        if (outside is not null)
        {
            await WaitForPromptAsync(outside);
            outside.ApplyReport(new IntegrationReport(outside.Id, "selftest", 1, AgentState.Working, "selftest", "x", null, null, null, Release: false));
            await Task.Delay(300);
            outside.ApplyReport(new IntegrationReport(outside.Id, "selftest", 2, AgentState.Idle, "selftest", "turn finished", null, null, null, Release: false));
            await Task.Delay(1500);
            Check(outside.ChangesWhileAway == 0, "a tab outside a repository stays unmarked");
            window.CloseTab(outside);
        }

        window.CloseTab(tab);
        try
        {
            foreach (var file in System.IO.Directory.EnumerateFiles(System.IO.Path.GetDirectoryName(repo)!, "*", System.IO.SearchOption.AllDirectories))
            {
                System.IO.File.SetAttributes(file, System.IO.FileAttributes.Normal);
            }

            System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(repo)!, recursive: true);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            Log($"  (temp repo not fully removed: {e.Message})");
        }

        Log($"=== selftest (changes) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Mute, watch and auto-advance (§12.17): a muted tab's notifications are dropped while its
    /// state still shows and the mute survives in the session file; a watch fires one
    /// notification when a row starts matching and again only after the row leaves; with
    /// autoAdvance on, the blocked tab in front moving on jumps to the next waiting one.
    /// </summary>
    private static async Task RunTriageAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (triage) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var triage = window.Extensions.Loaded.OfType<Extensions.TriageExtension>().FirstOrDefault();
        Check(triage is not null, "the triage extension loaded");
        if (triage is null)
        {
            Log("=== selftest (triage) result: FAILED ===");
            return;
        }

        var noisy = window.AddTab(first.Profile, activate: false);
        var other = window.AddTab(first.Profile, activate: false);
        await WaitForPromptAsync(noisy);
        await WaitForPromptAsync(other);
        noisy.UserLabel = "noisy";
        other.UserLabel = "other";
        window.ActiveTab = first;

        // ---- mute ----
        var toasts = window.Notifications?.ToastHost;
        var before = toasts?.Toasts.Count ?? 0;
        noisy.ApplyReport(new IntegrationReport(noisy.Id, "selftest", 1, AgentState.Blocked, "selftest", "first", null, null, null, Release: false));
        await Task.Delay(500);
        Check((toasts?.Toasts.Count ?? 0) == before + 1, "an unmuted blocked tab toasts");

        window.ActiveTab = noisy;
        Check(window.Commands.TryExecute("tab.mute") && noisy.IsMuted && Extensions.TriageExtension.IsMuted(noisy), "tab.mute marks the tab muted (a glyph on its item)");
        window.ActiveTab = first;
        var muted = toasts?.Toasts.Count ?? 0;
        noisy.ApplyReport(new IntegrationReport(noisy.Id, "selftest", 2, AgentState.Working, "selftest", "working", null, null, null, Release: false));
        await Task.Delay(200);
        noisy.ApplyReport(new IntegrationReport(noisy.Id, "selftest", 3, AgentState.Blocked, "selftest", "second", null, null, null, Release: false));
        await Task.Delay(500);
        Check((toasts?.Toasts.Count ?? 0) == muted && noisy.State == AgentState.Blocked, "a muted tab's blocked report raises no toast, while its state still shows Blocked");

        window.SaveSession(force: true);
        var saved = SessionSnapshot.Load(AppPaths.SessionFile, out _);
        var savedNoisy = saved?.Tabs.FirstOrDefault(t => t.Label == "noisy");
        Check(savedNoisy?.Extra is { } extra && extra.TryGetValue("triage.muted", out var m) && m == "true", "the mute is in the session file (ITab.Properties -> SavedTab.Extra)");

        window.ActiveTab = noisy;
        window.Commands.TryExecute("tab.mute");
        Check(!noisy.IsMuted, "tab.mute again unmutes");
        window.ActiveTab = first;

        // ---- watch ----
        Check(triage.SetWatch(other, "BUILD-\\d+-OK"), "a watch pattern is accepted");
        Check(!triage.SetWatch(first, "("), "...and a bad one refused");
        var watchBefore = toasts?.Toasts.Count ?? 0;
        // Built from pieces so the echoed command line does not match too: a snapshot landing
        // between the echo and the output would otherwise count two different hits.
        other.SendText("Write-Host ('BUILD-' + '42-OK')\r");
        var fired = false;
        for (var i = 0; i < 20 && !fired; i++)
        {
            await Task.Delay(400);
            fired = toasts is not null && toasts.Toasts.Count > watchBefore && toasts.Toasts.Any(t => t.TabId == other.Id && t.Message.Contains("BUILD-42-OK", StringComparison.Ordinal));
        }

        Check(fired, "the watch fires a notification when a matching row appears");
        var afterFire = toasts?.Toasts.Count ?? 0;
        await Task.Delay(2500);
        Check((toasts?.Toasts.Count ?? 0) == afterFire, "...once, not on every heartbeat while the row stays");
        Check(other.WatchText == "BUILD-\\d+-OK" && other.Tooltip.Contains("Watching for", StringComparison.Ordinal), "the watch shows in the tab's tooltip");
        triage.SetWatch(other, null);
        Check(other.WatchText is null, "an empty pattern removes the watch");

        // ---- auto-advance ----
        var settingsFile = AppPaths.SettingsFile;
        var hadSettings = System.IO.File.Exists(settingsFile);
        var previous = hadSettings ? System.IO.File.ReadAllText(settingsFile) : null;
        System.IO.File.WriteAllText(settingsFile, """{ "extensions": { "triage": { "autoAdvance": true } } }""");
        await Task.Delay(1800);
        other.ApplyReport(new IntegrationReport(other.Id, "selftest", 1, AgentState.Blocked, "selftest", "waiting too", null, null, null, Release: false));
        await Task.Delay(300);
        window.ActiveTab = noisy; // blocked, in front
        await Task.Delay(300);
        noisy.ApplyReport(new IntegrationReport(noisy.Id, "selftest", 4, AgentState.Working, "selftest", "answered", null, null, null, Release: false));
        await Task.Delay(600);
        Check(ReferenceEquals(window.ActiveTab, other), "autoAdvance: the blocked tab in front moving on jumps to the next waiting tab");

        if (hadSettings)
        {
            System.IO.File.WriteAllText(settingsFile, previous);
        }
        else
        {
            System.IO.File.WriteAllText(settingsFile, "{ }");
        }

        await Task.Delay(1200);
        window.ActiveTab = first;
        window.CloseTab(noisy);
        window.CloseTab(other);
        Log($"=== selftest (triage) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// The reply channel against the real OpenCode (§12.17): `opencode run` with a prompt that
    /// needs a permission; when the plugin reports blocked with the request id, the tab is
    /// answered through the queue and OpenCode's own permission API must move it on. If this
    /// OpenCode never asks (permissions set to allow), that is logged and the reply part is
    /// skipped rather than faked.
    /// </summary>
    private static async Task RunOpenCodeReplyAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (opencode-reply) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var started = Stopwatch.GetTimestamp();
        var transitions = new List<string>();
        tab.StateChanged += (_, t) => transitions.Add($"+{Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s {t.From}->{t.To} ({t.Reason})");
        var second = window.AddTab(tab.Profile, activate: true);
        await Task.Delay(1500);

        var status = IntegrationInstaller.Status("opencode");
        Log($"  plugin installed={status.Installed} current={status.Current}");
        Check(status is { Installed: true, Current: true }, "the v2 plugin is installed and current");

        // OPENCODE_PERMISSION merges into config.permission for this process: the bash tool asks.
        tab.SendText("$env:OPENCODE_PERMISSION='{\"bash\":\"ask\"}'; opencode run \"Run the shell command 'echo overshell-reply-probe' using your bash tool and tell me its output.\"\r");

        var deadline = DateTime.UtcNow.AddSeconds(90);
        string? blockedAt = null;
        var listening = false;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(500);
            listening |= tab.IntegrationListening;
            if (tab.State == AgentState.Blocked && tab.Agent.AuthoritySource == "opencode")
            {
                blockedAt = $"+{Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s";
                break;
            }

            if (tab.Agent.AuthoritySource == "opencode" && tab.State is AgentState.Done or AgentState.Idle && Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(20))
            {
                break;
            }
        }

        Log($"  {blockedAt ?? "never"} blocked; listening={listening} openRequest={tab.OpenRequest?.Kind}/{tab.OpenRequest?.Id} channel={tab.ReplyChannel} explain='{tab.Agent.Explain}'");
        Check(listening, "the plugin long-polls the command queue (a listening integration)");

        var askedThenAnswered = transitions.Any(t => t.Contains("->Blocked", StringComparison.Ordinal)) && transitions.Any(t => t.Contains("permission answered", StringComparison.Ordinal));
        if (blockedAt is null && askedThenAnswered)
        {
            // Measured: `opencode run` asks and answers its own permission within ~100 ms (headless
            // runs auto-reply "once"); only the TUI leaves a permission open for a human, and the
            // TUI is not driven here (7.8). What is proven live: the plugin reports the ask with
            // the state, and it long-polls the queue. The reply call itself is covered by the
            // inbox self-test's poller and follows OpenCode's own permission.reply signature.
            Log("  NOTE  headless `opencode run` asked and auto-answered its permission within the same instant; an open permission needs the TUI");
            Check(true, "the plugin reported the permission ask (Working->Blocked->Working with 'permission answered')");
        }
        else if (blockedAt is null)
        {
            Log("  NOTE  this OpenCode did not ask a permission for the bash tool; the reply itself is not exercised here");
        }        else
        {
            Check(tab.OpenRequest is { Kind: "permission", Id.Length: > 0 }, "the blocked report carried the permission's request id");
            Check(tab.ReplyChannel == ReplyChannel.Integration, "the reply channel is the integration");

            // Deny - the safer answer for an unattended run; OpenCode then reports permission.replied -> working.
            Check(tab.Answer(approve: false), "Answer(deny) was queued");
            var replied = false;
            var replyDeadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < replyDeadline)
            {
                await Task.Delay(300);
                if (tab.State != AgentState.Blocked)
                {
                    replied = true;
                    break;
                }
            }

            Log($"  after deny: state={tab.State} explain='{tab.Agent.Explain}' openRequest={tab.OpenRequest?.Id ?? "-"}");
            Check(replied, "OpenCode left the permission prompt after the reply went through its own API (permission.replied)");
            Check(tab.OpenRequest is null, "...and the open request is cleared");
        }

        // Let the run finish so the shell comes back.
        var finish = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < finish && tab.Agent.AuthoritySource == "opencode" && tab.State is not (AgentState.Done or AgentState.Idle))
        {
            await Task.Delay(500);
        }

        Log($"  transitions: {string.Join(" | ", transitions)}");
        await Task.Delay(2000);
        window.CloseTab(second);
        Log($"=== selftest (opencode-reply) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// The inbox and the reply channels (§12.17). The reply channel is exercised the way the
    /// OpenCode plugin uses it: a poller long-polls GET /v1/tabs/{id}/commands and receives
    /// what Answer / Reply enqueue, with the request id the blocked report carried; without a
    /// poller, a rule with answers types them into the tab (read back from the screen); the
    /// inbox lists the waiting tabs oldest first with the line that asked, y answers, Enter
    /// jumps, A asks before approving all.
    /// </summary>
    private static async Task RunInboxAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (inbox) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var inbox = window.Extensions.Loaded.OfType<Extensions.InboxExtension>().FirstOrDefault();
        var endpoint = window.Endpoint;
        Check(inbox is not null && endpoint is not null, "the inbox extension loaded and the endpoint is up");
        if (inbox is null || endpoint is null)
        {
            Log("=== selftest (inbox) result: FAILED ===");
            return;
        }

        // ---- a tab whose "integration" polls for commands, like the OpenCode plugin ----
        var agent = window.AddTab(first.Profile, activate: false);
        var typed = window.AddTab(first.Profile, activate: false);
        await WaitForPromptAsync(agent);
        await WaitForPromptAsync(typed);
        agent.UserLabel = "api";
        typed.UserLabel = "cli";

        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", endpoint.Token);
        var received = new List<System.Text.Json.Nodes.JsonObject>();
        var after = 0L;
        var polling = true;
        var poller = Task.Run(async () =>
        {
            while (polling)
            {
                try
                {
                    var text = await http.GetStringAsync($"{endpoint.BaseUrl}/v1/tabs/{agent.Id}/commands?after={after}&holdMs=3000");
                    var node = System.Text.Json.Nodes.JsonNode.Parse(text) as System.Text.Json.Nodes.JsonObject;
                    foreach (var command in (node?["commands"] as System.Text.Json.Nodes.JsonArray) ?? [])
                    {
                        if (command is System.Text.Json.Nodes.JsonObject o)
                        {
                            lock (received)
                            {
                                received.Add(o);
                            }

                            after = Math.Max(after, o["seq"]!.GetValue<long>());
                        }
                    }
                }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException)
                {
                    await Task.Delay(200);
                }
            }
        });
        await Task.Delay(700);
        Check(agent.IntegrationListening && agent.ReplyChannel == ReplyChannel.None, "a poller on the queue counts as a listening integration (channel None until the tab is an agent)");

        // The integration reports blocked with the request id, as the plugin does.
        agent.ApplyReport(new IntegrationReport(agent.Id, "opencode", 1, AgentState.Blocked, "opencode", "Run `git push`?", null, "ses-1", null, Release: false, RequestId: "per_42", RequestKind: "permission"));
        await Task.Delay(400);
        Check(agent.OpenRequest is { Id: "per_42", Kind: "permission", Title: "Run `git push`?" } && agent.ReplyChannel == ReplyChannel.Integration, "the blocked report's request id is kept as the open request; the channel is the integration");

        Check(agent.Answer(approve: true), "Answer(approve) is taken");
        await Task.Delay(600);
        System.Text.Json.Nodes.JsonObject? permission;
        lock (received)
        {
            permission = received.FirstOrDefault(o => o["kind"]?.GetValue<string>() == "permission");
        }

        Check(permission is not null && permission["requestId"]?.GetValue<string>() == "per_42" && permission["response"]?.GetValue<string>() == "approve", $"...and the poller received {{permission, per_42, approve}} ({permission?.ToJsonString()})");

        agent.Reply("use the staging remote");
        await Task.Delay(600);
        System.Text.Json.Nodes.JsonObject? prompt;
        lock (received)
        {
            prompt = received.FirstOrDefault(o => o["kind"]?.GetValue<string>() == "prompt");
        }

        Check(prompt is not null && prompt["response"]?.GetValue<string>() == "use the staging remote" && prompt["requestId"] is null, "free text goes to the integration as a prompt");
        var beforeTyped = agent.OutputVersion;
        await Task.Delay(400);
        Check(agent.OutputVersion == beforeTyped, "...and nothing was typed into the terminal");

        // A question: the free text names the question's id.
        agent.ApplyReport(new IntegrationReport(agent.Id, "opencode", 2, AgentState.Blocked, "opencode", "OpenCode is asking a question", null, "ses-1", null, Release: false, RequestId: "que_7", RequestKind: "question"));
        await Task.Delay(300);
        agent.Reply("the second option");
        await Task.Delay(600);
        System.Text.Json.Nodes.JsonObject? question;
        lock (received)
        {
            question = received.FirstOrDefault(o => o["kind"]?.GetValue<string>() == "question");
        }

        Check(question is not null && question["requestId"]?.GetValue<string>() == "que_7" && question["response"]?.GetValue<string>() == "the second option", "a reply while a question is open names the question");

        polling = false;
        await Task.WhenAny(poller, Task.Delay(4000));

        // ---- a tab with no poller: the rule's keys are typed ----
        // The report names copilot so the copilot rule (with answers) applies; the process probe
        // will release the fake integration a few seconds later for want of a copilot process -
        // correct, and why the answer is sent right away.
        typed.ApplyReport(new IntegrationReport(typed.Id, "selftest-keys", 1, AgentState.Blocked, "copilot", "Allow this? [y/N]", null, null, null, Release: false));
        await Task.Delay(300);
        Log($"  typed tab: channel={typed.ReplyChannel} answers={typed.Rules.Answers?.Approve}/{typed.Rules.Answers?.Deny}");
        Check(typed.ReplyChannel == ReplyChannel.Keys, "a copilot tab with no poller answers with the rule file's keys");
        Check(typed.Answer(approve: true), "Answer(approve) is taken through the keys");
        await Task.Delay(1500);
        typed.RequestScreen();
        await Task.Delay(400);
        Check(typed.ScreenRows.Any(r => r.TrimStart().StartsWith("y", StringComparison.Ordinal) || r.Contains("> y", StringComparison.Ordinal) || r.Contains("The term 'y'", StringComparison.Ordinal)), "...the shell received 'y' and Enter (visible on screen)");

        // ---- the inbox window ----
        var oldest = window.AddTab(first.Profile, activate: false);
        await Task.Delay(500);
        oldest.UserLabel = "older";
        oldest.ApplyReport(new IntegrationReport(oldest.Id, "selftest", 1, AgentState.Blocked, "selftest", "first question", null, null, null, Release: false));
        await Task.Delay(400);
        agent.ApplyReport(new IntegrationReport(agent.Id, "opencode", 3, AgentState.Blocked, "opencode", "Run `git push`?", null, "ses-1", null, Release: false, RequestId: "per_43", RequestKind: "permission"));
        // A finished-unseen tab: a selftest harness (generic rules, which the probe never releases).
        typed.ApplyReport(new IntegrationReport(typed.Id, "selftest", 5, AgentState.Working, "selftest", "working", null, null, null, Release: false));
        await Task.Delay(200);
        typed.ApplyReport(new IntegrationReport(typed.Id, "selftest", 6, AgentState.Done, "selftest", "all done", null, null, null, Release: false));
        await Task.Delay(400);
        window.ActiveTab = first;
        Log($"  typed after done: state={typed.State} unread={typed.Unread} needs={typed.NeedsAttention}");

        var items = Extensions.InboxExtension.Build(window.Tabs, DateTimeOffset.Now);
        Log($"  items: {string.Join(" | ", items.Select(i => $"{i.Tab.Label}:{i.Kind}:{i.Line}:{i.Channel}"))}");
        Check(items.Count == 3 && items[0].Tab == oldest && items[1].Tab == agent && items[2].Tab == typed, "the inbox lists blocked tabs oldest first, then the finished one");
        Check(items[1].Line == "Run `git push`?" && items[1].Kind == "needs you", "an item shows the line the harness asked");

        Check(window.DispatchChord(System.Windows.Input.Key.I, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift), "Ctrl+Shift+I opens the inbox");
        await Task.Delay(600);
        var inboxWindow = inbox.Window;
        Check(inboxWindow is { IsVisible: true } && inboxWindow.Items.Count == 3 && inboxWindow.SelectedIndex == 0, "the inbox window shows the three items with the oldest selected");
        if (inboxWindow is not null)
        {
            SaveVisual((System.Windows.FrameworkElement)inboxWindow.Content, "overshell-selftest-inbox.png");

            // The selected tab moves on: its item leaves, the selection stays on the next.
            oldest.ApplyReport(new IntegrationReport(oldest.Id, "selftest", 2, AgentState.Working, "selftest", "answered", null, null, null, Release: false));
            await Task.Delay(500);
            Check(inboxWindow.Items.Count == 2 && inboxWindow.SelectedIndex == 0 && inboxWindow.Items[0].Tab == agent, "an item leaves when its tab moves on; the selection moves to the next");

            // Approve all asks first; the question is an owned palette window of the main window.
            var approveAll = inboxWindow.ApproveAllAsync();
            await Task.Delay(700);
            var ask = window.OwnedWindows.OfType<Chrome.PaletteWindow>().FirstOrDefault(w => w.IsVisible);
            Check(ask is not null && inboxWindow.IsVisible, "A (approve all) asks before approving, and the inbox stays open behind the question");
            ask?.Close();
            await Task.WhenAny(approveAll, Task.Delay(2000));
            Check(approveAll.IsCompleted, "...closing the question without an answer approves nothing and finishes");

            inboxWindow.Close();
            await Task.Delay(300);
            Check(inbox.Window is null, "Esc / close ends the inbox");
        }

        // ---- toast actions (12.17) ----
        // A blocked report on a tab with a channel publishes a toast that carries Allow / Deny.
        var toasts = window.Notifications?.ToastHost;
        var toastsBefore = toasts?.Toasts.Count ?? 0;
        typed.ApplyReport(new IntegrationReport(typed.Id, "selftest-keys2", 1, AgentState.Blocked, "copilot", "Allow this too? [y/N]", null, null, null, Release: false));
        await Task.Delay(600);
        var toast = toasts?.Toasts.LastOrDefault(t => t.TabId == typed.Id);
        Log($"  toast: {(toast is null ? "none" : $"'{toast.Title}' canAnswer={toast.CanAnswer}")} (count {toastsBefore} -> {toasts?.Toasts.Count})");
        Check(toast is { CanAnswer: true }, "a blocked tab with a one-key channel gets an in-window toast with Allow / Deny");
        var replyUrl = Core.Integrations.ProtocolRequest.ReplyUrl(typed.Id, approve: false, Notifications.NotificationPipeline.ReplyNonce);
        var beforeDeny = typed.OutputVersion;
        window.HandleArguments([replyUrl]);
        await Task.Delay(1500);
        typed.RequestScreen();
        await Task.Delay(400);
        Check(typed.ScreenRows.Any(r => r.Contains("> n", StringComparison.Ordinal) || r.TrimStart().StartsWith("n", StringComparison.Ordinal) || r.Contains("The term 'n'", StringComparison.Ordinal)), "a native toast's Deny URL with this run's nonce answers the tab (the shell received 'n')");
        var beforeStray = typed.OutputVersion;
        window.HandleArguments([Core.Integrations.ProtocolRequest.ReplyUrl(typed.Id, approve: true, "not-this-run")]);
        await Task.Delay(1200);
        Check(typed.OutputVersion == beforeStray && ReferenceEquals(window.ActiveTab, typed), "...a reply URL without the nonce only focuses the tab, nothing is typed");
        if (toasts is not null && toast is not null)
        {
            SaveVisual((System.Windows.FrameworkElement)toasts.Content, "overshell-selftest-inbox-toast.png");
        }

        window.ActiveTab = first;
        window.CloseTab(agent);
        window.CloseTab(typed);
        window.CloseTab(oldest);
        Log($"=== selftest (inbox) result: {(pass ? "ALL PASS" : "FAILED")} ===");    }

    /// <summary>
    /// Keyboard navigation (§12.16): herd mode s / c put a cursor into the sidebar (herd) or
    /// the cards (dashboard), the view's own chord again leaving the view instead; arrows and
    /// j/k move it in the pane's own order, Enter activates (the dashboard then opens the
    /// terminal view), Space activates and keeps the cursor, Esc returns to the terminal; a
    /// chord leaves the cursor and runs.
    /// </summary>
    private static async Task RunKeyNavAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (keynav) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        bool Key(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers = System.Windows.Input.ModifierKeys.None) => window.DispatchChord(key, modifiers);
        bool Herd(System.Windows.Input.Key key) => Key(System.Windows.Input.Key.K, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift) && Key(key);

        var nav = window.Extensions.Loaded.OfType<Extensions.KeyNavExtension>().FirstOrDefault();
        Check(nav is not null, "the keynav extension loaded");
        if (nav is null)
        {
            Log("=== selftest (keynav) result: FAILED ===");
            return;
        }

        var second = window.AddTab(first.Profile, activate: false);
        var third = window.AddTab(first.Profile, activate: false);
        await Task.Delay(800);
        first.UserLabel = "one";
        second.UserLabel = "two";
        third.UserLabel = "three";
        window.ActiveTab = first;

        // ---- herd view: sidebar ----
        window.Commands.TryExecute("view.herd");
        await Task.Delay(600);
        Check(window.SidebarVisible, "the herd view shows the sidebar");
        Check(!Key(System.Windows.Input.Key.Down), "without a cursor, Down goes to the terminal");

        Check(Key(System.Windows.Input.Key.D2, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift) && window.ViewId == "terminal" && !window.SidebarVisible, "Ctrl+Shift+2 again leaves Herd for the view before it");
        Check(Key(System.Windows.Input.Key.D2, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift) && window.ViewId == "herd" && window.SidebarVisible, "...and once more brings it back");
        await Task.Delay(300);
        Check(Herd(System.Windows.Input.Key.S) && nav.Active == Extensions.KeyNavExtension.Pane.Sidebar, "Ctrl+Shift+K s puts the cursor into the sidebar");
        var order = window.SidebarOrder;
        Log($"  sidebar order: {string.Join(" > ", order.Select(t => t.Label))}; cursor on '{window.Shell.Cursor?.Label}'");
        Check(ReferenceEquals(window.Shell.Cursor, first) && first.IsCursor, "...starting on the active tab, which outlines itself");
        // The sidebar's order is attention then recency, so the active tab may sit anywhere in it;
        // step towards the row that exists.
        var index = order.ToList().IndexOf(first);
        var downwards = index < order.Count - 1;
        var stepKey = downwards ? System.Windows.Input.Key.Down : System.Windows.Input.Key.Up;
        var expectedNext = order[downwards ? index + 1 : index - 1];
        Check(Key(stepKey) && ReferenceEquals(window.Shell.Cursor, expectedNext) && !first.IsCursor, $"{stepKey} moves the cursor to the neighbouring row in the sidebar's order; the old row loses the outline");
        Check(Key(downwards ? System.Windows.Input.Key.J : System.Windows.Input.Key.K) && Key(downwards ? System.Windows.Input.Key.K : System.Windows.Input.Key.J) && ReferenceEquals(window.Shell.Cursor, expectedNext), "j and k move too (there and back)");
        Check(ReferenceEquals(window.ActiveTab, first), "...the active tab has not changed");
        await Task.Delay(150);
        SaveVisual(window.Sidebar, "overshell-selftest-keynav-sidebar.png");

        Check(Key(System.Windows.Input.Key.Return) && ReferenceEquals(window.ActiveTab, expectedNext) && nav.Active == Extensions.KeyNavExtension.Pane.None && window.Shell.Cursor is null, "Enter activates the row under the cursor and leaves the cursor");
        Check(Herd(System.Windows.Input.Key.S) && Key(System.Windows.Input.Key.End) && ReferenceEquals(window.Shell.Cursor, window.SidebarOrder[^1]), "End jumps to the last row");
        // The order is read again here: activating a row (Enter above) clears its unread flag and the
        // sidebar re-sorts on attention and recency, so the snapshot from before may be stale - the
        // extension itself walks the live order.
        var top = window.SidebarOrder[0];
        Check(Key(System.Windows.Input.Key.Home) && ReferenceEquals(window.Shell.Cursor, top), "Home to the first");
        Check(Key(System.Windows.Input.Key.Space) && ReferenceEquals(window.ActiveTab, top) && nav.Active == Extensions.KeyNavExtension.Pane.Sidebar, "Space activates and keeps the cursor");
        Check(Key(System.Windows.Input.Key.Escape) && nav.Active == Extensions.KeyNavExtension.Pane.None && !order.Any(t => t.IsCursor), "Esc leaves: no row outlined");

        // A chord while the cursor is up leaves it and still runs.
        window.Commands.TryExecute("sidebar.focus");
        Check(Key(System.Windows.Input.Key.T, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift) && nav.Active == Extensions.KeyNavExtension.Pane.None && window.Tabs.Count == 4, "a chord (Ctrl+Shift+T) leaves the cursor and runs as usual");
        window.CloseTab(window.Tabs[^1]);

        // ---- dashboard: cards ----
        window.Commands.TryExecute("view.dashboard");
        await Task.Delay(600);
        window.ActiveTab = first;
        Check(window.DashboardVisible && Herd(System.Windows.Input.Key.C) && nav.Active == Extensions.KeyNavExtension.Pane.Dashboard && ReferenceEquals(window.Shell.Cursor, first), "Ctrl+Shift+K c puts the cursor on the active tab's card");
        Check(Key(System.Windows.Input.Key.Down) && Key(System.Windows.Input.Key.Down) && ReferenceEquals(window.Shell.Cursor, third), "Down twice: the third card (strip order)");
        SaveVisual(window.DashboardView, "overshell-selftest-keynav-dashboard.png");

        Check(Key(System.Windows.Input.Key.Return) && ReferenceEquals(window.ActiveTab, third) && window.ViewId == "terminal", "Enter on a card opens that tab in the terminal view");

        window.Commands.TryExecute("view.terminal");
        window.CloseTab(second);
        window.CloseTab(third);
        Log($"=== selftest (keynav) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Prompt addressing (§12.16): address words at the front of a prompt choose the tabs
    /// from the keyboard - @3, @label, #group, @blocked - the bar echoes where it will go
    /// before Enter, only the addressed tabs receive the text (read back from their screens),
    /// an address that names nothing sends nothing, and the new Group target exists.
    /// </summary>
    private static async Task RunAddressAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (address) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        static async Task<bool> SawAsync(TerminalTab tab, string marker, int seconds = 6)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline)
            {
                tab.RequestScreen();
                await Task.Delay(400);
                if (tab.ScreenRows.Any(r => r.Contains(marker, StringComparison.Ordinal) && !r.Contains("Write-Host", StringComparison.Ordinal)))
                {
                    return true;
                }
            }

            return false;
        }

        var api = window.AddTab(first.Profile, activate: false);
        var web = window.AddTab(first.Profile, activate: false);
        await WaitForPromptAsync(api);
        await WaitForPromptAsync(web);
        first.UserLabel = "shell";
        api.UserLabel = "api";
        web.UserLabel = "web";
        api.Group = "backend";
        first.Group = "backend";
        window.ActiveTab = first;

        var bar = window.PromptBarView;
        window.Commands.TryExecute("prompt.toggle");
        await Task.Delay(400);

        // The echo while typing.
        bar.Text = "@api Write-Host addr-one";
        await Task.Delay(150);
        Check(bar.RouteText == "\u2192 api", $"typing '@api ...' echoes where it will go ('{bar.RouteText}')");
        bar.Text = "#back Write-Host x";
        await Task.Delay(150);
        Check(bar.RouteText == "\u2192 shell, api", $"'#back' echoes the group's tabs ('{bar.RouteText}')");
        bar.Text = "@nobody Write-Host x";
        await Task.Delay(150);
        Check(bar.RouteText.StartsWith("\u2192 nobody", StringComparison.Ordinal), $"an address that names nothing says so ('{bar.RouteText}')");
        bar.Text = "plain text";
        await Task.Delay(150);
        Check(bar.RouteText.Length == 0, "no address, no echo");

        // Only the addressed tab receives it; the address words are not sent.
        bar.Text = "@api Write-Host addr-one";
        bar.Send();
        Check(await SawAsync(api, "addr-one"), "@api: the api tab ran the prompt");
        await Task.Delay(600);
        web.RequestScreen();
        first.RequestScreen();
        await Task.Delay(400);
        Check(!web.ScreenRows.Any(r => r.Contains("addr-one", StringComparison.Ordinal)) && !first.ScreenRows.Any(r => r.Contains("addr-one", StringComparison.Ordinal)), "...and nobody else did");
        Check(!api.ScreenRows.Any(r => r.Contains("@api", StringComparison.Ordinal)), "...the address word itself was not sent");

        // By number, and a group, and two at once.
        bar.Text = "@3 Write-Host addr-three";
        bar.Send();
        Check(await SawAsync(web, "addr-three"), "@3: the third tab ran it");
        bar.Text = "#backend Write-Host addr-group";
        bar.Send();
        Check(await SawAsync(api, "addr-group") && await SawAsync(first, "addr-group"), "#backend: both tabs of the group ran it");
        web.RequestScreen();
        await Task.Delay(400);
        Check(!web.ScreenRows.Any(r => r.Contains("addr-group", StringComparison.Ordinal)), "...the tab outside the group did not");

        // Nothing matched: nothing sent.
        var before = api.OutputVersion + web.OutputVersion + first.OutputVersion;
        bar.Text = "@nobody Write-Host addr-none";
        bar.Send();
        await Task.Delay(1200);
        Check(api.OutputVersion + web.OutputVersion + first.OutputVersion == before, "an address that names nothing sends nothing");

        // The Group target without address words.
        window.ActiveTab = api;
        bar.SelectedTarget = Chrome.PromptTarget.Group;
        bar.Text = "Write-Host addr-target";
        bar.Send();
        Check(await SawAsync(api, "addr-target") && await SawAsync(first, "addr-target"), "the Group target sends to the active tab's group");
        bar.SelectedTarget = Chrome.PromptTarget.Active;

        window.Commands.TryExecute("prompt.toggle");
        window.CloseTab(api);
        window.CloseTab(web);
        Log($"=== selftest (address) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Global summon (§12.16): the hotkey is registered system-wide once the window has its
    /// handle (or the reason it could not be is recorded); fired, it brings a minimized window
    /// back on the tab that has waited longest, fired again while in front it minimizes;
    /// extensions.summon.to = current leaves the tab alone; the key moves on settings reload.
    /// The physical keypress is not synthesised (§7.8): the WM_HOTKEY handler is invoked.
    /// </summary>
    private static async Task RunSummonAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (summon) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var summon = window.Extensions.Loaded.OfType<Extensions.SummonExtension>().FirstOrDefault();
        Check(summon is not null, "the summon extension loaded");
        if (summon is null)
        {
            Log("=== selftest (summon) result: FAILED ===");
            return;
        }

        Log($"  registered={summon.IsRegistered} error='{summon.RegistrationError}' ready={window.Shell.IsReady}");
        Check(window.Shell.IsReady, "the shell reported Ready once the window had its handle");
        Check(summon.IsRegistered || summon.RegistrationError is not null, "RegisterHotKey was attempted after Ready: registered, or the reason is recorded");
        if (!summon.IsRegistered)
        {
            Log($"  NOTE  Win+` is held by another program here ({summon.RegistrationError}); the handler is still exercised below");
        }

        var second = window.AddTab(first.Profile, activate: false);
        await Task.Delay(600);
        second.UserLabel = "waiting";
        second.ApplyReport(new IntegrationReport(second.Id, "selftest", 1, AgentState.Blocked, "selftest", "a question", null, null, null, Release: false));
        await Task.Delay(300);
        window.ActiveTab = first;

        // In front with toggle on: the hotkey minimizes. "In front" is what the feature itself
        // checks - the foreground window as Windows sees it, not WPF's IsActive.
        var inFront = window.Shell.Ui.IsForeground;
        summon.Summon();
        await Task.Delay(400);
        if (inFront)
        {
            Check(window.WindowState == System.Windows.WindowState.Minimized && summon.LastAction == "minimized", "pressed while in front: the window minimizes (toggle)");
        }
        else
        {
            Log("  SKIP  minimize-when-in-front: another window holds the foreground");
            window.WindowState = System.Windows.WindowState.Minimized;
            await Task.Delay(300);
        }

        // Minimized: the hotkey brings it back on the waiting tab.
        summon.Summon();
        await Task.Delay(600);
        Log($"  after summon: state={window.WindowState} active='{window.ActiveTab?.Label}' action='{summon.LastAction}'");
        Check(window.WindowState != System.Windows.WindowState.Minimized, "pressed while away: the window comes back");
        Check(ReferenceEquals(window.ActiveTab, second) && summon.LastAction == "front (waiting)", "...on the tab that has waited longest (extensions.summon.to = attention)");

        // to = current, and a different key, through settings.
        var settingsFile = AppPaths.SettingsFile;
        var hadSettings = System.IO.File.Exists(settingsFile);
        var previous = hadSettings ? System.IO.File.ReadAllText(settingsFile) : null;
        System.IO.File.WriteAllText(settingsFile, """{ "extensions": { "summon": { "keys": "ctrl+alt+shift+f12", "to": "current", "toggle": false } } }""");
        await Task.Delay(1800);
        Log($"  after reload: registered={summon.IsRegistered} error='{summon.RegistrationError}'");
        Check(summon.IsRegistered && summon.RegistrationError is null, "a new key from settings is registered live (Ctrl+Alt+Shift+F12)");
        window.ActiveTab = first;
        summon.Summon();
        await Task.Delay(400);
        Check(ReferenceEquals(window.ActiveTab, first) && summon.LastAction == "front (current)" && window.WindowState != System.Windows.WindowState.Minimized, "to = current and toggle = false: front, the active tab untouched, never minimized");

        // Fire through the hotkey table itself, as WM_HOTKEY would.
        var host = (Extensibility.ShellHost)window.Shell;
        var fired = false;
        var (handle, error) = host.RegisterGlobalHotKey(new KeyChord(ChordModifiers.Control | ChordModifiers.Alt | ChordModifiers.Shift, "F11"), () => fired = true);
        Check(handle is not null && host.HotKeys.Fire(handle.Value) && fired, $"the hotkey table dispatches a registered id to its handler{(error is null ? string.Empty : $" ({error})")}");
        if (handle is not null)
        {
            host.UnregisterGlobalHotKey(handle.Value);
        }

        if (hadSettings)
        {
            System.IO.File.WriteAllText(settingsFile, previous);
        }
        else
        {
            System.IO.File.WriteAllText(settingsFile, "{ }");
        }

        await Task.Delay(1200);
        window.CloseTab(second);
        Log($"=== selftest (summon) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// MRU switching (§12.16): the order follows activations; Ctrl+Tab opens the overlay on
    /// the previous tab and steps through the list while held; Shift walks back; Esc cancels;
    /// the Ctrl-release handler (the same method the router's release calls - the Win32
    /// key-up itself is not synthesised, §7.8) commits; a tab closed while open leaves the
    /// list; Ctrl+PgDn still cycles in order; Tab outside the switcher reaches the terminal.
    /// </summary>
    private static async Task RunMruAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (mru) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var mru = window.Extensions.Loaded.OfType<Extensions.MruSwitcherExtension>().FirstOrDefault();
        Check(mru is not null, "the MRU switcher extension loaded");
        if (mru is null)
        {
            Log("=== selftest (mru) result: FAILED ===");
            return;
        }

        var ctrlTab = (System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Control);
        var ctrlShiftTab = (System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift);

        var b = window.AddTab(first.Profile, activate: true);
        var c = window.AddTab(first.Profile, activate: true);
        await Task.Delay(800);
        b.UserLabel = "bee";
        c.UserLabel = "sea";
        first.UserLabel = "ay";
        window.ActiveTab = first;
        window.ActiveTab = b;

        // Order: b (current), a, c.
        Log($"  order: {string.Join(" > ", mru.Order.Select(t => t.Label))}");
        Check(mru.Order.Select(t => t.Label).SequenceEqual(["bee", "ay", "sea"]), "the MRU order follows activations: current, previous, older");

        // Ctrl+Tab once: overlay opens on the previous tab.
        Check(window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2) && mru.IsOpen && mru.Selected == 1, "Ctrl+Tab opens the switcher on the previous tab");
        await Task.Delay(400);
        var overlay = mru.Overlay;
        Check(overlay is { IsVisible: true } && overlay.Labels.SequenceEqual(["bee", "ay", "sea"]) && overlay.SelectedIndex == 1, "the overlay lists the tabs in MRU order with the previous one selected");
        Check(ReferenceEquals(window.ActiveTab, b), "...nothing switched yet (Ctrl is held)");
        if (overlay is not null)
        {
            SaveVisual((System.Windows.FrameworkElement)overlay.Content, "overshell-selftest-mru-overlay.png");
        }

        // Another Ctrl+Tab while open goes to the interceptor, not the key map.
        Check(window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2) && mru.Selected == 2, "a second Ctrl+Tab while open steps further (intercepted before the key map)");
        Check(window.DispatchChord(ctrlShiftTab.Item1, ctrlShiftTab.Item2) && mru.Selected == 1, "Ctrl+Shift+Tab steps back");

        // Release commits.
        mru.Commit();
        await Task.Delay(200);
        Check(!mru.IsOpen && ReferenceEquals(window.ActiveTab, first) && overlay is { IsVisible: false }, "releasing Ctrl lands on the selected tab and hides the overlay");
        Check(mru.Order.Select(t => t.Label).SequenceEqual(["ay", "bee", "sea"]), "...and the landed tab is now the most recent");

        // Quick bounce: open + commit = previous tab.
        window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2);
        mru.Commit();
        Check(ReferenceEquals(window.ActiveTab, b), "a quick Ctrl+Tab bounces to the previous tab");
        window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2);
        mru.Commit();
        Check(ReferenceEquals(window.ActiveTab, first), "...and back again");

        // Esc cancels.
        window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2);
        Check(window.DispatchChord(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None) && !mru.IsOpen && ReferenceEquals(window.ActiveTab, first), "Esc cancels without switching");

        // A tab closed while the switcher is open leaves the list.
        window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2);
        window.CloseTab(c);
        await Task.Delay(300);
        Check(mru.IsOpen && mru.Order.Count == 2 && mru.Overlay!.Labels.SequenceEqual(["ay", "bee"]), "a tab closed while open leaves the list and the overlay");
        mru.Cancel();

        // In-order cycling still exists on PgDn.
        window.ActiveTab = first;
        Check(window.DispatchChord(System.Windows.Input.Key.PageDown, System.Windows.Input.ModifierKeys.Control) && ReferenceEquals(window.ActiveTab, b), "Ctrl+PgDn still cycles the strip in order");

        // Tab alone is the terminal's.
        Check(!window.DispatchChord(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.None), "Tab outside the switcher goes to the terminal");

        // Tabs that open without becoming active - a restored session's, a workspace's, one spawned
        // in the background - must be in the list too, after the visited ones: the switcher once
        // learned a tab only when it was activated, and a tab never visited since the start was
        // simply not offered, so Ctrl+Tab "skipped" it (and which one depended on the clicks).
        window.ActiveTab = first;
        var back1 = window.AddTab(first.Profile, activate: false);
        back1.UserLabel = "quiet-one";
        var back2 = window.AddTab(first.Profile, activate: false);
        back2.UserLabel = "quiet-two";
        await Task.Delay(300);
        Log($"  order with two background tabs: {string.Join(" > ", mru.Order.Select(t => t.Label))}");
        Check(mru.Order.Count == window.Tabs.Count && mru.Order.Select(t => t.Label).SequenceEqual(["ay", "bee", "quiet-one", "quiet-two"]), "tabs opened in the background are in the list, after the visited ones, in the order they opened");
        window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2);
        window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2);
        window.DispatchChord(ctrlTab.Item1, ctrlTab.Item2);
        Check(mru.IsOpen && mru.Selected == 3 && mru.Overlay!.Labels[3] == "quiet-two", "three Tabs with Ctrl held reach the last background tab");
        mru.Commit();
        await Task.Delay(200);
        Check(ReferenceEquals(window.ActiveTab, back2) && mru.Order[0] == back2, "...and releasing Ctrl lands on it, which makes it the most recent");
        window.ActiveTab = first;
        window.DispatchChord(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift);
        Check(mru.IsOpen && mru.Selected == window.Tabs.Count - 1 && mru.Overlay!.Labels[mru.Selected] == "quiet-one", "Ctrl+Shift+Tab from the top selects the least recently used tab - the one never visited");
        mru.Cancel();
        window.CloseTab(back2);
        window.CloseTab(back1);

        window.CloseTab(b);
        if (_settingsBeforeSeed is null) { System.IO.File.Delete(AppPaths.SettingsFile); } else { System.IO.File.WriteAllText(AppPaths.SettingsFile, _settingsBeforeSeed); }
        Log($"=== selftest (mru) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Key sequences and herd mode (§12.16): the leader chord makes the next keys the mode's -
    /// navigation keys stay, actions leave, a stray key is swallowed rather than reaching the
    /// shell, Esc and the timeout end it; the hint bar lists what the key map says; tab.last
    /// bounces; waiting tabs are walked oldest first; the mode is an extension that can be
    /// turned off.
    /// </summary>
    private static async Task RunHerdModeAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (herdmode) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        bool Chord(string text)
        {
            if (!KeyChord.TryParse(text, out var chord))
            {
                throw new InvalidOperationException($"bad chord {text}");
            }

            var key = Enum.Parse<System.Windows.Input.Key>(chord.Key, ignoreCase: true);
            var modifiers = System.Windows.Input.ModifierKeys.None;
            if (chord.Modifiers.HasFlag(ChordModifiers.Control)) modifiers |= System.Windows.Input.ModifierKeys.Control;
            if (chord.Modifiers.HasFlag(ChordModifiers.Shift)) modifiers |= System.Windows.Input.ModifierKeys.Shift;
            if (chord.Modifiers.HasFlag(ChordModifiers.Alt)) modifiers |= System.Windows.Input.ModifierKeys.Alt;
            return window.DispatchChord(key, modifiers);
        }

        var extension = window.Extensions.Loaded.OfType<Extensions.HerdModeExtension>().FirstOrDefault();
        Check(extension is not null, "the herd-mode extension loaded through the extension host");
        Check(window.Keybindings.Bindings.Keys.Count(k => k.Length == 2) >= 20 && window.Keybindings.Problems.Count == 0, $"its default sequences are in the key map ({window.Keybindings.Bindings.Keys.Count(k => k.Length == 2)} sequences, {window.Keybindings.Problems.Count} problems)");

        var second = window.AddTab(first.Profile, activate: false);
        var third = window.AddTab(first.Profile, activate: false);
        await Task.Delay(800);
        window.ActiveTab = first;

        // ---- leader, then stay keys ----
        Check(Chord("ctrl+shift+k"), "the leader chord is swallowed and starts a sequence");
        await Task.Delay(100);
        Check(window.PendingChords.Count == 1, "...the sequence is pending");
        var bar = extension?.Bar;
        Check(bar is not null && bar.IsVisible && bar.Prefix == "Ctrl+Shift+K" && bar.Keys.Contains("J") && bar.Keys.Contains("N") && bar.Keys.Contains("1-9") && bar.Keys.IndexOf("J") < bar.Keys.IndexOf("N"), $"the hint bar shows the leader and its continuations, navigation first, digits as one chip ({bar?.Keys.Count} chips)");
        if (bar is not null)
        {
            SaveVisual(bar, "overshell-selftest-herdmode-hints.png");
        }

        Check(Chord("j") && ReferenceEquals(window.ActiveTab, second), "j: next tab, and the key was taken");
        Check(window.PendingChords.Count == 1, "...a stay key keeps the mode pending");
        Check(Chord("j") && ReferenceEquals(window.ActiveTab, third), "j again: the next tab, no leader needed");
        Check(Chord("k") && ReferenceEquals(window.ActiveTab, second), "k: back one");
        Check(Chord("2") && ReferenceEquals(window.ActiveTab, second) && window.PendingChords.Count == 0, "2: jump to tab 2 and leave the mode (an action)");
        Check(bar is not null && !bar.IsVisible, "...the hint bar is gone");

        // ---- a stray key is swallowed, the mode ends ----
        Chord("ctrl+shift+k");
        var swallowed = Chord("q");
        Check(swallowed && window.PendingChords.Count == 0, "a key that is not in the mode is swallowed and ends it (nothing reaches the shell)");
        Check(!Chord("q"), "...and the same key outside the mode goes to the terminal");

        // ---- Esc cancels ----
        Chord("ctrl+shift+k");
        Check(Chord("esc") && window.PendingChords.Count == 0, "Esc cancels a pending sequence");

        // ---- timeout ----
        Chord("ctrl+shift+k");
        await Task.Delay(3600);
        Check(window.PendingChords.Count == 0, "a pending sequence lapses after keys.sequenceTimeoutMs");
        Check(bar is not null && !bar.IsVisible, "...and the bar hides with it");

        // ---- tab.last ----
        window.ActiveTab = first;
        window.ActiveTab = third;
        Check(window.Commands.TryExecute("tab.last") && ReferenceEquals(window.ActiveTab, first), "tab.last bounces to the tab active before this one");
        Check(window.Commands.TryExecute("tab.last") && ReferenceEquals(window.ActiveTab, third), "...and back");

        // ---- attention by age ----
        second.ApplyReport(new IntegrationReport(second.Id, "selftest", 1, AgentState.Blocked, "selftest", "older question", null, null, null, Release: false));
        await Task.Delay(300);
        third.ApplyReport(new IntegrationReport(third.Id, "selftest", 1, AgentState.Blocked, "selftest", "newer question", null, null, null, Release: false));
        await Task.Delay(300);
        window.ActiveTab = first;
        Check(window.Commands.TryExecute("tab.nextBlocked") && ReferenceEquals(window.ActiveTab, second), "tab.nextBlocked goes to the tab that has waited longest, not the next in strip order");
        Check(window.Commands.TryExecute("tab.nextBlocked") && ReferenceEquals(window.ActiveTab, third), "...then to the next oldest");
        Check(window.Commands.TryExecute("tab.previousBlocked") && ReferenceEquals(window.ActiveTab, second), "tab.previousBlocked walks the other way");
        window.ActiveTab = first;
        Check(window.Commands.TryExecute("tab.jumpToAttention") && ReferenceEquals(window.ActiveTab, second), "tab.jumpToAttention uses the same order (attention.order: age)");

        // ---- the mode through the leader + b ----
        window.ActiveTab = first;
        Chord("ctrl+shift+k");
        Check(Chord("b") && ReferenceEquals(window.ActiveTab, second) && window.PendingChords.Count == 1, "leader b: next waiting tab, mode stays");
        Chord("esc");

        // ---- extension settings: a user leader ----
        Check(window.Shell.Settings.ExtensionEnabled("herd.mode"), "extensions.herd.mode is enabled by default");

        window.CloseTab(second);
        window.CloseTab(third);
        Log($"=== selftest (herdmode) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// The tab's environment (§12.15): built from the registry as Windows Terminal builds it,
    /// so a PATH entry the launcher never had is there and a variable that lived only in the
    /// launcher's process is not; WT_SESSION, WT_PROFILE_ID and the integration variables
    /// present and carried into WSL through WSLENV; the setting turns it back into plain
    /// inheritance, live. The harness starts OverShell with a PATH stripped of the user's
    /// registry entries and a variable of its own.
    /// </summary>
    private static async Task RunEnvAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (env) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        static async Task<string> ReadInsideAsync(TerminalTab tab)
        {
            // One line the shell writes about its own environment. Into a file, not the screen:
            // with the user's PATH in it the line runs to thousands of characters, more rows than
            // a window that no window manager enlarged has, and the start would scroll away.
            var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"overshell-selftest-env-{Guid.NewGuid():N}.txt");
            tab.SendText($"\"ENV|path=$($env:PATH)|stale=[$env:OVERSHELL_SELFTEST_STALE]|wt=$([bool]$env:WT_SESSION)|pid=$([bool]$env:WT_PROFILE_ID)|ep=$([bool]$env:OVERSHELL_ENDPOINT)|tab=$env:OVERSHELL_TAB_ID|wslenv=$env:WSLENV|user=$env:USERNAME|appdata=$env:APPDATA|temp=$env:TEMP|END\" | Set-Content -LiteralPath '{file}' -NoNewline\r");
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(250);
                try
                {
                    if (System.IO.File.Exists(file))
                    {
                        var line = System.IO.File.ReadAllText(file);
                        if (line.Contains("|END", StringComparison.Ordinal))
                        {
                            System.IO.File.Delete(file);
                            return line;
                        }
                    }
                }
                catch (System.IO.IOException)
                {
                    // Still being written.
                }
            }

            return string.Empty;
        }

        static string Field(string line, string name)
        {
            var key = "|" + name + "=";
            var i = line.IndexOf(key, StringComparison.Ordinal);
            if (i < 0)
            {
                return string.Empty;
            }

            var from = i + key.Length;
            var to = line.IndexOf('|', from);
            return to < 0 ? line[from..] : line[from..to];
        }

        // What the registry says the user's PATH is - the entries the harness stripped.
        var userPath = (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Environment", "Path", null) as string) ?? string.Empty;
        var userEntries = userPath.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => Environment.ExpandEnvironmentVariables(e).TrimEnd('\\')).Where(e => e.Length > 0).ToList();
        var processPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var processEntries = processPath.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => e.TrimEnd('\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stripped = userEntries.Where(e => !processEntries.Contains(e)).ToList();
        var stale = Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_STALE");
        Log($"  launcher: PATH entries={processEntries.Count} user-registry entries={userEntries.Count} stripped from the launcher={stripped.Count} stale='{stale}'");
        Check(stripped.Count > 0 && stale is not null, "precondition: the harness started OverShell with a PATH missing the user's registry entries and a variable of its own");

        await WaitForPromptAsync(first);
        Log($"  first tab: env source '{first.Session.EnvironmentSource}'");
        Check(first.Session.EnvironmentSource.StartsWith("registry (", StringComparison.Ordinal), "the default builds the environment from the registry");

        var line = await ReadInsideAsync(first);
        var tabEntries = Field(line, "path").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => e.TrimEnd('\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = stripped.Where(e => !tabEntries.Contains(e)).ToList();
        Log($"  inside: path entries={tabEntries.Count} stripped-but-present={stripped.Count - missing.Count}/{stripped.Count} stale={Field(line, "stale")} wt={Field(line, "wt")} pid={Field(line, "pid")} ep={Field(line, "ep")} tab={Field(line, "tab")} wslenv={Field(line, "wslenv")} user={Field(line, "user")} appdata={Field(line, "appdata")} temp={Field(line, "temp")}");
        Check(line.Length > 0 && missing.Count == 0, "the user's registry PATH entries are in the tab although the launcher lacked them (WT semantics)");
        Check(Field(line, "stale") == "[]", "a variable that lived only in the launcher's process is not in the tab (WT semantics)");
        Check(Field(line, "wt") == "True" && Field(line, "pid") == "True", "WT_SESSION and WT_PROFILE_ID are set, as Terminal sets them");
        Check(Field(line, "ep") == "True" && Field(line, "tab") == first.Id, "the integration variables are set on top");
        var wslenv = Field(line, "wslenv").Split(':', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('/')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Check(wslenv.IsSupersetOf(["WT_SESSION", "WT_PROFILE_ID", "OVERSHELL_ENDPOINT", "OVERSHELL_TOKEN", "OVERSHELL_TAB_ID"]) && !wslenv.Contains("PATH"), "WSLENV carries Terminal's two variables and ours into WSL, never PATH");
        Check(Field(line, "user") == Environment.UserName && Field(line, "appdata").Length > 0 && Field(line, "temp").Length > 0, "USERNAME, APPDATA and TEMP are there (the logon-time variables)");
        Check(first.AnnouncesDirectory || first.ShellIntegration.Injected, "the shell integration still rides along");

        // ---- the setting off: inherit, live ----
        var settingsFile = AppPaths.SettingsFile;
        var hadSettings = System.IO.File.Exists(settingsFile);
        var previous = hadSettings ? System.IO.File.ReadAllText(settingsFile) : null;
        System.IO.File.WriteAllText(settingsFile, """{ "compatibility": { "reloadEnvironmentVariables": false } }""");
        await Task.Delay(1800);
        var inherited = window.AddTab(first.Profile, activate: true);
        await WaitForPromptAsync(inherited);
        Log($"  setting off: env source '{inherited.Session.EnvironmentSource}'");
        var inheritedLine = await ReadInsideAsync(inherited);
        var inheritedEntries = Field(inheritedLine, "path").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => e.TrimEnd('\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Log($"  inside (inherited): path entries={inheritedEntries.Count} stripped-present={stripped.Count(e => inheritedEntries.Contains(e))} stale={Field(inheritedLine, "stale")}");
        Check(inherited.Session.EnvironmentSource.StartsWith("inherited (compatibility", StringComparison.Ordinal), "reloadEnvironmentVariables=false inherits OverShell's environment, live");
        Check(inheritedLine.Length > 0 && Field(inheritedLine, "stale") == $"[{stale}]" && stripped.All(e => !inheritedEntries.Contains(e)), "...so the tab sees the launcher's variable and its stripped PATH");
        window.CloseTab(inherited);
        if (hadSettings)
        {
            System.IO.File.WriteAllText(settingsFile, previous);
        }
        else
        {
            System.IO.File.WriteAllText(settingsFile, "{ }");
        }

        await Task.Delay(1500);
        var again = window.AddTab(first.Profile, activate: true);
        await WaitForPromptAsync(again);
        Check(again.Session.EnvironmentSource.StartsWith("registry (", StringComparison.Ordinal), "...and back to the registry when the setting goes");
        Check(Chrome.ExplainWindow.Describe(again).Contains("env        registry (", StringComparison.Ordinal), "the explain panel names the source");
        window.CloseTab(again);

        Log($"=== selftest (env) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Shell integration without a profile edit (§12.15): a plain PowerShell profile gets the
    /// script on its command line and announces its directory from the first prompt; a
    /// profile that runs its own command, and a non-PowerShell shell, are left alone and the
    /// probe follows them instead; the setting turns it off live; PSReadLine and the profile
    /// still load; the explain panel says which is which.
    /// </summary>
    private static async Task RunInjectAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (inject) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        static async Task<bool> WaitForAsync(Func<bool> condition, int seconds)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline)
            {
                if (condition())
                {
                    return true;
                }

                await Task.Delay(200);
            }

            return condition();
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var script = AppPaths.ShellIntegrationScript;

        // ---- the default profile: injected ----
        // Require both marks before timing the cd. The self-test timer starts
        // late, so the startup observer records the actual process-relative times.
        var announced = await WaitForAsync(() => first.AnnouncesDirectory && first.ShellCommands.Ready, 12);
        LogStartup();
        Log($"  default profile: injected={first.ShellIntegration.Injected} reason='{first.ShellIntegration.Reason}' commandline='{first.ShellIntegration.CommandLine}'");
        Check(first.ShellIntegration.Injected && first.ShellIntegration.CommandLine.Contains($"-NoExit -Command \"try {{ . '{script}' }} catch {{ }}\"", StringComparison.Ordinal), "a plain pwsh profile gets -NoExit -Command with the script");
        Check(System.IO.File.Exists(script) && System.IO.File.ReadAllText(script) == IntegrationInstaller.ShellPromptContent(), "the script is on disk under the state root, current");
        Check(announced, $"the first integrated prompt announces both directory and readiness (directory={first.AnnouncesDirectory}, ready={first.ShellCommands.Ready})");
        first.RequestScreen();
        await Task.Delay(400);
        var rows = first.ScreenRows;
        var banner = rows.FirstOrDefault(r => r.Contains("PowerShell 7", StringComparison.Ordinal));
        Log($"  screen: rows={rows.Count} first='{rows.FirstOrDefault()}' banner={(banner is null ? "absent" : $"'{banner.Trim()}'")} title='{first.Title}'");

        var sw = Stopwatch.StartNew();
        first.SendText($"cd '{windows}'\r");
        var followed = await WaitForAsync(() => string.Equals(first.WorkingDirectory?.TrimEnd('\\'), windows, StringComparison.OrdinalIgnoreCase), 6);
        Log($"  after cd: cwd='{first.WorkingDirectory}' in {sw.Elapsed.TotalSeconds:F1}s");
        Check(followed && sw.Elapsed < TimeSpan.FromSeconds(2.5), "cd is followed at once - the prompt announced it, no probe cycle");

        await WaitForPromptAsync(first);
        sw.Restart();
        first.SendText("Write-Host \"psrl=$([bool](Get-Module PSReadLine)) profile=$([bool]$global:__OverShellPromptWrapped) wrapped=$([bool]$global:__OverShellInnerPrompt) host=$($Host.Name) interactive=$([Environment]::UserInteractive) arch=$env:PROCESSOR_ARCHITECTURE\"\r");
        Check(await WaitForAsync(() => first.PromptReady, 6), $"Write-Host returns to the prompt in {sw.Elapsed.TotalSeconds:F1}s");
        first.RequestScreen();
        await Task.Delay(400);
        var status = first.ScreenRows.LastOrDefault(r => r.StartsWith("psrl=", StringComparison.Ordinal)) ?? string.Empty;
        Log($"  inside: {status}");
        Check(status.Contains("psrl=True", StringComparison.Ordinal), "PSReadLine is loaded - an interactive session, not a script host");
        Check(status.Contains("profile=True", StringComparison.Ordinal), "the integration ran (its guard variable is set)");

        var explain = Chrome.ExplainWindow.Describe(first);
        Check(explain.Contains("shell      integration injected into the command line; directory announced by the shell", StringComparison.Ordinal), "the explain panel says the integration is injected and the directory announced");

        // ---- a profile that runs a command: left alone, probe at work ----
        var wrapped = window.AddTab(first.Profile with { CommandLine = "pwsh.exe -NoLogo -NoProfile -NoExit -Command $null" }, activate: true);
        await WaitForPromptAsync(wrapped);
        Log($"  -Command profile: injected={wrapped.ShellIntegration.Injected} reason='{wrapped.ShellIntegration.Reason}' announces={wrapped.AnnouncesDirectory}");
        Check(!wrapped.ShellIntegration.Injected && wrapped.ShellIntegration.Reason == "the profile runs a command" && wrapped.ShellIntegration.CommandLine == "pwsh.exe -NoLogo -NoProfile -NoExit -Command $null", "a profile with its own -Command is not touched");
        Check(!wrapped.AnnouncesDirectory, "...and announces nothing");
        wrapped.SendText($"cd '{windows}'\r");
        followed = await WaitForAsync(() => string.Equals(wrapped.WorkingDirectory?.TrimEnd('\\'), windows, StringComparison.OrdinalIgnoreCase), 8);
        Check(followed, "...so the probe follows its cd (prompt line)");
        Check(Chrome.ExplainWindow.Describe(wrapped).Contains("not injected - the profile runs a command; directory from the probe", StringComparison.Ordinal), "the explain panel says why not, and that the probe is at work");
        window.CloseTab(wrapped);

        // ---- cmd: not PowerShell ----
        var cmd = window.AddTab(first.Profile with { CommandLine = "cmd.exe", Name = "cmd" }, activate: true);
        await Task.Delay(2500);
        Check(!cmd.ShellIntegration.Injected && cmd.ShellIntegration.Reason == "cmd is not PowerShell", "cmd is left alone (its cd moves the process; the probe is exact there)");
        window.CloseTab(cmd);

        // ---- the setting, live ----
        var settingsFile = AppPaths.SettingsFile;
        var hadSettings = System.IO.File.Exists(settingsFile);
        var previous = hadSettings ? System.IO.File.ReadAllText(settingsFile) : null;
        System.IO.File.WriteAllText(settingsFile, """{ "detection": { "injectShellIntegration": false } }""");
        await Task.Delay(1800);
        var off = window.AddTab(first.Profile, activate: true);
        await WaitForPromptAsync(off);
        Log($"  setting off: injected={off.ShellIntegration.Injected} reason='{off.ShellIntegration.Reason}' announces={off.AnnouncesDirectory}");
        Check(!off.ShellIntegration.Injected && off.ShellIntegration.Reason == "off (detection.injectShellIntegration)" && !off.AnnouncesDirectory, "detection.injectShellIntegration=false leaves the command line alone, live");
        window.CloseTab(off);
        if (hadSettings)
        {
            System.IO.File.WriteAllText(settingsFile, previous);
        }
        else
        {
            System.IO.File.Delete(settingsFile);
        }

        await Task.Delay(1500);
        var on = window.AddTab(first.Profile, activate: true);
        await WaitForPromptAsync(on);
        Check(on.ShellIntegration.Injected && await WaitForAsync(() => on.AnnouncesDirectory, 5), "...and back on when the setting goes");
        window.CloseTab(on);

        Log($"=== selftest (inject) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Find in the buffer (§12.14): Ctrl+Shift+F opens the bar over the active tab; typing
    /// finds every occurrence, scrollback included, starting from the lowest one on screen;
    /// the current match is the terminal's own selection and stepping to a hidden one scrolls
    /// it into view; the other visible matches are tinted by the overlay; match case; new
    /// output is picked up; the open bar follows the active tab; a tear-off has its own.
    /// </summary>
    private static async Task RunFindAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (find) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        await WaitForPromptAsync(tab);

        // 120 rows, NEEDLE on every 30th, so some occurrences end up in scrollback.
        tab.SendText("foreach ($i in 1..120) { \"find-spike row $i\" + $(if ($i % 30 -eq 0) { ' NEEDLE' } else { '' }) }\r");
        await Task.Delay(3000);

        var bar = window.FindBarView;
        var controller = window.FindController;
        Check(!bar.IsVisible && controller.Session is null, "the bar starts hidden, with no session");

        Check(window.DispatchChord(System.Windows.Input.Key.F, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift), "Ctrl+Shift+F is terminal.find");
        await Task.Delay(500);
        Check(bar.IsVisible && controller.Session?.Tab == tab, "the bar opens over the active tab");
        if (window.IsActive)
        {
            Check(bar.IsKeyboardFocusWithin, "the box takes the keyboard");
        }
        else
        {
            Log("  SKIP  focus check: another window holds the foreground");
        }

        bar.Text = "needle";
        await Task.Delay(900);
        var session = controller.Session!;
        Log($"  search 'needle': count={session.Count} visible={session.VisibleCount} current={session.CurrentIndex} status='{session.Status}' overlay={session.DescribeOverlay()}");
        Check(session.Count == 5, "finds every occurrence, scrollback included (the command line and four rows)");
        Check(session.CurrentIndex == 4 && bar.StatusText == "5 of 5", "starts at the lowest match on screen - '5 of 5'");
        Check(session.CurrentRects.Count > 0, "the current match is on screen");
        Check(session.DescribeOverlay().Contains("visible=True", StringComparison.Ordinal) && session.DescribeOverlay().Contains($"children={session.VisibleCount}", StringComparison.Ordinal), $"the overlay shows one shape per visible match ({session.VisibleCount}): tints for the others, an outline for this one");
        var hwnd = tab.TerminalHwnd;
        var selected = await Task.Run(() => SelectedViaUia(hwnd));
        Check(selected == "NEEDLE", $"the current match is the terminal's own selection ('{selected}')");
        SaveScreen(window, "overshell-selftest-find-screen.png");
        SaveVisual(bar, "overshell-selftest-find-bar.png");

        // Up through older text; the command line was scrolled away.
        for (var i = 0; i < 4; i++)
        {
            Check(window.Commands.TryExecute("terminal.findUp"), $"terminal.findUp #{i + 1}");
            await Task.Delay(500);
        }

        tab.RequestScreen();
        await Task.Delay(400);
        Log($"  after 4x up: current={session.CurrentIndex} status='{session.Status}' rects={session.CurrentRects.Count} top row='{tab.ScreenRows.FirstOrDefault()}'");
        Check(session.CurrentIndex == 0 && bar.StatusText == "1 of 5", "four steps up reach the oldest match - '1 of 5'");
        Check(session.CurrentRects.Count > 0 && (tab.ScreenRows.FirstOrDefault() ?? string.Empty).Contains("foreach", StringComparison.Ordinal), "a hidden match is scrolled into view when stepped to");

        window.Commands.TryExecute("terminal.findUp");
        await Task.Delay(500);
        Check(session.CurrentIndex == 4, "stepping past the oldest wraps to the newest");
        window.Commands.TryExecute("terminal.findDown");
        await Task.Delay(500);
        Check(session.CurrentIndex == 0, "stepping past the newest wraps to the oldest");

        // Match case.
        bar.MatchCase.IsChecked = true;
        await Task.Delay(700);
        Log($"  match case 'needle': count={session.Count} status='{session.Status}' up.enabled={bar.BtnUp.IsEnabled} matchCase={session.MatchCase}");
        Check(session.Count == 0 && bar.StatusText == "No matches" && !bar.BtnUp.IsEnabled, "match case: 'needle' no longer matches NEEDLE; the arrows grey out");
        bar.Text = "NEEDLE";
        await Task.Delay(700);
        Check(session.Count == 5 && bar.BtnUp.IsEnabled, "...and 'NEEDLE' does");
        bar.Text = "zzzqqq";
        await Task.Delay(700);
        Check(session.Count == 0 && bar.StatusText == "No matches", "text that occurs nowhere reads 'No matches' (the provider answers E_FAIL, not null)");
        bar.Text = "NEEDLE";
        await Task.Delay(700);

        // New output is picked up by the poll without a step.
        tab.SendText("Write-Host extra-NEEDLE-line\r");
        await Task.Delay(1500);
        Log($"  after output: count={session.Count} status='{session.Status}'");
        Check(session.Count == 7, "new output is picked up (the echoed command and its output: 7)");

        // The open bar follows the active tab.
        var second = window.AddTab(tab.Profile, activate: true);
        await WaitForPromptAsync(second);
        await Task.Delay(600);
        Check(bar.IsVisible && controller.Session?.Tab == second && controller.Session.Count == 0 && bar.StatusText == "No matches", "switching tabs re-targets the open bar (a fresh shell: 'No matches')");
        window.ActiveTab = tab;
        await Task.Delay(800);
        Check(controller.Session?.Tab == tab && controller.Session.Count == 7, "...and back");

        // A tear-off has a bar of its own.
        var tearOff = window.Detach(second);
        await Task.Delay(700);
        if (tearOff is not null)
        {
            tearOff.Find.Open(second);
            await Task.Delay(400);
            Check(tearOff.Find.IsOpen && tearOff.Find.Session?.Tab == second, "a tear-off opens its own find bar over its tab");
            window.Attach(second);
            await Task.Delay(500);
            Check(!second.Detached && controller.Session?.Tab == second, "re-attaching ends the tear-off's session; the main bar follows the tab home");
        }
        else
        {
            Check(false, "detach for the tear-off find check");
        }

        window.ActiveTab = tab;
        await Task.Delay(300);
        controller.Close();
        await Task.Delay(300);
        Check(!bar.IsVisible && controller.Session is null, "closing hides the bar and ends the session");
        Check(session.DescribeOverlay().Contains("visible=False", StringComparison.Ordinal) || session.DescribeOverlay() == "none", "...and the highlights are gone");

        window.CloseTab(second);
        Log($"=== selftest (find) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    private static string? SelectedViaUia(nint hwnd)
    {
        try
        {
            var element = System.Windows.Automation.AutomationElement.FromHandle(hwnd);
            if (element.GetCurrentPattern(System.Windows.Automation.TextPattern.Pattern) is not System.Windows.Automation.TextPattern text)
            {
                return null;
            }

            var selection = text.GetSelection();
            return selection.Length > 0 ? selection[0].GetText(-1).TrimEnd() : string.Empty;
        }
        catch (Exception e)
        {
            return $"error {e.GetType().Name}";
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out Win32Rect rect);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint dc);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint obj);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool BitBlt(nint dest, int x, int y, int width, int height, nint src, int srcX, int srcY, uint rop);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint obj);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint dc);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Win32Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>
    /// What is actually on screen over a window's rectangle - native terminal, overlay
    /// windows and all - unlike <see cref="SaveVisual"/>, which renders WPF content only.
    /// Needs the window to be unobscured; the harness runs it on a free desktop area.
    /// </summary>
    private static void SaveScreen(System.Windows.Window window, string fileName)
    {
        const uint SrcCopy = 0x00CC0020;
        if (!OnInputDesktop)
        {
            Log($"  screen {fileName}: skipped (private desktop; the screen shows the user's desktop, not ours)");
            return;
        }

        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (!GetWindowRect(hwnd, out var rect))
            {
                Log($"  screen {fileName}: no window rect");
                return;
            }

            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            var screen = GetDC(0);
            var memory = CreateCompatibleDC(screen);
            var bitmap = CreateCompatibleBitmap(screen, width, height);
            var previous = SelectObject(memory, bitmap);
            try
            {
                if (!BitBlt(memory, 0, 0, width, height, screen, rect.Left, rect.Top, SrcCopy))
                {
                    Log($"  screen {fileName}: BitBlt failed");
                    return;
                }

                var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    bitmap, 0, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
                var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), fileName);
                using var stream = System.IO.File.Create(path);
                encoder.Save(stream);
                Log($"  screen saved: {path} ({width}x{height} at {rect.Left},{rect.Top})");
            }
            finally
            {
                SelectObject(memory, previous);
                DeleteObject(bitmap);
                DeleteDC(memory);
                ReleaseDC(0, screen);
            }
        }
        catch (Exception e)
        {
            Log($"  screen {fileName} failed: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Settings from the palette (12.22): the picker lists the catalog with current values, a
    /// knob's picker lists its values with the current one marked, choosing one writes the value
    /// into settings.jsonc - written from the commented defaults first - without touching the
    /// rest of the file, and the watcher applies it live exactly as a hand edit; typed numbers
    /// are judged; the help commands exist. Nothing is typed into any window: the pickers are
    /// driven through their item lists, as Enter would.
    /// </summary>
    private static async Task RunSettingsAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (settings) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        static List<Chrome.PaletteItem> Items(MainWindow w) =>
            w.Palette?.FindName("List") is System.Windows.Controls.ListBox list ? list.Items.Cast<Chrome.PaletteItem>().ToList() : [];

        var settingsFile = AppPaths.SettingsFile;
        var before = System.IO.File.Exists(settingsFile) ? System.IO.File.ReadAllText(settingsFile) : null;
        if (before is not null)
        {
            // Other modes leave a file behind (summon writes { }); this one starts from none, so
            // the first change has to write the commented defaults. Put back at the end.
            System.IO.File.Delete(settingsFile);
            await Task.Delay(800);
        }

        var status = (System.Windows.Controls.TextBlock)window.FindName("TxtMessage")!;
        await WaitForPromptAsync(first);

        // ---- the commands are there ----
        Check(window.Commands.Find("settings.edit") is { IsEnabled: true } && window.Commands.Find("settings.editKeys") is { IsEnabled: true } && window.Commands.Find("settings.change") is { IsEnabled: true }, "Open settings.jsonc, Open keybindings.jsonc and Change a setting are commands");
        Check(SettingsCatalog.Knobs.All(k => window.Commands.Find($"settings.set.{k.Path}") is { IsEnabled: true, Category: "Settings" }), $"every catalog entry is a command of its own ({SettingsCatalog.Knobs.Count})");
        Check(window.Commands.Find("help.tutorial") is { Category: "Help" } && window.Commands.Find("help.guide") is not null && window.Commands.Find("help.keys") is not null && window.Commands.Find("help.about") is not null, "Help: Tutorial, User guide, Keyboard shortcuts and About are commands");
        var routedWindows = window.RoutedWindowCount;
        window.Commands.TryExecute("help.about");
        Check(await TransferUntilAsync(() => window.About is { IsVisible: true, IsActive: true }), "About opens a persistent, focused details window");
        var about = window.About!;
        Check(about.Details.Contains(App.InformationalVersion, StringComparison.Ordinal) && about.Details.Contains(Environment.ProcessPath!, StringComparison.Ordinal) &&
            about.Details.Contains(AppPaths.ConfigRoot, StringComparison.OrdinalIgnoreCase) && about.Details.Contains(AppPaths.StateRoot, StringComparison.OrdinalIgnoreCase),
            "About identifies this exact build, executable, settings and state locations");
        Check(about.FindName("TxtDetails") is System.Windows.Controls.TextBox { IsReadOnly: true, IsKeyboardFocused: true }, "build details are selectable and receive keyboard focus for copying");
        window.Activate();
        await Task.Delay(150);
        Check(about.IsVisible, "About stays open when another window takes focus");
        window.Commands.TryExecute("help.about");
        Check(ReferenceEquals(window.About, about) && about.IsActive, "invoking About again activates the existing window");
        PreviewWindowKey(about, System.Windows.Input.Key.Escape);
        Check(await TransferUntilAsync(() => window.About is null && ShortcutRouter.FocusedWindow() == first.TerminalHwnd && window.RoutedWindowCount == routedWindows),
            "Escape closes About, releases its input registration and restores terminal focus");

        var appMenu = window.WorkspaceButton;
        window.OpenWorkspaceMenu();
        await Task.Delay(100);
        var menu = appMenu.ContextMenu!;
        Check(menu.IsOpen && menu.Items.OfType<System.Windows.Controls.MenuItem>().Any(item => item.Header is string text && text.StartsWith($"OverShell {App.DisplayVersion}", StringComparison.Ordinal)),
            "the app-icon menu displays the running version");
        menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(item => Equals(item.Tag, "help.about"))
            .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Check(await TransferUntilAsync(() => window.About is { IsVisible: true, IsActive: true } && !menu.IsOpen), "the app-icon menu opens About after dismissing itself");
        Check(await TransferUntilAsync(() => window.About!.ActualHeight < 600 &&
            window.About.FindName("TxtVersion") is System.Windows.Controls.TextBlock { ActualWidth: > 100, ActualHeight: > 0 }),
            "the About header is visible and the icon cannot inflate the dialog's height");
        SaveVisual((System.Windows.FrameworkElement)window.About!.Content, "overshell-selftest-about.png");
        ((System.Windows.Controls.Button)window.About.FindName("BtnClose")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(await TransferUntilAsync(() => window.About is null && ShortcutRouter.FocusedWindow() == first.TerminalHwnd), "the About Close button also restores terminal focus");

        // ---- the picker: every knob, with its current value ----
        window.Commands.TryExecute("settings.change");
        await Task.Delay(500);
        var knobs = Items(window);
        var opacityItem = knobs.FirstOrDefault(i => i.Title == "Terminal body opacity");
        Log($"  picker: {knobs.Count} setting(s); opacity row detail='{opacityItem?.Detail}' hint='{opacityItem?.Hint}'");
        Check(knobs.Count == SettingsCatalog.Knobs.Count && opacityItem is not null, "Change a setting lists the whole catalog");
        Check(opacityItem?.Detail?.StartsWith($"{SettingKnob.Display(JsoncEdit.ToJson(WindowSettings.DefaultTerminalOpacity))} (default)", StringComparison.Ordinal) == true && opacityItem.Hint == "window.terminalOpacity", "a row shows the current value, that it is the default, and the key");

        // Choosing the row opens its values (the invoke runs after the palette closed, as Enter does).
        window.Palette!.Close();
        await Task.Delay(150);
        opacityItem!.Invoke();
        await Task.Delay(500);
        var values = Items(window);
        var current = values.FirstOrDefault(v => v.Hint == "current");
        var half = values.FirstOrDefault(v => v.Title == "0.5");
        Log($"  values: {values.Count}; current='{current?.Title}'");
        Check(values.Count >= 9 && current?.Title == "0.85" && half is not null, "the opacity picker lists the presets with the current one marked");

        // ---- choosing a value writes the file and the watcher applies it ----
        window.Palette!.Close();
        await Task.Delay(150);
        half!.Invoke();
        await Task.Delay(1500);
        var text = System.IO.File.ReadAllText(settingsFile);
        Log($"  file: {text.Length} chars, starts '{text.Split('\n')[0]}'; opacity now {TerminalFactory.Composition.Opacity:F2}; status '{status.Text}'");
        Check(text.StartsWith("// Written by OverShell from the built-in defaults", StringComparison.Ordinal) && text.Contains("// OverShell default settings.", StringComparison.Ordinal), "settings.jsonc was written from the commented defaults first");
        Check(text.Contains("\"terminalOpacity\": 0.5,\n    \"terminalOpacityUnfocused\": null\n", StringComparison.Ordinal) && !text.Contains("\"terminalOpacity\": 0.85", StringComparison.Ordinal), "...and the value was replaced in place, its comma and the sibling line kept");
        Check(Math.Abs(TerminalFactory.Composition.Opacity - 0.5) < 0.001 && Math.Abs(first.Surface.BackgroundOpacity - 0.5) < 0.001, "the watcher applied it live: the composition and the surface are at 0.5");
        Check(status.Text.Contains("Terminal body opacity = 0.5", StringComparison.Ordinal), "the reload's status line names the change");

        // ---- a toggle and a choice, through the catalog directly ----
        window.ApplySetting(SettingsCatalog.Find("tabs.twoLine")!, "false");
        window.ApplySetting(SettingsCatalog.Find("theme")!, "\"light\"");
        await Task.Delay(1500);
        text = System.IO.File.ReadAllText(settingsFile);
        Check(!TerminalTab.TabSettings.TwoLine && Chrome.ThemeManager.Current.Theme == "light", "a toggle and a choice applied live (tabs.twoLine false, theme light)");
        Check(text.Contains("\"twoLine\": false", StringComparison.Ordinal) && text.Contains("\"theme\": \"light\"", StringComparison.Ordinal) && Jsonc.Parse(text, out _) is not null, "...both in the file, which still reads");

        // ---- typed values ----
        var opacity = SettingsCatalog.Find("window.terminalOpacity")!;
        Check(opacity.JsonForTyped("0.73") == "0.73" && opacity.JsonForTyped("1") == "1.0" && opacity.JsonForTyped("2") is null && opacity.JsonForTyped("x") is null, "typed numbers are judged against the range");
        window.ApplySetting(opacity, opacity.JsonForTyped("0.73")!);
        await Task.Delay(1500);
        Check(Math.Abs(TerminalFactory.Composition.Opacity - 0.73) < 0.001, "a typed 0.73 applied");

        var surface = first.TerminalHwnd;
        var renderer = SettingsCatalog.Find("window.wpfRendering")!;
        window.ApplySetting(renderer, "\"software\"");
        Check(await TransferUntilAsync(() => window.CurrentSettings.Window.ChromeMode == ChromeRenderMode.Software &&
            System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly),
            "the WPF software preference applies live");
        window.Commands.TryExecute("palette.commands");
        Check(await TransferUntilAsync(() => window.Palette is { } commands && ProfileInput(commands).IsKeyboardFocused),
            "the palette takes focus after the live renderer change");
        ProfileKey(window.Palette!, System.Windows.Input.Key.Escape);
        Check(await TransferUntilAsync(() => ShortcutRouter.FocusedWindow() == surface && window.RoutedWindowCount == routedWindows),
            "Escape restores the original native terminal after a renderer change");
        window.ApplySetting(renderer, "\"system\"");
        Check(await TransferUntilAsync(() => window.CurrentSettings.Window.ChromeMode == ChromeRenderMode.System &&
            System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.Default) &&
            first.TerminalHwnd == surface && Math.Abs(first.Surface.BackgroundOpacity - 0.73) < 0.001,
            "returning WPF to the system preference preserves the terminal HWND and opacity");

        // ---- the extension sections are keyed by their whole id ----
        window.ApplySetting(SettingsCatalog.Find("extensions.herd.mode.hints")!, "false");
        await Task.Delay(1200);
        text = System.IO.File.ReadAllText(settingsFile);
        var node = Jsonc.Parse(text, out _);
        Check(node?["extensions"]?["herd.mode"]?["hints"]?.GetValue<bool>() == false && window.CurrentSettings.ExtensionSettings<Extensions.HerdModeExtension.HerdModeSettings>("herd.mode", out _).Hints == false, "extensions[\"herd.mode\"].hints landed under the extension's id and the extension sees it");

        // ---- back to how it was ----
        if (before is null)
        {
            System.IO.File.Delete(settingsFile);
        }
        else
        {
            System.IO.File.WriteAllText(settingsFile, before);
        }

        await Task.Delay(1500);
        Check(Chrome.ThemeManager.Current.Theme != "light" && TerminalTab.TabSettings.TwoLine, "the original file restored: theme and tabs back");

        Log($"=== selftest (settings) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }
    /// <summary>
    /// The window that is not the active one (12.24, 12.25): by default the body keeps its opacity
    /// when the window is deactivated and the acrylic stays live (the frame is kept active for DWM),
    /// as Windows Terminal's does. terminalOpacityUnfocused
    /// 1.0, set live through the catalog, makes an inactive body the theme's own background, opaque,
    /// and back to translucent when the window is active again; measured on screen with a lime window behind.
    /// The property side (the surfaces' opacity following the window's activation) is checked on
    /// any desktop; the pixels on the input desktop only.
    /// </summary>
    private static async Task RunUnfocusedAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (unfocused) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        void CheckOnScreen(bool inFront, bool ok, string what)
        {
            if (OnInputDesktop && inFront)
            {
                Check(ok, what);
            }
            else
            {
                Log($"  SKIP  {what} ({(OnInputDesktop ? "another window holds the foreground" : "private desktop: nothing is on screen")})");
            }
        }

        var composition = TerminalFactory.Composition;
        var configured = window.CurrentSettings.Window.TerminalOpacity;
        var unfocused = window.CurrentSettings.Window.TerminalOpacityUnfocused;
        Log($"  composition enabled={composition.Enabled} opacity={composition.Opacity:F2}; settings terminalOpacity={configured:F2} terminalOpacityUnfocused={(unfocused is { } u0 ? u0.ToString("F2") : "null (same as the body)")}");
        Check(composition.Enabled && Math.Abs(composition.Opacity - configured) < 0.001 && configured < 1.0, "the default settings give a composed, translucent body");
        if (!composition.Enabled)
        {
            Log("=== selftest (unfocused) result: FAILED ===");
            return;
        }

        await WaitForPromptAsync(first);
        await Task.Delay(500);

        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var backing = new System.Windows.Window
        {
            WindowStyle = System.Windows.WindowStyle.None,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Background = System.Windows.Media.Brushes.Lime,
            Title = "overshell-selftest-backing",
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = 0,
            Top = 0,
            Width = 10,
            Height = 10,
        };
        backing.SourceInitialized += (_, _) =>
        {
            var h = new System.Windows.Interop.WindowInteropHelper(backing).Handle;
            SetWindowLongPtr(h, -20, (nint)(GetWindowLongPtr(h, -20) | 0x80));
        };
        backing.Show();
        var backingHwnd = new System.Windows.Interop.WindowInteropHelper(backing).Handle;
        GetWindowRect(hwnd, out var r);
        SetWindowPos(backingHwnd, hwnd, r.Left - 40, r.Top - 40, r.Right - r.Left + 80, r.Bottom - r.Top + 80, 0x0010 | 0x0040);
        var inFront = await BringToFrontAsync(window);
        await Task.Delay(800);

        // Three places: the terminal's empty area, the caption band right of the tabs, the status band's middle.
        var origin = first.View.PointToScreen(new System.Windows.Point(0, 0));
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(first.View);
        var body = ((int)(origin.X + first.View.ActualWidth * dpi.DpiScaleX * 0.7), (int)(origin.Y + first.View.ActualHeight * dpi.DpiScaleY * 0.75));
        var caption = (r.Left + (int)((r.Right - r.Left) * 0.62), r.Top + (int)(22 * dpi.DpiScaleY));
        var status = (r.Left + (int)((r.Right - r.Left) * 0.62), r.Bottom - (int)(12 * dpi.DpiScaleY));
        var theme = ((System.Windows.Media.SolidColorBrush)first.Background).Color;

        string Read(string when)
        {
            var b = ScreenPixel(body.Item1, body.Item2);
            var c = ScreenPixel(caption.Item1, caption.Item2);
            var s = ScreenPixel(status.Item1, status.Item2);
            Log($"  {when}: body #{b.R:X2}{b.G:X2}{b.B:X2}  caption #{c.R:X2}{c.G:X2}{c.B:X2}  status #{s.R:X2}{s.G:X2}{s.B:X2}  (theme background #{theme.R:X2}{theme.G:X2}{theme.B:X2}; window.IsActive={window.IsActive}; surface opacity {first.Surface.BackgroundOpacity:F2}; ring {window.TerminalBodyTintOpacity:F2})");
            return $"{b.R:X2}{b.G:X2}{b.B:X2}";
        }

        Read("active");
        var activeBody = ScreenPixel(body.Item1, body.Item2);
        CheckOnScreen(inFront, activeBody.G - Math.Max(activeBody.R, activeBody.B) >= 12, "active: the body is translucent (the lime behind shows through the acrylic)");
        Check(Math.Abs(first.Surface.BackgroundOpacity - configured) < 0.001 && Math.Abs((window.TerminalBodyTintOpacity ?? -1) - configured) < 0.001, $"active: the surface and the margin ring are at terminalOpacity {configured:F2}");

        // Another window of ours takes the activation - the main window is inactive the way it is
        // when the user works elsewhere - without any other process: on a private desktop (the
        // hidden runs) no other process can take the foreground, and on the input desktop the
        // tiling window manager tiles an ordinary window over the very pixels measured, while it
        // leaves a tool window alone. Placed beside OverShell: left of it when there is room (the
        // other monitor, usually), else right of it, else over its bottom-left corner, away from
        // the three sample points. Measured on the way, for the record: with a window of ours or a
        // foreign tool window holding the foreground, Windows kept painting the acrylic behind the
        // inactive OverShell; with a foreign ordinary window on the same monitor it switched to its
        // flat fallback (the caption band read #2C2E32 instead of the acrylic). The body's opacity
        // is OverShell's own doing either way, which is what this mode checks.
        var virtualLeft = (int)(System.Windows.SystemParameters.VirtualScreenLeft * dpi.DpiScaleX);
        var virtualRight = (int)((System.Windows.SystemParameters.VirtualScreenLeft + System.Windows.SystemParameters.VirtualScreenWidth) * dpi.DpiScaleX);
        var (dx, dy) = r.Left - virtualLeft >= 320 ? (r.Left - 300, r.Top + 60)
            : virtualRight - r.Right >= 320 ? (r.Right + 40, r.Top + 60)
            : (r.Left + 4, r.Bottom - 70);
        var distractor = new System.Windows.Window
        {
            WindowStyle = System.Windows.WindowStyle.None,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Background = System.Windows.Media.Brushes.DimGray,
            Title = "overshell-selftest-distractor",
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = dx / dpi.DpiScaleX,
            Top = dy / dpi.DpiScaleY,
            Width = 160,
            Height = 48,
        };
        distractor.SourceInitialized += (_, _) =>
        {
            var h = new System.Windows.Interop.WindowInteropHelper(distractor).Handle;
            SetWindowLongPtr(h, -20, (nint)(GetWindowLongPtr(h, -20) | 0x80));
        };
        // WPF's Activate uses SetForegroundWindow, which can be refused on
        // a private desktop. Move thread-local activation AND keyboard focus,
        // as a click into the intended window would, before checking opacity.
        void ActivateTestWindow(System.Windows.Window target, TerminalTab? terminal = null)
        {
            target.Activate();
            if (OnInputDesktop) return;
            var handle = new System.Windows.Interop.WindowInteropHelper(target).Handle;
            _ = SetTestActiveWindow(handle);
            if (terminal is not null) terminal.Surface.Focus();
            else _ = SetTestFocus(handle);
        }
        distractor.Show();
        await Task.Delay(300);
        ActivateTestWindow(distractor);
        await Task.Delay(1200);
        GetWindowRect(new System.Windows.Interop.WindowInteropHelper(distractor).Handle, out var fr);
        bool Covered((int X, int Y) at) => at.X >= fr.Left && at.X < fr.Right && at.Y >= fr.Top && at.Y < fr.Bottom;
        Log($"  distractor at ({fr.Left},{fr.Top})-({fr.Right},{fr.Bottom}); OverShell at ({r.Left},{r.Top})-({r.Right},{r.Bottom}); window.IsActive={window.IsActive} distractor.IsActive={distractor.IsActive} foreground-ours={ShortcutRouter.ForegroundIsOurs()}");
        var foreignInFront = !window.IsActive && !Covered(body) && !Covered(caption) && !Covered(status);
        Check(!window.IsActive && distractor.IsActive, "the main window is inactive while another window is the active one");        Read("inactive");
        var inactiveBody = ScreenPixel(body.Item1, body.Item2);
        SaveScreen(window, "overshell-selftest-unfocused.png");

        // The default (12.25): nothing changes on deactivation. The body stays at terminalOpacity and
        // the acrylic stays live - the window answers WM_NCACTIVATE as active, so DWM keeps painting
        // the material instead of its flat fallback - as Windows Terminal's does.
        Check(unfocused is null && TerminalFactory.UnfocusedOpacity is null, "the default leaves terminalOpacityUnfocused unset: the inactive body is to be the same as the active one");
        Check(Math.Abs(first.Surface.BackgroundOpacity - configured) < 0.001 && Math.Abs((window.TerminalBodyTintOpacity ?? -1) - configured) < 0.001, $"inactive: the surface and the margin ring stay at terminalOpacity {configured:F2} - no alpha swap on deactivation");
        CheckOnScreen(inFront && foreignInFront, inactiveBody.G - Math.Max(inactiveBody.R, inactiveBody.B) >= 12, $"inactive: the body is still translucent and the acrylic still live - the lime shows through as when active (#{inactiveBody.R:X2}{inactiveBody.G:X2}{inactiveBody.B:X2}), the frame kept active for DWM");

        // A tab opened while the window is inactive gets the same opacity.
        var late = window.AddTab(first.Profile, activate: false);
        await Task.Delay(400);
        Check(Math.Abs(late.Surface.BackgroundOpacity - configured) < 0.001, "a tab opened while the window is inactive starts at the same opacity");

        // The override (12.24's behaviour, opt-in since 12.25): 1 makes an inactive body the theme's own
        // background, opaque. Set through the catalog, applied by the file watcher while inactive.
        var knob = SettingsCatalog.Find("window.terminalOpacityUnfocused")!;
        var settingsBefore = System.IO.File.Exists(AppPaths.SettingsFile) ? System.IO.File.ReadAllText(AppPaths.SettingsFile) : null;
        window.ApplySetting(knob, "1.0");
        await Task.Delay(1500);
        // The reload's status line and focus restore bring the main window forward; the other window takes the activation again.
        ActivateTestWindow(distractor);
        await Task.Delay(800);
        Log($"  override 1.0: UnfocusedOpacity={TerminalFactory.UnfocusedOpacity?.ToString("F2") ?? "null"}; window.IsActive={window.IsActive}; first={first.Surface.BackgroundOpacity:F2} late={late.Surface.BackgroundOpacity:F2} ring={window.TerminalBodyTintOpacity:F2}");
        Check(TerminalFactory.UnfocusedOpacity == 1.0 && !window.IsActive && Math.Abs(first.Surface.BackgroundOpacity - 1.0) < 0.001 && Math.Abs(late.Surface.BackgroundOpacity - 1.0) < 0.001 && Math.Abs((window.TerminalBodyTintOpacity ?? -1) - 1.0) < 0.001, "terminalOpacityUnfocused 1.0, applied live while the window is inactive: every surface and the ring go opaque");
        Read("inactive, override 1.0");
        var inactiveOpaque = ScreenPixel(body.Item1, body.Item2);
        CheckOnScreen(inFront && foreignInFront, Distance(inactiveOpaque, theme) <= 6, $"...and the body reads exactly the theme's background (#{inactiveOpaque.R:X2}{inactiveOpaque.G:X2}{inactiveOpaque.B:X2})");

        // Back in front: translucent again. Pixel reads require the input desktop.
        ActivateTestWindow(window, window.ActiveTab);
        await Task.Delay(1000);
        var again = window.IsActive && (!OnInputDesktop || await BringToFrontAsync(window));
        Read("active again");
        var activeAgain = ScreenPixel(body.Item1, body.Item2);
        Check(window.IsActive && Math.Abs(first.Surface.BackgroundOpacity - configured) < 0.001 && Math.Abs(late.Surface.BackgroundOpacity - configured) < 0.001 && Math.Abs((window.TerminalBodyTintOpacity ?? -1) - configured) < 0.001, $"active again: every surface and the ring are back at {configured:F2}");
        CheckOnScreen(again, activeAgain.G - Math.Max(activeAgain.R, activeAgain.B) >= 12, "active again: the body is translucent again");

        // A tear-off follows its own window's activation (the override still on, so the two windows
        // differ): torn off while the main window is active, the tear-off is the active window and
        // the main window is not.
        var keeper = window.AddTab(first.Profile, activate: false);
        await WaitForPromptAsync(keeper);
        var tearOff = window.Detach(first);
        await Task.Delay(800);
        // Detach shows the tear-off without activating it; the user clicking into it is the case.
        if (tearOff is not null) ActivateTestWindow(tearOff, first);
        await Task.Delay(800);
        Log($"  torn off: tearOff.IsActive={tearOff?.IsActive} main.IsActive={window.IsActive} first.opacity={first.Surface.BackgroundOpacity:F2} keeper.opacity={keeper.Surface.BackgroundOpacity:F2}");
        Check(tearOff is { IsActive: true } && Math.Abs(first.Surface.BackgroundOpacity - configured) < 0.001 && Math.Abs(keeper.Surface.BackgroundOpacity - 1.0) < 0.001, "the active tear-off's tab is translucent; the now-inactive main window's tabs are at the inactive opacity");
        ActivateTestWindow(window, window.ActiveTab);
        await Task.Delay(600);
        Log($"  main active again: main.IsActive={window.IsActive} tearOff.IsActive={tearOff?.IsActive} first.opacity={first.Surface.BackgroundOpacity:F2} keeper.opacity={keeper.Surface.BackgroundOpacity:F2}");
        Check(window.IsActive && Math.Abs(first.Surface.BackgroundOpacity - 1.0) < 0.001 && Math.Abs(keeper.Surface.BackgroundOpacity - configured) < 0.001, "...and the other way round once the main window is active again");

        // Back to the default, through the same path; the file is put back as it was.
        window.ApplySetting(knob, "null");
        await Task.Delay(1500);
        Check(TerminalFactory.UnfocusedOpacity is null && Math.Abs(keeper.Surface.BackgroundOpacity - configured) < 0.001, "terminalOpacityUnfocused back to null: the inactive body follows the body opacity again");
        if (settingsBefore is null) { System.IO.File.Delete(AppPaths.SettingsFile); } else { System.IO.File.WriteAllText(AppPaths.SettingsFile, settingsBefore); }

        window.Attach(first);
        await Task.Delay(600);
        window.CloseTab(keeper);
        window.CloseTab(late);
        distractor.Close();
        backing.Close();
        Log($"=== selftest (unfocused) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetFocus")]
    private static extern nint SetTestFocus(nint window);

    /// <summary>
    /// A translucent terminal body (§12.20) through the fork's control: with window.terminalOpacity
    /// below 1 the surface is composed, the frame extends over the whole window and the host behind
    /// the terminal is transparent; a lime window placed behind OverShell gives the acrylic
    /// something known to blur, and real screen pixels in the terminal's empty area come out
    /// green-tinted - then flat, exactly the theme's background, when the opacity goes to 1 live,
    /// and tinted again at 0.5; a torn-off tab keeps the visual (it follows the window), and so
    /// does the tab brought back.
    /// </summary>
    private static async Task RunTransparencyAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (transparency) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        // The reads through the backdrop need the window in front; when the desktop keeps the
        // foreground they are logged as skipped (the same convention as the palette checks).
        void CheckThroughBackdrop(bool inFront, bool ok, string what)
        {
            if (inFront)
            {
                Check(ok, what);
            }
            else
            {
                Log($"  SKIP  {what} ({(OnInputDesktop ? "another window holds the foreground; acrylic is painted for the active window only" : "private desktop: nothing is on screen")})");
            }
        }

        // A pixel of our own window, opaque: on screen it is ours wherever the foreground is;
        // on a private desktop the screen shows the user's desktop, not ours.
        void CheckOnScreen(bool ok, string what)
        {
            if (OnInputDesktop)
            {
                Check(ok, what);
            }
            else
            {
                Log($"  SKIP  {what} (private desktop: nothing is on screen)");
            }
        }

        Log(OnInputDesktop ? "  on the input desktop: the pixel checks run" : "  on a private desktop: the pixel checks are skipped (run with -Visible for those)");

        // What goes back at the end is the file from before SeedState wrote the 0.5 (the config
        // root is shared by the other modes), not the seed itself.
        var settingsFile = AppPaths.SettingsFile;
        var previous = _settingsBeforeSeed;
        void RestoreSettings()
        {
            if (previous is null)
            {
                System.IO.File.Delete(settingsFile);
            }
            else
            {
                System.IO.File.WriteAllText(settingsFile, previous);
            }
        }

        var composition = TerminalFactory.Composition;
        Check(composition.Enabled && Math.Abs(composition.Opacity - 0.5) < 0.001, $"window.terminalOpacity 0.5 selects the composed terminal body (enabled={composition.Enabled}, opacity={composition.Opacity:F2})");
        var surface = first.Surface as WindowsTerminalSurface;
        Check(surface is { IsComposed: true } && first.Surface.Capabilities.HasFlag(SurfaceCapabilities.Transparency) && Math.Abs(first.Surface.BackgroundOpacity - 0.5) < 0.001, "the first tab's surface is composed, reports the Transparency capability and carries the opacity");
        Check(window.TerminalArea is System.Windows.Controls.Panel { Background: System.Windows.Media.SolidColorBrush { Color.A: 0 } } && window.TerminalBodyTintOpacity is { } tint && Math.Abs(tint - 0.5) < 0.001, "the WPF host paints nothing under the terminal; the margin ring carries the body opacity");
        if (surface is not { IsComposed: true })
        {
            RestoreSettings();
            Log("=== selftest (transparency) result: FAILED ===");
            return;
        }

        await WaitForPromptAsync(first);
        await Task.Delay(800);

        // ---- a known colour behind the window ----
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        GetWindowRect(hwnd, out var windowRect);
        var backing = new System.Windows.Window
        {
            WindowStyle = System.Windows.WindowStyle.None,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Background = System.Windows.Media.Brushes.Lime,
            Title = "overshell-selftest-backing",
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = 0,
            Top = 0,
            Width = 10,
            Height = 10,
        };
        backing.SourceInitialized += (_, _) =>
        {
            // A tool window: tiling window managers leave those alone.
            var h = new System.Windows.Interop.WindowInteropHelper(backing).Handle;
            SetWindowLongPtr(h, -20, (nint)(GetWindowLongPtr(h, -20) | 0x80));
        };
        backing.Show();
        var backingHwnd = new System.Windows.Interop.WindowInteropHelper(backing).Handle;

        void PlaceBehind(nint target)
        {
            GetWindowRect(target, out var r);
            // Directly beneath the target in the z-order, a little larger than it (so a pixel just
            // outside the target proves the lime is there), never activated.
            SetWindowPos(backingHwnd, target, r.Left - 40, r.Top - 40, r.Right - r.Left + 80, r.Bottom - r.Top + 80, 0x0010 | 0x0040);
            GetWindowRect(backingHwnd, out var b);
            var below = GetWindow(target, 2);
            var outside = ScreenPixel(r.Right + 20, (r.Top + r.Bottom) / 2);
            Log($"  backing placed for 0x{target:X}: target ({r.Left},{r.Top})-({r.Right},{r.Bottom}) backing ({b.Left},{b.Top})-({b.Right},{b.Bottom}) next-below=0x{below:X} (backing=0x{backingHwnd:X}) pixel beside the target #{outside.R:X2}{outside.G:X2}{outside.B:X2}");
        }

        PlaceBehind(hwnd);
        await Task.Delay(1200);
        GetWindowRect(backingHwnd, out var backingRect);
        Check(backingRect.Left <= windowRect.Left && backingRect.Top <= windowRect.Top && backingRect.Right >= windowRect.Right, $"a lime window sits behind OverShell over its whole rectangle ({backingRect.Left},{backingRect.Top})-({backingRect.Right},{backingRect.Bottom})");

        // The empty part of the terminal: well below the prompt, towards the right.
        (int X, int Y) SampleAt(TerminalTab tab)
        {
            var origin = tab.View.PointToScreen(new System.Windows.Point(0, 0));
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(tab.View);
            return ((int)(origin.X + tab.View.ActualWidth * dpi.DpiScaleX * 0.7), (int)(origin.Y + tab.View.ActualHeight * dpi.DpiScaleY * 0.75));
        }

        var themeBackground = ((System.Windows.Media.SolidColorBrush)first.Background).Color;
        var inFront = await BringToFrontAsync(window);
        var at = SampleAt(first);
        var tinted = ScreenPixel(at.X, at.Y);
        Log($"  terminal pixel at ({at.X},{at.Y}) with opacity 0.5 over lime: #{tinted.R:X2}{tinted.G:X2}{tinted.B:X2}; theme background #{themeBackground.R:X2}{themeBackground.G:X2}{themeBackground.B:X2}; in front={inFront}");
        SaveScreen(window, "overshell-selftest-transparency-0.5.png");
        CheckThroughBackdrop(inFront, tinted.G - Math.Max(tinted.R, tinted.B) >= 24 && Distance(tinted, themeBackground) >= 24, "...and the terminal's empty area is green-tinted: the lime shows through the acrylic through the terminal");

        // ---- the shipped default, and the alpha it really gets ----
        // From the 0.5 read, the acrylic's colour is h = 2*p50 - bg. Check every
        // channel at the default: checking green alone missed blue leaking into red
        // in Atlas's packed integer premultiplication.
        var defaultOpacity = WindowSettings.DefaultTerminalOpacity;
        System.IO.File.WriteAllText(settingsFile, $$"""{ "window": { "backdrop": "acrylic", "terminalOpacity": {{defaultOpacity.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } }""");
        window.ReloadConfiguration(all: false, settings: true);
        await Task.Delay(1500);
        // The foreground is judged at this read, not carried from the last one: on a live desktop
        // it can leave between two reads, and an inactive window shows the acrylic's opaque
        // fallback - a neutral grey, which would read as a wrong blend rather than a skipped one.
        inFront = inFront && ShortcutRouter.ForegroundIsOurs();
        var atDefault = ScreenPixel(at.X, at.Y);
        byte Expected(byte half, byte background) => (byte)Math.Round(
            (defaultOpacity * background) + ((1 - defaultOpacity) * Math.Clamp((2 * half) - background, 0, 255)));
        var expected = Color.FromRgb(Expected(tinted.R, themeBackground.R), Expected(tinted.G, themeBackground.G), Expected(tinted.B, themeBackground.B));
        Log($"  terminal pixel with the default opacity {defaultOpacity:F2}: #{atDefault.R:X2}{atDefault.G:X2}{atDefault.B:X2}; expected #{expected.R:X2}{expected.G:X2}{expected.B:X2}; in front={inFront}");
        CheckThroughBackdrop(inFront, Distance(atDefault, expected) <= 14, $"the default opacity {defaultOpacity:F2} blends every channel correctly without a colour cast");

        // ---- opaque again, live, through the settings ----
        System.IO.File.WriteAllText(settingsFile, """{ "window": { "backdrop": "acrylic", "terminalOpacity": 1.0 } }""");
        window.ReloadConfiguration(all: false, settings: true);
        await Task.Delay(1500);
        Check(Math.Abs(first.Surface.BackgroundOpacity - 1.0) < 0.001 && TerminalFactory.Composition.Enabled && Math.Abs(TerminalFactory.Composition.Opacity - 1.0) < 0.001, "terminalOpacity 1.0 reloaded: the surface's opacity follows live and the mode stays composed");
        var opaque = ScreenPixel(at.X, at.Y);
        Log($"  terminal pixel with opacity 1.0: #{opaque.R:X2}{opaque.G:X2}{opaque.B:X2}");
        SaveScreen(window, "overshell-selftest-transparency-1.0.png");
        CheckOnScreen(Distance(opaque, themeBackground) <= 6, "...and the same pixel is the theme's own background, opaque");

        System.IO.File.WriteAllText(settingsFile, """{ "window": { "backdrop": "acrylic", "terminalOpacity": 0.5 } }""");
        window.ReloadConfiguration(all: false, settings: true);
        await Task.Delay(1500);
        inFront = await BringToFrontAsync(window);
        var again = ScreenPixel(at.X, at.Y);
        CheckThroughBackdrop(inFront, again.G - Math.Max(again.R, again.B) >= 24, $"back to 0.5: tinted again (#{again.R:X2}{again.G:X2}{again.B:X2})");

        // ---- the visual follows the tab into a tear-off and back ----
        // Opaque for this part: DWM paints acrylic only for the active window and the tiling
        // window manager on the reference machine moves a window that gets activated, so the
        // proof that the visual moved with the tab is the theme background itself, exactly, in
        // the tear-off's terminal area - where a visual left behind would show the backdrop.
        // (A second tab first: the last tab cannot leave the main window.)
        System.IO.File.WriteAllText(settingsFile, """{ "window": { "backdrop": "acrylic", "terminalOpacity": 1.0 } }""");
        window.ReloadConfiguration(all: false, settings: true);
        var keeper = window.AddTab(first.Profile, activate: false);
        await WaitForPromptAsync(keeper);
        var tearOff = window.Detach(first);
        await Task.Delay(1200);
        if (tearOff is null)
        {
            Check(false, "the tab detaches into a tear-off window");
            backing.Close();
            RestoreSettings();
            Log("=== selftest (transparency) result: FAILED ===");
            return;
        }

        tearOff.Width = 900;
        tearOff.Height = 640;
        await Task.Delay(2000);
        var tornAt = SampleAt(first);
        var torn = ScreenPixel(tornAt.X, tornAt.Y);
        Log($"  torn-off terminal pixel at ({tornAt.X},{tornAt.Y}), opaque: #{torn.R:X2}{torn.G:X2}{torn.B:X2}");
        SaveScreen(tearOff, "overshell-selftest-transparency-tearoff.png");
        CheckOnScreen(Distance(torn, themeBackground) <= 6, "a torn-off tab's terminal is drawn in its own window after a resize (the visual moved with it)");

        window.Attach(first);
        window.ActiveTab = first;
        await Task.Delay(1200);
        System.IO.File.WriteAllText(settingsFile, """{ "window": { "backdrop": "acrylic", "terminalOpacity": 0.5 } }""");
        window.ReloadConfiguration(all: false, settings: true);
        inFront = await BringToFrontAsync(window);
        PlaceBehind(hwnd);
        await Task.Delay(1500);
        var backAt = SampleAt(first);
        var back = ScreenPixel(backAt.X, backAt.Y);
        CheckThroughBackdrop(inFront, back.G - Math.Max(back.R, back.B) >= 24, $"...and brought back, translucent in the main window again (#{back.R:X2}{back.G:X2}{back.B:X2})");
        // ---- a second tab: the hidden tab's visual leaves, the shown one's arrives ----
        var second = window.AddTab(first.Profile, activate: true);
        await WaitForPromptAsync(second);
        await Task.Delay(800);
        inFront = await BringToFrontAsync(window);
        var secondAt = SampleAt(second);
        var secondPixel = ScreenPixel(secondAt.X, secondAt.Y);
        Check(second.Surface is WindowsTerminalSurface { IsComposed: true }, "a second tab is composed too");
        CheckThroughBackdrop(inFront, secondPixel.G - Math.Max(secondPixel.R, secondPixel.B) >= 24, $"...and shows translucent while the first is hidden (#{secondPixel.R:X2}{secondPixel.G:X2}{secondPixel.B:X2})");
        window.CloseTab(second);
        window.CloseTab(keeper);
        await Task.Delay(500);

        backing.Close();
        RestoreSettings();

        Log($"=== selftest (transparency) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// DWM paints acrylic only for the active window (an inactive one gets an opaque fallback), so a
    /// pixel read through the backdrop needs the window in front. Asks for it and says whether it
    /// got it; a desktop in use may keep the foreground, and that is a skip, not a failure.
    /// </summary>
    private static async Task<bool> BringToFrontAsync(System.Windows.Window window)
    {
        if (!OnInputDesktop)
        {
            // Refused there anyway (the foreground belongs to the input desktop), and the screen
            // behind the read would be the user's, not ours.
            return false;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            window.Activate();
            await Task.Delay(700);
            if (ShortcutRouter.ForegroundIsOurs())
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether this process runs on the desktop the user sees. The harness runs the self-tests on
    /// a private Win32 desktop (tools/Invoke-SelfTest.ps1) so a run never takes the user's focus:
    /// there, our windows activate and focus among themselves exactly as on screen, but the
    /// foreground belongs to the input desktop (GetForegroundWindow is never ours), nothing is
    /// composed to the screen, and a pixel read from the screen DC shows the user's desktop. So
    /// the checks about our own windows judge by IsActive/GetFocus, and the ones that need the
    /// screen - the acrylic reads, the screenshots - are skipped unless the run is on the input
    /// desktop.
    /// </summary>
    private static bool OnInputDesktop => DetectInputDesktop();

    /// <summary>
    /// Whether our windows' activation state says anything: on a private desktop always (nothing
    /// else is there to take it), on the input desktop only while we hold the foreground.
    /// </summary>
    private static bool CanJudgeActivation() => !OnInputDesktop || ShortcutRouter.ForegroundIsOurs();

    private static bool DetectInputDesktop()
    {
        var input = OpenInputDesktop(0, false, 0x0001 /* DESKTOP_READOBJECTS */);
        if (input == 0)
        {
            // The secure desktop, or a locked session: nobody sees us either way.
            return false;
        }

        try
        {
            var ours = DesktopName(GetThreadDesktop(GetCurrentThreadId()));
            return ours.Length > 0 && string.Equals(ours, DesktopName(input), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CloseDesktop(input);
        }
    }

    private static string DesktopName(nint desktop)
    {
        var buffer = new char[256];
        return GetUserObjectInformation(desktop, 2 /* UOI_NAME */, buffer, buffer.Length * sizeof(char), out var bytes) && bytes >= sizeof(char)
            ? new string(buffer, 0, bytes / sizeof(char) - 1)
            : string.Empty;
    }

    /// <summary>The window class of a handle, for the focus lines: says which of our windows holds it.</summary>
    private static string WindowClass(nint hwnd)
    {
        if (hwnd == 0)
        {
            return "none";
        }

        var buffer = new char[256];
        var length = GetClassName(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : "?";
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, [System.Runtime.InteropServices.Out] char[] name, int max);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetActiveWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern nint OpenInputDesktop(uint flags, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool inherit, uint access);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetThreadDesktop(uint threadId);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CloseDesktop(nint desktop);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetUserObjectInformation(nint handle, int index, [System.Runtime.InteropServices.Out] char[] info, int length, out int lengthNeeded);

    private static int Distance(System.Windows.Media.Color a, System.Windows.Media.Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    /// <summary>One pixel of what is on screen, physical coordinates; black when the read fails.</summary>
    private static System.Windows.Media.Color ScreenPixel(int x, int y)
    {
        var screen = GetDC(0);
        try
        {
            var value = GetPixel(screen, x, y);
            if (value == 0xFFFFFFFF)
            {
                return System.Windows.Media.Colors.Black;
            }

            return System.Windows.Media.Color.FromRgb((byte)(value & 0xFF), (byte)((value >> 8) & 0xFF), (byte)((value >> 16) & 0xFF));
        }
        finally
        {
            ReleaseDC(0, screen);
        }
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern uint GetPixel(nint dc, int x, int y);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint FindWindowW(string? className, string? windowName);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    /// <summary>
    /// Tear-off chrome (§12.14): a tear-off wears the main window's chrome - no system
    /// caption, a caption surface with the tab's dot, icon, label and detail, the three
    /// caption buttons; the terminal keeps working inside; the close button re-attaches
    /// rather than ending the session; maximize and restore keep the margins right.
    /// </summary>
    private static async Task RunTearOffChromeAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (tearoff) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var second = window.AddTab(tab.Profile, activate: false);
        await WaitForPromptAsync(second);
        second.UserLabel = "torn off";
        second.ApplyReport(new IntegrationReport(second.Id, "opencode", 1, AgentState.Working, "opencode", "thinking about chrome", null, null, null, Release: false));
        var hwndBefore = second.TerminalHwnd;

        var tearOff = window.Detach(second);
        await Task.Delay(900);
        Check(tearOff is not null && second.Detached, "the tab is detached into a tear-off");
        if (tearOff is null)
        {
            Log("=== selftest (tearoff) result: FAILED ===");
            return;
        }

        Check(tearOff.WindowStyle == System.Windows.WindowStyle.None && System.Windows.Shell.WindowChrome.GetWindowChrome(tearOff) is { CaptionHeight: 0, UseAeroCaptionButtons: false }, "no system caption: our WindowChrome, like the main window");
        var captionTexts = FindAll<System.Windows.Controls.TextBlock>(tearOff.CaptionSurface).Select(t => t.Text).ToList();
        var buttons = FindAll<System.Windows.Controls.Button>(tearOff.CaptionSurface).ToList();
        var icons = FindAll<Chrome.HarnessIcon>(tearOff.CaptionSurface).ToList();
        Log($"  caption: texts=[{string.Join(" | ", captionTexts)}] buttons={buttons.Count} icons={icons.Count} (visible {icons.Count(i => i.IsVisible)}) background={((System.Windows.Media.SolidColorBrush)((System.Windows.Controls.Border)tearOff.CaptionSurface).Background).Color}");
        Check(captionTexts.Contains("torn off") && captionTexts.Any(t => t.Contains("working", StringComparison.Ordinal)), "the caption shows the tab's label and its state line");
        Check(icons.Count == 1 && icons[0].IsVisible, "…and the harness icon");
        Check(buttons.Count == 3 && buttons.Select(b => b.ToolTip as string).Any(t => t?.StartsWith("Back to the main window", StringComparison.Ordinal) == true), "three caption buttons; the close one says it re-attaches");
        Check(second.TerminalHwnd == hwndBefore, "the same terminal HWND lives on in the tear-off");
        SaveVisual(tearOff.CaptionSurface, "overshell-selftest-tearoff-caption.png");

        second.SendText("Write-Host tearoff-chrome-alive\r");
        await Task.Delay(1500);
        second.RequestScreen();
        await Task.Delay(400);
        Check(second.ScreenRows.Any(r => r.Contains("tearoff-chrome-alive", StringComparison.Ordinal) && !r.Contains("Write-Host", StringComparison.Ordinal)), "the shell runs inside the tear-off");

        tearOff.WindowState = System.Windows.WindowState.Maximized;
        await Task.Delay(500);
        var root = (System.Windows.Controls.Border)tearOff.Content;
        var maxButton = buttons.First(b => (b.ToolTip as string) is "Restore" or "Maximize");
        Check(root.Margin.Top > 0 && root.BorderThickness.Top == 0 && (string)maxButton.ToolTip == "Restore", "maximized: the root pulls in by the resize border and the button says Restore");
        tearOff.WindowState = System.Windows.WindowState.Normal;
        await Task.Delay(500);
        Check(root.Margin.Top == 0 && root.BorderThickness.Top == 1 && (string)maxButton.ToolTip == "Maximize", "restored: margins and border back");

        // The close button re-attaches.
        var closeButton = buttons.First(b => ((string)b.ToolTip).StartsWith("Back to the main window", StringComparison.Ordinal));
        closeButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(700);
        Check(!second.Detached && window.Tabs.Contains(second) && window.TearOffs.Count == 0 && second.IsRunning, "the close button brought the tab back into the main window; the session is alive");

        window.CloseTab(second);
        Log($"=== selftest (tearoff) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Themes (§12.14): the start follows Windows (dark here) with the system accent; setting
    /// theme=light recolours every theme brush live - the caption surface, text, the brand
    /// mark's glyph; a skin's colour still wins over the theme; "palette" and "#RRGGBB" accents
    /// land; and dark comes back. PNGs of the caption in both themes.
    /// </summary>
    private static async Task RunThemeAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (theme) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        Color BrushColor(string key) => ((System.Windows.Media.SolidColorBrush)System.Windows.Application.Current.FindResource(key)).Color;
        Color PaletteColor(string paletteId, string key) => Chrome.ThemeManager.Catalog.Find(paletteId) is { } p ? Color.FromArgb(p[key].A, p[key].R, p[key].G, p[key].B) : default;
        var caption = (System.Windows.FrameworkElement)window.FindName("TitleBarSurface")!;
        var windowsLight = Chrome.SystemTheme.AppsUseLightTheme();
        var systemAccent = Chrome.SystemTheme.Accent(onLight: windowsLight);

        var start = Chrome.ThemeManager.Current;
        var startPalette = Chrome.ThemeManager.Palette.Id;
        Log($"  start: theme={start.Theme} palette={startPalette} accent={start.Accent} from {start.AccentSource}; Windows apps {(windowsLight ? "light" : "dark")}, system accent {systemAccent}");
        Check(start.Theme == (windowsLight ? "light" : "dark"), "theme=system follows the Windows app theme");
        Check(startPalette == (windowsLight ? "porcelain" : "rose"), "the default palette pair: Rosé in dark mode, Porcelain in light");
        Check(start.AccentSource == "palette" && BrushColor("Accent.Base") == PaletteColor(startPalette, "Accent.Base"), "accent=palette (the default): Accent.Base is the palette's own");
        var darkChrome = BrushColor("Surface.Chrome");
        var startText = BrushColor("Text.Primary");
        SaveVisual(caption, $"overshell-selftest-theme-{start.Theme}.png");

        // ---- light, live, through settings.jsonc ----
        var settingsFile = AppPaths.SettingsFile;
        var hadSettings = System.IO.File.Exists(settingsFile);
        var previous = hadSettings ? System.IO.File.ReadAllText(settingsFile) : null;
        System.IO.File.WriteAllText(settingsFile, """{ "theme": "light", "accent": "#C0392B" }""");
        await Task.Delay(1800);
        var lightChrome = BrushColor("Surface.Chrome");
        Log($"  after theme=light accent=#C0392B: chrome {darkChrome} -> {lightChrome} text={BrushColor("Text.Primary")} accent={BrushColor("Accent.Base")} onAccent={BrushColor("Accent.OnAccent")} theme={Chrome.ThemeManager.Current.Theme}");
        Check(Chrome.ThemeManager.Current.Theme == "light" && lightChrome != darkChrome && Luma(lightChrome) > 0.8 && Luma(BrushColor("Text.Primary")) < 0.2, "theme=light repainted the chrome light and the text dark, live");
        Check(BrushColor("Accent.Base") == Color.FromRgb(0xC0, 0x39, 0x2B) && BrushColor("State.Working") == Color.FromRgb(0xC0, 0x39, 0x2B), "a #RRGGBB accent landed on Accent.Base and State.Working");
        Check(BrushColor("Accent.OnAccent") == Colors.White, "…with white on it (a dark accent)");
        Check(((System.Windows.Media.SolidColorBrush)caption.GetValue(System.Windows.Controls.Border.BackgroundProperty)).Color == lightChrome || caption.GetValue(System.Windows.Controls.Border.BackgroundProperty) is System.Windows.Media.SolidColorBrush { Color.A: < 255 }, "the live caption surface shows the new colour (same shared brush)");
        SaveVisual(caption, "overshell-selftest-theme-light.png");

        // ---- a skin's colour wins over the theme, and the theme change does not undo it ----
        System.IO.Directory.CreateDirectory(AppPaths.SkinsDir);
        var skin = System.IO.Path.Combine(AppPaths.SkinsDir, "selftest-theme.xaml");
        System.IO.File.WriteAllText(skin, """<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"><SolidColorBrush x:Key="Accent.Base" Color="#FF00AA55" /></ResourceDictionary>""");
        System.IO.File.WriteAllText(settingsFile, """{ "theme": "light", "accent": "#C0392B", "skin": "selftest-theme" }""");
        await Task.Delay(1800);
        Check(BrushColor("Accent.Base") == Color.FromRgb(0x00, 0xAA, 0x55), "a skin's Accent.Base wins over the theme's accent");
        System.IO.File.WriteAllText(settingsFile, """{ "theme": "dark", "accent": "palette", "skin": "selftest-theme" }""");
        await Task.Delay(1800);
        Check(Chrome.ThemeManager.Current.Theme == "dark" && BrushColor("Surface.Chrome") == PaletteColor("rose", "Surface.Chrome"), "theme=dark brought the dark side of the pair back (Rosé)");
        Check(BrushColor("Accent.Base") == Color.FromRgb(0x00, 0xAA, 0x55), "…and the skin's accent survived the theme change");
        Check(BrushColor("Text.Primary") == PaletteColor("rose", "Text.Primary"), "…while unskinned keys went back to the palette's");

        // ---- accent=system: the Windows accent and its family, over the palette ----
        System.IO.File.WriteAllText(settingsFile, """{ "theme": "dark", "accent": "system" }""");
        await Task.Delay(1800);
        var windowsAccent = Chrome.SystemTheme.Accent(onLight: false);
        Check(windowsAccent is null || (BrushColor("Accent.Base") == windowsAccent.Value && BrushColor("State.Working") == windowsAccent.Value),
            "accent=system: Accent.Base and State.Working are the Windows accent (the variant for a dark palette)");

        // ---- skin off: the palette accent (not the system one) as asked ----
        System.IO.File.WriteAllText(settingsFile, """{ "theme": "dark", "accent": "palette" }""");
        await Task.Delay(1800);
        Check(BrushColor("Accent.Base") == PaletteColor("rose", "Accent.Base") && BrushColor("State.Working") == PaletteColor("rose", "State.Working"), "accent=palette: Rosé's own rose, and its lavender for work in progress");

        // restore
        System.IO.File.Delete(skin);
        if (previous is not null) { System.IO.File.WriteAllText(settingsFile, previous); } else { System.IO.File.Delete(settingsFile); }
        await Task.Delay(1500);
        Log($"  restored: theme={Chrome.ThemeManager.Current.Theme} accent={Chrome.ThemeManager.Current.Accent} from {Chrome.ThemeManager.Current.AccentSource}");
        Check(Chrome.ThemeManager.Current.Theme == start.Theme && BrushColor("Surface.Chrome") == darkChrome && BrushColor("Text.Primary") == startText, "the start state came back once the overrides were removed");

        Log($"=== selftest (theme) result: {(pass ? "ALL PASS" : "FAILED")} ===");

        static double Luma(Color c) => ((0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B)) / 255.0;
    }

    /// <summary>
    /// The jump list (§12.14): read back from the application after start, it carries the
    /// three tasks, the seeded archived session and the seeded workspace, every entry an
    /// <c>overshell://</c> URL for this executable; the URLs are then handled by the running
    /// window the way a second instance would hand them over.
    /// </summary>
    private static async Task RunJumpListAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (jumplist) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        await Task.Delay(800);
        var list = System.Windows.Shell.JumpList.GetJumpList(System.Windows.Application.Current);
        var tasks = list?.JumpItems.OfType<System.Windows.Shell.JumpTask>().ToList() ?? [];
        Log($"  jump list: {tasks.Count} task(s): {string.Join(" | ", tasks.Select(t => $"[{t.CustomCategory ?? "Tasks"}] {t.Title} -> {t.Arguments}"))}");
        Check(tasks.Count >= 6, "the jump list is set and has the four tasks plus history and workspace entries");
        Check(tasks.Any(t => t.CustomCategory is null && t.Arguments == "overshell://new") && tasks.Any(t => t.Arguments == "overshell://reopen") && tasks.Any(t => t.Arguments == "overshell://history") && tasks.Any(t => t.Arguments == "overshell://autosaves"),
            "New tab, Reopen closed tab, Session history and Session autosaves are tasks with their URLs");
        Check(tasks.Any(t => t.CustomCategory == "Recent sessions" && t.Arguments!.StartsWith("overshell://history/", StringComparison.Ordinal) && t.Title.Contains("2 tabs", StringComparison.Ordinal)), "the seeded archived session is under 'Recent sessions' with its tab summary");
        Check(tasks.Any(t => t.CustomCategory == "Workspaces" && t.Title == "Jump WS" && t.Arguments == "overshell://workspace/Jump%20WS"), "the seeded workspace is under 'Workspaces'");
        Check(tasks.All(t => string.Equals(t.ApplicationPath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && string.Equals(t.IconResourcePath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)), "every entry starts this executable and uses its icon");

        // The URLs do what they say when handed to the running window.
        var before = window.Tabs.Count;
        window.HandleArguments(["overshell://new"]);
        await Task.Delay(600);
        Check(window.Tabs.Count == before + 1, "overshell://new opened a tab");

        window.CloseTab(window.Tabs[^1]);
        await Task.Delay(300);
        window.HandleArguments(["overshell://reopen"]);
        await Task.Delay(600);
        Check(window.Tabs.Count == before + 1, "overshell://reopen brought the closed tab back");

        var archive = tasks.First(t => t.CustomCategory == "Recent sessions").Arguments!;
        before = window.Tabs.Count;
        window.HandleArguments([archive]);
        await Task.Delay(800);
        Check(window.Tabs.Count == before + 2, "overshell://history/<archive> reopened the archived session's two tabs");

        window.HandleArguments(["overshell://history"]);
        Check(await TransferUntilAsync(() => window.OwnedWindows.OfType<Chrome.WorkspaceHub>()
            .Any(h => h is { IsVisible: true, Section: Chrome.HubSection.History } && h.History.Ready)),
            "overshell://history opened History in Workspace Hub");
        window.OwnedWindows.OfType<Chrome.WorkspaceHub>().FirstOrDefault()?.Close();
        await Task.Delay(300);

        foreach (var extra in window.Tabs.Skip(1).ToArray())
        {
            window.CloseTab(extra);
        }

        if (_seededWorkspace is not null)
        {
            // The config root is shared by the other modes; the seed must not become their workspace.
            System.IO.File.Delete(_seededWorkspace);
        }

        Log($"=== selftest (jumplist) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// The tab strip under crowding (§12.14): with room to spare tabs are 150-240 px; as tabs
    /// are added every tab shrinks to the same width down to 104 px; past that the strip
    /// scrolls, a chevron appears, the far edge fades, and activating a tab brings it into
    /// view. Measured at 4, 12 and 20 tabs, with a PNG of the strip at each.
    /// </summary>
    private static async Task RunOverflowAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (overflow) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var strip = window.Strip;
        var caption = (System.Windows.FrameworkElement)window.FindName("TitleBarSurface")!;
        double TabWidth() => FindAll<System.Windows.Controls.Border>(strip).Where(b => b.Name == "TabRoot").Select(b => b.ActualWidth).DefaultIfEmpty(0).Average();
        int Visible() => FindAll<System.Windows.Controls.Border>(strip).Count(b => b.Name == "TabRoot" && b.ActualWidth > 0);
        var chevron = (System.Windows.Controls.Button)strip.FindName("BtnOverflow");
        var fadeRight = (System.Windows.FrameworkElement)strip.FindName("FadeRight");
        var fadeLeft = (System.Windows.FrameworkElement)strip.FindName("FadeLeft");

        async Task AddUntil(int count)
        {
            while (window.Tabs.Count < count)
            {
                window.AddTab(tab.Profile, activate: false);
                await Task.Delay(60);
            }

            await Task.Delay(700);
        }

        await AddUntil(4);
        // The style's band (Tab.MinWidth..Tab.MaxWidth, floor Tab.CrowdedMinWidth): classic 150-240/104, modern 140-200/104.
        var relaxedMin = (double)window.FindResource("Tab.MinWidth");
        var relaxedMax = (double)window.FindResource("Tab.MaxWidth");
        var floor = (double)window.FindResource("Tab.CrowdedMinWidth");
        bool Relaxed(double width) => width >= relaxedMin && width <= relaxedMax;
        Log($"  4 tabs: width={TabWidth():F0} band={relaxedMin}-{relaxedMax} floor={floor} overflow={strip.IsOverflowing} chevron={chevron.IsVisible} fades={fadeLeft.IsVisible}/{fadeRight.IsVisible} strip={strip.ActualWidth:F0} caption={caption.ActualWidth:F0}");
        Check(Relaxed(TabWidth()) && !strip.IsOverflowing && !chevron.IsVisible, "4 tabs: relaxed widths, no overflow chrome");
        SaveVisual(caption, "overshell-selftest-overflow-04.png");

        var groupBefore = window.Tabs.Select(t => (Tab: t, t.Group)).ToArray();
        for (var i = 0; i < window.Tabs.Count; i++) window.Tabs[i].Group = i < 2 ? "one" : "two";
        await Task.Delay(300);
        Check(!strip.IsOverflowing && Relaxed(TabWidth()), "group headers share the width budget with long tab labels");
        foreach (var (groupTab, group) in groupBefore) groupTab.Group = group;
        await Task.Delay(300);

        await AddUntil(12);
        var w12 = TabWidth();
        Log($"  12 tabs: width={w12:F0} overflow={strip.IsOverflowing} chevron={chevron.IsVisible} fades={fadeLeft.IsVisible}/{fadeRight.IsVisible}");
        Check(w12 < relaxedMin && w12 >= floor, $"12 tabs: every tab shrank below {relaxedMin} px but not below {floor}");
        Check(Visible() == 12, "…all twelve are laid out");
        SaveVisual(caption, "overshell-selftest-overflow-12.png");

        await AddUntil(20);
        var w20 = TabWidth();
        Log($"  20 tabs: width={w20:F0} overflow={strip.IsOverflowing} chevron={chevron.IsVisible} fades={fadeLeft.IsVisible}/{fadeRight.IsVisible} scrollable={((System.Windows.Controls.ScrollViewer)strip.FindName("Scroller")).ScrollableWidth:F0}");
        Check(Math.Abs(w20 - floor) < 1.5, $"20 tabs: tabs stopped at the {floor} px floor");
        Check(strip.IsOverflowing && chevron.IsVisible, "…the strip scrolls and the overflow chevron is shown");
        Check(fadeRight.IsVisible && !fadeLeft.IsVisible, "…the right edge fades (more tabs that way), the left does not (at the start)");
        SaveVisual(caption, "overshell-selftest-overflow-20-start.png");

        // Activating the last tab scrolls it into view; the fades swap sides.
        var scroller = (System.Windows.Controls.ScrollViewer)strip.FindName("Scroller");
        window.ActiveTab = window.Tabs[^1];
        await Task.Delay(700);
        var lastRoot = FindAll<System.Windows.Controls.Border>(strip).Last(b => b.Name == "TabRoot");
        var lastRight = lastRoot.TranslatePoint(new System.Windows.Point(lastRoot.ActualWidth, 0), scroller).X;
        Log($"  last tab active: offset={scroller.HorizontalOffset:F0}/{scroller.ScrollableWidth:F0} last tab right edge at {lastRight:F0} of viewport {scroller.ViewportWidth:F0} fades={fadeLeft.IsVisible}/{fadeRight.IsVisible}");
        Check(scroller.HorizontalOffset > 0 && lastRight <= scroller.ViewportWidth + 0.5, "activating the last tab scrolled it into view");
        Check(fadeLeft.IsVisible, "…and now the left edge fades (tabs scrolled out that way)");
        SaveVisual(caption, "overshell-selftest-overflow-20-end.png");

        window.ActiveTab = window.Tabs[0];
        await Task.Delay(700);
        Check(scroller.HorizontalOffset < 1, "activating the first tab scrolled back to the start");

        await CheckOverflowActionsAsync(window, Check);

        // Back to few tabs: relaxed again.
        foreach (var extra in window.Tabs.Skip(1).ToArray())
        {
            window.CloseTab(extra);
        }

        await Task.Delay(700);
        Check(Relaxed(TabWidth()) && !strip.IsOverflowing && !chevron.IsVisible, "closing them relaxes the widths and hides the chrome");
        Log($"=== selftest (overflow) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Workspaces (§12.14): save the open tabs as one, see the file and its command appear,
    /// open it (tabs added next to the open ones, command typed, label and group kept), and
    /// reach it through an <c>overshell://workspace/…</c> request. Runs against a throwaway
    /// configuration root (the launcher sets OVERSHELL_CONFIG_DIR).
    /// </summary>
    private static async Task RunWorkspacesAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (workspaces) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        await WaitForPromptAsync(tab);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        // Two tabs, one with a label and a group, one a "running agent" by report.
        tab.UserLabel = "ws build";
        window.SetGroup(tab, "ws group");
        var second = window.AddTab(tab.Profile with { StartingDirectory = windows }, activate: false);
        await Task.Delay(1200);
        second.ApplyReport(new IntegrationReport(second.Id, "opencode", 1, AgentState.Working, "opencode", "working", null, "ses-ws", null, Release: false));
        await Task.Delay(300);

        // ---- save ----
        var path = window.SaveWorkspace("Selftest WS");
        var text = System.IO.File.ReadAllText(path);
        Log($"  saved: {path}\n{text}");
        Check(System.IO.Path.GetFileName(path) == "selftest-ws.jsonc" && path.StartsWith(AppPaths.WorkspacesDir, StringComparison.OrdinalIgnoreCase), "workspace.save wrote workspaces\\selftest-ws.jsonc under the configuration root");
        Check(text.Contains("\"label\": \"ws build\"", StringComparison.Ordinal) && text.Contains("\"group\": \"ws group\"", StringComparison.Ordinal), "…with the label and group");
        Check(text.Contains("\"command\": \"opencode\"", StringComparison.Ordinal), "…and the agent tab's program as its command");
        Check(window.Commands.Find("workspace.open.selftest-ws") is not null, "the command workspace.open.selftest-ws exists right away");

        // ---- a file written by hand appears as a command on reload ----
        var byHand = System.IO.Path.Combine(AppPaths.WorkspacesDir, "by-hand.jsonc");
        System.IO.File.WriteAllText(byHand, $$"""{ "name": "By Hand", "tabs": [ { "profile": "{{tab.Profile.Name}}", "cwd": "{{windows.Replace("\\", "\\\\")}}", "label": "handmade", "group": "hand", "command": "Write-Host workspace-cmd-ran" } ] }""");
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (DateTime.UtcNow < deadline && window.Commands.Find("workspace.open.by-hand") is null)
        {
            await Task.Delay(250);
        }

        Check(window.Commands.Find("workspace.open.by-hand") is not null, "a workspaces\\by-hand.jsonc saved by hand became a command without a restart (hot reload)");

        // ---- open: tabs added next to the open ones, the command typed once the shell is quiet ----
        var before = window.Tabs.Count;
        window.Commands.TryExecute("workspace.open.by-hand");
        await Task.Delay(500);
        var opened = window.Tabs.LastOrDefault();
        Check(window.Tabs.Count == before + 1 && opened is { UserLabel: "handmade", Group: "hand" } && ReferenceEquals(window.ActiveTab, opened), "opening added the tab next to the open ones, active, with its label and group");
        Check(string.Equals(opened?.WorkingDirectory?.TrimEnd('\\'), windows.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase), "…in the workspace's directory");
        Check(opened?.RestoreNote?.StartsWith("from workspace 'By Hand'", StringComparison.Ordinal) == true, "…with a note saying which workspace");

        var typed = false;
        deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !typed && opened is not null)
        {
            await Task.Delay(500);
            opened.RequestScreen();
            await Task.Delay(300);
            typed = opened.ScreenRows.Any(r => r.Contains("workspace-cmd-ran", StringComparison.Ordinal) && !r.Contains("Write-Host", StringComparison.Ordinal));
        }

        Check(typed, "the workspace's command was typed into the new shell and ran");

        // ---- protocol: a second start would hand this over; here the running window handles it ----
        before = window.Tabs.Count;
        window.HandleArguments([Core.Integrations.ProtocolRequest.WorkspaceUrl("Selftest WS")]);
        await Task.Delay(800);
        Log($"  after overshell://workspace/Selftest WS: tabs {before}->{window.Tabs.Count} labels=[{string.Join(", ", window.Tabs.Select(t => t.UserLabel ?? "-"))}]");
        Check(window.Tabs.Count == before + 2, "overshell://workspace/<name> opened the saved workspace's two tabs");
        Check(window.Tabs.Count(t => t.UserLabel == "ws build") == 2, "…the labelled one twice now (the original and the workspace's copy)");

        window.HandleArguments(["overshell://workspace/no-such"]);
        await Task.Delay(300);
        Check(((System.Windows.Controls.TextBlock)window.FindName("TxtMessage")!).Text.Contains("No workspace", StringComparison.Ordinal), "an unknown workspace name is a status message, not an error");

        foreach (var extra in window.Tabs.Skip(1).ToArray())
        {
            window.CloseTab(extra);
        }

        Log($"=== selftest (workspaces) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// The previous screen (§12.14): the launcher seeds an interrupted session whose tab has
    /// saved rows with a marker; the restored tab must show those rows dimmed above its new
    /// prompt, with the rule naming when they were seen. The running tab's rows must land in
    /// the screens file within a few seconds, keyed by the tab's id.
    /// </summary>
    private static async Task RunGhostAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (ghost) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        await WaitForPromptAsync(tab);
        tab.RequestScreen();
        await Task.Delay(400);
        var rows = tab.ScreenRows;
        var marker = rows.ToList().FindIndex(r => r.Contains("GHOST-MARKER-LINE", StringComparison.Ordinal));
        var rule = rows.ToList().FindIndex(r => r.Contains("interrupted", StringComparison.Ordinal) && r.Contains("the screen before", StringComparison.Ordinal));
        var prompt = rows.ToList().FindLastIndex(r => r.Contains("PS ", StringComparison.Ordinal) && r.Contains('>'));
        Log($"  restored={window.RestoredSession} rows={rows.Count} marker@{marker} rule@{rule} prompt@{prompt}");
        Log($"  screen: {string.Join(" ⏎ ", rows.Where(r => r.Trim().Length > 0).Take(8))}");
        Check(window.RestoredSession, "the interrupted session was restored");
        Check(marker >= 0, "the previous screen's rows are on the new screen");
        Check(rule > marker, "…followed by the rule naming the interrupted session");
        Check(prompt > rule, "…and the shell's prompt below both");

        // The rows are dim text, not something the shell ran: the shell's own output is unaffected.
        tab.SendText("Write-Host ghost-live-output\r");
        await Task.Delay(1500);
        tab.RequestScreen();
        await Task.Delay(400);
        Check(tab.ScreenRows.Any(r => r.Contains("ghost-live-output", StringComparison.Ordinal) && !r.Contains("Write-Host", StringComparison.Ordinal)), "the shell works normally under the ghost");

        // The screens file must reach above the viewport, including a hard
        // line break near the beginning, without persisting readable text.
        tab.SendText("1..90 | ForEach-Object { 'recovery-line-' + $_ }\r");
        await Task.Delay(6000);
        var screens = SessionScreens.Load(AppPaths.SessionScreensFile, out var error, new Hosting.WindowsShelf());
        var mine = screens?.Tabs.GetValueOrDefault(tab.Id);
        Log($"  screens file: tabs={screens?.Tabs.Count} mine={(mine is null ? "-" : $"{mine.Rows.Count} rows, last '{mine.Rows.LastOrDefault()}'")} error={error ?? "-"}");
        Check(mine is not null && mine.Rows.Any(r => r.Contains("ghost-live-output", StringComparison.Ordinal)), "the screens file carries this tab's current rows under its id");
        Check(mine != null && mine.Rows.Contains("recovery-line-1") && mine.Rows.Contains("recovery-line-90"), "recovery reaches beyond the old thirty-row limit");
        Check(!System.IO.File.ReadAllText(AppPaths.SessionScreensFile).Contains("ghost-live-output"), "screen text is protected on disk");
        Check(screens is not null && !screens.Tabs.ContainsKey("ghost001"), "the previous run's tab id is gone from the file (it is this run's file now)");

        Log($"=== selftest (ghost) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// P5 batch 3 (§12.14): the close question while agents work, the restore note on a
    /// restored tab, and the crash-loop guard. The launcher seeds the state root with a live
    /// file and archives that look like two early deaths, so the start must hold the restore.
    /// </summary>
    private static async Task RunResilienceAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (resilience) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        // ---- crash-loop guard: this start was seeded with two early interrupted runs ----
        var previous = window.PreviousSession;
        var archives = SessionHistory.List(AppPaths.StateRoot);
        Log($"  start: restored={window.RestoredSession} tabs={window.Tabs.Count} previous.started={previous?.StartedAt:HH:mm:ss} saved={previous?.SavedAt:HH:mm:ss} interrupted={previous?.Interrupted} archives={archives.Count} ({string.Join(", ", archives.Select(a => $"{(a.Interrupted ? "interrupted" : "closed")} {(a.SavedAt - (a.StartedAt ?? a.SavedAt)).TotalSeconds:F0}s"))})");
        Check(!window.RestoredSession && window.Tabs.Count == 1, "two early interrupted runs: the session was not restored (one default tab)");
        Check(archives.Any(a => a.Interrupted && a.Tabs.Count == 3), "…but the held session was archived first, so Session history brings it back");
        await Task.Delay(1500);
        var note = ((System.Windows.Controls.TextBlock)window.FindName("TxtMessage")!).Text;
        Log($"  status: '{note}'");
        Check(note.Contains("closed unexpectedly twice", StringComparison.Ordinal), "the status bar says why nothing was restored");

        // ---- restore note: reopen the held session from history, every tab says how it came back ----
        var held = archives.First(a => a.Interrupted && a.Tabs.Count == 3);
        var opened = window.ReopenSession(held);
        await Task.Delay(800);
        var notes = window.Tabs.Skip(1).Select(t => t.RestoreNote ?? "-").ToList();
        Log($"  reopened {opened}: notes = {string.Join(" | ", notes)}");
        Check(opened == 3 && notes.All(n => n.StartsWith("restored from ", StringComparison.Ordinal)), "every reopened tab carries a restore note");
        Check(notes.Any(n => n.Contains("typed `Write-Host resilience-resumed`", StringComparison.Ordinal)), "…the agent tab's note names the resume command and why");
        Check(notes.Any(n => n.Contains("directory only", StringComparison.Ordinal)), "…a plain shell's note says 'directory only'");
        Check(window.Tabs.Skip(1).Any(t => t.Tooltip.Contains("restored from", StringComparison.Ordinal)), "the note is in the tab tooltip");

        // ---- close question: an agent is Working, the close must ask ----
        var agentTab = window.Tabs.First(t => t.RestoreNote?.Contains("resilience-resumed", StringComparison.Ordinal) == true);
        await Task.Delay(3500); // the resume command types and runs
        agentTab.ApplyReport(new IntegrationReport(agentTab.Id, "selftest", 5, AgentState.Working, "selftest", "working", null, "ses-r", "Write-Host resilience-resumed", Release: false));
        await Task.Delay(300);
        MainWindow.AutoConfirmClose = false;
        window.Close();
        await Task.Delay(700);
        var picker = window.OwnedWindows.OfType<Chrome.CloseWorkspaceWindow>().SingleOrDefault();
        Check(window.IsLoaded, "Close() with a working agent did not close the window");
        Check(picker is { IsVisible: true, HideAction.IsKeyboardFocused: true } && picker.Summary.Text.Contains("1 agent working", StringComparison.Ordinal) &&
            picker.EndAction.IsVisible && picker.Cancel.IsCancel && picker.Remember.IsChecked != true,
            "close offers hide, end and cancel with no destructive default or auto-remember");
        if (picker is not null)
        {
            SaveVisual((System.Windows.FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent((System.Windows.FrameworkElement)picker.Content), "overshell-selftest-close-question.png", picker.Background);
            PreviewWindowKey(picker, System.Windows.Input.Key.Escape);
            await Task.Delay(400);
            Check(window.IsLoaded && !picker.IsVisible, "Escape preserves work and leaves the window open");
            window.Close();
            await Task.Delay(700);
            var again = window.OwnedWindows.OfType<Chrome.CloseWorkspaceWindow>().Single();
            PreviewWindowKey(again, System.Windows.Input.Key.E);
            Check(again.IsVisible && again.EndAction.IsKeyboardFocused, "E selects End without executing it");
            PreviewWindowKey(again, System.Windows.Input.Key.Return);
            Check(await TransferUntilAsync(() => window.OwnedWindows.OfType<Chrome.SessionPrompt>().Any()), "ending a busy workspace requires a second confirmation");
            if (window.OwnedWindows.OfType<Chrome.SessionPrompt>().FirstOrDefault() is { } confirm)
            {
                Check(confirm.Cancel.IsDefault && confirm.Cancel.IsKeyboardFocused, "the busy-agent confirmation defaults to cancel");
                confirm.Close();
                await Task.Delay(100);
                Check(window.IsVisible && agentTab.IsRunning, "cancelling leaves the busy agent running");
            }
        }

        MainWindow.AutoConfirmClose = true;
        Log($"=== selftest (resilience) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// The working directory from the process (§12.14). Part A runs in a <c>pwsh -NoProfile</c>
    /// tab - a shell that announces nothing - so the probe alone is measured: a cd is followed
    /// within seconds (PowerShell from its prompt line, since its process directory never
    /// moves), a nested cmd's directory wins (PEB), leaving it goes back. Part B is the default
    /// profile: when the machine has the shell integration installed, the shell announces its
    /// directory (OSC 9;9) and the probe must defer to it for the shell itself while still
    /// following a nested, silent cmd.
    /// </summary>
    private static async Task RunCwdAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (cwd) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        static async Task<bool> WaitForCwdAsync(TerminalTab tab, string expected, int seconds)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline)
            {
                if (string.Equals(tab.WorkingDirectory?.TrimEnd('\\'), expected.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                await Task.Delay(250);
            }

            return false;
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var system = Environment.SystemDirectory;
        var temp = System.IO.Path.GetTempPath().TrimEnd('\\');

        // ---- A: a shell that never announces ----
        // -Command keeps the shell integration from being injected (§12.15): a shell with nothing to announce.
        var bare = window.AddTab(first.Profile with { CommandLine = "pwsh.exe -NoLogo -NoProfile -NoExit -Command $null", StartingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }, activate: true);
        await WaitForPromptAsync(bare);
        Log($"  A start: cwd='{bare.WorkingDirectory}' announces={bare.AnnouncesDirectory}");

        var sw = Stopwatch.StartNew();
        bare.SendText($"cd '{windows}'\r");
        var followed = await WaitForCwdAsync(bare, windows, 8);
        Log($"  A after cd {windows}: cwd='{bare.WorkingDirectory}' in {sw.Elapsed.TotalSeconds:F1}s announces={bare.AnnouncesDirectory}");
        Check(!bare.AnnouncesDirectory, "A: -NoProfile pwsh announced nothing (the probe alone is at work)");
        Check(followed, "A: a cd with no shell integration was picked up (PowerShell: from its prompt line)");
        Check(sw.Elapsed < TimeSpan.FromSeconds(4), "A: …within four seconds");

        await WaitForPromptAsync(bare);
        bare.SendText($"cmd /k cd /d \"{system}\"\r");
        followed = await WaitForCwdAsync(bare, system, 8);
        Log($"  A nested cmd in {system}: cwd='{bare.WorkingDirectory}'");
        Check(followed, "A: a nested cmd's directory took over (deepest shell, from its process)");

        bare.SendText("exit\r");
        followed = await WaitForCwdAsync(bare, windows, 12);
        Log($"  A nested cmd exited: cwd='{bare.WorkingDirectory}'");
        Check(followed, "A: leaving the nested shell goes back to the outer shell's directory");

        await WaitForPromptAsync(bare);
        // Tabs rebuild TEMP from the registry; the harness's isolated TEMP is not
        // necessarily the child's. Name the intended fixture directory explicitly.
        bare.SendText($"$path='{temp.Replace("'", "''", StringComparison.Ordinal)}'; cd -LiteralPath $path; [Console]::Write(([string][char]27) + ']9;9;' + $path + ([char]7))\r");
        followed = await WaitForCwdAsync(bare, temp, 4);
        Log($"  A OSC 9;9 {temp}: cwd='{bare.WorkingDirectory}' announces={bare.AnnouncesDirectory}");
        Check(followed && bare.AnnouncesDirectory, "A: an OSC 9;9 announcement set the directory and marked the shell as announcing");

        await WaitForPromptAsync(bare);
        bare.SendText($"cd '{windows}'\r");
        await Task.Delay(5000);
        Log($"  A silent cd after an announcement: cwd='{bare.WorkingDirectory}'");
        Check(string.Equals(bare.WorkingDirectory?.TrimEnd('\\'), temp, StringComparison.OrdinalIgnoreCase), "A: once the shell has announced, the probe defers to it for the shell's own directory");

        var trace = System.IO.File.Exists(TraceLog.Agents.Path) ? System.IO.File.ReadAllText(TraceLog.Agents.Path) : string.Empty;
        Check(trace.Contains($"[{bare.Id}] cwd: {windows} via prompt line of pwsh", StringComparison.OrdinalIgnoreCase) && trace.Contains($"[{bare.Id}] cwd: {system} via process cmd", StringComparison.OrdinalIgnoreCase), "A: the trace names the source of each directory (prompt line / process)");
        window.CloseTab(bare);

        // ---- B: the default profile, with whatever the machine has ----
        await WaitForPromptAsync(first);
        first.SendText($"cd '{windows}'\r");
        await WaitForCwdAsync(first, windows, 8);
        Log($"  B default profile: cwd='{first.WorkingDirectory}' announces={first.AnnouncesDirectory} (shell integration {(first.AnnouncesDirectory ? "installed" : "not installed")})");
        Check(string.Equals(first.WorkingDirectory?.TrimEnd('\\'), windows, StringComparison.OrdinalIgnoreCase), "B: the default profile's cd was followed, by announcement or by probe");

        if (first.AnnouncesDirectory)
        {
            await WaitForPromptAsync(first);
            first.SendText($"cmd /k cd /d \"{system}\"\r");
            followed = await WaitForCwdAsync(first, system, 8);
            Log($"  B nested cmd under an announcing shell: cwd='{first.WorkingDirectory}'");
            Check(followed, "B: a silent nested cmd is still followed by the probe while the announcing shell is quiet");
            first.SendText("exit\r");
            followed = await WaitForCwdAsync(first, windows, 12);
            Check(followed, "B: back to the announcing shell's directory when the nested shell exits");
        }
        else
        {
            Log("  SKIP  B: nested-cmd-under-announcing-shell (install the shell integration to exercise it)");
        }

        // What a restore would use: the directory the tab is in now, not where its shell started.
        window.SaveSession(force: true);
        var saved = SessionSnapshot.Load(AppPaths.SessionFile, out _);
        var savedCwd = saved?.Tabs.FirstOrDefault()?.WorkingDirectory;
        Log($"  session file: cwd='{savedCwd}'");
        Check(string.Equals(savedCwd?.TrimEnd('\\'), windows, StringComparison.OrdinalIgnoreCase), "the session file carries the followed directory, so a restore reopens there");

        Log($"=== selftest (cwd) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }
    /// <summary>Waits until the shell has printed a prompt and gone quiet for a second (at most 20 s).</summary>
    private static async Task WaitForPromptAsync(TerminalTab tab)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            tab.RequestScreen();
            await Task.Delay(500);
            var last = tab.ScreenRows.LastOrDefault(r => r.Trim().Length > 0) ?? string.Empty;
            if (tab.HasStarted && tab.IsRunning && (last.Contains("PS ", StringComparison.Ordinal) || last.TrimEnd().EndsWith('>')))
            {
                await Task.Delay(600);
                return;
            }
        }
    }

    /// <summary>
    /// P5 batch 1 ($112.14): duplicate tab, the detached mark as an icon, state icons stripped
    /// from displayed titles, and the status note reaching a layout without a status bar.
    /// </summary>
    private static async Task RunPolishAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (polish) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        // The shell must be at its prompt before anything is typed: input sent while a profile
        // is still loading lands wherever the shell is at that moment.
        await WaitForPromptAsync(tab);

        // ---- title: a state icon in front is detection's business, not the caption's ----
        // Raw ESC/BEL typed into PSReadLine would be keys (Escape clears the line), so the
        // sequences are built by the shell from [char] codes, as the main self-test does.
        var bell = char.ConvertFromUtf32(0x1F514);
        tab.SendText("$e=[char]27; $a=[char]7; Write-Host \"${e}]0;" + bell + " OC | OverShell | polish${a}\"; Start-Sleep -Seconds 3\r");
        await Task.Delay(1500);
        Log($"  title: raw harness={tab.Harness ?? "-"} shown='{tab.Title}' caption='{window.Title}' tooltip-first='{tab.Tooltip.Split('\n')[0]}'");
        Check(tab.Harness == "opencode", "the raw title (with the bell icon) still detects OpenCode");
        Check(tab.Title == "OC | OverShell | polish", "the shown title has the icon stripped");
        Check(!window.Title.Contains(bell, StringComparison.Ordinal) && window.Title == tab.Label + " — OverShell", "the window caption follows the descriptive label without the status icon");
        Check(tab.Tooltip.Split('\n')[0] == tab.Label && tab.Tooltip.Contains("OC | OverShell | polish", StringComparison.Ordinal), "the tooltip shows the label and the full emitted title");

        // ---- duplicate: same profile, same directory, same group, right after the source ----
        await Task.Delay(2000); // the title command's sleep ends
        await WaitForPromptAsync(tab);
        tab.SendText("cd $env:windir; Write-Host \"${e}]9;9;$env:windir${a}\"\r");
        await Task.Delay(1200);
        window.SetGroup(tab, "polish group");
        var third = window.AddTab(tab.Profile, activate: false);
        await Task.Delay(800);
        var before = window.Tabs.Count;
        window.ActiveTab = tab;
        window.Commands.TryExecute("tab.duplicate");
        await Task.Delay(1500);
        var dup = window.ActiveTab;
        Log($"  duplicate: tabs {before}->{window.Tabs.Count} source cwd='{tab.WorkingDirectory}' dup cwd='{dup?.WorkingDirectory}' group='{dup?.Group}' index source={window.Tabs.IndexOf(tab)} dup={window.Tabs.IndexOf(dup!)} third={window.Tabs.IndexOf(third)}");
        Check(window.Tabs.Count == before + 1 && dup is not null && !ReferenceEquals(dup, tab), "tab.duplicate opened a tab and activated it");
        Check(dup is not null && string.Equals(dup.WorkingDirectory?.TrimEnd('\\'), tab.WorkingDirectory?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase), "the duplicate starts in the source's current directory, not the profile's");
        Check(dup?.Group == "polish group", "the duplicate joined the source's group");
        Check(dup is not null && window.Tabs.IndexOf(dup) == window.Tabs.IndexOf(tab) + 1, "the duplicate sits right after its source");
        Check(window.HintFor("tab.duplicate") == "Ctrl+Shift+D" && window.HintFor("tab.new") == "Ctrl+Shift+T" && window.HintFor("tab.detach") == "Ctrl+Shift+X" && window.HintFor("tab.reopenClosed") == "Ctrl+Shift+Z", "Windows Terminal chords: Ctrl+Shift+T new, Ctrl+Shift+D duplicate; detach and reopen moved");

        // ---- detached mark: an icon element in the item, no text prefix ----
        var tearOff = window.Detach(third);
        await Task.Delay(600);
        var marks = FindAll<System.Windows.Controls.TextBlock>(window).Where(tb => tb.Name == "DetachedMark").ToList();
        var visibleMarks = marks.Where(m => m.IsVisible).ToList();
        Log($"  detached: third.Detached={third.Detached} detail='{third.Detail}' marks={marks.Count} visible={visibleMarks.Count} font={visibleMarks.FirstOrDefault()?.FontFamily}");
        Check(third.Detached && !third.Detail.Contains('\u29C9'), "the detail text no longer carries the U+29C9 prefix");
        Check(visibleMarks.Count == 1 && visibleMarks[0].FontFamily.Source.Contains("Segoe Fluent Icons", StringComparison.Ordinal), "exactly one tab item shows the detached mark, drawn from the icon font");
        if (window.FindName("TitleBarSurface") is System.Windows.FrameworkElement strip)
        {
            SaveVisual(strip, "overshell-selftest-polish-tabstrip.png");
        }

        if (tearOff is not null)
        {
            window.Attach(third);
            await Task.Delay(300);
        }

        Check(!FindAll<System.Windows.Controls.TextBlock>(window).Any(tb => tb.Name == "DetachedMark" && tb.IsVisible), "attaching hides the mark again");

        // ---- zen: the status note has nowhere to go but the overlay ----
        window.Commands.TryExecute("view.zen");
        await Task.Delay(800);
        var toastsBefore = window.Notifications?.VisibleToasts ?? -1;
        window.Commands.TryExecute("session.save");
        await Task.Delay(600);
        var toastsAfter = window.Notifications?.VisibleToasts ?? -1;
        Log($"  zen: status visible={window.CurrentLayout.Status.Visible} toasts {toastsBefore}->{toastsAfter}");
        Check(!window.CurrentLayout.Status.Visible, "the zen layout has no status bar");
        Check(toastsAfter == toastsBefore + 1, "the status message went to an in-window toast instead");
        if (window.Notifications?.ToastVisual is { } toasts)
        {
            SaveVisual(toasts, "overshell-selftest-polish-zen-toast.png");
        }

        window.Commands.TryExecute("view.terminal");
        await Task.Delay(500);
        window.CloseTab(dup!);
        window.CloseTab(third);
        Log($"=== selftest (polish) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Harness icons (§12.13): one tab per bundled harness, made an agent by a report, then
    /// the tab strip rendered at 1x and 3x. Each icon must resolve to a geometry, draw a
    /// plausible number of pixels in its cell, and differ from the others - the text glyphs
    /// they replaced rendered as near-identical smudges at 11 px.
    /// </summary>
    private static async Task RunIconsAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (icons) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var harnesses = new[] { "opencode", "copilot", "claude", "codex", "generic" };
        var tabs = new List<TerminalTab> { tab };
        foreach (var _ in harnesses.Skip(1))
        {
            tabs.Add(window.AddTab(tab.Profile, activate: false));
        }

        await Task.Delay(1200);
        for (var i = 0; i < harnesses.Length; i++)
        {
            tabs[i].ApplyReport(new IntegrationReport(tabs[i].Id, harnesses[i], 1, AgentState.Idle, harnesses[i], "idle", null, null, null, Release: false));
            tabs[i].UserLabel = harnesses[i];
        }

        await Task.Delay(600);
        foreach (var t in tabs)
        {
            var geometry = t.IconGeometry;
            var bounds = geometry?.Bounds ?? System.Windows.Rect.Empty;
            Log($"  {t.Harness,-9} icon={(geometry is null ? "none" : $"geometry {bounds.Width:F0}x{bounds.Height:F0}")} textGlyph={t.ShowsTextGlyph} glyph='{t.Glyph}'");
            Check(geometry is not null && !t.ShowsTextGlyph, $"{t.Harness}: a vector icon resolved from the theme");
        }

        // Draw each icon alone on the theme's chrome colour, at the tab item's 12 DIP and at 3x,
        // and count the pixels that differ from the background - the shape's footprint.
        var fill = (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("Text.Secondary");
        var background = (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("Surface.Chrome");
        var footprints = new Dictionary<string, int>();
        var strip = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Background = background };
        foreach (var t in tabs)
        {
            var cell = new System.Windows.Controls.Border { Width = 24, Height = 24, Background = background };
            var icon = new Chrome.HarnessIcon { Tab = t, Size = 12, Fill = fill, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center };
            cell.Child = icon;
            strip.Children.Add(cell);
            footprints[t.Harness!] = CountInk(icon, 12, 3);
            Log($"  {t.Harness,-9} footprint at 3x: {footprints[t.Harness!]} px (12 DIP icon drawn at 36 px)");
            Check(footprints[t.Harness!] is > 150 and < 1200, $"{t.Harness}: the icon draws a shape, not a dot or a blob");
        }

        Check(footprints.Values.Distinct().Count() == footprints.Count, "the five icons have distinct footprints");

        // Crispness (12.15): OpenCode's mark is pixel art - rendered at 150 % every edge must
        // sit on a device pixel, so the bitmap holds only two colours (fill and background;
        // the muted block makes three) and no anti-aliased in-betweens; a vector icon at the
        // same scale has a whole-pixel box.
        var opencode = tabs.First(t => t.Harness == "opencode");
        var (colours, box) = RenderColours(new Chrome.HarnessIcon { Tab = opencode, Size = 12, Fill = System.Windows.Media.Brushes.White }, 1.5);
        Log($"  opencode at 150%: box {box.Width * 1.5:F1}x{box.Height * 1.5:F1} px ({box.Width:F2}x{box.Height:F2} DIP), {colours} distinct colours");
        Check(Math.Abs(box.Width * 1.5 - 12) < 0.01 && Math.Abs(box.Height * 1.5 - 15) < 0.01, "opencode: 12 DIP at 150 % becomes a 12x15 px box - 3 px per unit of its 4x5 grid, never a half pixel");
        Check(colours <= 3, $"opencode: no anti-aliased edges at 150 % ({colours} colours: background, frame, muted block)");
        var (_, vectorBox) = RenderColours(new Chrome.HarnessIcon { Tab = tabs.First(t => t.Harness == "copilot"), Size = 12, Fill = System.Windows.Media.Brushes.White }, 1.5);
        Check(Math.Abs(vectorBox.Width * 1.5 - 21) < 0.01 && Math.Abs(vectorBox.Height * 1.5 - 18) < 0.01, "copilot: the goggled face fits a 21x18 px box at 12 DIP and 150 % scale");
        Check(opencode.IconMutedGeometry is not null && tabs.First(t => t.Harness == "copilot").IconMutedGeometry is null, "the OpenCode mark has its second tone; the others have one");

        strip.Measure(new System.Windows.Size(1000, 100));
        strip.Arrange(new System.Windows.Rect(strip.DesiredSize));
        strip.UpdateLayout();
        SaveVisualScaled(strip, "overshell-selftest-icons-1x.png", 1);
        SaveVisualScaled(strip, "overshell-selftest-icons-4x.png", 4);

        // The real tab strip, with the five agent tabs, as the user sees it.
        if (window.FindName("TitleBarSurface") is System.Windows.FrameworkElement titleBar)
        {
            SaveVisual(titleBar, "overshell-selftest-icons-tabstrip.png");
        }

        // tabs.showHarnessGlyph / tabs.twoLine were defined and never read (pre-P4): both must
        // now take effect on the live items - here through the static the window sets on reload.
        var hadIcon = tabs[0].ShowsHarnessIcon;
        TerminalTab.TabSettings = new Core.Settings.TabSettings { ShowHarnessGlyph = false, TwoLine = false };
        foreach (var t in tabs)
        {
            t.TabSettingsChanged();
        }

        await Task.Delay(300);
        var iconElements = FindAll<Chrome.HarnessIcon>(window).Where(i => i.Tab is not null && tabs.Contains(i.Tab)).ToList();
        var detailElements = FindAll<System.Windows.Controls.TextBlock>(window).Where(tb => tb.Name == "TabDetail").ToList();
        Log($"  toggles off: ShowsHarnessIcon={tabs[0].ShowsHarnessIcon} (was {hadIcon}) icons visible={iconElements.Count(i => i.Visibility == System.Windows.Visibility.Visible)}/{iconElements.Count} detail lines visible={detailElements.Count(d => d.Visibility == System.Windows.Visibility.Visible)}/{detailElements.Count}");
        Check(hadIcon && !tabs[0].ShowsHarnessIcon, "tabs.showHarnessGlyph=false hides the harness icon on agent tabs");
        Check(iconElements.Count > 0 && iconElements.All(i => i.Visibility != System.Windows.Visibility.Visible), "every tab item's icon element collapsed");
        Check(detailElements.Count > 0 && detailElements.All(d => d.Visibility != System.Windows.Visibility.Visible), "tabs.twoLine=false collapsed every tab item's detail line");
        if (window.FindName("TitleBarSurface") is System.Windows.FrameworkElement titleBarOff)
        {
            SaveVisual(titleBarOff, "overshell-selftest-icons-tabstrip-toggles-off.png");
        }

        TerminalTab.TabSettings = new Core.Settings.TabSettings();
        foreach (var t in tabs)
        {
            t.TabSettingsChanged();
        }

        await Task.Delay(200);
        Check(iconElements.All(i => i.Visibility == System.Windows.Visibility.Visible) && detailElements.All(d => d.Visibility == System.Windows.Visibility.Visible), "both back on: icons and detail lines visible again");

        foreach (var t in tabs.Skip(1))
        {
            window.CloseTab(t);
        }

        Log($"=== selftest (icons) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    private static IEnumerable<T> FindAll<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var inner in FindAll<T>(child))
            {
                yield return inner;
            }
        }
    }

    /// <summary>Pixels of <paramref name="element"/> at <paramref name="scale"/> that are not fully transparent, after a layout at <paramref name="size"/>.</summary>
    /// <summary>Renders an icon at a DPI scale and returns how many distinct colours the bitmap holds and the icon's drawn box.</summary>
    private static (int Colours, System.Windows.Size Box) RenderColours(Chrome.HarnessIcon icon, double scale)
    {
        // Top-left, so the off-tree (96 dpi) centring cannot land the box on a half pixel of the scaled render.
        icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        icon.VerticalAlignment = System.Windows.VerticalAlignment.Top;
        var holder = new System.Windows.Controls.Border { Background = System.Windows.Media.Brushes.Black, Child = icon };
        holder.Measure(new System.Windows.Size(40, 40));
        holder.Arrange(new System.Windows.Rect(0, 0, 40, 40));
        holder.UpdateLayout();

        // Off-tree there is no PresentationSource, so the icon assumes 96 dpi; render the
        // 96-dpi layout at the scale and check the box the icon would use at that DPI.
        var px = (int)Math.Ceiling(40 * scale);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(px, px, 96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(holder);
        var pixels = new byte[px * px * 4];
        bitmap.CopyPixels(pixels, px * 4, 0);
        var colours = new HashSet<int>();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            colours.Add(pixels[i] | (pixels[i + 1] << 8) | (pixels[i + 2] << 16));
        }

        return (colours.Count, icon.BoxAt(scale));
    }

    private static int CountInk(System.Windows.FrameworkElement element, double size, int scale)    {
        element.Measure(new System.Windows.Size(size, size));
        element.Arrange(new System.Windows.Rect(0, 0, size, size));
        element.UpdateLayout();
        var px = (int)Math.Ceiling(size * scale);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(px, px, 96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[px * px * 4];
        bitmap.CopyPixels(pixels, px * 4, 0);
        var ink = 0;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 64)
            {
                ink++;
            }
        }

        return ink;
    }

    private static void SaveVisualScaled(System.Windows.FrameworkElement element, string fileName, int scale)
    {
        try
        {
            var width = (int)Math.Ceiling(element.ActualWidth * scale);
            var height = (int)Math.Ceiling(element.ActualHeight * scale);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(element);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), fileName);
            using var stream = System.IO.File.Create(path);
            encoder.Save(stream);
            Log($"  visual saved: {path} ({width}x{height})");
        }
        catch (Exception e)
        {
            Log($"  visual {fileName} failed: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// History (§12.13): a closed tab is remembered with its directory and agent session and
    /// comes back through <c>tab.reopenClosed</c> with the agent resumed; the picker lists
    /// closed tabs and archived sessions; an archived session is reopened next to the open tabs.
    /// Runs against a state root the launcher seeded with one archive.
    /// </summary>
    private static async Task RunHistoryAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (history) start ===");
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var second = window.AddTab(tab.Profile, activate: false);
        await Task.Delay(1500);
        second.UserLabel = "to be closed";
        second.ApplyReport(new IntegrationReport(second.Id, "selftest", 1, AgentState.Working, "selftest", "working", null, "ses-history", "Write-Host history-resumed", Release: false));
        await Task.Delay(300);
        Log($"  before close: tabs={window.Tabs.Count} second label='{second.UserLabel}' agent={second.IsAgent} resume='{second.ResumeCommand}' cwd='{second.WorkingDirectory}'");

        var archivesBefore = SessionHistory.List(AppPaths.StateRoot);
        Log($"  archives before: {archivesBefore.Count} ({string.Join("; ", archivesBefore.Select(a => $"{System.IO.Path.GetFileName(a.Path)}: {a.Tabs.Count} tab(s)"))})");

        // ---- close, remember ----
        window.CloseTab(second);
        await Task.Delay(300);
        var remembered = window.RecentlyClosed.LastOrDefault();
        Log($"  recently closed: {window.RecentlyClosed.Count} entr(ies); last label='{remembered?.Label}' agentRunning={remembered?.AgentRunning} resume='{remembered?.ResumeCommand}' closedAt={remembered?.ClosedAt:HH:mm:ss}");
        Check(window.Tabs.Count == 1, "the tab closed");
        Check(remembered is { Label: "to be closed", AgentRunning: true, ResumeCommand: "Write-Host history-resumed" }, "the closed tab was remembered with its label and agent session");
        Check(window.Commands.Find("tab.reopenClosed")?.IsEnabled == true, "tab.reopenClosed is enabled while something is remembered");

        // ---- the file carries it (within the two-second save) ----
        await Task.Delay(2600);
        var onDisk = SessionSnapshot.Load(AppPaths.SessionFile, out _);
        Check(onDisk?.RecentlyClosed.Count == 1 && onDisk.RecentlyClosed[0].Label == "to be closed", "the session file carries the recently closed entry");

        // ---- History in Workspace Hub ----
        window.Commands.TryExecute("session.history");
        var hub = window.OwnedWindows.OfType<Chrome.WorkspaceHub>().Single();
        var history = hub.History;
        Check(await TransferUntilAsync(() => history.Ready && history.Search.IsKeyboardFocused) && hub.Section == Chrome.HubSection.History,
            "session.history opens the History page with keyboard focus in search");
        var items = history.Rows.Items.Cast<Chrome.HistoryRow>().ToArray();
        Check(items.Length >= 2 && items[0].Title == "to be closed", "History lists the closed tab first");
        Check(items.Any(i => i.Entry.Kind == HistoryKind.Window && i.Title.Contains("tab")), "History lists the archived window with its tab count");
        history.Search.Text = "to be closed";
        Check(history.Rows.Items.Count == 1 && history.Rows.SelectedItem == items[0], "typing filters History by label");
        hub.Close();
        await TransferUntilAsync(() => window.IsActive);

        // ---- reopen: the tab comes back, the agent resumes ----
        window.Commands.TryExecute("tab.reopenClosed");
        await Task.Delay(300);
        var reopened = window.Tabs.LastOrDefault();
        Check(window.Tabs.Count == 2 && reopened is { UserLabel: "to be closed" } && ReferenceEquals(window.ActiveTab, reopened), "tab.reopenClosed reopened it, activated, with its label");
        Check(window.RecentlyClosed.Count == 0, "the entry left the recently-closed list");
        Check(reopened?.ResumeCommand == "Write-Host history-resumed" && reopened.Agent.SessionId == "ses-history", "the reopened tab knows its session id and resume command before any report");

        var typed = false;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !typed && reopened is not null)
        {
            await Task.Delay(500);
            reopened.RequestScreen();
            await Task.Delay(300);
            typed = reopened.ScreenRows.Any(r => r.Contains("history-resumed", StringComparison.Ordinal) && !r.Contains("Write-Host", StringComparison.Ordinal));
        }

        Check(typed, "the resume command was typed into the reopened tab and ran");

        // ---- reopen an archived session next to the open tabs ----
        var archive = SessionHistory.List(AppPaths.StateRoot).FirstOrDefault();
        if (archive is null)
        {
            Check(false, "an archived session exists to reopen (the launcher seeds one)");
        }
        else
        {
            var before = window.Tabs.Count;
            var opened = window.ReopenSession(archive);
            await Task.Delay(500);
            Log($"  reopened archive {System.IO.Path.GetFileName(archive.Path)}: {opened} tab(s); tabs now {window.Tabs.Count}; labels=[{string.Join(", ", window.Tabs.Select(t => t.UserLabel ?? "-"))}]");
            Check(opened == archive.Tabs.Count && window.Tabs.Count == before + opened, "every tab of the archived session was added next to the open ones");
            Check(window.Tabs.Skip(before).All(t => archive.Tabs.Any(a => a.Label == t.UserLabel)), "the reopened tabs carry the archive's labels");
        }

        Log($"=== selftest (history) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    private static async Task RunOpenCodeResumeAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (opencode-resume) start ===");
        var started = Stopwatch.GetTimestamp();
        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        async Task<(string? SessionId, string? Source, bool Released)> RunTurnAsync(string command)
        {
            tab.SendText(command + "\r");
            string? sessionId = null, source = null;
            var sawWorking = false;
            var deadline = DateTime.UtcNow.AddSeconds(90);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(1000);
                sessionId ??= tab.Agent.SessionId;
                source ??= tab.Agent.AuthoritySource;
                sawWorking |= tab.State == AgentState.Working;
                if (source is not null && sessionId is not null && sawWorking && tab.State is AgentState.Done or AgentState.Idle)
                {
                    break;
                }
            }

            Log($"  +{Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s turn done: state={tab.State} source={source ?? "-"} session={sessionId ?? "-"} working-seen={sawWorking}");

            // The process probe notices opencode.exe is gone and releases the plugin, which clears the id.
            var releaseDeadline = DateTime.UtcNow.AddSeconds(16);
            var released = false;
            while (DateTime.UtcNow < releaseDeadline && !released)
            {
                await Task.Delay(500);
                released = tab.Agent.Authority == AgentAuthority.Detector && tab.Harness is null;
            }

            return (sessionId, source, released);
        }

        var first = await RunTurnAsync("opencode run \"Reply with exactly the word pong and nothing else.\"");
        Check(first.Source == "opencode" && first.SessionId is not null, $"first run: the plugin reported a session id ({first.SessionId ?? "-"})");
        Check(first.Released, "first run: the plugin was released once opencode.exe was gone");
        Check(tab.Agent.SessionId is null, "after release the tab holds no session id");

        if (first.SessionId is null)
        {
            Log("=== selftest (opencode-resume) result: FAILED (no session to resume) ===");
            return;
        }

        var second = await RunTurnAsync($"opencode run --session {first.SessionId} \"Reply with exactly the word pong again.\"");
        Check(second.Source == "opencode", "resumed run: the plugin reported again");
        Check(second.SessionId == first.SessionId, $"resumed run: the plugin adopted the resumed session's id without a session.created event ({second.SessionId ?? "-"})");
        Check(tab.ResumeCommand == $"opencode --session {first.SessionId}", $"the tab's resume command names that session: {tab.ResumeCommand ?? "-"}");

        var rows = await new Agents.ScreenReader().ReadRowsAsync(MainWindow.FindTerminalHwnd(tab.View));
        Log($"  screen tail: {string.Join(" ⏎ ", (rows ?? []).TakeLast(6))}");
        Log($"=== selftest (opencode-resume) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    /// <summary>
    /// Spike 4 with the real harness: <c>opencode run</c> inside the tab, the installed
    /// OverShell plugin reporting over loopback. Records when the process probe and the
    /// plugin each recognised the agent, and every state the tab went through.
    /// </summary>
    private static async Task RunOpenCodeAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest (opencode) start ===");
        var started = Stopwatch.GetTimestamp();
        var transitions = new List<string>();
        tab.StateChanged += (_, t) => transitions.Add($"+{Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s {t.From}->{t.To} ({t.Reason})");

        // A second tab so the first is unviewed: Done must stick and toasts fire.
        var second = window.AddTab(tab.Profile, activate: true);
        await Task.Delay(1500);

        var status = IntegrationInstaller.Status("opencode");
        Log($"  plugin installed={status.Installed} current={status.Current} path={status.Path}");

        tab.SendText("opencode run \"Reply with exactly the word pong and nothing else.\"\r");

        string? probeAt = null, pluginAt = null, sessionId = null;
        var sawWorking = false;
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(1000);
            var t = $"+{Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s";
            if (probeAt is null && tab.Harness == "opencode" && tab.Agent.Authority == AgentAuthority.Detector)
            {
                probeAt = t;
                Log($"  {t} process probe: harness=opencode ({tab.Agent.Explain})");
            }

            if (pluginAt is null && tab.Agent.AuthoritySource == "opencode")
            {
                pluginAt = t;
                Log($"  {t} plugin report: state={tab.State} ({tab.Agent.Explain})");
            }

            sessionId ??= tab.Agent.SessionId;
            sawWorking |= tab.State == AgentState.Working;

            if (pluginAt is not null && sawWorking && tab.State is AgentState.Done or AgentState.Idle)
            {
                break;
            }
        }

        // Give the run a moment to print its answer and the shell to come back, then long
        // enough for two process probes to notice opencode.exe is gone and release the plugin.
        await Task.Delay(4000);
        var doneBeforeRelease = tab.State == AgentState.Done;
        var releaseDeadline = DateTime.UtcNow.AddSeconds(12);
        string? releasedAt = null;
        while (DateTime.UtcNow < releaseDeadline)
        {
            await Task.Delay(500);
            if (tab.Agent.Authority == AgentAuthority.Detector)
            {
                releasedAt = $"+{Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s";
                break;
            }
        }

        Log($"  transitions: {string.Join(" | ", transitions)}");
        Log($"  final: harness={tab.Harness ?? "-"} state={tab.State} unread={tab.Unread} authority={tab.Agent.Authority}/{tab.Agent.AuthoritySource ?? "-"} session={sessionId ?? "-"} summary='{tab.Summary}' explain='{tab.Agent.Explain}'");
        Log($"  probe detected at {probeAt ?? "never"}; plugin first reported at {pluginAt ?? "never"}; released at {releasedAt ?? "never"}");
        Log($"  toasts visible: {window.Notifications?.VisibleToasts ?? -1}");

        var rows = await new Agents.ScreenReader().ReadRowsAsync(MainWindow.FindTerminalHwnd(tab.View));
        Log($"  screen tail: {string.Join(" ⏎ ", (rows ?? []).TakeLast(6))}");

        var pass = true;
        void Check(bool ok, string what)
        {
            pass &= ok;
            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        Check(pluginAt is not null, "the OpenCode plugin reported to the endpoint");
        Check(sawWorking, "the tab was Working during the run");
        Check(doneBeforeRelease, "the run ended as Done (unviewed) and a second idle did not clear it");
        Check(sessionId is not null, $"session id recorded for resume: {sessionId}");
        Check(releasedAt is not null && tab.Harness is null, "the plugin was released once opencode.exe was gone; the tab is a shell again");
        Check(tab.State == AgentState.Done && tab.Unread, "the unseen Done survived the hand-over");

        window.ActiveTab = tab;
        await Task.Delay(500);
        Check(!window.IsActive || tab.State == AgentState.Unknown, "viewing the shell tab cleared Done to Unknown");

        window.CloseTab(second);
        Log($"=== selftest (opencode) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }

    private static async Task RunAsync(MainWindow window, TerminalTab tab)
    {
        Log("=== selftest start ===");
        var failures = 0;

        void Check(bool ok, string what)
        {
            if (!ok)
            {
                failures++;
            }

            Log($"  {(ok ? "PASS" : "FAIL")}  {what}");
        }

        var transitions = new List<(AgentState To, string Reason)>();
        tab.StateChanged += (_, t) => transitions.Add((t.To, t.Reason));
        var attention = new List<AgentAttention>();
        tab.AttentionRequested += (_, a) => attention.Add(a);

        // The state root is fresh, so this is a first start: the welcome note sits above the prompt.
        await WaitForPromptAsync(tab);
        tab.RequestScreen();
        await Task.Delay(400);
        Check(MainWindow.LooksLikeWelcome(tab.ScreenRows), "first run: the welcome note (the keys, Help: Tutorial) is above the first prompt");

        // A second tab makes the first one "not viewed": Done must then stick and toasts may show.
        var second = window.AddTab(tab.Profile, activate: true);
        await Task.Delay(1500);
        Check(!ReferenceEquals(window.ActiveTab, tab), "first tab is in the background");

        // ---- 0. the body fills the host: the control's scrollbar is the themed, narrow one ----
        // The control's own ScrollBar sits beside the terminal; at WPF's default 17 DIP it is a
        // bright strip of bare backdrop next to the body (12.25). Measured here as geometry: the
        // child HWND's right edge against the host's, and the scrollbar's width and template.
        {
            var view = second.View;
            var host = window.TerminalArea;
            var scroll = WindowsTerminalSurface.FindDescendant<System.Windows.Controls.Primitives.ScrollBar>(view);
            GetWindowRect(MainWindow.FindTerminalHwnd(view), out var termRect);
            var hostRight = host.PointToScreen(new System.Windows.Point(host.ActualWidth, 0)).X;
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(view).DpiScaleX;
            var gapDip = (hostRight - termRect.Right) / dpi;
            var themed = scroll is not null && scroll.Style is not null && ReferenceEquals(scroll.Style, System.Windows.Application.Current.TryFindResource(typeof(System.Windows.Controls.Primitives.ScrollBar)));
            Log($"  body geometry: scrollbar width={scroll?.ActualWidth:F1} dip themed={themed}; gap host-right minus terminal-right = {gapDip:F1} dip (margin {TerminalTab.ViewMargin.Right} + scrollbar)");
            Check(scroll is not null && themed && scroll.ActualWidth <= 10.5, "the terminal's scrollbar wears the theme's style (10 dip, transparent track), not WPF's 17 dip default");
            Check(gapDip <= TerminalTab.ViewMargin.Right + 10.5, "the terminal body reaches to within the view margin plus the narrow scrollbar of the host's right edge");
            var icon = window.CaptionIconState;
            Log($"  caption icon: source={icon.PixelWidth}px shown={icon.ShownDip:F2} dip at scale {icon.Scale:F2}");
            Check(icon.PixelWidth > 0 && Math.Abs(icon.ShownDip * icon.Scale - icon.PixelWidth) < 0.01, "the caption shows the application icon's frame for this DPI at exactly its pixel size (crisp, not a scaled glyph)");
            Check(window.WindowStyle == System.Windows.WindowStyle.None, "the main window has no caption style: with it DWM paints the backdrop's fallback whenever it re-evaluates the window (12.25)");
            var ring = window.TerminalBodyTintThickness;
            Check(ring is null || (Math.Abs(ring.Value.Right - (TerminalTab.ViewMargin.Right + (scroll?.ActualWidth ?? 0))) < 0.5), $"the body-tint ring runs under the scrollbar column too (right {ring?.Right:F1} dip), so the column reads as body, not as bare backdrop");
        }

        // ---- 1. stream signals: title detection, OSC 9;4 progress, BEL, OSC 133, OSC 777 ----
        // One pwsh command line, so no prompt interleaves and resets the title.
        var script = string.Join("; ",
            "$e=[char]27; $a=[char]7",
            "Write-Host \"${e}]0;OC | OverShell | selftest${a}\"",          // title -> harness opencode (agent)
            "Start-Sleep -m 900",
            "Write-Host \"${e}]9;4;1;50${a}\"",                            // progress 1 -> Blocked
            "Start-Sleep -m 900",
            "Write-Host \"${e}]0;OC | OverShell | selftest${a}${e}]9;4;3;0${a}\"", // progress 3 -> Working
            "Start-Sleep -m 900",
            "Write-Host \"${e}]9;4;4;100${a}\"",                           // progress 4 -> Done (unviewed)
            "Start-Sleep -m 900",
            "Write-Host \"${e}]9;4;0;0${a}\"",                             // clear progress
            "Start-Sleep -m 900",
            "Write-Host \"${e}]777;notify;OverShell;approval needed${a}\"", // OSC 777 -> Blocked, if ConPTY forwards it
            "Start-Sleep -m 900",
            "Write-Host \"${e}]133;C${a}\"",                               // FTCS marks
            "Write-Host \"${a}\"",                                         // bare BEL
            "Start-Sleep -m 900",
            "Write-Host \"${e}]133;D;0${a}\"",
            "Write-Host selftest-signals-done");

        tab.SendText(script + "\r");
        await Task.Delay(9000);

        Log($"  transitions: {string.Join(" | ", transitions.Select(t => $"{t.To} ({t.Reason})"))}");
        Log($"  attention: {string.Join(" | ", attention.Select(a => $"{a.State}:{a.Reason}"))}");
        Log($"  now: harness={tab.Harness ?? "-"} agent={tab.IsAgent} state={tab.State} label='{tab.Label}' detail='{tab.Detail}' explain='{tab.Agent.Explain}'");

        Check(tab.Harness == "opencode", "title 'OC | …' detected the OpenCode harness");
        Check(transitions.Any(t => t.To == AgentState.Blocked && t.Reason.Contains("progress state 1")), "OSC 9;4;1 (question) -> Blocked");
        Check(transitions.Any(t => t.To == AgentState.Working && t.Reason.Contains("progress state 3")), "OSC 9;4;3 (busy) -> Working");
        Check(transitions.Any(t => t.To == AgentState.Done && t.Reason.Contains("progress state 4")), "OSC 9;4;4 (unseen) -> Done while not viewed");
        Check(attention.Any(a => a.State == AgentState.Blocked), "Blocked raised an attention event");
        Check(attention.Any(a => a.State == AgentState.Done), "Done raised an attention event");
        Log($"  OSC 777 forwarded by ConPTY: {(transitions.Any(t => t.Reason.Contains("notification")) ? "yes" : "no")}");
        Log($"  bare BEL forwarded by ConPTY: {(transitions.Any(t => t.Reason == "bell") || attention.Any(a => a.Reason == "bell") ? "yes" : "no (or state did not allow Done)")}");
        Log($"  toasts visible: {window.Notifications?.VisibleToasts ?? -1}");
        if (window.Notifications?.ToastVisual is { } toasts)
        {
            SaveVisual(toasts, "overshell-selftest-toasts.png");
        }

        if (window.FindName("TitleBarSurface") is System.Windows.FrameworkElement stripDuring)
        {
            SaveVisual(stripDuring, "overshell-selftest-tabstrip-done.png");
        }

        // ---- 2. viewing clears Done ----
        window.ActiveTab = tab;
        await Task.Delay(700);
        Log($"  after viewing: state={tab.State} unread={tab.Unread} windowActive={window.IsActive}");
        Check(!window.IsActive || tab.State != AgentState.Done, "Done clears when the tab is viewed in a focused window (or window is unfocused)");

        // ---- 3. process probe (on the fresh second tab, before any integration claims it):
        //         a descendant named like a harness turns the tab into that agent, and back. ----
        var fakeDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "overshell-selftest");
        System.IO.Directory.CreateDirectory(fakeDir);
        var fake = System.IO.Path.Combine(fakeDir, "claude.exe");
        System.IO.File.Copy(System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"), fake, overwrite: true);
        second.SendText($"& '{fake}' /c \"echo selftest-fake-claude & timeout /t 6 /nobreak > NUL\"\r");
        await Task.Delay(4500);
        Log($"  during fake claude: harness={second.Harness ?? "-"} agent={second.IsAgent} authority={second.Agent.Authority} state={second.State}");
        Check(second.Harness == "claude", "process probe found 'claude.exe' below the shell");
        await Task.Delay(5000);
        Log($"  after fake claude exited: harness={second.Harness ?? "-"} agent={second.IsAgent} state={second.State}");
        Check(second.Harness is null && !second.IsAgent, "tab is a shell again once the harness process is gone");

        // ---- 4. endpoint from inside the tab: the environment OverShell injected ----
        var seq = 100;
        var reportFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "overshell-selftest-report.json");
        tab.SendText(
            $"Set-Content -NoNewline -Path '{reportFile}' -Value ('{{\"tab\":\"' + $env:OVERSHELL_TAB_ID + '\",\"source\":\"selftest\",\"seq\":{seq},\"state\":\"blocked\",\"message\":\"from inside the tab\"}}'); " +
            $"curl.exe -s -o NUL -w \"selftest-report %{{http_code}}`n\" -X POST \"$env:OVERSHELL_ENDPOINT/v1/report?token=$env:OVERSHELL_TOKEN\" -H \"Content-Type: application/json\" --data-binary \"@{reportFile}\"\r");
        await Task.Delay(3000);
        Log($"  after report: state={tab.State} authority={tab.Agent.Authority} explain='{tab.Agent.Explain}'");
        Check(tab.Agent.Authority == AgentAuthority.Integration && tab.State == AgentState.Blocked, "POST /v1/report from the tab's environment made the integration authoritative (Blocked)");

        // ---- 5. the Copilot hook shim, verbatim from the hook file, body on stdin ----
        var hookFile = (JsonObject)Jsonc.Parse(IntegrationInstaller.CopilotHookContent(), out _)!;
        var command = (string)((JsonArray)((JsonObject)((JsonArray)((JsonObject)hookFile["hooks"]!)["agentStop"]!)[0]!)["args"]!)[2]!;
        tab.SendText($"'{{\"sessionId\":\"selftest-session\",\"timestamp\":{seq + 1}}}' | cmd.exe /d /c \"{command}\"; Write-Host selftest-hook-done\r");
        var hookDeadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < hookDeadline && tab.Agent.AuthoritySource != CopilotHookTranslator.Source)
        {
            await Task.Delay(200);
        }

        Log($"  after copilot hook: state={tab.State} authority={tab.Agent.AuthoritySource} session={tab.Agent.SessionId} harness={tab.Harness} explain='{tab.Agent.Explain}'");
        Check(tab.Agent.AuthoritySource == CopilotHookTranslator.Source, "cmd.exe + curl shim reached /v1/copilot/{tab}/agentStop");
        Check(tab.Agent.SessionId == "selftest-session", "hook payload (stdin) was parsed: sessionId recorded");
        Check(tab.Harness == "copilot", "a hook report re-labels the tab as Copilot CLI");

        // No copilot.exe runs below this shell, so two probes later the hook's authority is released.
        await Task.Delay(6500);
        Log($"  after release window: authority={tab.Agent.Authority} harness={tab.Harness ?? "-"} explain='{tab.Agent.Explain}'");
        Check(tab.Agent.Authority == AgentAuthority.Detector, "an integration with no harness process below the shell is released within two probes");

        // ---- 6. GET /v1/tabs through the endpoint (diagnostics route) ----
        var tabsPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "overshell-selftest-tabs.json");
        System.IO.File.Delete(tabsPath);
        // Child shells can rebuild TEMP from the registry; use this run's explicit path.
        tab.SendText($"curl.exe -s \"$env:OVERSHELL_ENDPOINT/v1/tabs?token=$env:OVERSHELL_TOKEN\" | Set-Content -LiteralPath '{tabsPath.Replace("'", "''", StringComparison.Ordinal)}'\r");
        await TransferUntilAsync(() =>
        {
            try { return System.IO.File.Exists(tabsPath) && System.IO.File.ReadAllText(tabsPath).Contains(second.Id, StringComparison.Ordinal); }
            catch (System.IO.IOException) { return false; }
        });
        var tabsJson = System.IO.File.Exists(tabsPath) ? System.IO.File.ReadAllText(tabsPath) : string.Empty;
        Log($"  /v1/tabs: {tabsJson.Trim()}");
        Check(tabsJson.Contains(tab.Id) && tabsJson.Contains(second.Id), "GET /v1/tabs lists both tabs");

        // ---- 7. commands & keybinding resolution (no key injection: the registry is invoked directly) ----
        Check(window.Commands.Find("tab.jumpToAttention") is not null && window.Commands.Find("palette.commands") is not null, "commands registered");
        var before = window.ActiveTab;
        window.Commands.TryExecute("tab.next");
        Check(!ReferenceEquals(before, window.ActiveTab), "tab.next switched tabs");

        // Ctrl+Tab / Ctrl+Shift+Tab (12.25): right and left along the order the strip shows -
        // groups included, so a grouped strip is walked as the eye reads it - wrapping at either
        // end. Three more tabs, the first and third put in a group: the collection holds
        // g1, after, g2, while the strip shows the ungrouped tabs first and then [g1 g2].
        {
            var g1 = window.AddTab(tab.Profile, activate: false);
            var after = window.AddTab(tab.Profile, activate: false);
            var g2 = window.AddTab(tab.Profile, activate: false);
            g1.Group = "walk";
            g2.Group = "walk";
            await Task.Delay(300);
            var order = window.DisplayOrder;
            var tail = order.Skip(order.Count - 3).ToList();
            Log($"  display order tail: {string.Join(" > ", tail.Select(t => ReferenceEquals(t, g1) ? "g1" : ReferenceEquals(t, g2) ? "g2" : ReferenceEquals(t, after) ? "after" : t.Label))}; {order.Count} tabs");
            Check(ReferenceEquals(tail[0], after) && ReferenceEquals(tail[1], g1) && ReferenceEquals(tail[2], g2), "the display order keeps a group together, as the strip draws it");
            var ctrlTab = KeySequence.TryParse("ctrl+tab", out var ct) && window.Keybindings.TryResolve(ct.First, out var ctCmd) ? ctCmd : "(unbound)";
            var ctrlShiftTab = KeySequence.TryParse("ctrl+shift+tab", out var cst) && window.Keybindings.TryResolve(cst.First, out var cstCmd) ? cstCmd : "(unbound)";
            Log($"  ctrl+tab -> {ctrlTab}; ctrl+shift+tab -> {ctrlShiftTab}");
            Check(ctrlTab == "tab.next" && ctrlShiftTab == "tab.previous", "by default Ctrl+Tab is tab.next and Ctrl+Shift+Tab is tab.previous (switcherMode inOrder)");
            window.ActiveTab = after;
            Check(window.DispatchChord(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Control) && ReferenceEquals(window.ActiveTab, g1), "Ctrl+Tab goes to the tab on the right as shown (the group's first), not the collection's next");
            Check(window.DispatchChord(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Control) && ReferenceEquals(window.ActiveTab, g2), "...and on to its group-mate");
            Check(window.DispatchChord(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Control) && ReferenceEquals(window.ActiveTab, order[0]), "...and wraps from the last tab to the first");
            Check(window.DispatchChord(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift) && ReferenceEquals(window.ActiveTab, g2), "Ctrl+Shift+Tab goes left, wrapping from the first tab to the last");
            Check(window.DispatchChord(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift) && ReferenceEquals(window.ActiveTab, g1), "...and left again, to the group's first tab");
            var n = order.Count - 1;
            if (n <= 9)
            {
                Check(window.Commands.TryExecute($"tab.switchTo.{n}") && ReferenceEquals(window.ActiveTab, g1), $"Alt+{n} means the {n}th tab as shown (the group's first), not the collection's");
            }

            window.CloseTab(g1);
            window.CloseTab(after);
            window.CloseTab(g2);
            window.ActiveTab = before is not null && window.Tabs.Contains(before) ? before : window.Tabs[0];
            await Task.Delay(200);
        }
        window.Commands.TryExecute("tab.previous");

        var tabsBefore = window.Tabs.Count;
        Check(window.DispatchChord(System.Windows.Input.Key.T, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift), "Ctrl+Shift+T resolves through keybindings.jsonc to tab.new");
        await Task.Delay(1200);
        Check(window.Tabs.Count == tabsBefore + 1, "…and opened a tab");
        Check(!window.DispatchChord(System.Windows.Input.Key.C, System.Windows.Input.ModifierKeys.Control), "Ctrl+C with no selection is not swallowed (reaches the shell)");
        var third = window.Tabs[^1];
        window.CloseTab(third);

        // ---- 8. the palette is an owned, activated window: Win32 focus must move into it and back ----
        window.ActiveTab = tab;
        await Task.Delay(300);
        var terminalHwnd = MainWindow.FindTerminalHwnd(tab.View);
        // The switch focuses the surface through the dispatcher; the round trip starts from an
        // explicit focus so that what it measures is the palette, not the switch's timing. Asked
        // twice: on a private desktop the WPF focus occasionally lands on the host while the two
        // windows are still trading activation, and the child gets it on the next ask.
        tab.Surface.Focus();
        await Task.Delay(300);
        if (ShortcutRouter.FocusedWindow() != terminalHwnd)
        {
            Log($"  focus did not reach the terminal at the first ask (0x{ShortcutRouter.FocusedWindow():X}); asking again");
            tab.Surface.Focus();
            await Task.Delay(300);
        }

        var focusBefore = ShortcutRouter.FocusedWindow();
        Log($"  focus to start with: 0x{focusBefore:X} ({WindowClass(focusBefore)}); terminal 0x{terminalHwnd:X} ({WindowClass(terminalHwnd)}); active=0x{GetActiveWindow():X} ({WindowClass(GetActiveWindow())})");
        if (!window.IsActive)
        {
            // Another application holds the foreground (the machine is in use): an owned window
            // cannot take focus and closes itself on Deactivated, by design. Not a failure of ours.
            Log("  SKIP  palette focus checks: OverShell is not the foreground window");
        }
        else
        {
            Check(focusBefore == terminalHwnd, "the terminal takes the focus when asked (Surface.Focus)");
            window.Commands.TryExecute("palette.commands");
            await Task.Delay(700);
            var palette = window.Palette;
            var focusInPalette = ShortcutRouter.FocusedWindow();
            var paletteHwnd = palette is null ? 0 : new System.Windows.Interop.WindowInteropHelper(palette).Handle;
            var paletteItems = palette?.FindName("List") is System.Windows.Controls.ListBox list ? list.Items.Count : -1;
            Log($"  palette: open={palette?.IsVisible} hwnd=0x{paletteHwnd:X} items={paletteItems} focus before=0x{focusBefore:X} in=0x{focusInPalette:X} terminal=0x{terminalHwnd:X} foreground-ours={ShortcutRouter.ForegroundIsOurs()}");
            if (palette is null)
            {
                // It opened and closed itself, and only Deactivated does that: another process took
                // the foreground for a moment (the machine is in use). Closing an owned window hands
                // activation back to the owner, so the foreground looks ours again by now.
                Log("  SKIP  palette focus checks: the palette lost activation to another process while open");
            }
            else
            {
                Check(palette is { IsVisible: true } && paletteItems > 5, "palette.commands opened with the command list");
                Check(focusInPalette != terminalHwnd && focusInPalette != 0, "Win32 focus left the terminal for the palette (owned window, not a Popup)");
                palette?.Close();
                await Task.Delay(700);
                var focusAfter = ShortcutRouter.FocusedWindow();
                Log($"  palette closed: focus after=0x{focusAfter:X} foreground-ours={ShortcutRouter.ForegroundIsOurs()} judge={CanJudgeActivation()}");
                if (CanJudgeActivation())
                {
                    Check(focusAfter == terminalHwnd, "focus returned to the terminal after the palette closed");
                }
                else
                {
                    Log("  SKIP  focus returned to the terminal after the palette closed: the foreground left us meanwhile");
                }
            }
        }

        // ---- 9. labels persist on their own saved tab ----
        window.Commands.TryExecute("tab.rename");
        await Task.Delay(500);
        Check(window.Palette is { IsVisible: true }, "tab.rename opened the prompt");
        window.Palette?.Close();
        await Task.Delay(300);
        window.RenameTab(tab, "selftest label");
        var reloaded = SessionSnapshot.Load(AppPaths.SessionFile, out _);
        Check(reloaded?.Tabs.SingleOrDefault(t => t.NamingId == tab.NamingId)?.Label == "selftest label", "label round-trips on its own saved tab");
        Check(tab.Label == "selftest label", "the tab shows the user's label");
        window.RenameTab(tab, null);

        // ---- 10. views and layouts (P1) ----
        window.Commands.TryExecute("view.herd");
        await Task.Delay(600);
        Log($"  herd: layout={window.CurrentLayout.Name} caption={window.CaptionHeight} right-panel={window.FindName("RightPanel") is System.Windows.FrameworkElement rp && rp.Visibility == System.Windows.Visibility.Visible} groups={window.Sidebar.Items.Count} rows={window.Sidebar.Items.Sum(g => g.Tabs.Count)}");
        Check(window.CurrentLayout.Name == "herd" && window.ViewId == "herd", "view.herd applied the herd layout");
        Check(window.Sidebar.IsVisible && window.Sidebar.Items.Sum(g => g.Tabs.Count) == window.Tabs.Count, "the Herd sidebar lists every tab, grouped by project");
        Check(window.Sidebar.Items.Count >= 1 && window.Sidebar.Items[0].Tabs.Count >= 1, "groups are non-empty");
        SaveVisual(window.Sidebar, "overshell-selftest-sidebar.png");

        window.Commands.TryExecute("view.herd");
        await Task.Delay(400);
        Check(window.ViewId == "terminal" && !window.SidebarVisible, "view.herd again returns to the view before it");
        window.Commands.TryExecute("view.herd");
        await Task.Delay(400);

        window.Commands.TryExecute("view.dashboard");
        await Task.Delay(1800);
        var dashboard = (System.Windows.FrameworkElement)window.FindName("Dashboard")!;
        var terminalHost = (System.Windows.FrameworkElement)window.FindName("TerminalHost")!;
        var cards = dashboard.FindName("Cards") as System.Windows.Controls.ItemsControl;
        Log($"  dashboard: visible={dashboard.IsVisible} terminal-visible={terminalHost.IsVisible} cards={cards?.Items.Count} screen-lengths=[{string.Join(", ", window.Tabs.Select(t => t.ScreenText.Length))}] watched=[{string.Join(", ", window.Tabs.Select(t => t.ScreenWatched))}]");
        Check(dashboard.IsVisible && !terminalHost.IsVisible, "view.dashboard shows the cards and hides the terminal host");
        Check(cards?.Items.Count == window.Tabs.Count, "one card per tab");
        Check(window.Tabs.All(t => t.ScreenText.Length > 0), "every card body has screen text read through UIA while the terminals are hidden");
        Check(window.ViewId == "dashboard" && window.CurrentLayout.Name == "dashboard", "dashboard view id and layout");
        SaveVisual(dashboard, "overshell-selftest-dashboard.png");

        window.Commands.TryExecute("view.zen");
        await Task.Delay(500);
        var status = (System.Windows.FrameworkElement)window.FindName("StatusBarSurface")!;
        Log($"  zen: caption={window.CaptionHeight} status-visible={status.IsVisible} strip-visible={window.Strip.IsVisible} terminal-visible={terminalHost.IsVisible}");
        Check(window.CaptionHeight < 40 && !status.IsVisible && !window.Strip.IsVisible && terminalHost.IsVisible, "view.zen hides tabs and status and slims the caption");

        // Zen is a toggle, by its key and by name in the palette: "focus" and "zen" list it
        // before the cursor commands and the layout of the same name.
        window.Commands.TryExecute("view.zen");
        await Task.Delay(400);
        Check(window.ViewId == "dashboard" && dashboard.IsVisible, "view.zen again leaves Zen for the view it was entered from");
        foreach (var (query, expected) in new[] { ("focus", "zen"), ("zen", "dashboard") })
        {
            window.Commands.TryExecute("palette.commands");
            await Task.Delay(200);
            var palette = window.Palette!;
            ProfileInput(palette).Text = ">" + query;
            var top = ProfileRows(palette).FirstOrDefault()?.Title;
            ProfileKey(palette, System.Windows.Input.Key.Return);
            var toggled = await TransferUntilAsync(() => window.Palette is null && window.ViewId == expected);
            Check(top == "View: Zen" && toggled, $"the palette lists View: Zen first for '{query}' (top: {top}) and Enter toggles it (view: {window.ViewId})");
        }

        window.Commands.TryExecute("view.zen");
        await Task.Delay(400);
        window.Commands.TryExecute("view.toggle");
        await Task.Delay(400);
        Check(window.ViewId == "dashboard", "view.toggle returns to the previous view");

        window.Commands.TryExecute("view.terminal");
        await Task.Delay(700);
        Log($"  terminal: layout={window.CurrentLayout.Name} caption={window.CaptionHeight} strip-in-caption={window.Strip.Parent is System.Windows.Controls.ContentControl { Name: "CaptionTabsHost" }} focus=0x{ShortcutRouter.FocusedWindow():X} ({WindowClass(ShortcutRouter.FocusedWindow())}) terminal=0x{MainWindow.FindTerminalHwnd(window.ActiveTab!.View):X} active=0x{GetActiveWindow():X} ({WindowClass(GetActiveWindow())})");
        Check(window.CurrentLayout.Name == "top" && window.CaptionHeight == (double)window.FindResource("Metrics.CaptionHeight") && window.Strip.Parent is System.Windows.Controls.ContentControl, "view.terminal restores the compact top layout with the strip in the caption");
        Check(!window.IsActive || ShortcutRouter.FocusedWindow() == MainWindow.FindTerminalHwnd(window.ActiveTab!.View), "focus is back in the terminal (when the window is foreground)");
        Check(window.Tabs.All(t => !t.ScreenWatched), "screen watching stops when no view needs it");

        // Every preset, applied and rendered: placements are asserted, the pictures are evidence.
        var windowRoot = (System.Windows.FrameworkElement)window.FindName("WindowRoot")!;
        var bottomBar = (System.Windows.FrameworkElement)window.FindName("BottomBar")!;
        var leftHost = (System.Windows.FrameworkElement)window.FindName("LeftPanel")!;
        var rightHost = (System.Windows.FrameworkElement)window.FindName("RightPanel")!;
        foreach (var preset in new[] { "bottom", "left-rail", "left-list", "right-list", "herd", "zen", "top" })
        {
            Check(window.ApplyLayoutByName(preset), $"layout preset '{preset}' exists");
            await Task.Delay(350);
            var layout = window.CurrentLayout;
            Log($"  layout {preset}: tabs={layout.Tabs.Placement}/{layout.Tabs.EffectiveStyle} strip-parent={window.Strip.Parent?.GetType().Name} strip-width={window.Strip.Width} bottom={bottomBar.IsVisible} left={leftHost.IsVisible} right={rightHost.IsVisible} sidebar={window.Sidebar.IsVisible} status={status.IsVisible} caption={window.CaptionHeight}");
            SaveVisual(windowRoot, $"overshell-selftest-layout-{preset}.png");
        }

        Check(window.CurrentLayout.Name == "top" && window.Strip.Parent is System.Windows.Controls.ContentControl { Name: "CaptionTabsHost" }, "the cycle ends back on the top preset");

        // Views and layouts are toggles: a chain unwinds instead of bouncing between the last
        // two, Terminal is home, and a layout again gives the view back its own.
        window.Commands.TryExecute("view.herd");
        window.Commands.TryExecute("view.zen");
        window.Commands.TryExecute("view.zen");
        var afterZen = window.ViewId;
        window.Commands.TryExecute("view.herd");
        await Task.Delay(400);
        Check(afterZen == "herd" && window.ViewId == "terminal", $"Zen then Herd, each run again, unwind to where they started (zen → {afterZen}, herd → {window.ViewId})");
        window.Commands.TryExecute("view.terminal");
        Check(window.ViewId == "terminal", "Terminal is home: its command again stays");
        window.Commands.TryExecute("view.dashboard");
        window.Commands.TryExecute("view.dashboard");
        await Task.Delay(400);
        Check(window.ViewId == "terminal" && !dashboard.IsVisible && terminalHost.IsVisible, "view.dashboard again returns to the view before it");

        window.Commands.TryExecute("layout.zen");
        await Task.Delay(300);
        var overridden = window.CurrentLayout.Name;
        window.Commands.TryExecute("layout.zen");
        await Task.Delay(300);
        Check(overridden == "zen" && window.CurrentLayout.Name == "top" && window.Strip.Parent is System.Windows.Controls.ContentControl { Name: "CaptionTabsHost" },
            $"layout.zen again gives the terminal view back its own layout ({overridden} → {window.CurrentLayout.Name})");
        window.Commands.TryExecute("layout.top");
        Check(window.CurrentLayout.Name == "top", "...and the command for its own layout leaves it as it is");

        // ---- 11. layouts through configuration: a user layout file, hot-reloaded ----
        var configRoot = OverShell.Core.AppPaths.ConfigRoot;
        var tempConfig = configRoot.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase);
        if (!tempConfig)
        {
            Log($"  SKIP  hot-reload checks: OVERSHELL_CONFIG_DIR is not under %TEMP% ({configRoot}); not touching real configuration");
        }
        else
        {
            System.IO.Directory.CreateDirectory(OverShell.Core.AppPaths.LayoutsDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(OverShell.Core.AppPaths.LayoutsDir, "top.jsonc"),
                """{ "description": "selftest override", "tabs": { "placement": "left", "style": "list", "width": 210 }, "sidebar": { "placement": "right", "width": 260 } }""");
            System.IO.File.WriteAllText(OverShell.Core.AppPaths.KeybindingsFile, """[ { "keys": "ctrl+alt+9", "command": "tab.new" }, { "keys": "ctrl+shift+t", "command": "unbound" } ]""");
            await Task.Delay(1500);

            var leftPanel = (System.Windows.FrameworkElement)window.FindName("LeftPanel")!;
            Log($"  after reload: layout={window.CurrentLayout.Name} tabs={window.CurrentLayout.Tabs.Placement}/{window.CurrentLayout.Tabs.EffectiveStyle} width={window.Strip.Width} left-visible={leftPanel.IsVisible} sidebar-visible={window.Sidebar.IsVisible} caption={window.CaptionHeight}");
            Check(window.CurrentLayout.Tabs.Placement == OverShell.Core.Layout.TabsPlacement.Left && leftPanel.IsVisible && Math.Abs(window.Strip.Width - 210) < 0.5, "a user layouts\\top.jsonc was picked up and applied live: tab list on the left");
            Check(window.Sidebar.IsVisible && window.CurrentLayout.Sidebar.Placement == OverShell.Core.Layout.SidePlacement.Right, "…with the sidebar on the right");
            Check(window.CaptionHeight < 40, "…and a slim caption, since the strip left it");

            var tabsBeforeReload = window.Tabs.Count;
            Check(window.DispatchChord(System.Windows.Input.Key.D9, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt), "a reloaded keybindings.jsonc binds Ctrl+Alt+9 to tab.new");
            await Task.Delay(1000);
            Check(window.Tabs.Count == tabsBeforeReload + 1, "…and it opened a tab");
            Check(!window.DispatchChord(System.Windows.Input.Key.T, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift), "…and \"unbound\" removed Ctrl+Shift+T");
            window.CloseTab(window.Tabs[^1]);

            System.IO.File.Delete(System.IO.Path.Combine(OverShell.Core.AppPaths.LayoutsDir, "top.jsonc"));
            System.IO.File.Delete(OverShell.Core.AppPaths.KeybindingsFile);
            await Task.Delay(1500);
            Log($"  after removing overrides: layout tabs={window.CurrentLayout.Tabs.Placement} caption={window.CaptionHeight}");
            Check(window.CurrentLayout.Tabs.Placement == OverShell.Core.Layout.TabsPlacement.Top && window.CaptionHeight == (double)window.FindResource("Metrics.CaptionHeight"), "deleting the override restores the compact preset live");
            Check(window.DispatchChord(System.Windows.Input.Key.T, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift), "…and Ctrl+Shift+T is bound again");
            await Task.Delay(800);
            window.CloseTab(window.Tabs[^1]);
        }

        // ---- 12. git decoration: a tab that starts in a repository shows its branch ----
        var repo = OverShell.Core.Git.GitRepository.FindRoot(AppContext.BaseDirectory) ?? "W:\\Github\\OverShell";
        if (System.IO.Directory.Exists(System.IO.Path.Combine(repo, ".git")) || System.IO.File.Exists(System.IO.Path.Combine(repo, ".git")))
        {
            // The shell in this profile emits no OSC 9;9 / OSC 7, so `cd` would not be seen; a
            // profile starting in the repository exercises the same path from the first heartbeat.
            var repoTab = window.AddTab(tab.Profile with { StartingDirectory = repo }, activate: false);
            var gitDeadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < gitDeadline && repoTab.Branch is null)
            {
                await Task.Delay(250);
            }

            Log($"  git: cwd='{repoTab.WorkingDirectory}' root='{repoTab.GitRoot}' branch='{repoTab.Branch}' project='{repoTab.Project}' detail='{repoTab.SidebarDetail}' header='{repoTab.ProjectAndBranch}'");
            Check(repoTab.Branch == OverShell.Core.Git.GitRepository.ReadBranch(repo), "a tab in a repository shows the branch from .git/HEAD");
            Check(repoTab.ProjectAndBranch.EndsWith(repoTab.Branch ?? "?", StringComparison.Ordinal), "ProjectAndBranch carries it for cards and the sidebar");
            Check(repoTab.Project == new System.IO.DirectoryInfo(repo).Name, "the project is the repository's directory name");
            window.CloseTab(repoTab);
        }
        else
        {
            Log($"  SKIP  git checks: no repository found from {AppContext.BaseDirectory}");
        }

        // ---- 13. P2: prompt bar, groups, explain, protocol handoff, skin, Claude shim ----
        window.ActiveTab = second;
        await Task.Delay(300);
        window.Commands.TryExecute("prompt.toggle");
        await Task.Delay(400);
        Check(window.PromptBarView.IsVisible, "prompt.toggle shows the prompt bar");
        window.PromptBarView.Text = "Write-Host selftest-prompt-ok";
        window.PromptBarView.SelectedTarget = Chrome.PromptTarget.Active;
        window.PromptBarView.Send();
        await Task.Delay(1500);
        second.RequestScreen();
        await Task.Delay(400);
        Log($"  prompt: history={window.PromptBarView.History.Count} rows={string.Join(" | ", second.ScreenRows.TakeLast(5).Select(Escape))}");
        Check(second.ScreenRows.Any(r => r.Trim() == "selftest-prompt-ok"), "the prompt bar sent the text to the active tab and it ran");
        Check(window.PromptBarView.History.Count == 1, "the prompt is in the history");

        var sent = window.SendPrompt("Write-Host selftest-broadcast", Chrome.PromptTarget.All);
        await Task.Delay(1800);
        tab.RequestScreen();
        second.RequestScreen();
        await Task.Delay(500);
        Check(sent == window.Tabs.Count(t => t.IsRunning) && tab.ScreenRows.Any(r => r.Trim() == "selftest-broadcast") && second.ScreenRows.Any(r => r.Trim() == "selftest-broadcast"), "broadcast reached every tab");

        window.Commands.TryExecute("prompt.toggle");
        await Task.Delay(300);
        Check(!window.PromptBarView.IsVisible, "prompt.toggle hides the prompt bar again");

        window.SetGroup(second, "selftest group");
        await Task.Delay(300);
        var groups = window.Strip.Items.Items.Groups;
        Log($"  groups: second.Group='{second.Group}' view groups={groups?.Count} names=[{string.Join(", ", (groups is null ? [] : groups.OfType<System.Windows.Data.CollectionViewGroup>().Select(g => g.Name?.ToString() ?? "(none)")))}]");
        Check(second.Group == "selftest group" && groups is { Count: 2 }, "a grouped tab gets its own header group in the strip");
        var before2 = window.Tabs.IndexOf(second);
        window.Commands.TryExecute("tab.moveLeft");
        await Task.Delay(200);
        Log($"  move: {before2} -> {window.Tabs.IndexOf(second)} group now '{second.Group}'");
        Check(window.Tabs.IndexOf(second) == before2 - 1 && second.Group == tab.Group, "moving a tab onto another's place adopts that tab's group");
        window.Commands.TryExecute("tab.moveRight");
        await Task.Delay(200);
        window.SetGroup(second, null);

        window.ActiveTab = tab;
        await Task.Delay(300);
        window.Commands.TryExecute("tab.explain");
        await Task.Delay(700);
        var explain = window.Explain;
        Log($"  explain: open={explain?.IsVisible} text={(explain?.Text.Length ?? 0)} chars foreground-ours={ShortcutRouter.ForegroundIsOurs()}");
        if (explain is null)
        {
            Log("  SKIP  explain checks: the panel lost activation to another process while open");
        }
        else
        {
            Check(explain is { IsVisible: true } && explain.Text.Contains("authority", StringComparison.Ordinal) && explain.Text.Contains(tab.Agent.Explain, StringComparison.Ordinal), "tab.explain opens the evidence panel with the current explanation");
            Check(explain is not null && explain.Text.Contains("transitions", StringComparison.Ordinal), "…including the transition history");
        }

        explain?.Close();
        await Task.Delay(300);

        // A second OverShell process with an overshell:// URL must hand it to us and exit.
        window.ActiveTab = tab;
        await Task.Delay(200);
        var handoff = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, OverShell.Core.Integrations.ProtocolRequest.FocusUrl(second.Id)) { UseShellExecute = false });
        var handoffExited = handoff is not null && handoff.WaitForExit(8000);
        await Task.Delay(800);
        Log($"  handoff: second process exited={handoffExited} code={(handoffExited ? handoff!.ExitCode : -1)} active={window.ActiveTab?.Id} wanted={second.Id}");
        Check(handoffExited && handoff!.ExitCode == 0, "the second instance handed over and exited 0");
        Check(ReferenceEquals(window.ActiveTab, second), "overshell://focus/<tab> switched to that tab in the running window");

        if (tempConfig)
        {
            // Merged into whatever settings.jsonc holds and put back after, so the check means the
            // same under a seeded configuration (a style or palette run) as under the defaults.
            var settingsBefore = System.IO.File.Exists(OverShell.Core.AppPaths.SettingsFile) ? System.IO.File.ReadAllText(OverShell.Core.AppPaths.SettingsFile) : null;
            string WithSkin(string skin) => Jsonc.Serialize(Jsonc.Merge(Jsonc.Parse(settingsBefore ?? "{}", out _), Jsonc.Parse($$"""{ "skin": {{skin}} }""", out _)));
            var accent = (System.Windows.Media.SolidColorBrush)System.Windows.Application.Current.FindResource("Accent.Base");
            var original = accent.Color;
            System.IO.Directory.CreateDirectory(OverShell.Core.AppPaths.SkinsDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(OverShell.Core.AppPaths.SkinsDir, "selftest.xaml"),
                """<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"><SolidColorBrush x:Key="Accent.Base" Color="#FF00FF00" /></ResourceDictionary>""");
            System.IO.File.WriteAllText(OverShell.Core.AppPaths.SettingsFile, WithSkin("\"selftest\""));
            await Task.Delay(1500);
            Log($"  skin: Accent.Base {original} -> {accent.Color} (skin '{Chrome.SkinLoader.CurrentName}')");
            Check(accent.Color == System.Windows.Media.Color.FromArgb(0xFF, 0x00, 0xFF, 0x00), "a skin named in settings.jsonc recoloured a theme brush live");
            System.IO.File.WriteAllText(OverShell.Core.AppPaths.SettingsFile, WithSkin("null"));
            await Task.Delay(1500);
            Check(accent.Color == original, "removing the skin restores the original colour");
            if (settingsBefore is null) System.IO.File.Delete(OverShell.Core.AppPaths.SettingsFile); else System.IO.File.WriteAllText(OverShell.Core.AppPaths.SettingsFile, settingsBefore);
            await Task.Delay(800);
        }

        // The Claude shim, verbatim: the same cmd.exe + curl line the installer writes.
        var claudeCommand = IntegrationInstaller.ShimCommand("claude", "Notification");
        tab.SendText($"'{{\"session_id\":\"claude-selftest\",\"hook_event_name\":\"Notification\",\"notification_type\":\"permission_prompt\",\"message\":\"Claude needs your permission\"}}' | cmd.exe /d /c \"{claudeCommand}\"\r");
        var claudeDeadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < claudeDeadline && tab.Agent.AuthoritySource != ClaudeHookTranslator.Source)
        {
            await Task.Delay(200);
        }

        Log($"  claude hook: authority={tab.Agent.AuthoritySource} state={tab.State} harness={tab.Harness} session={tab.Agent.SessionId} explain='{tab.Agent.Explain}'");
        Check(tab.Agent.AuthoritySource == ClaudeHookTranslator.Source && tab.State == AgentState.Blocked && tab.Harness == "claude", "the Claude shim reached /v1/claude/{tab}/Notification and blocked the tab");
        Check(tab.Agent.SessionId == "claude-selftest", "Claude's session_id was recorded");

        // ---- 14. P3: Codex notify shim, native toast, tear-off ----
        // The Codex shim exactly as installed (script from the embedded resource, JSON as the
        // last argument), with the second tab's integration environment.
        var codexScript = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "overshell-selftest-codex-notify.ps1");
        System.IO.File.WriteAllText(codexScript, IntegrationInstaller.CodexScriptContent());
        window.ActiveTab = second;
        await Task.Delay(300);
        var codexJson = "{\"type\":\"agent-turn-complete\",\"thread-id\":\"thr-selftest\",\"turn-id\":\"t1\",\"cwd\":\"C:\\\\x\",\"input-messages\":[\"hi\"],\"last-assistant-message\":\"All done here.\"}";
        // Codex starts a native process with argv, not through an interactive shell's
        // quoting/line editor. Exercise that same boundary and preserve embedded JSON.
        var codexStart = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", codexScript, codexJson }) codexStart.ArgumentList.Add(argument);
        foreach (var pair in window.Endpoint!.EnvironmentFor(second.Id)) codexStart.Environment[pair.Key] = pair.Value;
        using var codexProcess = Process.Start(codexStart)!;
        var codexOutput = codexProcess.StandardOutput.ReadToEndAsync();
        var codexError = codexProcess.StandardError.ReadToEndAsync();
        try { await codexProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
        catch (TimeoutException)
        {
            codexProcess.Kill(entireProcessTree: true);
            await codexProcess.WaitForExitAsync();
            throw;
        }
        Log($"  codex process: exit={codexProcess.ExitCode} stdout='{await codexOutput}' stderr='{await codexError}'");
        var codexDeadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < codexDeadline && second.Agent.SessionId != "thr-selftest")
        {
            await Task.Delay(250);
        }

        Log($"  codex notify: session={second.Agent.SessionId} state={second.State} authority={second.Agent.Authority} harness={second.Harness} summary='{second.Summary}' resume='{second.ResumeCommand}' explain='{second.Agent.Explain}'");
        Check(second.Agent.SessionId == "thr-selftest" && second.Harness == "codex", "the Codex notify script posted the turn-complete payload and the tab became a Codex agent");
        Check(second.Agent.Authority == AgentAuthority.Detector, "…without taking authority (advisory)");
        Check(second.ResumeCommand == "codex resume thr-selftest" && second.Summary == "All done here.", "…recording the thread for resume and the last message as the summary");
        System.IO.File.Delete(codexScript);

        // The native toast sink: WinRT through hand-written COM. The shell's history is read
        // back by Windows PowerShell (which can call WinRT) after the run, in the run script.
        var toastResult = Notifications.NativeToast.Show("OverShell self-test", "toast sink check", "you can dismiss this", OverShell.Core.Integrations.ProtocolRequest.FocusUrl(tab.Id), "overshell-selftest", "overshell", silent: true);
        Log($"  toast: {(toastResult ?? "shown")}");
        Check(toastResult is null, "the native toast was accepted by the notification platform");

        // Tear-off: the live surface moves to a second window and back — same HWND, session alive.
        window.ActiveTab = tab;
        await Task.Delay(300);
        var hwndBefore = second.TerminalHwnd;
        var tearOff = window.Detach(second);
        await Task.Delay(800);
        var tearOffHwnd = tearOff is null ? 0 : new System.Windows.Interop.WindowInteropHelper(tearOff).Handle;
        Log($"  detach: window=0x{tearOffHwnd:X} visible={tearOff?.IsVisible} detached={second.Detached} view-parent={second.View.Parent?.GetType().Name} hwnd before=0x{hwndBefore:X} after=0x{second.TerminalHwnd:X} main-active={window.ActiveTab?.Id} tabs={window.Tabs.Count}");
        Check(tearOff is { IsVisible: true } && second.Detached && !ReferenceEquals(second.View.Parent, window.FindName("TerminalHost")), "tab.detach moved the surface into its own window");
        Check(second.TerminalHwnd == hwndBefore && second.IsRunning, "same terminal HWND, session alive");
        Check(window.Tabs.Contains(second) && ReferenceEquals(window.ActiveTab, tab), "the tab stays in the collection; the main window shows its neighbour");

        second.SendText("Write-Host selftest-tearoff-ok\r");
        await Task.Delay(1500);
        second.RequestScreen();
        await Task.Delay(400);
        Check(second.ScreenRows.Any(r => r.Trim() == "selftest-tearoff-ok"), "output written in the tear-off shows on its screen (UIA reads the moved HWND)");

        window.Attach(second);
        await Task.Delay(600);
        Log($"  attach: detached={second.Detached} view-parent={second.View.Parent?.GetType().Name} tear-offs={window.TearOffs.Count} active={window.ActiveTab?.Id} hwnd=0x{second.TerminalHwnd:X}");
        Check(!second.Detached && ReferenceEquals(second.View.Parent, window.FindName("TerminalHost")) && window.TearOffs.Count == 0, "tab.attach brought the surface back and closed the window");
        Check(ReferenceEquals(window.ActiveTab, second) && second.TerminalHwnd == hwndBefore && second.IsRunning, "…active again, same HWND, still alive");

        window.CloseTab(second);
        await Task.Delay(300);
        Check(window.Tabs.Count == 1, "closed the second tab");

        // Leave the palette open for a moment so a screenshot can catch it, and record its
        // layout: the content border plus its shadow margin must equal the window height,
        // or the last row is being clipped.
        window.Commands.TryExecute("palette.tabs");
        await Task.Delay(1500);
        if (window.Palette is { } open)
        {
            var border = (System.Windows.Controls.Border)open.Content;
            var listBox = open.FindName("List") as System.Windows.Controls.ListBox;
            Log($"  palette.tabs layout: window={open.ActualWidth:F0}x{open.ActualHeight:F0} border={border.ActualHeight:F0}+{border.Margin.Top + border.Margin.Bottom:F0} list={listBox?.ActualHeight:F0} items={listBox?.Items.Count}");
            Check(Math.Abs(border.ActualHeight + border.Margin.Top + border.Margin.Bottom - open.ActualHeight) < 1, "palette window height matches its content");
            SaveVisual(border, "overshell-selftest-palette.png");
        }

        if (window.FindName("TitleBarSurface") is System.Windows.FrameworkElement strip)
        {
            SaveVisual(strip, "overshell-selftest-tabstrip.png");
        }

        await Task.Delay(1500);
        window.Palette?.Close();

        try
        {
            System.IO.Directory.Delete(fakeDir, recursive: true);
        }
        catch (System.IO.IOException)
        {
            // Still exiting; the next run overwrites it anyway.
        }

        Log($"=== selftest result: {(failures == 0 ? "ALL PASS" : $"{failures} FAILED")} ===");
    }

    /// <summary>Non-ASCII made visible, for log lines a console may mangle.</summary>
    private static string Escape(string s) => string.Concat(s.Select(c => c < 0x7F ? c.ToString() : $"\\u{(int)c:X4}"));

    internal static void CaptureHostUpgrade(System.Windows.Window window, string stage)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) || OnInputDesktop) return;
        window.Dispatcher.BeginInvoke(() =>
        {
            if (window.IsVisible && window.Content is System.Windows.FrameworkElement body &&
                VisualTreeHelper.GetParent(body) is System.Windows.FrameworkElement root)
                SaveVisual(root, $"host-upgrade-{stage}.png", window.Background);
        }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// Renders a WPF element exactly as laid out (no DWM shadow, no other windows on top) to <c>%TEMP%</c>.
    /// <paramref name="background"/> is painted first: the system backdrop a translucent chrome sits on
    /// is not part of a WPF render, and without it that chrome comes out over nothing.
    /// </summary>
    private static void SaveVisual(System.Windows.FrameworkElement element, string fileName, System.Windows.Media.Brush? background = null)
    {
        try
        {
            if (RenderVisual(element, background) is not { } bitmap)
            {
                Log($"  visual {fileName}: nothing to render ({element.ActualWidth:F0}x{element.ActualHeight:F0})");
                return;
            }

            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), fileName);
            using var stream = System.IO.File.Create(path);
            encoder.Save(stream);
            Log($"  visual saved: {path} ({Math.Ceiling(element.ActualWidth)}x{Math.Ceiling(element.ActualHeight)})");
        }
        catch (Exception e)
        {
            Log($"  visual {fileName} failed: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>The bitmap <see cref="SaveVisual"/> writes, at the element's DPI; null when it has no size.</summary>
    private static System.Windows.Media.Imaging.RenderTargetBitmap? RenderVisual(System.Windows.FrameworkElement element, System.Windows.Media.Brush? background = null)
    {
        var width = (int)Math.Ceiling(element.ActualWidth);
        var height = (int)Math.Ceiling(element.ActualHeight);
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(element);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(width * dpi.DpiScaleX), (int)(height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);

        // Through a VisualBrush, so an element laid out away from its parent's origin lands at 0,0.
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Auto bounds include overflowing descendants and can squeeze a whole
            // scroll extent into the capture. Use the actual viewport in local DIPs.
            var bounds = new System.Windows.Rect(0, 0, width, height);
            if (background is not null)
            {
                dc.DrawRectangle(background, null, bounds);
            }

            dc.DrawRectangle(new System.Windows.Media.VisualBrush(element)
            {
                ViewboxUnits = System.Windows.Media.BrushMappingMode.Absolute,
                Viewbox = bounds,
                Stretch = System.Windows.Media.Stretch.Fill,
            }, null, bounds);
        }

        bitmap.Render(visual);
        return bitmap;
    }

    // One line a harness can parse, whatever mode ran: the result lines above are per mode and
    // say nothing about what was skipped. Counted from the PASS/FAIL/SKIP lines as they are logged.
    private static int _passed, _failed, _skipped;

    /// <summary>A note from elsewhere in the app for the self-test log (a swallowed exception, say); nothing when no mode runs.</summary>
    internal static void Note(string message)
    {
        if (Enabled)
        {
            Log("  note: " + message);
        }
    }

    private static void Log(string message)
    {
        if (message.StartsWith("  PASS", StringComparison.Ordinal))
        {
            _passed++;
        }
        else if (message.StartsWith("  FAIL", StringComparison.Ordinal))
        {
            _failed++;
        }
        else if (message.StartsWith("  SKIP", StringComparison.Ordinal))
        {
            _skipped++;
        }

        try
        {
            System.IO.File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}");
        }
        catch
        {
            // Diagnostics only.
        }
    }
}
