using System.Text.Json.Nodes;
using OverShell.Core.Integrations;
using Xunit;

namespace OverShell.Tests;

public class TerminalCliTests
{
    [Fact]
    public async Task Input_is_one_value_and_does_not_select_a_workspace_or_grant_ownership()
    {
        var cli = TerminalCli.Parse(["send", "alias:work", "--no-enter", "--instance", "lab", "--", "--host other 💻"]);
        Assert.Equal(["--instance", "lab"], cli.Target);
        var output = new StringWriter();
        var exit = await cli.ExecuteAsync((method, path, body, _) =>
        {
            Assert.Equal("POST", method);
            Assert.Equal("/v1/tabs/alias%3Awork/input", path);
            Assert.Equal("--host other 💻", body!["text"]!.ToString());
            Assert.False(body["enter"]!.GetValue<bool>());
            Assert.Null(body["_controller"]);
            return Task.FromResult<(int, JsonNode?)>((200, new JsonObject { ["ok"] = true }));
        }, output, default);
        Assert.Equal(0, exit);
        Assert.True(JsonNode.Parse(output.ToString())!["ok"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("run tab -- first second")]
    [InlineData("send tab")]
    [InlineData("run tab --timeout 0 -- first")]
    [InlineData("wait tab --prompt --states Done")]
    [InlineData("wait tab --run other")]
    [InlineData("wait tab --states BadState")]
    [InlineData("events --follow --timeout 0")]
    [InlineData("tabs other")]
    [InlineData("capture ..")]
    public void Ambiguous_or_invalid_cli_calls_are_rejected(string line) => Assert.Throws<ArgumentException>(() => TerminalCli.Parse(line.Split(' ')));

    [Fact]
    public async Task Wait_timeout_keeps_a_scoped_result_and_never_repeats_the_command()
    {
        long now = 0;
        var receipts = new CommandRuns(() => now);
        var owner = Guid.NewGuid();
        var run = receipts.Reserve("a", owner)!;
        var pending = await receipts.WaitAsync("a", run.Id, owner, TimeSpan.Zero, default);
        Assert.True(pending.Data!["timedOut"]!.GetValue<bool>());
        Assert.Equal(run.Id, pending.Data["runId"]!.ToString());
        var wait = receipts.WaitAsync("a", run.Id, owner, TimeSpan.FromSeconds(5), default);
        receipts.Complete(run, new(ControlStatus.Ok) { Data = new() { ["exitCode"] = 23, ["output"] = "kept" } });
        Assert.Equal(23, (await wait).Data!["exitCode"]!.GetValue<int>());
        receipts.Complete(run, ControlResult.Refused("duplicate"));
        Assert.Equal("kept", (await receipts.WaitAsync("a", run.Id, owner, TimeSpan.Zero, default)).Data!["output"]!.ToString());
        Assert.Equal(ControlStatus.Refused, (await receipts.WaitAsync("a", run.Id, Guid.NewGuid(), TimeSpan.Zero, default)).Status);
        Assert.Equal(ControlStatus.Refused, (await receipts.WaitAsync("b", run.Id, owner, TimeSpan.Zero, default)).Status);
        now = 1800000;
        Assert.Equal(ControlStatus.Refused, (await receipts.WaitAsync("a", run.Id, owner, TimeSpan.Zero, default)).Status);
        var closing = receipts.Reserve("b", owner)!;
        var waiter = receipts.WaitAsync("b", closing.Id, owner, TimeSpan.FromSeconds(10), default);
        receipts.Forget("b");
        Assert.Equal(ControlStatus.Refused, (await waiter).Status);
    }

    [Fact]
    public async Task Events_keep_order_and_expose_overflow_and_window_replacement_without_screen_text()
    {
        var events = new TerminalEvents();
        var next = events.ReadAsync(0, null, TimeSpan.FromSeconds(3), default);
        events.Publish("a", "opened");
        var first = await next;
        Assert.Equal(1L, first["cursor"]!.GetValue<long>());
        var stream = first["stream"]!.ToString();
        for (var i = 0; i < 600; i++) events.Publish("a", "command.finished", "Done", i, 15);
        var batch = await events.ReadAsync(1, stream, TimeSpan.Zero, default);
        Assert.True(batch["trimmed"]!.GetValue<bool>());
        var items = batch["events"]!.AsArray();
        Assert.Equal(512, items.Count);
        Assert.Equal(599, items.Last()!["exitCode"]!.GetValue<int>());
        Assert.DoesNotContain("output", items.ToJsonString());
        Assert.NotNull((await new TerminalEvents().ReadAsync(0, stream, TimeSpan.Zero, default))["error"]);
    }

    [Fact]
    public async Task Following_events_uses_the_returned_cursor_and_stops_on_a_replaced_window()
    {
        var cli = TerminalCli.Parse(["events", "--follow", "--timeout", "7", "--after", "17"]);
        var writer = new StringWriter();
        var stream = Guid.NewGuid().ToString("N");
        var calls = 0;
        var status = await cli.ExecuteAsync((method, path, body, _) =>
        {
            Assert.Equal("GET", method);
            Assert.Null(body);
            if (++calls == 1)
            {
                Assert.Equal("/v1/events?after=17&timeout=7", path);
                return Task.FromResult<(int, JsonNode?)>((200, new JsonObject
                {
                    ["stream"] = stream, ["cursor"] = 18L, ["events"] = new JsonArray(new JsonObject { ["id"] = 18L })
                }));
            }
            Assert.Equal($"/v1/events?after=18&stream={stream}&timeout=7", path);
            return Task.FromResult<(int, JsonNode?)>((409, new JsonObject { ["error"] = "The event stream changed" }));
        }, writer, default);
        Assert.Equal(1, status);
        Assert.Equal(2, calls);
        Assert.Equal(2, writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void Activity_is_bounded_hides_common_sensitive_fields_and_disarms_untrusted_client_names()
    {
        var log = new ClientActivity();
        var owner = Guid.NewGuid();
        for (var i = 0; i < 300; i++) log.Add("powershell", "Type", "example", owner, "test");
        log.Add("powershell", "Run", "name\n\u202eleft", owner, "echo $env:API_KEY");
        Assert.Equal(150, log.Items.Count);
        Assert.Equal("Sensitive input hidden", log.Items[0].Detail);
        Assert.DoesNotContain('\n', log.Items[0].Source);
        Assert.DoesNotContain('\u202e', log.Items[0].Source);
        log.Clear();
        Assert.Empty(log.Items);
    }
}
