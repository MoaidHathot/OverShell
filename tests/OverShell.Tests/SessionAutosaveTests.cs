using OverShell.Core.Integrations;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

/// <summary>§12.31: which tabs a save keeps when Windows ends their programs.</summary>
public class SessionSavePolicyTests
{
    private static TabSaveFacts Exited(int? code, bool? whileEnding) => new(Restore: true, HasStarted: true, IsRunning: false, IsOneShot: false, code, whileEnding);

    [Fact]
    public void The_exit_code_of_a_real_forced_restart_is_the_one_windows_ends_programs_with()
    {
        // Every tab of the restart in the herd log: "process exited with code 1073807364".
        Assert.Equal(1073807364, SessionSavePolicy.EndedByWindowsExitCode);
        Assert.True(SessionSavePolicy.EndedByWindows(1073807364, windowsEnding: false));
        Assert.False(SessionSavePolicy.EndedByWindows(0, windowsEnding: false));
        Assert.False(SessionSavePolicy.EndedByWindows(null, windowsEnding: false));
        Assert.True(SessionSavePolicy.EndedByWindows(0, windowsEnding: true));
    }

    [Fact]
    public void Live_tabs_are_saved_as_they_are_and_tabs_out_of_restores_never()
    {
        Assert.Equal(TabSave.Now, SessionSavePolicy.For(new(true, HasStarted: true, IsRunning: true, IsOneShot: false, null, null), windowsEndingNow: false));
        Assert.Equal(TabSave.Now, SessionSavePolicy.For(new(true, HasStarted: false, IsRunning: false, IsOneShot: false, null, null), windowsEndingNow: false));
        Assert.Equal(TabSave.Now, SessionSavePolicy.For(new(true, HasStarted: true, IsRunning: false, IsOneShot: true, 0, false), windowsEndingNow: false));
        Assert.Equal(TabSave.Now, SessionSavePolicy.For(new(true, HasStarted: true, IsRunning: true, IsOneShot: false, null, null), windowsEndingNow: true));

        Assert.Equal(TabSave.Skip, SessionSavePolicy.For(new(Restore: false, true, true, false, null, null), windowsEndingNow: false));
        Assert.Equal(TabSave.Skip, SessionSavePolicy.For(new(Restore: false, true, false, false, SessionSavePolicy.EndedByWindowsExitCode, true), windowsEndingNow: true));
    }

    [Fact]
    public void A_shell_its_user_ended_is_not_saved_as_before()
    {
        Assert.Equal(TabSave.Skip, SessionSavePolicy.For(Exited(0, whileEnding: false), windowsEndingNow: false));
        Assert.Equal(TabSave.Skip, SessionSavePolicy.For(Exited(1, whileEnding: false), windowsEndingNow: false));

        // Ended before the sign-out began: still the user's doing, even when a later save runs during it.
        Assert.Equal(TabSave.Skip, SessionSavePolicy.For(Exited(0, whileEnding: false), windowsEndingNow: true));
    }

    [Fact]
    public void A_program_windows_ended_is_saved_as_it_was_before()
    {
        // The exit code alone says it, noticed or not, signing out or not (a forced restart may never ask).
        Assert.Equal(TabSave.AsBeforeExit, SessionSavePolicy.For(Exited(SessionSavePolicy.EndedByWindowsExitCode, whileEnding: false), windowsEndingNow: false));
        Assert.Equal(TabSave.AsBeforeExit, SessionSavePolicy.For(Exited(SessionSavePolicy.EndedByWindowsExitCode, whileEnding: null), windowsEndingNow: false));

        // Any exit noticed while Windows was signing out.
        Assert.Equal(TabSave.AsBeforeExit, SessionSavePolicy.For(Exited(0, whileEnding: true), windowsEndingNow: false));

        // An exit the window has not noticed yet is judged by the moment of the save.
        Assert.Equal(TabSave.AsBeforeExit, SessionSavePolicy.For(Exited(0, whileEnding: null), windowsEndingNow: true));
        Assert.Equal(TabSave.Skip, SessionSavePolicy.For(Exited(0, whileEnding: null), windowsEndingNow: false));
    }
}

/// <summary>§12.31: autosaves - written when the tabs changed, listed apart from the archives, thinned with age.</summary>
public class SessionAutosavesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 16, 0, 0, TimeSpan.FromHours(2));

    private static SessionSnapshot Session(DateTimeOffset at, params string[] dirs) => new()
    {
        StartedAt = T0.AddHours(-30),
        SavedAt = at,
        Tabs = dirs.Select(d => new SavedTab { ProfileId = "{p}", WorkingDirectory = d }).ToList(),
        RecentlyClosed = [new SavedTab { ProfileId = "{p}", Label = "closed earlier" }],
    };

    private static ArchivedSession At(DateTimeOffset at) => new($"{at:yyyyMMdd-HHmmss}.json", at, null, true, null, [new SavedTab()]);

    [Fact]
    public void Writes_a_copy_of_the_tabs_apart_from_the_archives()
    {
        var root = Directory.CreateTempSubdirectory("overshell-autosaves");
        try
        {
            var path = SessionAutosaves.Write(root.FullName, Session(T0, @"C:\a", @"C:\b"), keepDays: 7, out var error);
            Assert.Null(error);
            Assert.NotNull(path);
            Assert.Equal(SessionAutosaves.Directory(root.FullName), Path.GetDirectoryName(path));
            Assert.Equal(Path.Combine(root.FullName, "sessions", "autosaves"), SessionAutosaves.Directory(root.FullName));
            Assert.False(File.Exists(path + ".tmp"));

            var listed = Assert.Single(SessionAutosaves.List(root.FullName));
            Assert.Equal(2, listed.Tabs.Count);
            Assert.Equal(T0.AddHours(-30), listed.StartedAt);
            var copy = SessionSnapshot.Load(path, out _)!;
            Assert.Empty(copy.RecentlyClosed);
            Assert.Null(copy.CloseReason);

            // Archives and autosaves do not see each other: the archive list is the folder above.
            Assert.Empty(SessionHistory.List(root.FullName));
            var archive = new SessionSnapshot { SavedAt = T0, CloseReason = SessionCloseReason.Closed, Tabs = [new SavedTab { ProfileId = "{p}", WorkingDirectory = @"C:\archived" }] };
            Assert.NotNull(SessionHistory.Archive(root.FullName, archive, out _));
            Assert.Single(SessionHistory.List(root.FullName));
            Assert.Single(SessionAutosaves.List(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Nothing_is_written_without_tabs_or_when_the_tabs_are_the_newest_autosaves()
    {
        var root = Directory.CreateTempSubdirectory("overshell-autosaves");
        try
        {
            Assert.Null(SessionAutosaves.Write(root.FullName, Session(T0), 7, out var error));
            Assert.Null(error);
            Assert.False(Directory.Exists(SessionAutosaves.Directory(root.FullName)));

            Assert.NotNull(SessionAutosaves.Write(root.FullName, Session(T0, @"C:\a"), 7, out _));
            Assert.Null(SessionAutosaves.Write(root.FullName, Session(T0.AddMinutes(10), @"C:\a"), 7, out error));
            Assert.Null(error);

            // A different tab set is new; two in the same second get distinct names.
            var second = SessionAutosaves.Write(root.FullName, Session(T0, @"C:\a", @"C:\b"), 7, out _);
            Assert.NotNull(second);
            Assert.EndsWith("-2.json", second);
            Assert.Equal(2, SessionAutosaves.List(root.FullName).Count);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Every_autosave_of_the_last_hour_stays_then_one_an_hour_for_a_day_then_one_a_day()
    {
        var keptHour = At(T0.AddMinutes(-70));            // 14:50
        var sameHour = At(T0.AddMinutes(-100));           // 14:20, older in the same hour
        var sameDay = At(T0.AddHours(-30));               // yesterday 10:00, after yesterday 15:00
        var tooOld = At(T0.AddDays(-8).AddHours(-4));     // eight days back
        var autosaves = new[]
        {
            At(T0.AddMinutes(-5)), At(T0.AddMinutes(-30)), At(T0.AddMinutes(-50)),
            keptHour, sameHour, At(T0.AddMinutes(-175)),
            At(T0.AddHours(-16.5)), At(T0.AddHours(-20)),
            At(T0.AddHours(-25)), sameDay,
            At(T0.AddDays(-4).AddHours(-7)),
            tooOld,
        };

        var expired = SessionAutosaves.Expired(autosaves, T0, keepDays: 7);
        Assert.Equal([sameHour, sameDay, tooOld], expired.OrderByDescending(a => a.SavedAt));

        // One day kept: nothing older than a day survives.
        var oneDay = SessionAutosaves.Expired(autosaves, T0, keepDays: 1);
        Assert.Equal(5, oneDay.Count);
        Assert.All(oneDay, a => Assert.True(a == sameHour || T0 - a.SavedAt >= TimeSpan.FromDays(1)));

        // Nonsense keeps a day rather than nothing.
        Assert.Equal(oneDay, SessionAutosaves.Expired(autosaves, T0, keepDays: 0));
    }

    [Fact]
    public void Writing_lets_the_expired_ones_go()
    {
        var root = Directory.CreateTempSubdirectory("overshell-autosaves");
        try
        {
            Assert.NotNull(SessionAutosaves.Write(root.FullName, Session(T0.AddDays(-9), @"C:\old"), 7, out _));
            Assert.NotNull(SessionAutosaves.Write(root.FullName, Session(T0.AddMinutes(-20), @"C:\recent"), 7, out _));
            Assert.NotNull(SessionAutosaves.Write(root.FullName, Session(T0, @"C:\now"), 7, out _));

            var left = SessionAutosaves.List(root.FullName);
            Assert.Equal([@"C:\now", @"C:\recent"], left.Select(a => a.Tabs[0].WorkingDirectory));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_settings_default_to_ten_minutes_and_a_week_and_say_when_they_are_wrong()
    {
        var defaults = AppSettings.LoadDefaults();
        Assert.Equal(10, defaults.Session.AutosaveMinutes);
        Assert.Equal(7, defaults.Session.AutosaveDays);
        Assert.Empty(defaults.Problems);

        var file = Path.Combine(Directory.CreateTempSubdirectory("overshell-autosave-settings").FullName, "settings.jsonc");
        try
        {
            File.WriteAllText(file, """{ "session": { "autosaveMinutes": -1, "autosaveDays": 0 } }""");
            var wrong = AppSettings.Load(file);
            Assert.Contains(wrong.Problems, p => p.StartsWith("session.autosaveMinutes", StringComparison.Ordinal));
            Assert.Contains(wrong.Problems, p => p.StartsWith("session.autosaveDays", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Fact]
    public void Protocol_urls_for_autosaves_parse()
    {
        var picker = ProtocolRequest.Parse(ProtocolRequest.AutosavesUrl())!;
        Assert.Equal(ProtocolAction.Autosaves, picker.Action);
        Assert.Null(picker.Target);

        var one = ProtocolRequest.Parse(ProtocolRequest.AutosavesUrl("20261214-160528"))!;
        Assert.Equal(ProtocolAction.Autosaves, one.Action);
        Assert.Equal("20261214-160528", one.Target);
        Assert.Equal("overshell://autosaves/20261214-160528", ProtocolRequest.AutosavesUrl("20261214-160528"));
    }
}
