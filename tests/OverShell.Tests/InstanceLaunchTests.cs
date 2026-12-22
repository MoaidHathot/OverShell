using OverShell.App.Hosting;
using OverShell.Core.Extensibility;
using OverShell.Core.Agents;
using OverShell.Core.Notifications;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public class InstanceLaunchTests
{
    [Fact]
    public void Smart_launch_disambiguates_and_upgrade_policy_never_substitutes_a_generation()
    {
        DirectoryInstance Item(string name, int? pid) => new(name, name + "-gen", pid, "0.9.0+source", false, false,
            [new(new(null, name, "gen", "id"), "1", name, null, null, null, null, "Idle", false, null, null, 123)]);
        var main = Item("main", 10);
        var work = Item("work", null);
        DirectoryHost host = new(null, new(50, "0.9.0", 1, "", DateTimeOffset.Now, 0, 0, 1, 2, 0, 0, null), [work, main]);
        Assert.Null(PlainLaunch.Route(new(), host));
        Assert.Equal(["--attach", "work", "--expect", "work-gen"], PlainLaunch.Route(new(), host with { Instances = [work] })!);
        Assert.Equal(["--attach", "work", "--expect", "work-gen"], PlainLaunch.Route(new() { DefaultInstance = "work" }, host)!);
        var selected = PlainLaunch.Route(new() { OnLaunch = "main" }, host)!;
        Assert.True(PlainLaunch.Newer("0.10.0", main));
        Assert.False(PlainLaunch.Newer("0.10.0", work));
        Assert.False(PlainLaunch.Newer("0.8.0", main));
        var upgraded = InstanceLaunch.Parse(PlainLaunch.Apply("upgrade", host, main, selected));
        Assert.Equal((LaunchAction.Upgrade, "main", "main-gen"), (upgraded.Action, upgraded.Name, upgraded.Expected));
        Assert.True(InstanceLaunch.Parse(PlainLaunch.Apply("separate", host, main, selected)).Temporary);
    }

    [Fact]
    public void Toast_activation_requires_the_exact_generation_and_a_request_alert_is_not_repeated()
    {
        var ledger = new AttentionLedger();
        Assert.False(ledger.Observe(AgentState.Blocked, "q1", true, false));
        Assert.False(ledger.Observe(AgentState.Blocked, "q1", false, false));
        Assert.True(ledger.Observe(AgentState.Blocked, "q2", false, false));
        Assert.False(ledger.Observe(AgentState.Blocked, "q2", false, false));
        Assert.False(ledger.Observe(AgentState.Working, null, false, false));
        Assert.True(ledger.Observe(AgentState.Done, null, false, false));
        Assert.False(ledger.Observe(AgentState.Error, null, false, true));
        var launch = InstanceLaunch.Parse(["overshell://focus/abc123?instance=work&live=original&pool=test"]);
        Assert.Equal(LaunchAction.Attach, launch.Action);
        Assert.Equal("original", launch.Expected);
        Assert.Equal("test", launch.Pool);
    }

    [Fact]
    public void Global_search_scopes_by_workspace_and_prefers_the_exact_hint()
    {
        DirectoryTab Tab(string name, string hint, string label) => new(new(null, name, "gen", name + hint), hint, label, null, null, null, null, "Idle", false, null, null, null);
        var health = new HostHealth(1, "test", 1, "", DateTimeOffset.Now, 0, 0, 2, 3, 0, 0, null);
        DirectoryHost[] hosts = [new(null, health, [
            new("work", "gen", 2, null, false, false, [Tab("work", "1", "Authentication"), Tab("work", "A", "Backend")]),
            new("dev", "dev-gen", null, null, false, false, [Tab("dev", "A", "Backend")])])];
        Assert.Equal("workA", FleetSearch.Find(hosts, "WORK:a", null).First().Address.Id);
        Assert.Equal(2, FleetSearch.Find(hosts, "*:backend", null).Count());
        Assert.Equal("devA", Assert.Single(FleetSearch.Find(hosts, "default/dev:backend", null)).Address.Id);
        Assert.False(FleetSearch.IsAddress("Help: About"));
    }

    [Fact]
    public void Development_preset_is_scoped_for_both_launch_and_inspection()
    {
        var config = new InstanceSettings { DevelopmentName = "Sandbox", DevelopmentHost = "lab" };
        var dev = InstanceLaunch.Parse(["--dev"], config);
        Assert.True(dev.Isolated);
        Assert.Equal("lab", dev.Pool);
        Assert.Equal("sandbox", dev.Name);
        var inspect = InstanceLaunch.Parse(["--dev", "--instances"], config);
        Assert.Equal(dev.Pool, inspect.Pool);
        Assert.Equal(LaunchAction.List, inspect.Action);
        Assert.Throws<ArgumentException>(() => InstanceLaunch.Parse(["--dev", "--host", "live"]));
    }

    [Fact]
    public void Closing_a_window_does_not_depend_on_detecting_a_long_running_job()
    {
        var defaults = AppSettings.LoadDefaults().Session;
        Assert.Equal(WindowCloseAction.Ask, defaults.CloseAction(false, false));
        Assert.Equal(WindowCloseAction.Ask, defaults.CloseAction(false, true));
        Assert.Equal(WindowCloseAction.Terminate, defaults.CloseAction(true, false));
        Assert.Equal(WindowCloseAction.Ask, defaults.CloseAction(false, false, explicitEnd: true));
        Assert.Equal(WindowCloseAction.Ask, new SessionSettings { OnWindowClose = "terminate" }.CloseAction(false, true));
        Assert.Equal(WindowCloseAction.Ask, new SessionSettings { OnWindowClose = "ask" }.CloseAction(false, false));
        Assert.Equal(WindowCloseAction.Ask, new SessionSettings { OnWindowClose = "typo" }.CloseAction(false, false));
        Assert.Equal(WindowCloseAction.Disconnect, defaults.CloseAction(false, true, "disconnect"));
        Assert.Equal(WindowCloseAction.Terminate, defaults.CloseAction(false, false, "terminate"));
        Assert.Equal(WindowCloseAction.Ask, defaults.CloseAction(false, true, "terminate"));
        Assert.Equal(WindowCloseAction.Ask, new SessionSettings { OnWindowClose = "disconnect" }.CloseAction(false, false, "ask"));
        Assert.Equal(WindowCloseAction.Terminate, defaults.CloseAction(true, false, "disconnect"));
    }

    [Fact]
    public void Default_launch_returns_to_main_while_explicit_new_and_reuse_keep_distinct_intents()
    {
        string[] live = ["work", "main"];
        Assert.Equal("main", InstanceLaunch.Parse([]).Resolve([], false));
        Assert.Equal("main", InstanceLaunch.Parse([]).Resolve(live, true));
        Assert.Equal("main", InstanceLaunch.Parse(["--host", "lab"]).Resolve(live, true));
        var prefs = new InstanceSettings { DefaultInstance = "lab/Dev" };
        var preferred = InstanceLaunch.Parse([], prefs);
        Assert.Equal(("lab", "dev"), (preferred.Pool, preferred.Name));
        Assert.Equal("main", InstanceLaunch.Parse([], new() { OnLaunch = "main", DefaultInstance = "lab/dev" }).Name);
        Assert.Equal("work", InstanceLaunch.Parse([], new() { OnLaunch = "reuse" }).Resolve(live, true));
        Assert.NotEqual("main", InstanceLaunch.Parse([], new() { OnLaunch = "new" }).Resolve([], false));
        Assert.NotEqual("main", InstanceLaunch.Parse(["--new-instance"], prefs).Resolve([], false));
        Assert.Equal("chosen", InstanceLaunch.Parse(["--instance", "chosen"], prefs).Name);
        Assert.DoesNotContain(InstanceLaunch.Parse(["--new-instance"]).Resolve(live, true), live);
        Assert.Equal("work", InstanceLaunch.Parse(["--reuse"]).Resolve(live, true));
        Assert.Equal("work", InstanceLaunch.Parse(["overshell://new"]).Resolve(live, true));
        Assert.Equal("work", InstanceLaunch.Parse(["--new-tab"]).Resolve(live, true));
        Assert.Equal("main", InstanceLaunch.Parse(["--upgrade", "--instance", "Main"]).Resolve(live, true));
        Assert.NotEqual("main", InstanceLaunch.Parse(["--temporary"]).Resolve([], false));
    }

    [Theory]
    [InlineData("--instance")]
    [InlineData("--resume-saved wrong")]
    [InlineData("--saved --upgrade")]
    [InlineData("--resume-saved 8df124f9b8144acf91bd634f7d1224dc --instance work")]
    [InlineData("--instance ../foo")]
    [InlineData("--host c:/windows")]
    [InlineData("--instance work --temporary")]
    [InlineData("--instance MAIN --isolated")]
    [InlineData("--instance A --move-tab abcdef12 --to a")]
    [InlineData("--move-project abcdef12 --to work")]
    [InlineData("--new-instance --reuse")]
    [InlineData("--upgrade --fresh")]
    [InlineData("--new-tab --new-window")]
    public void Rejects_unsafe_or_ambiguous_arguments(string text) =>
        Assert.Throws<ArgumentException>(() => InstanceLaunch.Parse(text.Split(' ')));

    [Fact]
    public void Automatic_window_labels_are_stable_without_reusing_a_machine_address()
    {
        var create = InstanceLaunch.Parse(["--new-instance"]);
        var second = create.Resolve(["main"], true);
        var third = create.Resolve([second, "main"], true);
        var recycled = create.Resolve([third, "main"], true);
        var badge = new InstanceBadge();
        Assert.Equal("Window 2", badge.Title(second));
        Assert.Equal("3", badge.Mark(third));
        Assert.Equal("2", badge.Mark(recycled));
        Assert.NotEqual(second, recycled);
        Assert.DoesNotContain("window-", badge.Title("window-e82bd1836c7d"));
        Assert.Equal("window-backend", badge.Title("window-backend"));
        Assert.Equal("Temporary", badge.Title(InstanceLaunch.Parse(["--temporary"]).Resolve([], false)));
        Assert.Equal("Q", (badge with { DisplayName = "QA" }).Mark(second));
    }

    [Fact]
    public void State_and_pipes_have_stable_but_separate_ownership()
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            var roots = new InstanceRoots(path.FullName, null);
            Assert.Equal(path.FullName, roots.For("main"));
            Assert.Equal(roots.For("Work"), roots.For("work"));
            var pipe = roots.Pipe("User", 1, null);
            Assert.Equal(pipe, roots.Pipe("USER", 1, ""));
            Assert.NotEqual(pipe, roots.Pipe("user", 2, null));
            Assert.NotEqual(pipe, roots.Pipe("user", 1, "private"));
            Assert.NotEqual(pipe, (roots with { Pool = "dev" }).Pipe("user", 1, null));
            var shared = path.CreateSubdirectory("shared").FullName;
            File.WriteAllText(Path.Combine(shared, "settings.jsonc"), "original");
            File.WriteAllText(Path.Combine(shared, "session.json"), "not config");
            Directory.CreateDirectory(Path.Combine(shared, "modes", "studio"));
            File.WriteAllText(Path.Combine(shared, "modes", "studio", "init.lua"), "-- installed");
            File.WriteAllText(Path.Combine(shared, "modes", "studio", "notes.txt"), "not config");
            File.WriteAllText(Path.Combine(shared, "modes", "focus.jsonc"), "{}");
            File.WriteAllText(Path.Combine(shared, "companions.jsonc"), "{}");
            var isolated = roots.Configuration("dev", shared, true);
            Assert.False(File.Exists(Path.Combine(isolated, "session.json")));
            Assert.True(File.Exists(Path.Combine(isolated, "modes", "focus.jsonc")));
            Assert.True(File.Exists(Path.Combine(isolated, "companions.jsonc")));
            Assert.True(File.Exists(Path.Combine(isolated, "modes", "studio", "init.lua")));
            Assert.False(File.Exists(Path.Combine(isolated, "modes", "studio", "notes.txt")));
            File.WriteAllText(Path.Combine(isolated, "settings.jsonc"), "test");
            Assert.Equal(isolated, roots.Configuration("DEV", shared, false));
            Assert.Equal("original", File.ReadAllText(Path.Combine(shared, "settings.jsonc")));
        }
        finally { path.Delete(recursive: true); }
    }
}
