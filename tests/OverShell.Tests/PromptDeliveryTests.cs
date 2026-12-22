using System.Text.Json.Nodes;
using OverShell.Core.Agents;
using OverShell.Core.Input;
using OverShell.Core.Integrations;
using Xunit;

namespace OverShell.Tests;

public class PromptDeliveryTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);
    private static PromptRecipient Agent(string id, AgentState state = AgentState.Working) =>
        new(id, "Same label", true, state, "opencode", "session-" + id, 1, null, false, true, false, Now);

    [Fact]
    public void Mixed_broadcast_delivers_independently_with_one_turn_per_waiting_message()
    {
        var recipients = new[] { Agent("a"), Agent("b", AgentState.Idle), Agent("c", AgentState.Blocked) }.ToDictionary(t => t.TabId);
        var sent = new List<string>();
        var box = new PromptOutbox(id => recipients[id], (item, action) => { sent.Add(item.Recipient.TabId + item.Draft.Text); return null; });
        box.Submit(recipients.Values.ToArray(), new("1"), DeliveryMode.WhenReady, Now);
        box.Submit([recipients["a"]], new("2"), DeliveryMode.QueueNext, Now);
        Assert.Equal(["b1"], sent);
        recipients["a"] = recipients["a"] with { State = AgentState.Done, StateSince = Now.AddSeconds(1) };
        recipients["c"] = recipients["c"] with { State = AgentState.Idle, RequestOpen = true };
        box.Pump(Now.AddSeconds(1));
        box.Pump(Now.AddSeconds(2));
        Assert.Equal(["b1", "a1"], sent);
        recipients["a"] = recipients["a"] with { StateSince = Now.AddSeconds(3) };
        box.Pump(Now.AddSeconds(3));
        Assert.Equal(["b1", "a1", "a2"], sent);
        Assert.Equal(1, box.PendingCount);
    }

    [Fact]
    public void Held_drafts_can_be_revised_and_cancelled_and_never_follow_an_address_to_another_session()
    {
        var recipient = Agent("a");
        var actions = new List<string>();
        var box = new PromptOutbox(_ => recipient, (item, action) => { actions.Add(item.Draft.Text); return null; });
        PromptDelivery Wait() => box.Submit([recipient], new("old", ["report.xml"]), DeliveryMode.WhenReady, Now).Single();
        var edit = Wait();
        Assert.True(box.BeginEdit(edit, Now));
        Assert.True(box.Cancel(Wait(), Now));
        recipient = recipient with { State = AgentState.Idle };
        box.Pump(Now);
        Assert.Empty(actions);
        Assert.True(box.EndEdit(edit, "new", Now));
        Assert.Equal(["new"], actions);
        Assert.Equal("report.xml", edit.Draft.Files.Single());
        recipient = Agent("a");
        var stale = Wait();
        recipient = Agent("a", AgentState.Idle) with { Revision = 2 };
        box.Pump(Now);
        Assert.Equal(DeliveryState.Cancelled, stale.State);
        recipient = Agent("a");
        var timeout = Wait();
        box.Pump(Now.AddHours(1));
        Assert.Equal(DeliveryState.Failed, timeout.State);
        Assert.Equal(["new"], actions);
    }

    [Theory]
    [InlineData("cancelled", 2)]
    [InlineData("delivered", 1)]
    [InlineData("unknown", 1)]
    public void Replacing_native_messages_requires_positive_cancellation_and_exact_receipts(string status, int sends)
    {
        var agent = Agent("a") with { Bridge = "v1:test", Listening = true };
        var calls = new List<DeliveryAction>();
        var box = new PromptOutbox(_ => agent, (_, action) => { calls.Add(action); return null; });
        var item = box.Submit([agent], new("old"), DeliveryMode.QueueNext, Now).Single();
        void Receipt(string state) => box.Receipt("a", "session-a", "v1:test", item.Id, state, Now);
        box.Receipt("a", "wrong", "v1:test", item.Id, "delivered", Now);
        Assert.Equal(DeliveryState.Submitting, item.State);
        Receipt("queued");
        Assert.True(box.BeginEdit(item, Now));
        Assert.True(box.EndEdit(item, "replacement", Now));
        Assert.Equal(DeliveryAction.Cancel, calls.Last());
        Receipt(status);
        Receipt(status);
        Assert.Equal(sends, calls.Count(a => a == DeliveryAction.Queue));
        if (sends == 2) Assert.Equal("replacement", box.Items.Last().Draft.Text);
    }

    [Fact]
    public void A_receipt_is_metadata_only_and_bridge_commands_carry_the_session_guard()
    {
        var report = IntegrationReport.Parse("a", JsonNode.Parse("""{"source":"opencode-ui","promptBridge":"v1:test","promptReceipt":{"id":"msg_test","sessionId":"a","status":"delivered"}}"""), out var error);
        Assert.Null(error);
        Assert.True(report!.MetadataOnly);
        Assert.Equal("delivered", report.Receipt?.Status);
        var command = new TabCommandQueue().Enqueue("a", "prompt.queue", "msg_test", "hello", prompt: new("session-a", "v1:test"));
        Assert.Equal("session-a", command.ToJson()["prompt"]?["sessionId"]?.ToString());
    }
}
