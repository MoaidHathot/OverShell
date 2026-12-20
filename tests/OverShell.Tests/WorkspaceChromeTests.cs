using System.Windows.Media;
using OverShell.App.Chrome;
using OverShell.Core.Appearance;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public sealed class WorkspaceChromeTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static DirectoryHost[] Snapshot()
    {
        DirectoryTab Tab(string id, string state, int minutes = 0, string? harness = null) =>
            new(new("qa", "work", "first", id), id, "Backend", "logs", "Project", @"D:\build", harness, state, state == "Done",
                state is "Blocked" or "Error" ? Now.AddMinutes(-minutes) : null, null, 120)
            { WorkingSince = state == "Working" ? Now.AddMinutes(-minutes) : null };
        var health = new HostHealth(1, "test", 1, "", Now, 0, 0, 1, 6, 0, 0, null);
        return [new("qa", health, [new("work", "first", 123, "test", false, false, [
            Tab("a", "Working", 130, "helper"), Tab("b", "Blocked", 5), Tab("c", "Idle"),
            Tab("d", "Done"), Tab("e", "Error", 10), Tab("f", "Blocked", 15)])])];
    }

    [Fact]
    public void Directory_groups_prioritize_the_oldest_request_and_keep_results_bound_to_live_IDs()
    {
        var all = FleetListing.Search(Snapshot(), "", null, false);
        Assert.Equal((2, 1, 1, 1), (all.Waiting, all.Working, all.Done, all.Errors));
        Assert.Equal(["f", "e", "b", "a", "d", "c"], all.Rows(FleetFilter.All, FleetGrouping.State).Select(t => t.Address.Id));
        var inbox = FleetListing.Search(Snapshot(), "", null, true);
        Assert.Equal(4, inbox.Tabs.Count);
        Assert.Equal("e", Assert.Single(inbox.Rows(FleetFilter.Errors, FleetGrouping.Workspace)).Address.Id);
        Assert.Equal("a", FleetListing.Search(Snapshot(), "qa/work:a", null, false).Tabs[0].Address.Id);
        Assert.Empty(FleetListing.Search(Snapshot(), "other/work:a", null, false).Tabs);
        var job = Assert.Single(all.Rows(FleetFilter.Working, FleetGrouping.Agent));
        Assert.Equal("2h 10m", WorkspaceLists.Age(job, Now));
        Assert.Equal("helper", FleetListing.Section(job, FleetGrouping.Agent));
        Assert.Equal("", WorkspaceLists.Age(job with { WorkingSince = null }, Now));
    }

    [Fact]
    public void Friendly_names_help_free_text_search_without_reinterpreting_a_qualified_address()
    {
        var hosts = Snapshot();
        var named = FleetListing.Search(hosts, "Workbench", "qa", false, _ => "Workbench");
        Assert.Equal(hosts.Tabs().Select(t => t.Address), named.Tabs.Select(t => t.Address));
        Assert.Empty(FleetListing.Search(hosts, "Workbench:a", "qa", false, _ => "Workbench").Tabs);
        Assert.Equal("first", FleetListing.Search(hosts, "qa/work:a", "qa", false, _ => "Workbench").Tabs.First().Address.Generation);
    }

    [Fact]
    public void Dashboard_roles_keep_windows_high_contrast_pairs_without_overwriting_terminal_colors()
    {
        var colors = PaletteRoles.All.ToDictionary(r => r.Key, _ => Colors.Gray);
        ThemeManager.ApplySystemContrast(colors, Colors.Black, Colors.White, Colors.Yellow, Colors.Blue);
        Assert.Equal(Colors.Black, colors["Surface.ChromeTranslucent"]);
        Assert.Equal(Colors.White, colors["Text.Support"]);
        Assert.Equal(Colors.White, colors["Border.Focus"]);
        Assert.Equal(Colors.Yellow, colors["Accent.Base"]);
        Assert.Equal(Colors.Blue, colors["Accent.OnAccent"]);
    }

    [Fact]
    public void Owner_monitor_coordinates_bound_a_wide_picker_even_on_a_tiled_secondary_display()
    {
        var monitor = new WindowWorkArea(new(-1280, 0, 1280, 720), new(-1440, 266, 680, 442), 2);
        var result = monitor.Picker(960, 520);
        Assert.Equal(new System.Windows.Rect(-640, 0, 640, 360), result);
        var narrow = monitor.Picker(420, 200);
        Assert.True(new System.Windows.Rect(-640, 0, 640, 360).Contains(narrow));
        Assert.Equal(new System.Windows.Rect(-426, 0, 426, 360), monitor.Flyout(new(-20, 680), 426, 522));
        Assert.Equal(new System.Windows.Rect(-640, 60, 426, 200), monitor.Flyout(new(-1500, 120), 426, 200));
    }

    [Fact]
    public void Badge_monograms_preserve_graphemes_and_workspace_addresses_remain_independent()
    {
        var prefs = new InstanceSettings();
        prefs.Profiles["qa/work"] = new InstanceBadge { DisplayName = "🛠️ Build", Environment = "QA" };
        Assert.Equal("🛠️", prefs.Badge("qa", "work").Mark("work"));
        Assert.Equal("work", prefs.Badge(null, "work").Title("work"));
        Assert.Equal("Main", prefs.Badge(null, "main").Title("main"));
    }
}
