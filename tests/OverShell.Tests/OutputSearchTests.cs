using OverShell.Core.Search;
using OverShell.Core.Tabs;
using Xunit;

namespace OverShell.Tests;

public sealed class OutputSearchTests
{
    [Fact]
    public void Pattern_hits_refer_to_the_exact_source_selection_including_repeated_text_and_unicode()
    {
        OutputSource[] sources = [new("a", "Twin", "𐐀 ok 123\r\nError 123\r\nmore", false), new("b", "Twin", "error 456", true)];
        var result = OutputSearch.Find(sources, @"^error \d+", false, true);
        Assert.Equal(["a", "b"], result.Hits.Select(h => h.Source.Id));
        Assert.Equal(["Error 123", "error 456"], result.Hits.Select(h => h.Source.Text.Substring(h.Index, h.Length)));
        Assert.Equal("Error 123", result.Hits[0].Preview);
        Assert.Single(OutputSearch.Find(sources, "error", true, false).Hits);
        Assert.Empty(OutputSearch.Find(sources, @"\d+", true, false).Hits);
    }

    [Fact]
    public void Untrusted_or_stale_queries_are_bounded()
    {
        OutputSource[] text = [new("id", "Log", new string('x', 100000), false)];
        Assert.NotNull(OutputSearch.Find(text, "[", false, true).Problem);
        Assert.NotNull(OutputSearch.Find(text, @"(x)\1", false, true).Problem);
        Assert.Empty(OutputSearch.Find(text, "^", false, true).Hits);
        Assert.True(OutputSearch.Find(text, "x", false, true).Limited);
        Assert.Equal(OutputSearch.Limit, OutputSearch.Find(text, "x", false, false).Hits.Length);
        Assert.Throws<OperationCanceledException>(() => OutputSearch.Find(text, "x", false, true, new(true)));
    }

    [Fact]
    public void Command_blocks_are_size_bounded_remove_closed_tabs_and_keep_the_failure_tail_intact()
    {
        var history = new CommandJournal();
        for (var i = 0; i < 300; i++) history.Add("a", "shell", "A", DateTimeOffset.Now, TimeSpan.Zero, 0, $"test {i}", "ok");
        Assert.Equal(CommandJournal.MaxEntries, history.Count);
        Assert.Equal("test 299", history.Items.First().Command);
        history.Forget("a");
        Assert.Empty(history.Items);
        var text = "🐟" + new string('x', CommandJournal.MaxOutput - 2) + "!";
        for (var i = 0; i < 60; i++) history.Add("b", "tests", "B", DateTimeOffset.Now, TimeSpan.FromSeconds(7), 17, "test", text);
        Assert.True(history.Items.Sum(i => i.Output.Length) <= CommandJournal.MaxText);
        var last = history.Items.First();
        Assert.True(last.Clipped && last.Failed);
        Assert.Equal('x', last.Output[0]);
        Assert.Contains("Exit: 17", last.Question);
        Assert.EndsWith("!", last.Question);
    }
}
