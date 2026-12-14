using System.Diagnostics;
using System.IO;
using OverShell.App.Terminal.ConPty;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Integrations;
using OverShell.Core.Search;
using OverShell.Core.Settings;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    /// <summary>
    /// A restart Windows forces (§12.31), across two processes. <c>signout1</c>: four shells - an
    /// agent at work, a plain one, one its user ends, one that ends while Windows is signing out.
    /// The first two are ended the way Windows ends programs at a sign-out (TerminateProcess with
    /// DBG_TERMINATE_PROCESS); the session file must keep all but the one its user ended, the agent
    /// as it was before, and so must the sign-out's own save when WM_QUERYENDSESSION arrives after
    /// the shells are gone. The launcher then kills the process, as Windows would
    /// (<c>-End kill</c>). <c>signout2</c> (<c>-KeepState</c>): the next start restores them and
    /// resumes the agent.
    /// </summary>
    private static async Task RunSignOutAsync(MainWindow window, TerminalTab first)
    {
        Log($"=== selftest ({Mode}) start ===");
        var pass = true;
        void Check(bool ok, string what) { pass &= ok; Log($"  {(ok ? "PASS" : "FAIL")}  {what}"); }

        if (Mode == "signout1")
        {
            var agent = first;
            await WaitForPromptAsync(agent);
            agent.UserLabel = "signout agent";
            agent.ApplyReport(new IntegrationReport(agent.Id, "selftest", 1, AgentState.Working, "selftest", "working", null, "ses-signout", "Write-Host signout-resumed", Release: false));
            var shell = window.AddTab(first.Profile, activate: false);
            var leaver = window.AddTab(first.Profile, activate: false);
            var late = window.AddTab(first.Profile, activate: false);
            shell.UserLabel = "signout shell";
            leaver.UserLabel = "user exits";
            late.UserLabel = "ended while signing out";
            foreach (var tab in new[] { shell, leaver, late })
            {
                await WaitForPromptAsync(tab);
            }

            await Task.Delay(2600); // a periodic save with all four, the agent at work
            var running = SessionSnapshot.Load(AppPaths.SessionFile, out _);
            Check(running is { CloseReason: null, Tabs.Count: 4 } && running.Tabs.Single(t => t.Label == "signout agent") is { AgentRunning: true, SessionId: "ses-signout" },
                "while running, the file has the four tabs and the agent at work");

            // ---- the user ends one shell: not kept, as before ----
            leaver.SendText("exit\r");
            Check(await TransferUntilAsync(() => leaver.HasStarted && !leaver.IsRunning), "the user's 'exit' ended its shell");
            await Task.Delay(2600);
            var afterExit = SessionSnapshot.Load(AppPaths.SessionFile, out _);
            Log($"  after exit: code={leaver.ExitCode} tabs=[{string.Join(", ", afterExit?.Tabs.Select(t => t.Label) ?? [])}]");
            Check(afterExit?.Tabs.Count == 3 && afterExit.Tabs.All(t => t.Label != "user exits"), "a shell its user ended is not kept in the session");

            // ---- Windows ends two shells: kept as they were ----
            Check(EndLikeWindows(agent) && EndLikeWindows(shell), "two shells ended with TerminateProcess(DBG_TERMINATE_PROCESS), as a sign-out ends them");
            Check(await TransferUntilAsync(() => !agent.IsRunning && !shell.IsRunning), "both tabs saw their programs end");
            await Task.Delay(2600);
            var ended = SessionSnapshot.Load(AppPaths.SessionFile, out _);
            var savedAgent = ended?.Tabs.SingleOrDefault(t => t.Label == "signout agent");
            Log($"  ended: agent code={agent.ExitCode} state={agent.State} shell code={shell.ExitCode}; file tabs=[{string.Join(", ", ended?.Tabs.Select(t => $"{t.Label}{(t.AgentRunning ? "*" : string.Empty)}") ?? [])}]");
            Check(agent.ExitCode == SessionSavePolicy.EndedByWindowsExitCode && shell.ExitCode == SessionSavePolicy.EndedByWindowsExitCode && agent.State == AgentState.Exited,
                "the tabs report Windows' exit code and read Exited");
            Check(ended is { CloseReason: null, Tabs.Count: 3 } && ended.Tabs.Any(t => t.Label == "signout shell") && ended.Tabs.All(t => t.Label != "user exits"),
                "the file keeps the tabs Windows ended - and still not the one its user ended");
            Check(savedAgent is { AgentRunning: true, SessionId: "ses-signout", ResumeCommand: "Write-Host signout-resumed", Harness: "selftest" },
                "the agent is saved as it was before: running, with its session and resume command");

            // ---- an exit while Windows is signing out: kept too ----
            var signingOut = MainWindow.WindowsSigningOut;
            MainWindow.WindowsSigningOut = () => true;
            try
            {
                late.SendText("exit\r");
                Check(await TransferUntilAsync(() => late.HasStarted && !late.IsRunning), "a shell ended while Windows signs out (SM_SHUTTINGDOWN, stood in for)");
                await Task.Delay(2600);
                var signedOut = SessionSnapshot.Load(AppPaths.SessionFile, out _);
                Log($"  while signing out: late code={late.ExitCode}; file tabs=[{string.Join(", ", signedOut?.Tabs.Select(t => t.Label) ?? [])}]");
                Check(signedOut?.Tabs.Count == 3 && signedOut.Tabs.Any(t => t.Label == "ended while signing out") && signedOut.Tabs.All(t => t.Label != "user exits"),
                    "a program that ends during the sign-out is kept; the one its user ended before it is not");

                // ---- the sign-out's own save, after the shells are gone ----
                var cancelled = false;
                System.Windows.Application.Current.SessionEnding += (_, e) => { e.Cancel = true; cancelled = true; };
                var sent = SendQueryEndSession(window);
                await Task.Delay(300);
                var closing = SessionSnapshot.Load(AppPaths.SessionFile, out _);
                var archive = SessionHistory.List(AppPaths.StateRoot).FirstOrDefault();
                Log($"  WM_QUERYENDSESSION [{string.Join(", ", sent)}] cancelled={cancelled}: file closeReason={closing?.CloseReason} tabs={closing?.Tabs.Count}; archive {Path.GetFileName(archive?.Path)} tabs={archive?.Tabs.Count}");
                Check(cancelled && closing is { CloseReason: SessionCloseReason.SessionEnding, Tabs.Count: 3 } && closing.Tabs.Single(t => t.Label == "signout agent").AgentRunning,
                    "the sign-out's save, made after its shells died, still carries them, the agent running");
                Check(archive is { CloseReason: SessionCloseReason.SessionEnding, Tabs.Count: 3 }, "and archived them in the session history");
            }
            finally
            {
                MainWindow.WindowsSigningOut = signingOut;
            }

            Log("  the launcher ends the process now, as Windows would (-End kill)");
        }
        else
        {
            var labels = window.Tabs.Select(t => t.UserLabel ?? "-").ToList();
            Log($"  restored={window.RestoredSession} previous={window.PreviousSession?.CloseReason} tabs=[{string.Join(", ", labels)}]");
            Check(window.RestoredSession && window.PreviousSession is { CloseReason: SessionCloseReason.SessionEnding },
                "the next start restored the session Windows ended");
            Check(labels.Count == 3 && labels.Contains("signout agent") && labels.Contains("signout shell") && labels.Contains("ended while signing out") && !labels.Contains("user exits"),
                "its tabs came back - not the one its user had ended");

            await Task.Delay(1500);
            var note = ((System.Windows.Controls.TextBlock)window.FindName("TxtMessage")!).Text;
            Log($"  status: '{note}'");
            Check(note.StartsWith("Restored 3 tabs after Windows signed out or restarted", StringComparison.Ordinal), "the status bar says Windows ended the last session");

            var agent = window.Tabs.Single(t => t.UserLabel == "signout agent");
            Check(agent.SessionId == "ses-signout" && agent.ResumeCommand == "Write-Host signout-resumed", "the agent tab was seeded with its session id and resume command");
            var typed = false;
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && !typed)
            {
                await Task.Delay(500);
                agent.RequestScreen();
                await Task.Delay(300);
                typed = agent.ScreenRows.Any(r => r.Contains("signout-resumed", StringComparison.Ordinal) && !r.Contains("Write-Host", StringComparison.Ordinal));
            }

            Log($"  agent screen tail: {string.Join(" ⏎ ", agent.ScreenRows.TakeLast(4))}");
            Check(typed, "the agent was resumed: its resume command typed and run");
            Check(agent.RestoreNote?.Contains("typed `Write-Host signout-resumed`", StringComparison.Ordinal) == true, "its restore note says how it came back");
        }

        Log($"=== selftest ({Mode}) result: {(pass ? "ALL PASS" : "FAILED")} ===");

        // What Windows does to every console program as the user signs out.
        static bool EndLikeWindows(TerminalTab tab)
        {
            if (tab.Session.ProcessId is not { } pid)
            {
                return false;
            }

            try
            {
                using var process = Process.GetProcessById(pid);
                return ConPtyNative.TerminateProcess(process.SafeHandle, unchecked((uint)SessionSavePolicy.EndedByWindowsExitCode));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Log($"  could not end [{tab.Id}]: {e.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// The autosaves of a lost run and of an older one, and the live file that lost run left: it
    /// ended with Windows and came back empty - what §12.31 is about. An autosave nine days old
    /// waits to be let go by the first autosave written.
    /// </summary>
    private static void SeedAutosaves(DateTimeOffset now)
    {
        // Naming ids are hex (TabLabels.IsNamingId); a tab opened from one of these keeps it.
        var lostRun = now.AddHours(-2);
        Write(now.AddDays(-9), now.AddDays(-9).AddHours(-1), new SavedTab { Label = "nine days old", WorkingDirectory = @"C:\" });
        Write(now.AddHours(-3), now.AddHours(-5), new SavedTab { Label = "older one", WorkingDirectory = @"C:\", NamingId = "0d000000000000000000000000000001" }, new SavedTab { Label = "older two", WorkingDirectory = @"C:\Windows", NamingId = "0d000000000000000000000000000002" });
        Write(now.AddMinutes(-40), lostRun,
            new SavedTab { Label = "lost agent", WorkingDirectory = @"C:\", NamingId = "1a000000000000000000000000000001", Harness = "selftest", AgentRunning = true, SessionId = "ses-autosave", ResumeCommand = "Write-Host autosave-resumed" },
            new SavedTab { Label = "lost shell", WorkingDirectory = @"C:\Windows", NamingId = "1a000000000000000000000000000002" },
            new SavedTab { Label = "lost third", WorkingDirectory = @"C:\Windows\System32", NamingId = "1a000000000000000000000000000003" });
        new SessionSnapshot { StartedAt = lostRun, SavedAt = now.AddMinutes(-5), CloseReason = SessionCloseReason.SessionEnding, Tabs = [] }
            .Save(AppPaths.SessionFile, out _);

        static void Write(DateTimeOffset savedAt, DateTimeOffset startedAt, params SavedTab[] tabs)
        {
            var snapshot = new SessionSnapshot { StartedAt = startedAt, SavedAt = savedAt, Tabs = [.. tabs] };
            if (SessionAutosaves.Write(AppPaths.StateRoot, snapshot, keepDays: 30, out var error) is null)
            {
                Log($"  seed: autosave not written ({error ?? "same tabs as the newest"})");
            }
        }
    }

    /// <summary>
    /// Autosaves (§12.31): the start points at the lost run's autosave; the picker lists them
    /// newest first with their tabs in the preview; one tab, then the rest, open from it, the agent
    /// resumed; history points at them; writing skips repeats and lets an old one go; the
    /// heartbeat writes one by itself; <c>overshell://autosaves/&lt;stem&gt;</c> opens one.
    /// </summary>
    private static async Task RunAutosavesAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (autosaves) start ===");
        var pass = true;
        void Check(bool ok, string what) { pass &= ok; Log($"  {(ok ? "PASS" : "FAIL")}  {what}"); }

        // ---- the start: nothing to restore, and it says where the tabs are ----
        await Task.Delay(1500);
        var seeded = SessionAutosaves.List(AppPaths.StateRoot);
        var lost = seeded.First(a => a.Tabs.Count == 3);
        var older = seeded.First(a => a.Tabs.Count == 2);
        var note = ((System.Windows.Controls.TextBlock)window.FindName("TxtMessage")!).Text;
        Log($"  start: restored={window.RestoredSession} tabs={window.Tabs.Count} previous={window.PreviousSession?.CloseReason}/{window.PreviousSession?.Tabs.Count} autosaves={seeded.Count}; status '{note}'");
        Check(!window.RestoredSession && window.Tabs.Count == 1, "the last session came back empty: nothing restored, one default tab");
        Check(note.Contains($"autosave from {lost.SavedAt.ToLocalTime():HH:mm} has 3 tabs", StringComparison.Ordinal) && note.Contains("Session autosaves", StringComparison.Ordinal),
            "the status bar points at the lost run's autosave");

        // ---- the picker ----
        var items = window.BuildAutosaveItems(PaletteQuery.Parse(string.Empty));
        Log($"  picker: {string.Join(" | ", items.Select(i => $"{i.Title} [{i.Detail}]"))}");
        Check(items.Count == 3 && items.All(i => i.Title.StartsWith("Autosave ", StringComparison.Ordinal)) && items[0].Detail!.StartsWith("3 tabs", StringComparison.Ordinal) && items[1].Detail!.StartsWith("2 tabs", StringComparison.Ordinal),
            "the picker lists the autosaves newest first with their tab summaries");
        var preview = items[0].Preview?.Invoke() ?? string.Empty;
        Log($"  preview: {preview.Replace(Environment.NewLine, " ⏎ ")}");
        Check(new[] { "lost agent", "lost shell", "lost third" }.All(n => preview.Contains(n, StringComparison.Ordinal)) && preview.Contains("● lost agent", StringComparison.Ordinal),
            "the preview lists its tabs, the agent marked");
        Check(items[0].AlternateInvoke is not null, "each autosave has an alternate action: choose which tabs");
        var filtered = window.BuildAutosaveItems(PaletteQuery.Parse("lost agent"));
        Check(filtered.Count == 1 && filtered[0].Detail!.StartsWith("3 tabs", StringComparison.Ordinal), "typing a tab's name finds the autosave that has it");

        window.Commands.TryExecute("session.autosaves");
        await Task.Delay(600);
        var picker = window.Palette;
        var shown = picker?.FindName("List") is System.Windows.Controls.ListBox list ? list.Items.Count : -1;
        if (picker is null || !CanJudgeActivation())
        {
            Log("  SKIP  session.autosaves opened the picker: it lost activation to another process while open");
        }
        else
        {
            Check(picker.IsVisible && shown == items.Count, "session.autosaves opened the picker with those rows");
        }

        picker?.Close();
        await Task.Delay(300);

        // ---- choose tabs: one, then the ones not open ----
        var rows = window.BuildSessionTabItems(lost, PaletteQuery.Parse(string.Empty));
        Log($"  tabs: {string.Join(" | ", rows.Select(i => $"{i.Title} [{i.Detail}]"))}");
        Check(rows.Count == 4 && rows[0].Title == "Open all 3 tabs" && rows.Any(r => r.Title == "lost agent" && r.Detail!.Contains("was running", StringComparison.Ordinal) && r.Detail.Contains(@"C:\", StringComparison.Ordinal)),
            "choosing lists 'Open all 3 tabs' and each tab with its directory and agent");
        rows.Single(r => r.Title == "lost shell").Invoke();
        await Task.Delay(500);
        var reopened = window.Tabs.LastOrDefault(t => t.UserLabel == "lost shell");
        Log($"  one tab: tabs={window.Tabs.Count} note='{reopened?.RestoreNote}'");
        Check(window.Tabs.Count == 2 && reopened is not null && ReferenceEquals(window.ActiveTab, reopened), "one tab opened from the autosave, in front");
        Check(reopened?.RestoreNote?.StartsWith($"restored from {lost.SavedAt.ToLocalTime():HH:mm}", StringComparison.Ordinal) == true, "its restore note names the autosave's time");

        rows = window.BuildSessionTabItems(lost, PaletteQuery.Parse(string.Empty));
        Check(rows[0].Title == "Open the 2 tabs not open now" && rows.Single(r => r.Title == "lost shell").Detail!.Contains("open now", StringComparison.Ordinal),
            "then it offers the two not open now, and marks the one that is");
        rows[0].Invoke();
        await Task.Delay(500);
        var agent = window.Tabs.SingleOrDefault(t => t.UserLabel == "lost agent");
        Check(window.Tabs.Count == 4 && agent is not null && window.Tabs.Any(t => t.UserLabel == "lost third"), "the other two opened");
        var typed = false;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (agent is not null && DateTime.UtcNow < deadline && !typed)
        {
            await Task.Delay(500);
            agent.RequestScreen();
            await Task.Delay(300);
            typed = agent.ScreenRows.Any(r => r.Contains("autosave-resumed", StringComparison.Ordinal) && !r.Contains("Write-Host", StringComparison.Ordinal));
        }

        Check(typed && agent?.SessionId == "ses-autosave", "the agent from the autosave resumed: seeded with its session, resume command typed and run");

        // ---- history points at them ----
        var history = window.BuildHistoryItems(PaletteQuery.Parse(string.Empty));
        Check(history.Any(i => i.Title == "Session autosaves" && i.Detail!.StartsWith("3 copies", StringComparison.Ordinal)), "Session history has a 'Session autosaves' row");

        // ---- writing ----
        var written = window.AutosaveNow();
        var afterWrite = SessionAutosaves.List(AppPaths.StateRoot);
        Log($"  written: {Path.GetFileName(written)}; autosaves now [{string.Join(", ", afterWrite.Select(a => $"{Path.GetFileName(a.Path)}: {a.Tabs.Count}"))}]");
        Check(written is not null && afterWrite.Count == 3 && afterWrite[0].Tabs.Count == 4 && afterWrite.All(a => a.Tabs.All(t => t.Label != "nine days old")),
            "an autosave of these four tabs was written, and the nine-day-old one let go");
        Check(window.AutosaveNow() is null, "the same tabs again are not written twice");
        Check(window.BuildAutosaveItems(PaletteQuery.Parse(string.Empty))[0].Title.EndsWith(" · this run", StringComparison.Ordinal), "this run's autosaves say so");
        Check(SessionHistory.List(AppPaths.StateRoot).All(a => !a.Path.Contains("autosaves", StringComparison.OrdinalIgnoreCase)), "autosaves stay out of the archive list");

        first.UserLabel = "renamed for the heartbeat";
        window.AutosaveSoon();
        Check(await TransferUntilAsync(() => SessionAutosaves.List(AppPaths.StateRoot).FirstOrDefault()?.Tabs.Any(t => t.Label == "renamed for the heartbeat") == true),
            "the heartbeat wrote an autosave by itself once it was due, off the UI thread");

        // ---- overshell://autosaves/<stem> ----
        var before = window.Tabs.Count;
        window.HandleArguments([ProtocolRequest.AutosavesUrl(Path.GetFileNameWithoutExtension(older.Path))]);
        await Task.Delay(800);
        Check(window.Tabs.Count == before + 2 && window.Tabs.Any(t => t.UserLabel == "older two"), "overshell://autosaves/<stem> opened that autosave's two tabs");

        Log($"=== selftest (autosaves) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }
}
