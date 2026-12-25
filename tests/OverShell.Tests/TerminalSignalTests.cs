using OverShell.App.Terminal;
using Xunit;

namespace OverShell.Tests;

public class TerminalSignalTests
{
    private static List<TerminalSignal> Feed(params string[] chunks)
    {
        var stream = new TerminalStreamState();
        var signals = new List<TerminalSignal>();
        stream.Signal += signals.Add;
        foreach (var chunk in chunks) stream.Observe(chunk);
        return signals;
    }

    [Theory]
    [InlineData(6000, 4096)]
    [InlineData(20000, 16384)]
    [InlineData(60000, 4096)]
    public void A_fragmented_clipboard_write_never_rings_the_bell(int size, int step)
    {
        var text = "\x1b]52;c;" + new string('A', size) + "\a\x1b]133;A\a";
        var signal = Assert.Single(Feed(text.Chunk(step).Select(c => new string(c)).ToArray()));
        Assert.Equal(TerminalSignalKind.PromptMark, signal.Kind);
    }

    [Fact]
    public void Long_notifications_preserve_order_with_real_bells_and_split_terminators()
    {
        var text = new string('N', 3000);
        var signals = Feed("\a\x1b]777;notify;Title;" + text[..2500], text[2500..] + "\a\a\x1b]9;next\x1b", "\\");
        Assert.Equal([TerminalSignalKind.Bell, TerminalSignalKind.Notification, TerminalSignalKind.Bell, TerminalSignalKind.Notification],
            signals.Select(s => s.Kind));
        Assert.Equal(text, signals[1].Body);
        Assert.Equal("next", signals[3].Body);
    }

    [Fact]
    public void Kitty_queries_and_cancelled_notifications_do_not_raise_attention()
    {
        Assert.Empty(Feed("\x1b]99;i=probe:p=?;query\a\x1b]777;notify;T;unfinished\x18"));
    }

    [Fact]
    public void Styling_and_arbitrary_chunk_boundaries_do_not_break_an_osc_8_label()
    {
        var stream = new TerminalStreamState();
        foreach (var c in "\x1b]8;id=1;https://example.org\x1b\\go \x1b[32mhere\x1b[0m\x1b]8;;\a") stream.Observe(c.ToString());
        Assert.Equal("https://example.org", stream.FindOsc8Link("go here", 3)?.Url);
    }
}
