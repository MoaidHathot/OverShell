using OverShell.App.Hosting;
using OverShell.Config;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public sealed class HostUpgradeTests
{
    private static DirectoryInstance Source()
    {
        var tab = new DirectoryTab(new(null, "main", "old", "a"), "1", "Review", null, null,
            @"C:\work", "opencode", "Working", false, null, null, 42) { SessionId = "ses_a", NamingId = "stable" };
        return new("main", "old", 1, "0.12.4", false, false, [tab]);
    }

    [Fact]
    public void Restart_is_an_explicit_pool_operation_and_does_not_ambiguously_accept_window_or_live_switches()
    {
        var request = InstanceLaunch.Parse(["--host", "Lab", "--upgrade-host", "--when-idle"]);
        Assert.Equal(LaunchAction.UpgradeHost, request.Action);
        Assert.True(request.WhenIdle);
        Assert.Equal("lab", request.Pool);
        Assert.True(InstanceLaunch.Parse(["--upgrade-host", "--preview"]).Preview);
        foreach (var illegal in new[] { "--upgrade-host --instance main", "--when-idle", "--upgrade --when-idle",
            "--upgrade-host --fresh", "--upgrade-host --temporary", "--upgrade-host --upgrade-all", "--upgrade-host --preview --when-idle",
            "--upgrade-host --dev", "--instance main --restore-upgrade ..", "--upgrade-host overshell://focus/test" })
            Assert.Throws<ArgumentException>(() => InstanceLaunch.Parse(illegal.Split(' ')));
        Assert.Throws<ArgumentException>(() => UiUpdates.Package(new("0.12.5", ""), "lab", null, null, false, restartHost: true));
        Assert.False(HostUpgrade.SupportsRestart("0.13.0-lua.1"));
        var start = UiUpdates.Package(new("0.13.0", "", @"C:\feed"), "lab", null, null, false, restartHost: true);
        Assert.Equal(["dnx", "OverShell@0.13.0", "--source", @"C:\feed", "--", "--host", "lab", "--upgrade-host"], start.ArgumentList);
    }

    [Fact]
    public void Consent_follows_the_reviewed_conversations_not_just_the_tab_count()
    {
        var before = Source();
        var tab = before.Tabs.Single();
        var health = new HostHealth(123, "0.12.4+release", 1, "app", DateTimeOffset.Now, 0, 0, 1, 1, 0, 0, null)
            { Capabilities = new(true, true, true, true) { SavedTerminals = true } };
        HostUpgrade.CheckVersion(health, "0.12.5");
        Assert.Throws<InvalidOperationException>(() => HostUpgrade.CheckVersion(health with { Version = "0.12.3" }, "0.12.5"));
        Assert.Throws<InvalidOperationException>(() => HostUpgrade.CheckVersion(health with { Protocol = 2 }, "0.12.5"));
        Assert.Throws<InvalidOperationException>(() => HostUpgrade.CheckVersion(health with { Version = "0.13.0" }, "0.12.5"));
        var host = new DirectoryHost(null, health, [before]);
        var plan = new HostUpgradePlan(host, [], [], new Dictionary<string, SessionSnapshot>())
            { LaunchKeys = new Dictionary<string, string> { ["main"] = "original" } };
        var manual = plan with { ManualChecks = ["Check the shell"] };
        Assert.True(manual.Ready);
        Assert.False(manual.CanSchedule);
        Assert.Throws<InvalidOperationException>(() => plan.RequireSame(manual));
        Assert.Throws<InvalidOperationException>(() => plan.RequireSame(plan with { LaunchKeys = new Dictionary<string, string> { ["main"] = "changed" } }));
        plan.RequireSame(host with { Instances = [before with { Tabs = [tab with { State = "Idle" }] }] });
        plan.RequireSame(host with { Instances = [before with { UiPid = null }] }, detached: true);
        Assert.Throws<InvalidOperationException>(() => plan.RequireSame(host, detached: true));
        Assert.Throws<InvalidOperationException>(() => plan.RequireSame(host with { Health = health with { ProcessId = 124 } }));
        foreach (var changed in new[] { before with { UiPid = 2 }, before with { Generation = "new" },
            before with { Tabs = [tab with { SessionId = "ses_b" }] }, before with { Tabs = [tab with { ProcessId = 77 }] },
            before with { Tabs = [tab with { Directory = @"C:\other" }] } })
            Assert.Throws<InvalidOperationException>(() => plan.RequireSame(host with { Instances = [changed] }));
    }

    [Theory]
    [InlineData("pwsh.exe -NoLogo -NoProfile -ExecutionPolicy Bypass", true)]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe -NoExit", true)]
    [InlineData("bash --login -i", true)]
    [InlineData("cmd /d", true)]
    [InlineData("cmd /k script.cmd", false)]
    [InlineData("pwsh -NonInteractive", false)]
    [InlineData("pwsh -c Write-Host", false)]
    [InlineData("bash -lc program", false)]
    [InlineData("wsl -e server", false)]
    [InlineData("opencode --session ses_duplicate", false)]
    public void Only_interactive_profiles_are_reopened_as_shells(string command, bool allowed)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var catalog = ProfileCatalog.Load(new ProfileSettings(), dir.FullName, dir.FullName, null,
                [new TerminalProfile { Id = "id", Name = "test", CommandLine = command }]);
            var tab = new SavedTab { NamingId = "12345678", WorkingDirectory = dir.FullName, ProfileId = "id" };
            var rules = AgentRules.LoadDefaults();
            if (allowed) Assert.Null(HostUpgrade.ValidateTab(tab, catalog, rules, new()).Resume);
            else Assert.Throws<InvalidOperationException>(() => HostUpgrade.ValidateTab(tab, catalog, rules, new()));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void A_seeded_session_id_is_not_proof_that_the_agent_resumed()
    {
        var original = Source();
        var next = original.Tabs.Single() with { Address = new(null, "main", "new", "b"), ProcessId = 77 };
        var restarted = original with { UiPid = 99, Generation = "new", Version = "next", Tabs = [next] };
        Assert.False(HostUpgrade.Verified(original, restarted, "next"));
        next = next with { SessionReported = true };
        Assert.True(HostUpgrade.Verified(original, restarted with { Tabs = [next] }, "next"));
        Assert.False(HostUpgrade.Verified(original, restarted with { Tabs = [next with { SessionId = "ses_other" }] }, "next"));
    }

    [Fact]
    public void Hidden_workspace_waits_for_the_UI_to_finish_a_typed_resume_even_if_the_agent_reported_first()
    {
        var original = Source() with { UiPid = null };
        var next = original.Tabs.Single() with
        {
            Address = new(null, "main", "new", "b"), ProcessId = 77, State = "Idle", SessionReported = true
        };
        var opened = original with { UiPid = 99, Generation = "new", Version = "next", Tabs = [next] };
        Assert.False(HostUpgrade.Verified(original, opened, "next"));
        Assert.False(HostUpgrade.Verified(original, opened with { Tabs = [next with { PendingInput = true }] }, "next"));
        var settled = opened with { Tabs = [next with { PendingInput = false }] };
        Assert.True(HostUpgrade.Verified(original, settled, "next"));
        Assert.True(HostUpgrade.Verified(original, settled with { UiPid = null }, "next", background: true));
    }

    [Fact]
    public void Recovery_copy_excludes_commands_and_answers_and_requires_a_safe_exact_target()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var rules = AgentRules.LoadDefaults();
            var session = new SessionSettings { ResumeWithoutId = true };
            var profiles = ProfileCatalog.Load(new ProfileSettings(), root.FullName, root.FullName, null,
                [new TerminalProfile { Id = "ps", Name = "PS", CommandLine = "powershell.exe -NoProfile" }]);
            var tab = new SavedTab { Id = "a", NamingId = "1234abcd", ProfileId = "ps", ProfileName = "PS", WorkingDirectory = root.FullName,
                AgentRunning = true, SessionId = "ses_123", Harness = "opencode", ResumeCommand = "untrusted stored command",
                Pending = new("old question", DateTimeOffset.Now) };
            var target = HostUpgrade.ValidateTab(tab, profiles, rules, session);
            foreach (var unsupported in new[] { tab with { SessionId = null }, tab with { SessionId = "a;something" },
                tab with { Harness = "no-rule" }, tab with { WorkingDirectory = null }, tab with { ProfileName = "gone", ProfileId = "gone" },
                tab with { ProfileId = "gone" }, tab with { NamingId = "bad" }, tab with { Lifetime = new(History: false) }, tab with { Lifetime = new(Scratch: true) } })
                Assert.Throws<InvalidOperationException>(() => HostUpgrade.ValidateTab(unsupported, profiles, rules, session));
            var ticket = Guid.NewGuid();
            var settings = AppSettings.LoadDefaults();
            var stamp = HostUpgrade.WriteRecovery(root.FullName, ticket,
                new SessionSnapshot { Tabs = [tab], View = "herd", RecentlyClosed = [tab] }, HostUpgrade.LaunchKey([target], settings));
            var copy = HostUpgrade.ReadRecovery(root.FullName, ticket);
            Assert.Equal("herd", copy.View);
            var restored = Assert.Single(copy.Tabs);
            Assert.Null(restored.Pending);
            Assert.Null(restored.ResumeCommand);
            Assert.Null(Assert.Single(copy.RecentlyClosed).ResumeCommand);
            Assert.Equal("opencode --session ses_123", Assert.Single(HostUpgrade.RestorePlans(copy, stamp, profiles, rules, settings)).Command);
            var changed = ProfileCatalog.Load(new ProfileSettings(), root.FullName, root.FullName, null,
                [new TerminalProfile { Id = "ps", Name = "PS", CommandLine = "cmd.exe" }]);
            Assert.Throws<InvalidOperationException>(() => HostUpgrade.RestorePlans(copy, stamp, changed, rules, settings));
            copy.Tabs[0] = restored with { SessionId = "ses_other" };
            Assert.Throws<InvalidOperationException>(() => HostUpgrade.RestorePlans(copy, stamp, profiles, rules, settings));
            Assert.Throws<InvalidOperationException>(() => HostUpgrade.ReadRecovery(root.FullName, Guid.NewGuid()));
        }
        finally { root.Delete(true); }
    }
}
