using System.Security.Cryptography;
using System.Text;
using OverShell.App.Hosting;
using OverShell.App.Terminal.ConPty;
using OverShell.App.Chrome;
using OverShell.Core.Agents;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public sealed class ProgramResumeTests
{
    private const string Token = "dummy-token-replace-me";
    private const long Time = 1795543200;
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(Time);
    private readonly ProgramResumeProtocol _protocol = new(Token);
    private static string Field(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
    internal static string Sign(string body, string token = Token) =>
        body + ":mac=" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body + ":" + token)));

    [Fact]
    public void Published_vector_and_a_local_command_preserve_argument_boundaries_and_empty_arguments()
    {
        var published = _protocol.Verify("pid=74877:time=1795543200:clear=1:mac=c30603369f98fef581a4098be889175b0c74f0641e49f8b25f4326cb38f97c93", Now);
        Assert.Equal(new ResumeChange(74877, null), published);
        string[] args = ["copilot", "--resume=session", "", "folder with spaces", "$(test); & 你好", "\"test\\", "%TEMP%"];
        var body = $"argv={string.Join(',', args.Select(Field))}:pid=74877:time={Time}:cwd={Field(@"C:\My project")}:extra=1:need=argv,cwd";
        var proposal = _protocol.Verify(Sign(body), Now)?.Proposal;
        Assert.Equal(args, proposal!.Argv);
        Assert.Equal(@"C:\My project", proposal.Directory);
    }

    [Fact]
    public void Unverified_truncated_stale_and_out_of_order_messages_never_change_a_record()
    {
        var body = $"pid=90:time={Time}:argv={Field("tool")}";
        Assert.Null(_protocol.Verify(Sign(body, ProgramResumeProtocol.CreateToken()), Now));
        Assert.Null(_protocol.Verify(Sign(body)[..^1], Now));
        Assert.Null(_protocol.Verify(Sign(body) + ":extra=1", Now));
        Assert.Null(_protocol.Verify(Sign(body), Now.AddSeconds(61)));
        Assert.Null(_protocol.Verify(Sign(body), Now.AddSeconds(-61)));
        Assert.NotNull(_protocol.Verify(Sign(body), Now)?.Proposal);
        Assert.Null(_protocol.Verify(Sign($"pid=90:time={Time - 1}:clear=1"), Now));
        Assert.Null(_protocol.Verify(Sign($"pid=90:time={Time}:argv=" + new string('A', 4096)), Now));
    }

    [Theory]
    [InlineData("argv=")]
    [InlineData("argv=YQo=")]
    [InlineData("argv=dGVzdA==:clear=1")]
    [InlineData("argv=dGVzdA==:need=scope")]
    [InlineData("argv=dGVzdA==:cwd=ZGl y")]
    [InlineData("argv=dGVzdA==:argv=dGVzdA==")]
    [InlineData("argv=dGVzdA==:missingseparator")]
    public void Only_a_verified_malformed_report_clears_its_owner(string payload)
    {
        var change = _protocol.Verify(Sign($"pid=48:time={Time}:{payload}"), Now);
        Assert.Equal(new ResumeChange(48, null), change);
    }

    [Theory]
    [InlineData("../tool")]
    [InlineData("-flag")]
    [InlineData("C:tool")]
    [InlineData(@"\bin\tool")]
    [InlineData(@"\\drive\tool")]
    [InlineData("/C:/dir")]
    public void Resume_only_takes_bare_names_or_local_absolute_paths(string name)
    {
        var change = _protocol.Verify(Sign($"pid=48:time={Time}:argv={Field(name)}"), Now);
        Assert.Equal(new ResumeChange(48, null), change);
    }

    [Fact]
    public void Only_the_initial_local_program_receives_a_fresh_token()
    {
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { ["osc7577_token"] = "inherited", ["WSLENV"] = "WT_SESSION:OSC7577_TOKEN/u:OTHER/p" };
        var token = ProgramResumeProtocol.CreateToken();
        Assert.NotEqual(token, ProgramResumeProtocol.CreateToken());
        ConPtySession.ConfigureProgramToken(variables, token);
        Assert.Equal(token, variables["OSC7577_TOKEN"]);
        Assert.Equal("WT_SESSION:OTHER/p", variables["WSLENV"]);
        ConPtySession.ConfigureProgramToken(variables, null);
        Assert.False(variables.ContainsKey("OSC7577_TOKEN"));
    }

    [Fact]
    public void A_ticket_is_tab_bound_private_single_use_and_never_replaced_by_a_recent_agent()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = new ProgramResumeStore(folder.FullName);
            var proposal = new ProgramResume(["cmd", "/d", "resume-fixture-argument"], Environment.SystemDirectory);
            var ticket = store.Save("one", proposal);
            var session = new SavedTab { Id="one", AgentRunning=true, Harness="opencode", ResumeCommand="opencode --continue", ProgramTicket=ticket };
            Assert.Equal(ResumeMode.None, SessionRestore.Plan(session, "pwsh", AgentRules.LoadDefaults(), new()).Mode);
            Assert.DoesNotContain("resume-fixture-argument", Encoding.UTF8.GetString(File.ReadAllBytes(folder.GetFiles("*.bin", SearchOption.AllDirectories).Single().FullName)));
            Assert.Null(store.Take("other", ticket));
            Assert.Null(store.Take("one", @"..\other"));
            var loaded = store.Take("one", ticket);
            Assert.Equal(proposal.Argv, loaded!.Argv);
            Assert.Null(store.Take("one", ticket));
            Assert.Empty(folder.GetFiles("*.bin", SearchOption.AllDirectories));
            Assert.Null(ProgramResumeStore.Resolve(loaded with { Directory = Path.Combine(folder.FullName, "gone") }, false));
            Assert.Equal("a<U+202E>b", ProgramReviewWindow.Escape("a\u202eb"));
        }
        finally { folder.Delete(true); }
    }
}
