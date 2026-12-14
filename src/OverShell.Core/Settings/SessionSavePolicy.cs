namespace OverShell.Core.Settings;

/// <summary>What a session save does with one tab.</summary>
public enum TabSave
{
    /// <summary>Not saved: a tab kept out of restores (a scratch terminal), or one whose program its user ended.</summary>
    Skip,

    /// <summary>Saved as it is now.</summary>
    Now,

    /// <summary>Saved as it was while its program ran: Windows ended the program, not the user.</summary>
    AsBeforeExit,
}

/// <summary>What a save knows about one tab's program.</summary>
/// <param name="Restore">The tab takes part in restores (its lifetime says so).</param>
/// <param name="HasStarted">The program was started.</param>
/// <param name="IsRunning">The program is still running.</param>
/// <param name="IsOneShot">A one-shot command whose output the tab keeps after it ends.</param>
/// <param name="ExitCode">The program's exit code, once it has ended.</param>
/// <param name="ExitedWhileWindowsEnding">Whether Windows was signing out when the window noticed the exit; null until it has.</param>
public readonly record struct TabSaveFacts(bool Restore, bool HasStarted, bool IsRunning, bool IsOneShot, int? ExitCode, bool? ExitedWhileWindowsEnding);

/// <summary>
/// Which tabs a session save keeps (DESIGN.md §12.31). A tab whose program ended stays in the
/// window, dead, until it is closed, and is not saved: its user ended that shell, and the next
/// start should not bring it back. Windows signing out or restarting is the exception. It ends
/// every console program first - with <see cref="EndedByWindowsExitCode"/>, before the window
/// is asked to close, and without asking at all when the restart is forced - so the saves made
/// in between found no tab worth keeping, and the next start restored nothing. Those tabs are
/// saved as they were before their programs ended: directory, label, agent, session id.
/// </summary>
public static class SessionSavePolicy
{
    /// <summary>
    /// DBG_TERMINATE_PROCESS (0x40010004): the exit code of a program Windows ends as the user
    /// signs out or the machine restarts. Every tab of a real forced restart reported it; a
    /// debugger stopping a process gives it too.
    /// </summary>
    public const int EndedByWindowsExitCode = 0x40010004;

    /// <summary>True when an ended program was ended by Windows signing out rather than by its user.</summary>
    public static bool EndedByWindows(int? exitCode, bool windowsEnding) => exitCode == EndedByWindowsExitCode || windowsEnding;

    /// <summary>
    /// The decision for one tab. <paramref name="windowsEndingNow"/> - Windows is signing out as
    /// the save is made - stands in for an exit the window has not noticed yet: the process is
    /// gone a moment before the window hears of it.
    /// </summary>
    public static TabSave For(TabSaveFacts tab, bool windowsEndingNow)
    {
        if (!tab.Restore)
        {
            return TabSave.Skip;
        }

        if (tab.IsRunning || !tab.HasStarted || tab.IsOneShot)
        {
            return TabSave.Now;
        }

        return EndedByWindows(tab.ExitCode, tab.ExitedWhileWindowsEnding ?? windowsEndingNow) ? TabSave.AsBeforeExit : TabSave.Skip;
    }
}
