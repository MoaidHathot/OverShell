using System.Text;
using OverShell.App.Terminal;
using OverShell.Core.Agents;
using Xunit;

namespace OverShell.Tests;

public sealed class ProgramStatusTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Now;
    private readonly AgentStateMachine _machine = new(AgentRules.LoadDefaults().Generic, false);
    private void Report(string body) => _machine.OnProgramStatus(ProgramStatus.Parse(body)!, Now);

    [Fact]
    public void Split_probe_and_longest_message_work_with_both_terminators()
    {
        var reader = new TerminalStreamState();
        var signals = new List<TerminalSignal>();
        reader.Signal += signals.Add;
        var text = new string('x', 2048);
        var packet = $"\u001b]7501;?\u001b\\\u001b]7501;state=blocked:app=deploy:kind=question:msg={Convert.ToBase64String(Encoding.UTF8.GetBytes(text))}\a\u001bc";
        foreach (var c in packet) reader.Observe(c.ToString());
        Assert.Equal([TerminalSignalKind.ProgramQuery, TerminalSignalKind.Program, TerminalSignalKind.Reset], signals.Select(s => s.Kind));
        Assert.Equal(text, signals[1].Program!.Message);
        Assert.Equal("question", signals[1].Program!.Kind);
    }

    [Theory]
    [InlineData("app=job")]
    [InlineData("state=next")]
    [InlineData("state=error:id=bad//job")]
    [InlineData("state=working:id=a/b/c/d/e/f/g/h/i")]
    [InlineData("state=idle:id=bad id")]
    [InlineData("state=done:msg=abcd=")]
    [InlineData("state=done:msg=AA")]
    [InlineData("state=done:title=wA==")]
    [InlineData("state=done:msg=YQo=")]
    [InlineData("state=done:msg=woU=")]
    public void Invalid_reports_change_nothing(string body) => Assert.Null(ProgramStatus.Parse(body));

    [Fact]
    public void Bounded_pairs_and_single_line_text()
    {
        var message = Convert.ToBase64String(Encoding.UTF8.GetBytes("task\u202eone"));
        var report = ProgramStatus.Parse($"state=done:malformed: state = working :progress=101:future=1:kind=auth:msg={message.TrimEnd('=')}");
        Assert.Equal(new ProgramStatus("", AgentState.Working, Message: "task one"), report);
        Assert.Null(ProgramStatus.Parse("state=done:msg=" + new string('A', 2732)));
        Assert.Null(ProgramStatus.Parse("state=idle:title=" + new string('A', 257)));
        Assert.Null(ProgramStatus.Parse("state=idle:x=".PadRight(4088, 'x')));
        Assert.NotNull(ProgramStatus.Parse("state=idle:x=".PadRight(4088, 'x'), bel: true));
    }

    [Fact]
    public void Waiting_worker_overrides_idle_root_without_becoming_an_agent_and_clears_by_subtree()
    {
        _machine.SetViewed(false, Now);
        var alerts = new List<AgentAttention>();
        _machine.AttentionRequested += alerts.Add;
        Report("state=idle:app=release");
        Report("id=build:app=dotnet:state=working:progress=0");
        Assert.Equal(0d, _machine.Progress);
        Report("id=build2:state=working");
        Report("id=build/test:state=blocked:kind=auth:msg=TG9nIGlu:progress=40");
        Report("id=build/test:state=blocked:kind=auth:msg=TG9nIGlu:progress=42");
        _machine.OnProgress(3, 0, Now);
        _machine.OnBell(Now);
        _machine.Tick(Now.AddDays(1));
        Assert.False(_machine.IsAgent);
        Assert.Equal(AgentAuthority.Program, _machine.Authority);
        Assert.Equal("Log in", _machine.Summary);
        Assert.Equal("dotnet", _machine.Program?.App);
        Assert.Equal(0.42, _machine.Progress);
        Assert.Equal(AgentState.Blocked, Assert.Single(alerts).State);
        Report("id=build:state=clear");
        Assert.Equal("build2", _machine.Program?.Id);
        Assert.Equal("release", _machine.Program?.App);
        Assert.True(_machine.ProgressIndeterminate);
        Assert.Null(_machine.Program?.Message);
        Report("state=clear");
        Assert.Null(_machine.Program);
        Assert.Equal(AgentState.Unknown, _machine.State);
        Assert.False(_machine.ProgressIndeterminate);
    }

    [Fact]
    public void Prompt_drops_live_tasks_and_keeps_unseen_results_until_acknowledged()
    {
        _machine.SetViewed(false, Now);
        Report("id=test:state=error");
        Report("id=deploy:state=blocked");
        _machine.OnPromptMark('A', Now);
        Assert.Equal(AgentState.Error, _machine.State);
        _machine.SetViewed(true, Now);
        Assert.False(_machine.NeedsAttention);
        Report("state=working");
        Report("state=done");
        _machine.OnExit(0, Now);
        Assert.Equal(AgentState.Exited, _machine.State);
        Assert.Equal(AgentState.Done, _machine.Program?.State);
    }

    [Fact]
    public void Restore_is_silent_and_an_integration_outweighs_status_and_screen_evidence()
    {
        _machine.SetViewed(false, Now);
        _machine.SetRules(AgentRules.LoadDefaults().Find("opencode")!, true, Now);
        var alerts = new List<AgentAttention>();
        var changes = new List<AgentTransition>();
        _machine.AttentionRequested += alerts.Add;
        _machine.Transitioned += changes.Add;
        _machine.RestorePrograms([new("", AgentState.Blocked, "tool", "question")], Now, Now);
        _machine.OnScreen(["working"], Now);
        Assert.Empty(alerts);
        Assert.Empty(changes);
        Assert.Equal(AgentState.Blocked, _machine.State);
        _machine.OnReport("bridge", 1, AgentState.Working, null, "real", "session", Now);
        Report("state=blocked:kind=permission");
        Assert.Equal("real", _machine.Summary);
        Assert.Null(_machine.Program);
        Assert.Equal(AgentState.Working, _machine.State);
        Assert.Equal(AgentAuthority.Integration, _machine.Authority);
    }

    [Fact]
    public void Bound_is_least_recently_updated_and_full_reset_drops_everything()
    {
        for (var i = 0; i < 64; i++) Report($"id=t{i}:state=working");
        Report("id=t0:state=working:progress=3");
        Report("id=t64:state=error");
        var records = _machine.ProgramSnapshot()!;
        Assert.Equal(64, records.Length);
        Assert.DoesNotContain(records, r => r.Id == "t1");
        _machine.OnTerminalReset(Now);
        Assert.Null(_machine.Program);
        Assert.False(_machine.NeedsAttention);
    }
}
