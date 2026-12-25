using OverShell.App.Terminal;
using Xunit;

namespace OverShell.Tests;

public class ShellCommandsTests
{
    [Fact]
    public void Paste_review_is_sensitive_to_control_characters_line_breaks_and_the_current_program()
    {
        Assert.Null(Core.Input.TerminalPaste.Warning("echo ready", false));
        Assert.Null(Core.Input.TerminalPaste.Warning("two\r\nlines", true));
        Assert.NotNull(Core.Input.TerminalPaste.Warning("echo ready\r", false));
        Assert.NotNull(Core.Input.TerminalPaste.Warning("\u001b[201~", true));
        Assert.NotNull(Core.Input.TerminalPaste.Warning(new string('x', 5200), true));
        Assert.Equal("[201~abc", Core.Input.TerminalPaste.Encode("\u001b[201~a\u009bb\u007fc", false));
    }

    [Fact]
    public void Encrypted_recovery_keeps_bounded_scrollback_and_refuses_corrupt_data()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Root, "screens.json");
        var protector = new App.Hosting.WindowsShelf();
        var tail = Core.Settings.SessionScreens.Trim(Enumerable.Range(0, 301).Select(i => "secret-row-" + i).ToArray(), 200);
        var snapshot = new Core.Settings.SessionScreens { Tabs = { ["a"] = new() { Rows = tail } } };
        Assert.True(snapshot.Save(path, out _, protector));
        Assert.DoesNotContain("secret-row-", File.ReadAllText(path));
        var recovered = Core.Settings.SessionScreens.Load(path, out _, protector)!.Tabs["a"].Rows;
        Assert.Equal("secret-row-101", recovered.First());
        Assert.Equal("secret-row-300", recovered.Last());
        File.WriteAllText(path, """{"protected":"bad envelope"}""");
        Assert.Null(Core.Settings.SessionScreens.Load(path, out var error, protector));
        Assert.NotNull(error);
    }

    private sealed class TempFolder : IDisposable
    {
        internal string Root { get; } = Directory.CreateTempSubdirectory().FullName;
        public void Dispose() => Directory.Delete(Root, true);
    }

    [Fact]
    public void Fragmented_marks_keep_exit_code_and_do_not_complete_from_bells_or_empty_prompts()
    {
        var stream = new TerminalStreamState();
        var tracker = new ShellCommands();
        var results = new List<ShellResult>();
        tracker.Finished += results.Add;
        stream.Signal += signal => { if (signal.Kind == TerminalSignalKind.PromptMark) tracker.Mark(signal); };
        foreach (var c in "\x1b]133;B\a\x1b]133;D;0\a\x1b]133;A\a\x1b]133;B\a\x1b]133;C\a\afoo\x1b]133;D;17\x1b\\\x1b]133;A\a\x1b]133;B\a") stream.Observe(c.ToString());
        Assert.Equal(17, Assert.Single(results).ExitCode);
        Assert.True(tracker.Ready);
        tracker.Owner = Guid.NewGuid();
        tracker.TakeBack();
        Assert.False(tracker.Ready);
        Assert.Equal(Guid.Empty, tracker.Owner);
    }

    [Fact]
    public void A_new_prompt_without_a_finish_interrupts_the_wait()
    {
        var tracker = new ShellCommands();
        var count = 0;
        tracker.Interrupted += () => count++;
        tracker.Finished += _ => Assert.Fail("No fabricated result");
        foreach (var c in "ABCABD") tracker.Mark(new(TerminalSignalKind.PromptMark, DateTimeOffset.Now, Mark: c));
        Assert.Equal(1, count);
    }
}
