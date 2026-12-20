using OverShell.App.Hosting;
using OverShell.Core.Agents;
using OverShell.Core.Settings;
using OverShell.Core.Shelf;
using Xunit;

namespace OverShell.Tests;

public sealed class ShelfTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private ShelfStore Store => new(_root.FullName, new WindowsShelf());
    public void Dispose() => _root.Delete(true);
    private static SavedWork Work(string name) => new(Guid.NewGuid(), name, new() { Id = name, WorkingDirectory = @"C:\work" }, "main", DateTimeOffset.Now);

    [Fact]
    public async Task Another_window_cannot_lose_notes_or_resurrect_a_deleted_record()
    {
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Store.SaveAsync([Work($"job-{i}")])));
        var index = await Store.ReadAsync();
        Assert.Equal(10, index.Items.Length);
        var first = index.Items[0];
        var original = first with { Note = "don't forget the tests" };
        var updated = (await Store.SaveAsync([original])).Items.Single(i => i.Id == first.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store.SaveAsync([Work("extra"), first with { Pinned = true }]));
        Assert.Equal(10, (await Store.ReadAsync()).Items.Length);
        Assert.Equal(original.Note, updated.Note);
        await Store.RemoveAsync(updated);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store.SaveAsync([updated]));
        using (Store.Reserve(first.Id)) Assert.ThrowsAny<IOException>(() => Store.Reserve(first.Id));
    }

    [Fact]
    public async Task A_blocked_index_replacement_cannot_leave_orphaned_transcripts_or_replace_the_previous_copy()
    {
        var item = Work("done");
        var old = (await Store.SaveAsync([item])).Items.Single();
        var summary = _root.GetFiles("*.bin").Single().FullName;
        using (File.Open(summary, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = await Record.ExceptionAsync(() => Store.SaveAsync([old with { Title = "pending" }],
                new Dictionary<Guid, CapturedOutput> { [item.Id] = new("never published", "selection") }));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        Assert.Empty(_root.GetFiles("*.text"));
        Assert.Empty(_root.GetFiles("*.tmp"));
        Assert.Equal(old.Revision, (await Store.ReadAsync()).Items.Single().Revision);
    }

    [Fact]
    public async Task Output_and_metadata_are_protected_and_damaged_data_is_not_silently_reset()
    {
        var work = Work("distinctive-private-label");
        var output = new CapturedOutput("distinctive-private-transcript", "screen");
        await Store.SaveAsync([work], new Dictionary<Guid, CapturedOutput> { [work.Id] = output });
        var item = Assert.Single((await Store.ReadAsync()).Items);
        Assert.Equal(output.Text, await Store.TextAsync(item.Output!));
        Assert.All(_root.GetFiles(), file => Assert.DoesNotContain("distinctive-private", File.ReadAllText(file.FullName)));
        await Store.RemoveAsync(item);
        Assert.Empty(_root.GetFiles("*.text"));
        var path = _root.GetFiles("*.bin").Single().FullName;
        File.WriteAllText(path, "damaged");
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => Store.SaveAsync([work]));
        Assert.Equal("damaged", File.ReadAllText(path));
    }

    [Fact]
    public void Saved_searches_combine_structured_filters_without_leaking_archived_tasks()
    {
        var now = DateTimeOffset.Now;
        var job = Work("Token refresh") with { Tags = ["backend"], Collections = ["Release one"], SavedAt = now.AddDays(-40),
            Tab = new() { Harness = "opencode", Project = "OverShell" } };
        var rows = new[] { new WorkRow(job, RecoveryKind.Conversation, null, false), new WorkRow(job with { Archived = true }, RecoveryKind.Conversation, null, false) };
        var match = Assert.Single(ShelfListing.Search(rows, "@OpenCode #BACKEND project:overshell collection:\"Release one\" status:forgotten", now, WorkGroup.Agent));
        Assert.Equal("opencode", match.Section);
        Assert.False(match.Item.Archived);
        Assert.True(Assert.Single(ShelfListing.Search(rows, "status:archived #backend", now)).Item.Archived);
        Assert.Empty(ShelfListing.Search(rows, "status:recent", now));
    }

    [Fact]
    public void A_tab_switching_conversations_cannot_substitute_an_unrelated_task()
    {
        var item = Work("open") with { Tab = new() { Id = "t", Harness = "opencode", SessionId = "ses_exact" } };
        var live = new Core.Extensibility.DirectoryTab(new(null, "main", "generation", "t"), "1", "Work", null, null, null,
            "opencode", "Idle", false, null, null, 321) { HasSessionIdentity = true, SessionId = "ses_exact" };
        Assert.True(item.Matches(live));
        Assert.False(item.Matches(live with { SessionId = "ses_unrelated" }));
        Assert.False(item.Matches(live with { SessionId = null }));
        Assert.False(item.Matches(live with { State = "Exited" }));
        Assert.True(item.Matches(live with { Address = new(null, "other", "new-gen", "other-tab") }));
    }

    [Fact]
    public void Transcript_limits_trim_the_head_without_splitting_a_scalar_or_replaying_escapes()
    {
        var captured = CapturedOutput.Tail("\u001b[31m" + "🙂" + new string('a', 1023), "scrollback", 1024);
        Assert.True(captured.Truncated);
        Assert.Equal(new string('a', 1023), captured.Text);
        Assert.Equal("prompt\nanswer", CapturedOutput.Tail("prompt\n\u001banswer\a", "screen", 1024).Text);
    }

    [Fact]
    public void Exact_recovery_uses_local_rules_never_saved_commands_or_last_session()
    {
        var rules = AgentRules.LoadDefaults();
        var tab = new SavedTab { Id = "a", Harness = "opencode", SessionId = "ses_correct", ResumeCommand = "opencode --continue" };
        var record = Work("test") with { Tab = tab };
        Assert.Equal("opencode --session ses_correct", record.Plan("pwsh.exe", rules).Command);
        Assert.Equal(ResumeMode.Relaunch, record.Plan("opencode.exe", rules).Mode);
        Assert.Null(record.Validate().Tab.ResumeCommand);
        Assert.False(record.SameTask(tab with { SessionId = "ses_other" }));
        foreach (var id in new string?[] { null, "", "wrong id", "-continue", "bad\nvalue" })
            Assert.Equal(ResumeMode.None, (record with { Tab = tab with { SessionId = id } }).Plan("pwsh.exe", rules).Mode);
        Assert.Null((record with { WasOneShot = true }).Plan("pwsh.exe", rules).Command);
        Assert.Null(record.Plan("pwsh.exe", rules, false).Command);
    }
}
