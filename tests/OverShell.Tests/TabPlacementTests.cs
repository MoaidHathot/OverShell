using System.Text.Json;
using System.Text.Json.Nodes;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;
using Xunit;

namespace OverShell.Tests;

public class TabPlacementTests
{
    private static string Insert(TabSlot[] source, TabInsertion at)
    {
        var next = source.ToList();
        next.Insert(at.Index, new("X", at.Group));
        return string.Concat(TabPlacement.Display(next, x => x.Group).Select(x => x.Id));
    }

    [Theory]
    [InlineData("start", "XABCDEF")]
    [InlineData("beforeCurrent", "ABXCDEF")]
    [InlineData("afterCurrent", "ABCXDEF")]
    [InlineData("groupStart", "AXBCDEF")]
    [InlineData("groupEnd", "ABCDEXF")]
    [InlineData("projectEnd", "ABCDXEF")]
    [InlineData("end", "ABCDEFX")]
    public void Placement_matches_the_visual_picker_even_when_the_source_is_interleaved(string strategy, string expected)
    {
        TabSlot[] tabs = [new("A", "notes"), new("B", "work"), new("F"), new("C", "work", @"D:\app"), new("D", "work", @"D:\app"), new("E", "work", @"E:\app")];
        Assert.Equal(expected, Insert(tabs, TabPlacement.Resolve(tabs, "C", new(strategy), projectRoot: @"d:\APP\")));
        Assert.Equal(expected.IndexOf('X'), TabPlacement.PreviewIndex(strategy));
        Assert.Equal(new TabInsertion(0, null), TabPlacement.Resolve([], null, new(strategy)));
    }

    [Fact]
    public void Anchors_and_explicit_groups_use_identity_and_reject_conflicts()
    {
        TabSlot[] tabs = [new("A"), new("B", "group"), new("C"), new("D", "group")];
        Assert.Equal("ACBXD", Insert(tabs, TabPlacement.Resolve(tabs, "C", new(After: "B"))));
        Assert.Equal("AXCBD", Insert(tabs, TabPlacement.Resolve(tabs, "B", new(Before: "C"))));
        Assert.Equal("ACXBD", Insert(tabs, TabPlacement.Resolve(tabs, "A", new("groupStart"), "group")));
        Assert.Equal("ACBDX", Insert(tabs, TabPlacement.Resolve(tabs, "A", new("afterCurrent"), "group")));
        Assert.Throws<ArgumentException>(() => TabPlacement.Resolve(tabs, "A", new(After: "B"), "other"));
        Assert.Throws<ArgumentException>(() => TabPlacement.Resolve(tabs, "A", new(Before: "gone")));
        Assert.Throws<ArgumentException>(() => TabPlacement.Resolve(tabs, "A", new("end", After: "A")));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("123")]
    [InlineData("\"middle\"")]
    [InlineData("{\"before\":\" \"}")]
    [InlineData("{\"after\":1}")]
    [InlineData("{\"before\":\"A\",\"after\":\"B\"}")]
    public void Reject_ambiguous_positions_before_launch(string json)
    {
        var body = JsonNode.Parse("{\"position\":" + json + "}")!.AsObject();
        Assert.Null(TabRequestParser.Parse(body, out var error));
        Assert.Contains("position", error);
        Assert.Throws<JsonException>(() => body.Deserialize<OpenBlock>(Jsonc.SerializerOptions));
    }

    [Fact]
    public void Command_line_separates_tab_anchors_from_comparison_image_paths()
    {
        var root = Directory.GetCurrentDirectory();
        var open = BlockClient.Parse(["app", "new", "terminal", "--tab", "--position", "afterCurrent", "--background"], root);
        Assert.Equal("open", open.Operation);
        Assert.Equal("afterCurrent", open.Body["position"]?.ToString());
        Assert.False(open.Body["activate"]!.GetValue<bool>());
        var compare = BlockClient.Parse(["open", "images.compare", "--after-tab", "b1", "--before", "old.png", "--after", "new.png"], root);
        Assert.Equal("b1", compare.Body["position"]!["after"]?.ToString());
        Assert.Equal("new.png", compare.Body["input"]!["after"]?.ToString());
        Assert.Throws<ArgumentException>(() => BlockClient.Parse(["open", "file.md", "--before-tab", "a", "--position", "end"], root));
        Assert.Throws<ArgumentException>(() => BlockClient.Parse(["open", "file.md", "--before-tab", " "], root));
        Assert.Throws<ArgumentException>(() => BlockClient.Parse(["open", "file.md", "--position", "start", "--right"], root));
    }

    [Fact]
    public void Config_round_trip_and_unknown_setting_fallback()
    {
        var path = Path.GetTempFileName();
        try
        {
            Assert.Equal("end", AppSettings.LoadDefaults().Tabs.EffectiveNewTabPosition);
            foreach (var choice in SettingsCatalog.Find("tabs.newTabPosition")!.Choices)
            {
                File.WriteAllText(path, "{\"tabs\":{\"newTabPosition\":" + choice.Json + "}}");
                var settings = AppSettings.Load(path);
                Assert.Empty(settings.Problems);
                Assert.Equal(SettingKnob.Display(choice.Json), settings.Tabs.EffectiveNewTabPosition);
            }
            File.WriteAllText(path, """{"tabs":{"newTabPosition":"random"}}""");
            var bad = AppSettings.Load(path);
            Assert.Equal("end", bad.Tabs.EffectiveNewTabPosition);
            Assert.Contains(bad.Problems, p => p.Contains("tabs.newTabPosition"));
            var original = new OpenBlock(App: "terminal") { Position = new(After: "a") };
            Assert.Equal(original, JsonSerializer.Deserialize<OpenBlock>(Jsonc.Serialize(original), Jsonc.SerializerOptions));
        }
        finally { File.Delete(path); }
    }
}
